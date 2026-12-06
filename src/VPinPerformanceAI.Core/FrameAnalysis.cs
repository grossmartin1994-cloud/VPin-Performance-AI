using System.Globalization;
using Microsoft.VisualBasic.FileIO;

namespace VPinPerformanceAI.Core;

public sealed record FrameMetrics(int Samples, double AverageFps, double MedianMs, double P95Ms,
    double P99Ms, double OnePercentLowFps, int SlowFrames, double SlowThresholdMs);

public static class FrameAnalysis
{
    // Nearest-rank percentiles; 1% low = reciprocal of the mean of the slowest ceil(N/100) intervals.
    public static FrameMetrics Calculate(IEnumerable<double> intervals, double refreshHz)
    {
        if (!double.IsFinite(refreshHz) || refreshHz < 1 || refreshHz > 1000)
            throw new ArgumentOutOfRangeException(nameof(refreshHz));
        var a = intervals.ToArray();
        if (a.Length == 0 || a.Any(x => !double.IsFinite(x) || x <= 0))
            throw new InvalidDataException("Positive finite frame intervals are required.");
        Array.Sort(a);
        double Rank(double p) => a[Math.Max(0, (int)Math.Ceiling(p * a.Length) - 1)];
        var tail = Math.Max(1, (int)Math.Ceiling(a.Length * .01));
        double threshold = 1.5 * 1000 / refreshHz;
        return new(a.Length, 1000 / a.Average(), Rank(.5), Rank(.95), Rank(.99),
            1000 / a.TakeLast(tail).Average(), a.Count(x => x > threshold), threshold);
    }
}

public sealed record FrameStream(string Application, string ProcessId, string SwapChain,
    IReadOnlyList<double> PresentIntervals, IReadOnlyList<double> DisplayIntervals, int InvalidPresent, int MissingDisplay);

public static class PresentMonCsv
{
    public static FrameStream[] Read(string path, CancellationToken token = default)
    {
        const int maxRows = 2_000_000;
        using var parser = new TextFieldParser(path);
        parser.TextFieldType = FieldType.Delimited;
        parser.SetDelimiters(",");
        parser.HasFieldsEnclosedInQuotes = true;
        var header = parser.ReadFields() ?? throw new InvalidDataException("Empty CSV.");
        int Col(string name) => Array.FindIndex(header, x => string.Equals(x.Trim(), name, StringComparison.OrdinalIgnoreCase));
        int app = Col("Application"), pid = Col("ProcessID"), swap = Col("SwapChainAddress");
        int present = Col("MsBetweenPresents"), display = Col("MsBetweenDisplayChange");
        if (app < 0 || pid < 0 || swap < 0 || present < 0)
            throw new InvalidDataException("Expected PresentMon console CSV with Application, ProcessID, SwapChainAddress and MsBetweenPresents.");
        var groups = new Dictionary<(string App, string Pid, string Swap), Accumulator>();
        int rows = 0;
        while (!parser.EndOfData)
        {
            token.ThrowIfCancellationRequested();
            if (++rows > maxRows) throw new InvalidDataException("CSV exceeds the two-million-row import limit.");
            var row = parser.ReadFields() ?? Array.Empty<string>();
            if (row.Length != header.Length) throw new InvalidDataException($"Unexpected column count in record {rows}.");
            var key = (row[app], row[pid], row[swap]);
            if (key.Item1.Length == 0 || key.Item2.Length == 0 || key.Item3.Length == 0)
                throw new InvalidDataException("Missing stream identity.");
            if (!groups.TryGetValue(key, out var g)) groups[key] = g = new();
            if (TryInterval(row[present], out double p)) g.Present.Add(p); else g.InvalidPresent++;
            if (display >= 0 && TryInterval(row[display], out double d)) g.Display.Add(d); else g.MissingDisplay++;
        }
        return groups.Select(x => new FrameStream(x.Key.App, x.Key.Pid, x.Key.Swap,
            x.Value.Present.AsReadOnly(), x.Value.Display.AsReadOnly(), x.Value.InvalidPresent, x.Value.MissingDisplay))
            .OrderByDescending(x => x.PresentIntervals.Count).ToArray();
    }

    private static bool TryInterval(string value, out double ms) =>
        double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out ms) && double.IsFinite(ms) && ms > 0;

    private sealed class Accumulator
    {
        public List<double> Present { get; } = new();
        public List<double> Display { get; } = new();
        public int InvalidPresent;
        public int MissingDisplay;
    }
}
