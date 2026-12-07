using System.Globalization;

namespace VPinPerformanceAI.Core;

public static class CaptureArguments
{
    public static readonly IReadOnlyList<string> DefaultTargets = Array.AsReadOnly(new[]
    {
        "VPinballX.exe", "VPinballX64.exe", "VPinballX_GL.exe", "VPinballX_GL64.exe",
        "VPinballX_BGFX64.exe"
    });

    public static readonly IReadOnlyList<string> AuxiliaryTargets = Array.AsReadOnly(new[] { "PinUPPlayer.exe", "B2SBackglassServerEXE.exe", "DmdDevice.exe", "DmdExt.exe" });

    public static string[] Build(string output, string session, int seconds, int delay, IEnumerable<string>? targets = null, int? processId = null)
    {
        if (seconds < 10 || seconds > (processId.HasValue ? 1800 : 300)) throw new ArgumentOutOfRangeException(nameof(seconds));
        if (delay < 0 || delay > 60) throw new ArgumentOutOfRangeException(nameof(delay));
        if (string.IsNullOrWhiteSpace(output) || !Path.IsPathFullyQualified(output))
            throw new ArgumentException("Absolute output path required.", nameof(output));
        if (string.IsNullOrWhiteSpace(session) || !session.StartsWith("VPinPerformanceAI-", StringComparison.Ordinal)
            || session.Any(x => !char.IsAsciiLetterOrDigit(x) && x != '-'))
            throw new ArgumentException("Invalid private capture session name.", nameof(session));
        var names = (targets ?? DefaultTargets).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (names.Length == 0 || names.Length > 16 || names.Any(n => string.IsNullOrWhiteSpace(n)
            || n.Any(c => c is '/' or '\\' or ':' or '"' || char.IsControl(c))
            || !n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("Use executable file names, not paths.", nameof(targets));
        var args = new List<string> { "--v1_metrics", "--no_console_stats", "--no_track_input",
            "--session_name", session, "--output_file", output, "--timed", seconds.ToString(CultureInfo.InvariantCulture),
            "--terminate_after_timed" };
        if (delay > 0) { args.Add("--delay"); args.Add(delay.ToString(CultureInfo.InvariantCulture)); }
        if (processId is int pid)
        {
            if (pid <= 0) throw new ArgumentOutOfRangeException(nameof(processId));
            args.Add("--process_id"); args.Add(pid.ToString(CultureInfo.InvariantCulture));
            args.Add("--terminate_on_proc_exit");
        }
        else foreach (var name in names) { args.Add("--process_name"); args.Add(name); }
        return args.ToArray();
    }
}
