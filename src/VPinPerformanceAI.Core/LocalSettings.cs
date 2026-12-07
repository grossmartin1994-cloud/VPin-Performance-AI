using System.Text.Json;

namespace VPinPerformanceAI.Core;

public sealed record LocalSettings
{
    public string Language { get; init; } = "";
    public string TableFolder { get; init; } = "";
    public string PresentMonPath { get; init; } = "";
    public string PlayfieldDevice { get; init; } = "";
    public string BackglassDevice { get; init; } = "";
    public string DmdDevice { get; init; } = "";
    public string JoystickMapping { get; init; } = "";
    public double TargetHz { get; init; } = 60;
    public bool AutoRefreshHz { get; init; } = true;
    public OptimizationGoal Goal { get; init; } = OptimizationGoal.Balanced;
    public GoalWeights CustomWeights { get; init; } = new(.35,.30,.25,.10);
    public string Previous { get; init; } = "LeftShift";
    public string Next { get; init; } = "RightShift";
    public string Confirm { get; init; } = "Return";
    public string Back { get; init; } = "Escape";
}

public sealed class SettingsStore(string file)
{
    public LocalSettings Load() => File.Exists(file)
        ? JsonSerializer.Deserialize<LocalSettings>(File.ReadAllText(file))
            ?? throw new InvalidDataException("Settings contain no object.")
        : new LocalSettings();

    public void Save(LocalSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
        var temp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temp, file, overwrite: true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}

public static class TableScanner
{
    public static string[] Scan(string folder, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
            throw new DirectoryNotFoundException(folder);
        var root = Path.GetFullPath(folder);
        if (File.GetAttributes(root).HasFlag(FileAttributes.ReparsePoint))
            throw new IOException("Choose a non-linked table directory.");
        var result = new List<string>();
        // A user-selected directory only; avoid junctions, symlinks and whole-drive searches.
        foreach (var path in Directory.EnumerateFiles(root, "*", new EnumerationOptions
        {
            RecurseSubdirectories = true, IgnoreInaccessible = false,
            AttributesToSkip = FileAttributes.ReparsePoint, MaxRecursionDepth = 12
        }))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.Equals(Path.GetExtension(path), ".vpx", StringComparison.OrdinalIgnoreCase))
                result.Add(path);
        }
        return result.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToArray();
    }
}

public static class ButtonMap
{
    public static bool IsUnique(IEnumerable<string> keys)
    {
        var values = keys.ToArray();
        return values.Length == 4 && values.All(x => !string.IsNullOrWhiteSpace(x))
            && values.Distinct(StringComparer.OrdinalIgnoreCase).Count() == 4;
    }
}
