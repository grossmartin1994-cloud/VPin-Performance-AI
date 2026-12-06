using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.VisualBasic.FileIO;
using VPinPerformanceAI.Core;

namespace VPinPerformanceAI.App;

internal sealed record CaptureIdentity(string Table, string Context, string Profile);
internal sealed record LiveStream(string Name, string Pid, string SwapChain, double[] Intervals);
internal sealed record LiveSnapshot(string Capture, DateTimeOffset Updated, LiveStream[] Streams);

internal sealed class SessionMonitor(string csv, string captureId, IEnumerable<string> targets)
{
    private readonly HashSet<string> targetNames = new(targets, StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, HashSet<string>> observed = new();
    private readonly Dictionary<(string Name, string Pid, string Swap), Queue<double>> rolling = new();
    private string[]? header;
    private long offset;
    private static string SnapshotFile => Path.Combine(CaptureWorker.DataFolder, "live.json");
    public void Tick()
    {
        try { Observe(); } catch (Exception) { }
        try
        {
            if (!ReadNewLines()) return;
            WriteJson(SnapshotFile, new LiveSnapshot(captureId, DateTimeOffset.UtcNow,
                rolling.Select(x => new LiveStream(x.Key.Name, x.Key.Pid, x.Key.Swap, x.Value.ToArray())).ToArray()));
        }
        catch (Exception) { /* capture must continue even if optional live preview is unavailable */ }
    }
    public static LiveSnapshot? ReadLive()
    {
        try { return JsonSerializer.Deserialize<LiveSnapshot>(File.ReadAllText(SnapshotFile)); }
        catch (Exception) { return null; }
    }

    private void Observe()
    {
        // Targets are validated executable names; escape WQL string literals.
        var where = string.Join(" OR ", targetNames.Select(n => "Name = '" + n.Replace("'", "\\'") + "'"));
        using var query = new ManagementObjectSearcher("SELECT Name, ProcessId, CommandLine FROM Win32_Process WHERE " + where);
        using var results = query.Get();
        foreach (ManagementObject row in results)
        {
            using (row)
            {
                string name = row["Name"]?.ToString() ?? "";
                if (!targetNames.Contains(name)) continue;
                string pid = Convert.ToString(row["ProcessId"], CultureInfo.InvariantCulture) ?? "";
                var path = TablePath(row["CommandLine"] as string);
                if (!observed.TryGetValue(pid, out var paths)) observed[pid] = paths = new(StringComparer.OrdinalIgnoreCase);
                paths.Add(path ?? "");
            }
        }
    }

    internal static string? TablePath(string? command)
    {
        if (string.IsNullOrWhiteSpace(command)) return null;
        IntPtr argv = CommandLineToArgvW(command, out int count);
        if (argv == IntPtr.Zero) return null;
        try
        {
            var matches = new List<string>();
            for (int i = 1; i < count; i++)
            {
                var value = Marshal.PtrToStringUni(Marshal.ReadIntPtr(argv, i * IntPtr.Size));
                if (value is not null && Path.IsPathFullyQualified(value) && value.EndsWith(".vpx", StringComparison.OrdinalIgnoreCase) && File.Exists(value))
                    matches.Add(Path.GetFullPath(value));
            }
            return matches.Distinct(StringComparer.OrdinalIgnoreCase).Count() == 1 ? matches[0] : null;
        }
        finally { LocalFree(argv); }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr CommandLineToArgvW(string command, out int count);
    [DllImport("kernel32.dll")] private static extern IntPtr LocalFree(IntPtr address);

    private bool ReadNewLines()
    {
        if (!File.Exists(csv)) return false;
        using var stream = new FileStream(csv, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (stream.Length < offset) { offset = 0; header = null; rolling.Clear(); }
        stream.Position = offset;
        // Bound work each tick; leave an incomplete final line for the next tick.
        var bytes = new byte[(int)Math.Min(stream.Length - offset, 1024 * 1024)];
        int read = stream.Read(bytes, 0, bytes.Length);
        if (read == 0) return false;
        int last = Array.LastIndexOf(bytes, (byte)10, read - 1, read);
        if (last < 0) return false;
        offset += last + 1;
        var lines = System.Text.Encoding.UTF8.GetString(bytes, 0, last + 1).Split('\n');
        bool updated = false;
        foreach (var line in lines)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            using var parser = new TextFieldParser(new StringReader(line.TrimStart('\uFEFF')));
            parser.SetDelimiters(","); parser.HasFieldsEnclosedInQuotes = true;
            var row = parser.ReadFields();
            if (row is null) continue;
            if (header is null) { header = row; continue; }
            int a = Array.IndexOf(header, "Application"), p = Array.IndexOf(header, "ProcessID"),
                s = Array.IndexOf(header, "SwapChainAddress"), f = Array.IndexOf(header, "MsBetweenPresents");
            if (a < 0 || p < 0 || s < 0 || f < 0 || row.Length != header.Length) continue;
            if (!double.TryParse(row[f], NumberStyles.Float, CultureInfo.InvariantCulture, out var ms) || !double.IsFinite(ms) || ms <= 0) continue;
            var key = (row[a], row[p], row[s]);
            if (!rolling.TryGetValue(key, out var q)) rolling[key] = q = new Queue<double>();
            q.Enqueue(ms); while (q.Count > 240) q.Dequeue();
            updated = true;
        }
        return updated;
    }

    internal void Persist(string completedCsv, string profile, string context, double hz)
    {
        var streams = PresentMonCsv.Read(completedCsv);
        var store = new BenchmarkStore(Path.Combine(CaptureWorker.DataFolder, "benchmarks.sqlite"));
        var pids = streams.Select(s => s.ProcessId).Distinct().ToArray();
        // Only assign an absolute table path if one captured process was observed with an unambiguous path.
        string table = pids.Length == 1 && observed.TryGetValue(pids[0], out var paths) && paths.Count == 1
            ? paths.Single() : "";
        foreach (var s in streams)
        {
            string key = s.Application + "|" + s.ProcessId + "|" + s.SwapChain;
            foreach (var (metric, intervals) in new[] { ("present", s.PresentIntervals), ("display", s.DisplayIntervals) })
            {
                if (intervals.Count == 0) continue;
                var row = new BenchmarkRow(captureId + "|" + key + "|" + metric, completedCsv,
                    table, context, profile, key, metric, hz, FrameAnalysis.Calculate(intervals, hz), DateTimeOffset.UtcNow);
                store.Save(row);
            }
        }
    }

    internal static void WriteJson<T>(string file, T value)
    {
        string tmp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try { File.WriteAllText(tmp, JsonSerializer.Serialize(value)); File.Move(tmp, file, true); }
        finally { if (File.Exists(tmp)) File.Delete(tmp); }
    }
}
