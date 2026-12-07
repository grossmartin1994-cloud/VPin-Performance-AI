using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using VPinPerformanceAI.Core;

namespace VPinPerformanceAI.App;

// Opt-in, no window, no keyboard hooks. Watches only known VPX executable names.
internal static class SessionWatcher
{
    private const string Name = @"Local\VPinPerformanceAI-Watch";
    private const string Stop = @"Local\VPinPerformanceAI-WatchStop";
    internal static string Status => Path.Combine(CaptureWorker.DataFolder,"watch-status.txt");
    internal static void Launch()
    {
        var start = new ProcessStartInfo(Environment.ProcessPath ?? throw new InvalidOperationException("Executable path unavailable."))
        { UseShellExecute=false, CreateNoWindow=true };
        start.ArgumentList.Add("--watch-vpx");
        using var p=Process.Start(start) ?? throw new InvalidOperationException("Watcher could not start.");
    }
    internal static bool RequestStop()
    {
        try { using var e=EventWaitHandle.OpenExisting(Stop); e.Set(); return true; }
        catch(WaitHandleCannotBeOpenedException) { return false; }
    }
    internal static int Run()
    {
        using var mutex=new Mutex(true,Name,out bool first);
        if(!first) return 2;
        using var stop=new EventWaitHandle(false,EventResetMode.ManualReset,Stop);
        stop.Reset();
        Directory.CreateDirectory(CaptureWorker.DataFolder);
        void Report(string text) { try { File.WriteAllText(Status,text); } catch(Exception) {} }
        try
        {
            var settings=new SettingsStore(Path.Combine(CaptureWorker.DataFolder,"settings.json")).Load();
            if(!File.Exists(settings.PresentMonPath)) throw new FileNotFoundException("Configure PresentMon first.");
            Report("Watching VPX / Warte auf VPX");
            var seen=new System.Collections.Generic.HashSet<string>();
            while(!stop.WaitOne(1500))
            {
                var all=Process.GetProcesses();
                try
                {
                    var candidates=all.Where(p=>CaptureArguments.DefaultTargets.Contains(p.ProcessName+".exe",StringComparer.OrdinalIgnoreCase)).ToArray();
                    if(candidates.Length!=1) continue;
                    var p=candidates[0];
                    string key=p.Id+":"+p.StartTime.ToUniversalTime().Ticks;
                    if(seen.Contains(key)) continue;
                    // Warm-up based on process age, not a guarantee the table has finished loading.
                    if(DateTime.UtcNow-p.StartTime.ToUniversalTime()<TimeSpan.FromSeconds(30)) continue;
                    if(p.MainWindowHandle==IntPtr.Zero) continue;
                    seen.Add(key);
                    if(seen.Count>10000) seen.Clear();
                    var start=new ProcessStartInfo(Environment.ProcessPath!) {UseShellExecute=false,CreateNoWindow=true};
                    foreach(var a in new[]{"--capture-vpx","--pid",p.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),"--seconds","1800","--delay","0"})
                        start.ArgumentList.Add(a);
                    using var worker=Process.Start(start) ?? throw new InvalidOperationException("Capture worker failed.");
                    Report("Session recording / Sitzung wird gemessen");
                    while(!worker.WaitForExit(1000))
                    {
                        if(stop.WaitOne(0)) { Report("Watcher stopped; current capture may finish / Aktuelle Messung darf enden"); return 0; }
                    }
                    Report("Watching VPX / Warte auf VPX");
                }
                catch(InvalidOperationException) {}
                finally { foreach(var p in all) p.Dispose(); }
            }
            Report("Watcher stopped / Automatik beendet");
            return 0;
        }
        catch(Exception ex) { Report(ex.Message); return 1; }
    }
}
