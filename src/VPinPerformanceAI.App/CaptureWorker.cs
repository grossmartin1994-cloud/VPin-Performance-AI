using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using VPinPerformanceAI.Core;

namespace VPinPerformanceAI.App;

internal static class CaptureWorker
{
    private const string MutexName = @"Local\VPinPerformanceAI-Capture";
    private const string StopName = @"Local\VPinPerformanceAI-CaptureStop";
    internal static string DataFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VPinPerformanceAI");
    internal static string StatusFile => Path.Combine(DataFolder, "capture-status.txt");

    internal static int RequestStop()
    {
        try { using var signal = EventWaitHandle.OpenExisting(StopName); signal.Set(); return 0; }
        catch (WaitHandleCannotBeOpenedException) { return 1; }
    }

    internal static void Launch(int seconds, int delay, string profile = "", string context = "")
    {
        var exe = Environment.ProcessPath ?? throw new InvalidOperationException("Executable path unavailable.");
        var start = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true };
        foreach (var arg in new[] { "--capture-vpx", "--seconds", seconds.ToString(CultureInfo.InvariantCulture),
            "--delay", delay.ToString(CultureInfo.InvariantCulture) }) start.ArgumentList.Add(arg);
        if (!string.IsNullOrEmpty(profile)) { start.ArgumentList.Add("--profile"); start.ArgumentList.Add(profile); }
        if (!string.IsNullOrEmpty(context)) { start.ArgumentList.Add("--context"); start.ArgumentList.Add(context); }
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Capture worker could not start.");
    }

    internal static int Run(string[] args)
    {
        using var mutex = new Mutex(true, MutexName, out var first);
        if (!first) return 2;
        using var signal = new EventWaitHandle(false, EventResetMode.ManualReset, StopName);
        signal.Reset();
        Directory.CreateDirectory(DataFolder);
        Process? process = null;
        string? executable = null;
        string? session = null;
        try
        {
            int seconds = 120, delay = 15;
            int? pid = null;
            string profile = "", context = "";
            double? targetHz = null;
            var targets = new List<string>();
            for (int i = 1; i < args.Length; i++)
            {
                string option = args[i];
                if (++i >= args.Length) throw new ArgumentException("Missing value: " + option);
                switch (option)
                {
                    case "--seconds": seconds = int.Parse(args[i], CultureInfo.InvariantCulture); break;
                    case "--delay": delay = int.Parse(args[i], CultureInfo.InvariantCulture); break;
                    case "--process-name": targets.Add(args[i]); break;
                    case "--profile": profile = args[i]; break;
                    case "--context": context = args[i]; break;
                    case "--hz": targetHz = double.Parse(args[i], CultureInfo.InvariantCulture); break;
                    case "--pid": pid = int.Parse(args[i], CultureInfo.InvariantCulture); break;
                    default: throw new ArgumentException("Unknown capture option: " + option);
                }
            }
            var settings = new SettingsStore(Path.Combine(DataFolder, "settings.json")).Load();
            var monitorMode = CabinetEnvironment.Playfield(settings.PlayfieldDevice);
            double hz = targetHz ?? (settings.AutoRefreshHz ? monitorMode?.RefreshHz ?? settings.TargetHz : settings.TargetHz);
            if (!double.IsFinite(hz) || hz < 1 || hz > 1000) throw new ArgumentOutOfRangeException("hz");
            executable = settings.PresentMonPath;
            if (string.IsNullOrWhiteSpace(executable) || !Path.IsPathFullyQualified(executable)
                || !File.Exists(executable) || !Path.GetExtension(executable).Equals(".exe", StringComparison.OrdinalIgnoreCase))
                throw new FileNotFoundException("Configure the official PresentMon console EXE in Desktop Mode first.");
            var dir = Path.Combine(DataFolder, "captures");
            var staging = Path.Combine(dir, "incomplete");
            Directory.CreateDirectory(staging);
            var id = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N");
            session = "VPinPerformanceAI-" + id;
            var partial = Path.Combine(staging, id + ".csv");
            var output = Path.Combine(dir, id + ".csv");
            if (pid is int selectedPid)
            {
                using var targetProcess = Process.GetProcessById(selectedPid);
                if (!CaptureArguments.DefaultTargets.Contains(targetProcess.ProcessName + ".exe", StringComparer.OrdinalIgnoreCase))
                    throw new InvalidOperationException("PID does not belong to a recognized VPX executable.");
            }
            var command = CaptureArguments.Build(partial, session, seconds, delay, targets.Count == 0 ? CaptureArguments.DefaultTargets.Concat(CaptureArguments.AuxiliaryTargets) : targets, pid);
            WriteStatus($"Recording / Aufzeichnung: {seconds}s, delay / Vorlauf: {delay}s ({DateTime.Now:g})");
            var start = NewStart(executable, command);
            start.RedirectStandardError = true; start.RedirectStandardOutput = true;
            process = Process.Start(start) ?? throw new InvalidOperationException("PresentMon could not start.");
            var stderr = process.StandardError.ReadToEndAsync();
            var stdout = process.StandardOutput.ReadToEndAsync();
            var clock = Stopwatch.StartNew();
            var monitor = new SessionMonitor(partial, id, targets.Count == 0 ? CaptureArguments.DefaultTargets : targets, monitorMode, pid.HasValue ? "session" : "timed");
            double nextTick = 0;
            while (!process.WaitForExit(250))
            {
                if (clock.Elapsed.TotalSeconds >= nextTick && !signal.WaitOne(0))
                {
                    nextTick = clock.Elapsed.TotalSeconds + 3;
                    monitor.Tick();
                }
                if (signal.WaitOne(0) || clock.Elapsed.TotalSeconds > seconds + delay + 45)
                {
                    StopOwnedSession(executable, session, process);
                    WriteStatus("Capture cancelled or timed out / Messung abgebrochen. Incomplete data not published.");
                    return 3;
                }
            }
            if (process.ExitCode != 0 || !File.Exists(partial) || new FileInfo(partial).Length == 0)
                throw new InvalidOperationException($"PresentMon exit code {process.ExitCode}. Check ETW permissions and console version. {stderr.GetAwaiter().GetResult()} {stdout.GetAwaiter().GetResult()}");
            // Only completed captures become visible to the CSV menu.
            File.Move(partial, output);
            try { monitor.Persist(output, profile, context, hz); }
            catch (Exception ex) { WriteStatus("CSV saved; benchmark database unavailable: " + ex.Message); return 1; }
            WriteStatus($"Capture finished / Messung beendet: {Path.GetFileName(output)}. Select CSV to analyze.");
            return 0;
        }
        catch (Exception ex)
        {
            if (process is not null && executable is not null && session is not null)
                StopOwnedSession(executable, session, process);
            WriteStatus("Capture failed / Messung fehlgeschlagen: " + ex.Message);
            return 1;
        }
        finally
        {
            process?.Dispose();
            try { File.Delete(Path.Combine(DataFolder, "live.json")); } catch (Exception) { }
        }
    }

    private static ProcessStartInfo NewStart(string executable, IEnumerable<string> args)
    {
        var info = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true,
            WorkingDirectory = Path.GetDirectoryName(executable)! };
        foreach (var arg in args) info.ArgumentList.Add(arg);
        return info;
    }

    private static void StopOwnedSession(string executable, string session, Process process)
    {
        try
        {
            if (process.HasExited) return;
            using var stop = Process.Start(NewStart(executable, new[] { "--session_name", session, "--terminate_existing_session" }));
            if (stop is not null && !stop.WaitForExit(5000)) { stop.Kill(); stop.WaitForExit(1000); }
            if (!process.WaitForExit(5000)) { process.Kill(); process.WaitForExit(1000); }
        }
        catch (Exception) { try { if (!process.HasExited) process.Kill(); } catch (Exception) { } }
    }

    private static void WriteStatus(string message)
    {
        // Bound errors from external software and keep writes local.
        var temp = StatusFile + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, message.Length > 4096 ? message[..4096] : message);
            File.Move(temp, StatusFile, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
