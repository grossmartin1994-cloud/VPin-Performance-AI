namespace VPinPerformanceAI.Core;

// A transparent frame-delivery indicator, not an overall hardware or latency rating.
public static class PerformanceScore
{
    public static double? Calculate(FrameMetrics metrics, double hz)
    {
        if (metrics.Samples < 120 || !double.IsFinite(hz) || hz <= 0
            || !double.IsFinite(metrics.AverageFps) || metrics.AverageFps <= 0
            || !double.IsFinite(metrics.P99Ms) || metrics.P99Ms <= 0
            || metrics.SlowFrames < 0 || metrics.SlowFrames > metrics.Samples) return null;
        var attainment = Math.Clamp(metrics.AverageFps / hz, 0, 1);
        var consistency = Math.Clamp(1000 / hz / metrics.P99Ms, 0, 1);
        var slowRate = (double)metrics.SlowFrames / metrics.Samples;
        return 100 * (.60 * attainment + .25 * consistency + .15 * (1 - slowRate));
    }
}
