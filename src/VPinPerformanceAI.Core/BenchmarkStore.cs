using Microsoft.Data.Sqlite;
using System.Text.Json;

namespace VPinPerformanceAI.Core;

public sealed record BenchmarkRow(string Id, string Capture, string Table, string Context, string Profile,
    string Stream, string Metric, double Hz, FrameMetrics Metrics, DateTimeOffset RecordedAt)
{
    public CaptureEnvironment? Environment { get; init; }
    public StreamAssessment? Attribution { get; init; }
    public int? Dropped { get; init; }
    public int KnownDropStates { get; init; }
    public double? GpuBusyP95 { get; init; }
    public double? CpuBusyP95 { get; init; }
    public double? RenderCompleteP95 { get; init; }
    public double? DisplayLatencyP95 { get; init; }
    public string PresentMode { get; init; } = "";
    public string SyncInterval { get; init; } = "";
    public string ResourceFile { get; init; } = "";
    public int MissingIntervals { get; init; }
    public string CaptureType { get; init; } = "";
}

public sealed class BenchmarkStore(string file)
{
    private SqliteConnection Open()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = file, Pooling = false }.ToString());
        connection.Open();
        using var schema = connection.CreateCommand();
        schema.CommandText = """
            CREATE TABLE IF NOT EXISTS benchmarks (
                id TEXT PRIMARY KEY, table_path TEXT NOT NULL, context_key TEXT NOT NULL,
                recorded_at TEXT NOT NULL, payload TEXT NOT NULL
            );
            CREATE INDEX IF NOT EXISTS ix_benchmarks_table ON benchmarks(table_path, context_key);
            """;
        try { schema.ExecuteNonQuery(); return connection; }
        catch { connection.Dispose(); throw; }
    }
    public void Save(BenchmarkRow row)
    {
        using var connection = Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "INSERT OR REPLACE INTO benchmarks(id,table_path,context_key,recorded_at,payload) VALUES($id,$table,$ctx,$date,$json)";
        cmd.Parameters.AddWithValue("$id", row.Id);
        cmd.Parameters.AddWithValue("$table", row.Table);
        cmd.Parameters.AddWithValue("$ctx", row.Context);
        cmd.Parameters.AddWithValue("$date", row.RecordedAt.ToUniversalTime().ToString("O"));
        cmd.Parameters.AddWithValue("$json", JsonSerializer.Serialize(row));
        cmd.ExecuteNonQuery();
    }
    public BenchmarkRow[] Recent(int limit = 200)
    {
        using var connection = Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT payload FROM benchmarks ORDER BY recorded_at DESC LIMIT $limit";
        cmd.Parameters.AddWithValue("$limit", Math.Clamp(limit, 1, 5000));
        using var reader = cmd.ExecuteReader();
        var rows = new List<BenchmarkRow>();
        while (reader.Read()) if (JsonSerializer.Deserialize<BenchmarkRow>(reader.GetString(0)) is { } row) rows.Add(row);
        return rows.ToArray();
    }
}

public sealed record Advice(string Code, string German, string English);
public static class PerformanceAdvisor
{
    public static Advice[] Analyze(FrameMetrics m, double hz)
    {
        var budget = 1000 / hz;
        var result = new List<Advice>();
        if (m.Samples < hz * 10)
            result.Add(new("short", "Wenige Messintervalle: längeren, vergleichbaren Test durchführen.", "Few measured intervals: record a longer comparable test."));
        if (m.AverageFps < hz * .95)
            result.Add(new("fps", "Durchschnitt unter Ziel. CPU/GPU-Auslastung und Synchronisation prüfen; Ursache noch unbekannt.", "Average below target. Inspect CPU/GPU usage and synchronization; cause unknown."));
        if (m.P99Ms > budget * 1.5 || m.SlowFrames >= m.Samples * .01)
            result.Add(new("stutter", "Langsame Frames erkannt. Vergleichstest mit einer Grafikoption, z.B. AO, durchführen.", "Slow frames detected. Compare one graphics option, e.g. AO."));
        if (result.Count == 0)
            result.Add(new("stable", "Gemessene Intervalle nahe Ziel; keine sichere Aussage zur Eingabelatenz.", "Measured intervals near target; no conclusion about input latency."));
        return result.ToArray();
    }
}

public sealed record ProfileEvidence(string Profile, int Runs, double MedianP99, double MedianSlowRate, double MedianFps)
{
    public double? GoalScore { get; init; }
}
public static class LocalLearning
{
    // Only compare an explicitly chosen context, same table, metric and target Hz. Require repeated runs.
    public static ProfileEvidence[] Rank(IEnumerable<BenchmarkRow> rows, string table, string context, string metric, double hz, OptimizationGoal goal = OptimizationGoal.Balanced, GoalWeights? custom = null, bool requireEnvironment = false)
    {
        if (string.IsNullOrWhiteSpace(table) || string.IsNullOrWhiteSpace(context)) return Array.Empty<ProfileEvidence>();
        double Median(IEnumerable<double> xs)
        {
            var a = xs.OrderBy(x => x).ToArray();
            return (a[(a.Length - 1) / 2] + a[a.Length / 2]) / 2;
        }
        var eligible = rows.Where(r => r.Table == table && r.Context == context && r.Metric == metric && r.Hz == hz
            && !string.IsNullOrWhiteSpace(r.Profile) && r.Metrics.Samples >= hz * 10 && (!requireEnvironment || r.Metrics.DurationSeconds >= 60)).ToArray();
        if (requireEnvironment)
        {
            eligible = eligible.Where(r => r.Environment?.Complete == true && r.Attribution?.Role == "playfield-candidate").ToArray();
            if (eligible.Select(r => r.Environment!.Fingerprint).Distinct().Count() != 1 ||
                eligible.Select(r => r.Environment!.SettingsHash.Split(':').Last()).Distinct().Count() != 1 ||
                eligible.GroupBy(r => r.Profile).Any(g => g.Select(r => r.Environment!.SettingsHash).Distinct().Count() != 1))
                return Array.Empty<ProfileEvidence>();
        }
        return eligible.GroupBy(r => r.Profile).Select(g => g.GroupBy(r => r.Capture).Where(x => x.Count() == 1).Select(x => x.Single()).ToArray())
            .Where(g => g.Length >= 2)
            .Select(g => new ProfileEvidence(g[0].Profile, g.Length, Median(g.Select(r => r.Metrics.P99Ms)),
                Median(g.Select(r => (double)r.Metrics.SlowFrames / r.Metrics.Samples)), Median(g.Select(r => r.Metrics.AverageFps)))
            { GoalScore = Median(g.Select(r => OptimizationPolicy.Score(r.Metrics,hz,r.Profile == "Baseline" ? 1 : .7,custom ?? OptimizationPolicy.Weights(goal)))) })
            .OrderByDescending(x => x.GoalScore).ThenBy(x => x.MedianSlowRate).ThenBy(x => x.MedianP99).ToArray();
    }

    // Reuse only matched platform evidence; each table counts once. A suggestion is not an automatic configuration change.
    public static string[] Prioritize(IEnumerable<BenchmarkRow> rows, CaptureEnvironment platform, double hz)
    {
        if (!platform.Complete) return Array.Empty<string>();
        var data = rows.Where(r => r.Environment?.Complete == true &&
            r.Environment.PlatformFingerprint == platform.PlatformFingerprint &&
            r.Environment.SettingsHash.Split(':').Last() == platform.SettingsHash.Split(':').Last() &&
            r.Context.StartsWith("AB:",StringComparison.Ordinal) && r.Metric=="display" && r.Hz==hz).ToArray();
        var evidence = new List<(string Profile,string Table,double Gain)>();
        foreach(var group in data.GroupBy(r=>(r.Table,r.Context)))
        {
            var ranks=Rank(group,group.Key.Table,group.Key.Context,"display",hz,OptimizationGoal.MaximumPerformance,requireEnvironment:true);
            var baseline=ranks.FirstOrDefault(r=>r.Profile=="Baseline");
            if(baseline?.GoalScore is not double start) continue;
            foreach(var candidate in ranks.Where(r=>r.Profile!="Baseline"&&r.GoalScore.HasValue))
                evidence.Add((candidate.Profile,group.Key.Table,candidate.GoalScore!.Value-start));
        }
        return evidence.GroupBy(x=>x.Profile)
            .Select(g=>new {Profile=g.Key, Tables=g.GroupBy(x=>x.Table).Select(t=>t.Average(x=>x.Gain)).ToArray()})
            .Where(x=>x.Tables.Length>=2 && x.Tables.Average()>2 && x.Tables.Count(v=>v>0)>x.Tables.Length/2)
            .OrderByDescending(x=>x.Tables.Average()).Select(x=>x.Profile).ToArray();
    }
}
