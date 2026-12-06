using System.Security.Cryptography;
using System.Text;

namespace VPinPerformanceAI.Core;

public sealed record OptimizationCandidate(string Name, string Key, string Value, string Description);
public static class SafeOptimizer
{
    // VPX 10.8 table override experiment; only allowlisted graphics options.
    public static readonly IReadOnlyList<OptimizationCandidate> Candidates = Array.AsReadOnly(new[]
    {
        new OptimizationCandidate("AO static", "DynamicAO", "0", "Test static ambient occlusion"),
        new OptimizationCandidate("AO disabled", "DisableAO", "1", "Test without ambient occlusion")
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
    // Export only. Never write to a live VPX table or the global configuration.
    public static string Export(string table, string outputDirectory, OptimizationCandidate candidate)
    {
        if (!Path.IsPathFullyQualified(table) || !File.Exists(table) || !Path.GetExtension(table).Equals(".vpx", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Select an existing VPX table.");
        var ini = Path.ChangeExtension(table, ".ini");
        var original = File.Exists(ini) ? File.ReadAllBytes(ini) : Array.Empty<byte>();
        var utf8 = new UTF8Encoding(false, true);
        string text = utf8.GetString(original).TrimStart('\uFEFF');
        var preview = BuildPreview(text, candidate);
        var dir = Path.Combine(outputDirectory, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        File.WriteAllBytes(Path.Combine(dir, "original.ini.backup"), original);
        File.WriteAllText(Path.Combine(dir, "candidate.ini"), preview, utf8);
        File.WriteAllText(Path.Combine(dir, "manifest.json"), System.Text.Json.JsonSerializer.Serialize(new
        {
            Table = table, OriginalExists = File.Exists(ini), OriginalSha256 = Hash(original),
            Candidate = candidate, CreatedUtc = DateTimeOffset.UtcNow
        }));
        return dir;
    }
}
