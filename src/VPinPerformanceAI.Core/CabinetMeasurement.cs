namespace VPinPerformanceAI.Core;

public sealed record MonitorMode(string Device, int Width, int Height, double? RefreshHz);
public sealed record CaptureEnvironment(string Cpu, string Gpu, string Driver, string VpxVersion,
    string Backend, string TableRevision, string SettingsHash, MonitorMode? Playfield)
{
    public string PlatformFingerprint => string.Join("|", Cpu, Gpu, Driver, VpxVersion, Backend,
        Playfield?.Device, Playfield?.Width, Playfield?.Height, Playfield?.RefreshHz?.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
    public string Fingerprint => PlatformFingerprint + "|" + TableRevision;
    public bool Complete => new[] {Cpu, Gpu, Driver, VpxVersion, Backend, TableRevision, SettingsHash}
        .All(x => !string.IsNullOrWhiteSpace(x)) && Playfield?.RefreshHz is > 0;
}
public sealed record ResourceSample(DateTimeOffset Time, double? CpuPercent, double? PeakCorePercent,
    double? RamPercent, double? Gpu3DPercent, double? VideoDecodePercent, double? DedicatedGpuMiB,
    double? DiskBytesPerSecond, IReadOnlyDictionary<string,double> ProcessCpuPercent)
{
    public double? CpuMHz { get; init; }
    public double? CpuTempC { get; init; }
    public double? GpuTempC { get; init; }
    public double? GpuMHz { get; init; }
    public double? GpuPowerW { get; init; }
}
public sealed record StreamAssessment(string Role, string Confidence, string Explanation);
public static class CabinetMeasurement
{
    // A process/window match does not prove the swapchain output. No silent guess when several streams exist.
    public static StreamAssessment Assess(FrameStream stream, int streamsForProcess, bool windowOnPlayfield,
        bool knownVpx, bool auxiliary)
    {
        if (auxiliary) return new("auxiliary", "process", "Auxiliary process; not playfield.");
        if (!knownVpx) return new("unknown", "none", "Not identified as VPX.");
        if (streamsForProcess == 1 && windowOnPlayfield && stream.DisplayIntervals.Count >= 120)
            return new("playfield-candidate", "probable", "One VPX stream and a VPX window on the configured monitor; verify output.");
        return new("unverified-vpx", "low", "Multiple streams, missing display intervals or monitor attribution.");
    }
}
public static class CabinetDiagnostics
{
    public static Advice[] Analyze(FrameMetrics m, double hz, IReadOnlyList<ResourceSample> samples,
        double? gpuBusy, double? displayLatency, int? dropped, int knownDropStates)
    {
        var result = PerformanceAdvisor.Analyze(m,hz).ToList();
        double budget = 1000 / hz;
        bool poor = m.AverageFps < hz * .95 || m.SlowFrames > m.Samples * .01;
        bool Sustained(Func<ResourceSample,double?> selector, double limit)
        {
            var a = samples.Select(selector).Where(x => x.HasValue).Select(x => x!.Value).ToArray();
            return a.Length >= 5 && a.Count(x => x >= limit) >= a.Length * .6;
        }
        if (poor && Sustained(s => s.Gpu3DPercent, 90) && gpuBusy >= budget * .8)
            result.Add(new("gpu", "Möglicher GPU-Engpass: hohe 3D-Auslastung und GPU-Zeit. Reflexionen/AO einzeln testen.", "Possible GPU limit: high 3D utilization and GPU time. Test reflections/AO individually."));
        if (poor && Sustained(s => s.PeakCorePercent, 90) && Sustained(s => s.Gpu3DPercent is double g ? 100-g : null, 25))
            result.Add(new("cpu", "Möglicher CPU-Engpass: hohe Auslastung einzelner logischer Kerne bei GPU-Reserve. VPX und Emulation prüfen.", "Possible CPU limit: busy logical cores and GPU headroom. Inspect VPX and emulation."));
        if (poor && Sustained(s => s.VideoDecodePercent, 75))
            result.Add(new("video", "Hohe Videodecodierung parallel zur Messung. PuP-Pack als mögliche Ursache separat testen.", "High video decode during capture. Test PuP pack separately as a possible contributor."));
        if (Sustained(s => s.CpuTempC, 90) || Sustained(s => s.GpuTempC, 85))
            result.Add(new("heat", "Hohe gemeldete Temperatur. Taktraten und Herstellerspezifikation prüfen; kein Beweis für Throttling.", "High reported temperature. Check clocks and vendor limits; not proof of throttling."));
        if (Sustained(s => s.RamPercent, 90))
            result.Add(new("ram", "Hohe Commit-Auslastung. Speicherbedarf und Auslagerung prüfen.", "High committed-memory utilization. Inspect memory pressure and paging."));
        if (dropped is > 0 && knownDropStates > 0)
            result.Add(new("dropped", $"{dropped}/{knownDropStates} bekannte Presents verworfen; VSync/Present Mode prüfen.", $"{dropped}/{knownDropStates} known presents dropped; inspect VSync/present mode."));
        if (displayLatency is double latency)
            result.Add(new("latency", $"P95 Present→Display: {latency:F2} ms. Keine physische Button-Latenz.", $"P95 present-to-display: {latency:F2} ms. Not physical button latency."));
        return result.ToArray();
    }
}

public enum OptimizationGoal { UltraQuality, Balanced, MaximumPerformance, Competitive, Custom }
public sealed record GoalWeights(double Fps, double P99, double Slow, double Quality);
public static class OptimizationPolicy
{
    public static GoalWeights Weights(OptimizationGoal goal) => goal switch
    {
        OptimizationGoal.UltraQuality => new(.30,.20,.15,.35),
        OptimizationGoal.Balanced => new(.35,.30,.25,.10),
        OptimizationGoal.MaximumPerformance => new(.35,.35,.30,0),
        OptimizationGoal.Competitive => new(.20,.45,.35,0),
        _ => new(.35,.30,.25,.10)
    };
    public static double Score(FrameMetrics m, double hz, double quality, GoalWeights w)
    {
        if (m.Samples < 120 || !double.IsFinite(hz) || hz <= 0 || m.P99Ms <= 0)
            throw new ArgumentException("Insufficient evidence.");
        double[] weights = [w.Fps,w.P99,w.Slow,w.Quality];
        if (weights.Any(x => !double.IsFinite(x) || x < 0) || weights.Sum() <= 0) throw new ArgumentException("Invalid weights.");
        // Competitive is still a frame-delivery proxy, not a physical latency measure.
        return 100 * (w.Fps*Math.Clamp(m.AverageFps/hz,0,1) + w.P99*Math.Clamp(1000/hz/m.P99Ms,0,1)
            + w.Slow*(1-(double)m.SlowFrames/m.Samples) + w.Quality*Math.Clamp(quality,0,1))/weights.Sum();
    }
}
