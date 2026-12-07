using System.Security.Cryptography;
using System.Text;

namespace VPinPerformanceAI.Core;

public sealed record OptimizationCandidate(string Name, string Key, string Value, string Description);
public sealed record OptimizationManifest(string Table, bool OriginalExists, string OriginalSha256, string CandidateSha256,
    OptimizationCandidate Candidate, DateTimeOffset CreatedUtc);
public static class SafeOptimizer
{
    // VPX 10.8 table override experiment; only allowlisted graphics options.
    public static readonly IReadOnlyList<OptimizationCandidate> Candidates = Array.AsReadOnly(new[]
    {
        new OptimizationCandidate("AO static", "DynamicAO", "0", "Test static ambient occlusion"),
        new OptimizationCandidate("AO disabled", "DisableAO", "1", "Test without ambient occlusion"),
        new OptimizationCandidate("SSR disabled", "SSRefl", "0", "Test without screen-space reflections"),
        new OptimizationCandidate("Playfield reflections disabled", "PFReflection", "0", "Test without playfield reflections"),
        new OptimizationCandidate("Post-process AA disabled", "FXAA", "0", "Test without post-process AA")
    });

    public static string BuildPreview(string original, OptimizationCandidate candidate)
    {
        if (!Candidates.Contains(candidate)) throw new ArgumentException("Unknown graphics candidate.");
        // Retain all unknown content; reject ambiguous duplicate Player sections and duplicate keys.
        var newline = original.Contains("\r\n") ? "\r\n" : "\n";
        var lines = original.Replace("\r\n", "\n").Split('\n').ToList();
        if (lines.Count == 1 && lines[0] == "") lines.Clear();
        var sections = Enumerable.Range(0, lines.Count).Where(i => lines[i].Trim().StartsWith('[')).ToArray();
        var players = sections.Where(i => lines[i].Trim().Equals("[Player]", StringComparison.OrdinalIgnoreCase)).ToArray();
        if (players.Length > 1) throw new InvalidDataException("Duplicate Player section.");
        if (players.Length == 0)
        {
            lines.Add("[Player]"); lines.Add(candidate.Key + " = " + candidate.Value);
        }
        else
        {
            int begin = players[0] + 1, end = sections.FirstOrDefault(i => i >= begin, lines.Count);
            var keys = Enumerable.Range(begin, end - begin).Where(i =>
            {
                int equals = lines[i].IndexOf('=');
                return equals > 0 && lines[i][..equals].Trim().Equals(candidate.Key, StringComparison.OrdinalIgnoreCase);
            }).ToArray();
            if (keys.Length > 1) throw new InvalidDataException("Duplicate graphics key.");
            if (keys.Length == 1) lines[keys[0]] = candidate.Key + " = " + candidate.Value;
            else lines.Insert(end, candidate.Key + " = " + candidate.Value);
        }
        return string.Join(newline, lines);
    }

    public static string Hash(byte[] data) => Convert.ToHexString(SHA256.HashData(data));
    // Export first. Application of a candidate is separate, explicit, hash-guarded and reversible.
    public static string Export(string table, string outputDirectory, OptimizationCandidate candidate)
    {
        if (!Path.IsPathFullyQualified(table) || !File.Exists(table) || !Path.GetExtension(table).Equals(".vpx", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Select an existing VPX table.");
        var ini = Path.ChangeExtension(table, ".ini");
        var original = File.Exists(ini) ? File.ReadAllBytes(ini) : Array.Empty<byte>();
        var utf8 = new UTF8Encoding(false, true);
        string text = utf8.GetString(original).TrimStart('\uFEFF');
        var preview = BuildPreview(text, candidate);
        byte[] previewBytes = utf8.GetBytes(preview);
        if (original.AsSpan().StartsWith(new byte[] { 0xEF, 0xBB, 0xBF }))
            previewBytes = new byte[] { 0xEF, 0xBB, 0xBF }.Concat(previewBytes).ToArray();
        var dir = Path.Combine(outputDirectory, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        File.WriteAllBytes(Path.Combine(dir, "original.ini.backup"), original);
        File.WriteAllBytes(Path.Combine(dir, "candidate.ini"), previewBytes);
        File.WriteAllText(Path.Combine(dir, "manifest.json"), System.Text.Json.JsonSerializer.Serialize(
            new OptimizationManifest(table, File.Exists(ini), Hash(original), Hash(previewBytes), candidate, DateTimeOffset.UtcNow)));
        return dir;
    }

    public static OptimizationManifest ReadManifest(string directory) =>
        System.Text.Json.JsonSerializer.Deserialize<OptimizationManifest>(File.ReadAllText(Path.Combine(directory, "manifest.json")))
        ?? throw new InvalidDataException("Invalid optimization manifest.");

    public static void ApplyOrRestore(string directory, string tableRoot, bool restore)
    {
        var m = ReadManifest(directory);
        if (!Candidates.Contains(m.Candidate)) throw new InvalidDataException("Unknown graphics candidate.");
        string table = Path.GetFullPath(m.Table);
        string root = Path.GetFullPath(tableRoot);
        string relative = Path.GetRelativePath(root, table);
        if (relative == ".." || relative.StartsWith(".." + Path.DirectorySeparatorChar) || Path.IsPathRooted(relative)
            || !File.Exists(table) || !Path.GetExtension(table).Equals(".vpx", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Table is outside the selected table directory.");
        string ini = Path.ChangeExtension(table, ".ini");
        if (Path.GetFileName(ini).Equals("VPinballX.ini", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Global configuration is not supported.");
        for (var parent = new DirectoryInfo(Path.GetDirectoryName(table)!); parent is not null; parent = parent.Parent)
            if (parent.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new IOException("Linked directories are not supported.");
        if (File.GetAttributes(table).HasFlag(FileAttributes.ReparsePoint)
            || (File.Exists(ini) && File.GetAttributes(ini).HasFlag(FileAttributes.ReparsePoint)))
            throw new IOException("Linked files are not supported.");
        var original = File.ReadAllBytes(Path.Combine(directory, "original.ini.backup"));
        var candidate = File.ReadAllBytes(Path.Combine(directory, "candidate.ini"));
        if (Hash(original) != m.OriginalSha256 || Hash(candidate) != m.CandidateSha256)
            throw new InvalidDataException("Backup or candidate checksum mismatch.");
        var utf8 = new UTF8Encoding(false, true);
        var expected = BuildPreview(utf8.GetString(original).TrimStart('\uFEFF'), m.Candidate);
        if (utf8.GetString(candidate).TrimStart('\uFEFF') != expected)
            throw new InvalidDataException("Candidate includes unauthorized changes.");
        var exists = File.Exists(ini);
        string expectedHash = restore ? m.CandidateSha256 : m.OriginalSha256;
        bool expectedExists = restore || m.OriginalExists;
        if (exists != expectedExists || (exists && Hash(File.ReadAllBytes(ini)) != expectedHash))
            throw new IOException("Current INI changed; refusing to overwrite. Keep the backup and resolve manually.");
        if (restore && !m.OriginalExists)
        {
            File.Delete(ini);
            return;
        }
        var temp = ini + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                file.Write(restore ? original : candidate); file.Flush(flushToDisk: true);
            }
            if (exists) File.Replace(temp, ini, null);
            else File.Move(temp, ini);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
