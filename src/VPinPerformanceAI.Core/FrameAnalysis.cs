using System.Globalization;
using Microsoft.VisualBasic.FileIO;

namespace VPinPerformanceAI.Core;

public sealed record FrameMetrics(int Samples, double AverageFps, double MedianMs, double P95Ms,
    double P99Ms, double OnePercentLowFps, int SlowFrames, double SlowThresholdMs)
{
    public double P999Ms { get; init; }
    public double PointOnePercentLowFps { get; init; }
    public double DurationSeconds { get; init; }
    public int StutterEpisodes { get; init; }
    public int LongestSlowRun { get; init; }
    public double EpisodesPerMinute { get; init; }
    public int SevereFrames { get; init; }
}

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
        double threshold = 1.5 * 1000 / refreshHz;
        int episodes = 0, run = 0, longest = 0;
        foreach (double interval in a)
        {
            if (interval > threshold) { if (run++ == 0) episodes++; longest = Math.Max(longest, run); }
            else run = 0;
        }
        double duration = a.Sum() / 1000;
        Array.Sort(a);
        double Rank(double p) => a[Math.Max(0, (int)Math.Ceiling(p * a.Length) - 1)];
        var tail = Math.Max(1, (int)Math.Ceiling(a.Length * .01));
        return new FrameMetrics(a.Length, 1000 / a.Average(), Rank(.5), Rank(.95), Rank(.99),
            1000 / a.TakeLast(tail).Average(), a.Count(x => x > threshold), threshold)
        {
            P999Ms = Rank(.999), PointOnePercentLowFps = 1000 / a.TakeLast(Math.Max(1, (int)Math.Ceiling(a.Length * .001))).Average(),
            DurationSeconds = duration, StutterEpisodes = episodes, LongestSlowRun = longest,
            EpisodesPerMinute = episodes * 60 / duration, SevereFrames = a.Count(x => x >= 2.5 * 1000 / refreshHz)
        };
    }
}

public sealed record FrameStream(string Application, string ProcessId, string SwapChain,
    IReadOnlyList<double> PresentIntervals, IReadOnlyList<double> DisplayIntervals, int InvalidPresent, int MissingDisplay)
{
    public int? DroppedFrames { get; init; }
    public int KnownDropStates { get; init; }
    public double? GpuActiveP95Ms { get; init; }
    public double? CpuBusyP95Ms { get; init; }
    public double? RenderCompleteP95Ms { get; init; }
    public double? PresentToDisplayP95Ms { get; init; }
    public string PresentMode { get; init; } = "";
    public string SyncInterval { get; init; } = "";
}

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
        int dropped = Col("Dropped"), gpu = Col("MsGPUActive"), latency = Col("MsUntilDisplayed"),
            mode = Col("PresentMode"), sync = Col("SyncInterval"), cpu = Col("MsCPUBusy"), render = Col("MsUntilRenderComplete");
        if (gpu < 0) gpu = Col("MsGPUBusy");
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
            bool wasDropped = dropped >= 0 && row[dropped] == "1";
            if (dropped >= 0 && row[dropped] is "0" or "1") { g.KnownDrops++; if (wasDropped) g.Drops++; }
            if (!wasDropped && display >= 0 && TryInterval(row[display], out double d)) g.Display.Add(d); else g.MissingDisplay++;
            if (gpu >= 0 && TryInterval(row[gpu], out double active)) g.Gpu.Add(active);
            if (cpu >= 0 && TryInterval(row[cpu], out double busy)) g.Cpu.Add(busy);
            if (render >= 0 && TryInterval(row[render], out double complete)) g.Render.Add(complete);
            if (!wasDropped && latency >= 0 && TryInterval(row[latency], out double delay)) g.Latency.Add(delay);
            if (mode >= 0) g.Modes.Add(row[mode]);
            if (sync >= 0) g.Sync.Add(row[sync]);
        }
        return groups.Select(x => new FrameStream(x.Key.App, x.Key.Pid, x.Key.Swap,
            x.Value.Present.AsReadOnly(), x.Value.Display.AsReadOnly(), x.Value.InvalidPresent, x.Value.MissingDisplay)
            {
                DroppedFrames = x.Value.KnownDrops == 0 ? null : x.Value.Drops, KnownDropStates = x.Value.KnownDrops,
                GpuActiveP95Ms = Percentile(x.Value.Gpu), CpuBusyP95Ms = Percentile(x.Value.Cpu), RenderCompleteP95Ms = Percentile(x.Value.Render), PresentToDisplayP95Ms = Percentile(x.Value.Latency),
                PresentMode = string.Join(" / ", x.Value.Modes.Order()), SyncInterval = string.Join(" / ", x.Value.Sync.Order())
            })
            .OrderByDescending(x => x.PresentIntervals.Count).ToArray();
    }

    private static double? Percentile(List<double> a)
    {
        if (a.Count == 0) return null;
        a.Sort(); return a[(int)Math.Ceiling(a.Count * .95) - 1];
    }

    private static bool TryInterval(string value, out double ms) =>
        double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out ms) && double.IsFinite(ms) && ms > 0;

    private sealed class Accumulator
    {
        public List<double> Present { get; } = new();
        public List<double> Display { get; } = new();
        public List<double> Gpu { get; } = new();
        public List<double> Cpu { get; } = new();
        public List<double> Render { get; } = new();
        public List<double> Latency { get; } = new();
        public HashSet<string> Modes { get; } = new();
        public HashSet<string> Sync { get; } = new();
        public int Drops, KnownDrops;
        public int InvalidPresent;
        public int MissingDisplay;
    }
}
