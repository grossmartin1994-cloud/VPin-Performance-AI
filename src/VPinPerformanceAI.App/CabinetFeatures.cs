using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using VPinPerformanceAI.Core;
using Forms = System.Windows.Forms;
using Path = System.IO.Path;

namespace VPinPerformanceAI.App;

internal sealed partial class MainWindow
{
    private readonly DispatcherTimer inputTimer = new() { Interval = TimeSpan.FromMilliseconds(50) };
    private readonly DispatcherTimer liveTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private Dictionary<int, uint> previousJoystick = new();
    private bool joystickMapping;
    private readonly List<string> joystickCapture = new();
    private readonly List<AuxiliaryDisplay> auxiliary = new();
    private readonly Canvas chart = new() { Width = 720, Height = 170, Background = Brush("#101827") };
    private Viewbox? chartBox;
    private string liveStream = "";
    private string liveCapture = "";
    private BenchmarkStore Benchmarks => new(Path.Combine(CaptureWorker.DataFolder, "benchmarks.sqlite"));

    private void InitializeCabinetFeatures(DockPanel layout)
    {
        chartBox = new Viewbox { Child = chart, Height = 170, Stretch = Stretch.Uniform, Visibility = Visibility.Collapsed };
        DockPanel.SetDock(chartBox, Dock.Top);
        layout.Children.Insert(layout.Children.Count - 1, chartBox);
        inputTimer.Tick += (_, _) => PollJoystick();
        liveTimer.Tick += (_, _) => { if (IsActive && page == "live") RefreshLive(); };
        Activated += (_, _) => { previousJoystick.Clear(); RefreshAuxiliary(); };
        Deactivated += (_, _) => { previousJoystick.Clear(); CloseAuxiliary(); };
        Closed += (_, _) => { inputTimer.Stop(); liveTimer.Stop(); CloseAuxiliary(); };
        inputTimer.Start(); liveTimer.Start();
    }

    private void PollJoystick()
    {
        if (!IsActive) return;
        if (!joystickMapping && string.IsNullOrWhiteSpace(settings.JoystickMapping)) return;
        try
        {
            var current = CabinetInput.Read();
            var edge = CabinetInput.FirstEdge(previousJoystick, current);
            previousJoystick = current;
            if (edge is null) return;
            if (joystickMapping)
            {
                if (joystickCapture.Contains(edge)) { status.Text = T("Button bereits verwendet.", "Button already used.") + " " + JoystickPrompt(); return; }
                joystickCapture.Add(edge);
                if (joystickCapture.Count == 4)
                {
                    joystickMapping = false;
                    Save(settings with { JoystickMapping = string.Join(",", joystickCapture) });
                }
                else status.Text = JoystickPrompt();
                return;
            }
            if (mapping) return;
            var mapped = settings.JoystickMapping.Split(',');
            if (mapped.Length != 4) return;
            int action = Array.IndexOf(mapped, edge);
            if (action == 2) Activate();
            else if (action == 3) GoBack();
            else if ((action == 0 || action == 1) && list.Items.Count > 0)
            {
                list.SelectedIndex = (Math.Max(0, list.SelectedIndex) + (action == 0 ? -1 : 1) + list.Items.Count) % list.Items.Count;
                list.ScrollIntoView(list.SelectedItem);
            }
        }
        catch (Exception) { previousJoystick.Clear(); }
    }

    private string JoystickPrompt() => new[]
    {
        T("Linken Flipper drücken", "Press left flipper"), T("Rechten Flipper drücken", "Press right flipper"),
        T("Start drücken", "Press start"), T("Exit drücken", "Press exit")
    }[joystickCapture.Count];

    private void StartJoystickMapping()
    {
        Page("joystick", T("Joystick konfigurieren", "Configure joystick"), new (string, Action)[]
        {
            (T("Vier Buttons zuweisen", "Map four buttons"), () =>
            {
                joystickCapture.Clear(); previousJoystick.Clear(); joystickMapping = true;
                Page("joy-map", T("Joystick-Zuweisung", "Joystick mapping"), Array.Empty<(string, Action)>(), JoystickPrompt());
            }),
            (T("Joystick-Zuweisung löschen", "Clear joystick mapping"), () => Save(settings with { JoystickMapping = "" }))
        }, T("WinMM-kompatible USB-Controller. Gerätewechsel kann neue Zuweisung erfordern.", "WinMM-compatible USB controllers. Remap after device changes if necessary."));
    }

    private void AuxMenu() => Page("aux", T("Zusatzbildschirme", "Auxiliary displays"), new (string, Action)[]
    {
        (T("Backglass zuordnen", "Assign backglass"), () => AuxSelect(false)),
        (T("LCD-DMD zuordnen", "Assign LCD DMD"), () => AuxSelect(true))
    });

    private void AuxSelect(bool dmd)
    {
        var playfield = Forms.Screen.AllScreens.FirstOrDefault(s => s.DeviceName == settings.PlayfieldDevice) ?? Forms.Screen.PrimaryScreen;
        string other = dmd ? settings.BackglassDevice : settings.DmdDevice;
        var entries = Forms.Screen.AllScreens.Where(s => s.DeviceName != playfield?.DeviceName && s.DeviceName != other)
            .Select(s => ($"{s.DeviceName} • {s.Bounds.Width} × {s.Bounds.Height}", (Action)(() =>
                SetAux(dmd, s.DeviceName)))).ToList();
        entries.Insert(0, (T("Deaktivieren", "Disable"), () => SetAux(dmd, "")));
        Page("aux-select", dmd ? "LCD DMD" : "Backglass", entries);
    }

    private void SetAux(bool dmd, string name)
    {
        Save(dmd ? settings with { DmdDevice = name } : settings with { BackglassDevice = name });
        RefreshAuxiliary();
    }
    private void CloseAuxiliary()
    {
        foreach (var window in auxiliary) window.Close();
        auxiliary.Clear();
    }
    private void RefreshAuxiliary()
    {
        CloseAuxiliary();
        if (!cabinet || !IsActive) return;
        var playfield = Forms.Screen.AllScreens.FirstOrDefault(s => s.DeviceName == settings.PlayfieldDevice) ?? Forms.Screen.PrimaryScreen;
        foreach (var (device, dmd) in new[] { (settings.BackglassDevice, false), (settings.DmdDevice, true) })
        {
            if (string.IsNullOrWhiteSpace(device) || device == playfield?.DeviceName) continue;
            if (dmd && settings.DmdDevice == settings.BackglassDevice) continue;
            var screen = Forms.Screen.AllScreens.FirstOrDefault(s => s.DeviceName == device);
            if (screen is null) continue;
            var window = new AuxiliaryDisplay(screen, dmd);
            auxiliary.Add(window);
            window.UpdateText(dmd ? "VPIN AI" : "VPIN PERFORMANCE AI");
            window.Show();
        }
    }
    private void AuxText(string value)
    {
        foreach (var window in auxiliary) window.UpdateText(value);
    }

    private void AuxMetrics(FrameMetrics metrics, double hz, bool live)
    {
        foreach (var window in auxiliary) window.UpdateMetrics(metrics, hz, live, german);
    }

    private double EffectiveHz => settings.AutoRefreshHz ? CabinetEnvironment.Playfield(settings.PlayfieldDevice)?.RefreshHz ?? settings.TargetHz : settings.TargetHz;
    private void TargetHzMenu() => Page("hz", T("Ziel-Bildwiederholrate", "Target refresh rate"),
        new[] { (T("Automatisch vom Playfield", "Automatic from playfield"), (Action)(() => Save(settings with { AutoRefreshHz = true }))) }
            .Concat(new[] {60,75,100,120,144,165,180,200,240}.Select(hz => ($"{hz} Hz", (Action)(() => Save(settings with { TargetHz = hz, AutoRefreshHz = false }))))),
        $"{EffectiveHz:0.##} Hz • " + (settings.AutoRefreshHz ? T("Automatisch / Ersatzwert falls unbekannt", "Automatic / fallback if unavailable") : T("Manuell", "Manual")));

    private void WatchMenu() => Page("watch", T("Automatische Spielmessung","Automatic session recording"), new (string,Action)[]
    {
        (T("Automatik starten","Start watcher"), () =>
        {
            try { if (!File.Exists(settings.PresentMonPath)) throw new FileNotFoundException("PresentMon missing."); SessionWatcher.Launch(); status.Text=T("Start angefordert. Status prüfen.","Start requested. Check status."); }
            catch(Exception ex){ status.Text=ex.Message; }
        }),
        (T("Automatik stoppen","Stop watcher"), () => status.Text=SessionWatcher.RequestStop()?T("Stopp angefordert. Laufende Aufnahme darf enden.","Stop requested. Current capture may finish."):T("Keine Automatik aktiv.","Watcher not active.")),
        (T("Status anzeigen","Show status"), () => { try { status.Text=File.Exists(SessionWatcher.Status)?File.ReadAllText(SessionWatcher.Status):"—"; } catch(Exception ex){status.Text=ex.Message;} })
    }, T("Bekannte VPX-Prozesse, 30 s Aufwärmzeit, bis Tischende oder maximal 30 min. Keine automatische Konfigurationsänderung.",
         "Known VPX processes, 30 s warm-up, until process exit or at most 30 min. No automatic settings writes."));

    private void GoalMenu() => Page("goal",T("Optimierungsziel","Optimization goal"),Enum.GetValues<OptimizationGoal>().Select(goal =>
        (goal.ToString() + (goal==settings.Goal?" ✓":""),(Action)(() => { if(goal==OptimizationGoal.Custom) CustomGoal(); else Save(settings with {Goal=goal}); }))));
    private void CustomGoal() => Page("custom-goal",T("Eigene Gewichtung","Custom weights"),new (string,Action)[]
    {
        ("FPS 50% / P99 30% / Slow 20%",()=>Save(settings with {Goal=OptimizationGoal.Custom,CustomWeights=new(.5,.3,.2,0)})),
        ("FPS 20% / P99 50% / Slow 30%",()=>Save(settings with {Goal=OptimizationGoal.Custom,CustomWeights=new(.2,.5,.3,0)})),
        ("FPS 25% / P99 25% / Slow 10% / Quality 40%",()=>Save(settings with {Goal=OptimizationGoal.Custom,CustomWeights=new(.25,.25,.1,.4)}))
    },T("Qualität = relative Einstellungsheuristik, nicht gemessen. Competitive = Frame-Proxy, keine Button-Latenz.",
        "Quality is a relative settings heuristic, not measured. Competitive is a frame proxy, not button latency."));

    private void HideLiveChart()
    {
        if (chartBox is not null) chartBox.Visibility = Visibility.Collapsed;
        if (page != "live") AuxText("VPIN PERFORMANCE AI");
    }

    private void LiveMenu()
    {
        Page("live", T("Live-Performance", "Live performance"), Array.Empty<(string, Action)>());
        liveStream = ""; liveCapture = "";
        RefreshLive();
    }

    private void RefreshLive()
    {
        var snapshot = SessionMonitor.ReadLive();
        if (snapshot is null || DateTimeOffset.UtcNow - snapshot.Updated > TimeSpan.FromSeconds(10))
        {
            status.Text = T("Keine aktuellen Daten. Starte zuerst eine Aufzeichnung.", "No current data. Start a recording first.");
            if (chartBox is not null) chartBox.Visibility = Visibility.Collapsed;
            SetLiveGauge(null, settings.TargetHz);
            AuxText("VPIN PERFORMANCE AI");
            return;
        }
        var streams = snapshot.Streams;
        if (snapshot.Capture != liveCapture || !streams.Any(s => StreamKey(s) == liveStream) || list.Items.Count != streams.Length)
        {
            liveCapture = snapshot.Capture;
            var old = liveStream;
            Page("live", T("Live-Performance", "Live performance"), streams.Select(s =>
                ($"{s.Name} • {s.Pid} • {s.SwapChain}", (Action)(() => { liveStream = StreamKey(s); RefreshLive(); }))));
            liveStream = streams.Any(s => StreamKey(s) == old) ? old : streams.FirstOrDefault() is { } first ? StreamKey(first) : "";
        }
        if (streams.FirstOrDefault(s => StreamKey(s) == liveStream) is not { } stream || stream.Intervals.Length == 0)
        {
            status.Text = T("Warte auf gepufferte PresentMon-Frames.", "Waiting for buffered PresentMon frames.");
            SetLiveGauge(null, settings.TargetHz);
            return;
        }
        var metrics = FrameAnalysis.Calculate(stream.Intervals, EffectiveHz);
        status.Text = $"{metrics.AverageFps:F1} FPS • P99 {metrics.P99Ms:F1} ms • {metrics.Samples} {T("Intervalle", "intervals")}\n" +
            T("Present-Aufrufe; gepufferte Ausgabe kann verzögert sein.", "Present calls; buffered output may be delayed.");
        DrawChart(stream.Intervals, EffectiveHz);
        SetLiveGauge(metrics, EffectiveHz);
        AuxMetrics(metrics, EffectiveHz, true);
    }

    private static string StreamKey(LiveStream s) => $"{s.Name}|{s.Pid}|{s.SwapChain}";
    private void DrawChart(IReadOnlyList<double> points, double hz)
    {
        chart.Children.Clear();
        var max = Math.Max(1000 / hz * 2, points.Max());
        double Y(double x) => 160 - 145 * x / max;
        var line = new Line { X1 = 0, X2 = 720, Y1 = Y(1000 / hz), Y2 = Y(1000 / hz), Stroke = NeonVisuals.Blue, StrokeThickness = 1 };
        chart.Children.Add(line);
        var plot = new Polyline { Stroke = NeonVisuals.Cyan, StrokeThickness = 2 };
        for (int i = 0; i < points.Count; i++)
            plot.Points.Add(new Point(i * 719.0 / Math.Max(1, points.Count - 1), Y(points[i])));
        chart.Children.Add(plot);
        if (chartBox is not null) chartBox.Visibility = Visibility.Visible;
    }

    private async void HistoryMenu()
    {
        busy = true; Page("history", T("Benchmark-Historie", "Benchmark history"), Array.Empty<(string, Action)>());
        try
        {
            var rows = await System.Threading.Tasks.Task.Run(() => Benchmarks.Recent());
            Page("history", T("Benchmark-Historie", "Benchmark history"), rows.Select(r =>
                ($"{r.RecordedAt.ToLocalTime():dd.MM HH:mm} • {(string.IsNullOrWhiteSpace(r.Table) ? T("Unbekannter Tisch", "Unknown table") : Path.GetFileNameWithoutExtension(r.Table))} • {r.Metric} • {r.Metrics.AverageFps:F1} FPS",
                 (Action)(() => BenchmarkDetails(r)))));
        }
        catch (Exception ex) { status.Text = ex.Message; }
        finally { busy = false; }
    }

    private void BenchmarkDetails(BenchmarkRow row)
    {
        var m = row.Metrics;
        var entries = new List<(string, Action)>
        {
            ($"{m.AverageFps:F2} FPS • 1% Low {m.OnePercentLowFps:F2}", () => {}),
            ($"P95 {m.P95Ms:F2} ms • P99 {m.P99Ms:F2} ms • {m.SlowFrames} {T("langsame Frames", "slow frames")}", () => {}),
            (T("Erweiterte Messwerte / Sensoren", "Extended metrics / sensors"), () => DetailMetrics(row)),
            (T("AI Advisor", "AI Advisor"), () => AdvisorMenu(row)),
            (T("Lokale Profilbewertung", "Local profile ranking"), () => LearningMenu(row)),
            (T("Messdatei öffnen / auswerten", "Analyze capture file"), () => RefreshMenu(row.Capture))
        };
        Page("benchmark", T("Benchmark-Ergebnis", "Benchmark result"), entries,
            $"{row.Table}\n{row.Metric} • {row.Hz} Hz • {row.Stream}");
        SetLiveGauge(m, row.Hz, false);
        AuxMetrics(m, row.Hz, false);
    }

    private void AdvisorMenu(BenchmarkRow row) => Page("advisor", "AI ADVISOR", CabinetDiagnostics.Analyze(row.Metrics, row.Hz, ReadResources(row), row.GpuBusyP95, row.DisplayLatencyP95, row.Dropped, row.KnownDropStates)
        .Select(a => (german ? a.German : a.English, (Action)(() => status.Text = german ? a.German : a.English))),
        T("Regelbasierte Hinweise aus Messwerten. Keine bewiesene CPU/GPU-Diagnose.", "Rule-based advice from measured values. No proven CPU/GPU diagnosis."));

    private static ResourceSample[] ReadResources(BenchmarkRow row)
    {
        try { return System.Text.Json.JsonSerializer.Deserialize<ResourceSample[]>(File.ReadAllText(row.ResourceFile)) ?? Array.Empty<ResourceSample>(); }
        catch(Exception) { return Array.Empty<ResourceSample>(); }
    }
    private void DetailMetrics(BenchmarkRow row)
    {
        string N(double? value,string unit="")=>value is double v?$"{v:F2}{unit}":T("Nicht verfügbar","Unavailable");
        var m=row.Metrics;
        var samples=ReadResources(row);
        double? Average(Func<ResourceSample,double?> f)
        {
            var valid=samples.Select(f).Where(v=>v.HasValue).Select(v=>v!.Value).ToArray();
            return valid.Length==0?null:valid.Average();
        }
        var lines=new List<string>{
            $"{T("Zuordnung","Attribution")}: {row.Attribution?.Role??"unknown"} ({row.Attribution?.Confidence??"none"})",
            $"P99.9: {N(m.P999Ms>0?m.P999Ms:null," ms")} • 0.1% Low: {N(m.PointOnePercentLowFps>0?m.PointOnePercentLowFps:null," FPS")}",
            $"{T("Ruckler-Episoden","Slow-frame episodes")}: {(m.DurationSeconds>0?$"{m.StutterEpisodes} / {m.EpisodesPerMinute:F1} min⁻¹":"—")}",
            $"{T("Verworfene Presents","Dropped presents")}: {row.Dropped?.ToString()??"—"} / {row.KnownDropStates}",
            $"GPU Active P95: {N(row.GpuBusyP95," ms")}",
            $"CPU Busy P95: {N(row.CpuBusyP95," ms")} • Render Complete P95: {N(row.RenderCompleteP95," ms")}",
            $"Present → Display P95: {N(row.DisplayLatencyP95," ms")}",
            $"PresentMode: {row.PresentMode} • SyncInterval: {row.SyncInterval}",
            $"CPU: {N(Average(s=>s.CpuPercent)," %")} • {T("stärkster logischer Kern","peak logical core")}: {N(Average(s=>s.PeakCorePercent)," %")}",
            $"CPU MHz: {N(Average(s=>s.CpuMHz))} • GPU MHz: {N(Average(s=>s.GpuMHz))}",
            $"CPU / GPU °C: {N(Average(s=>s.CpuTempC))} / {N(Average(s=>s.GpuTempC))} • GPU: {N(Average(s=>s.GpuPowerW)," W")}",
            $"GPU 3D: {N(Average(s=>s.Gpu3DPercent)," %")} • Video Decode: {N(Average(s=>s.VideoDecodePercent)," %")}",
            $"GPU Dedicated: {N(Average(s=>s.DedicatedGpuMiB)," MiB")} • Commit RAM: {N(Average(s=>s.RamPercent)," %")}",
            $"Disk: {N(Average(s=>s.DiskBytesPerSecond)," B/s")}",
            $"{T("Fehlende Intervalle (inkl. Drops bei Display)","Missing intervals (incl. display drops)")}: {row.MissingIntervals}",
            $"{T("Hardware-Abfragen","Resource samples")}: {samples.Length}",
            $"VPX: {row.Environment?.VpxVersion??"—"} / {row.Environment?.Backend??"—"}",
            $"{T("Physische Button-Latenz","Physical button latency")}: {T("nicht gemessen","not measured")}"
        };
        lines.AddRange(samples.SelectMany(s=>s.ProcessCpuPercent).GroupBy(x=>x.Key).OrderByDescending(g=>g.Average(x=>x.Value)).Take(12)
            .Select(g=>$"{g.Key}: CPU {g.Average(x=>x.Value):F1}%"));
        Page("detail-metrics",T("Messdetails","Measurement details"),lines.Select(s=>(s,(Action)(()=>status.Text=s))),
            T("Systemweite Sensoren sind Hinweise, keine ursächliche Zuordnung. Fehlende Daten werden nicht ersetzt.","System-wide counters are evidence, not causal attribution. Missing values are not invented."));
    }

    private void LearningMenu(BenchmarkRow row)
    {
        try
        {
            var scores = LocalLearning.Rank(Benchmarks.Recent(5000), row.Table, row.Context, row.Metric, row.Hz, settings.Goal, settings.Goal == OptimizationGoal.Custom ? settings.CustomWeights : null, true);
            Page("learning", T("Lokale Profilbewertung", "Local profile ranking"), scores.Select(s =>
                ($"{s.Profile} • {s.Runs} {T("Tests", "runs")} • P99 {s.MedianP99:F1} ms • {s.MedianSlowRate:P1}",
                 (Action)(() => status.Text = s.Profile))),
                T("Nur wiederholte, eindeutig zugeordnete Tests mit gleichem explizitem Vergleichskontext. Keine automatische Übernahme.", "Repeated unambiguous tests with same explicit context only. No automatic application."));
        }
        catch (Exception ex) { status.Text = ex.Message; }
    }

    private void TableDetails(string path) => Page("table", Path.GetFileNameWithoutExtension(path), new (string, Action)[]
    {
        (T("Optimierungstest vorbereiten (VPX 10.8)", "Prepare optimization test (VPX 10.8)"), () => CandidateMenu(path)),
        (T("Gespeicherte Optimierungstests", "Saved optimization tests"), () => OptimizationRuns(path)),
        (T("Benchmark-Historie", "Benchmark history"), HistoryMenu)
    }, path);

    private void CandidateMenu(string path)
    {
        string[] priority=Array.Empty<string>();
        try
        {
            var rows=Benchmarks.Recent(5000);
            var reference=rows.FirstOrDefault(r=>string.Equals(r.Table,path,StringComparison.OrdinalIgnoreCase)&&r.Environment?.Complete==true);
            if(reference?.Environment is { } platform) priority=LocalLearning.Prioritize(rows,platform,EffectiveHz);
        }
        catch(Exception) { }
        Page("candidates", T("Grafik-Testprofil erstellen", "Create graphics test profile"),
            SafeOptimizer.Candidates.OrderBy(c=>Array.IndexOf(priority,c.Name) is int index && index>=0?index:int.MaxValue)
                .Select(c => ($"{(priority.Contains(c.Name)?"★ ":"")}{c.Name} • {c.Key} = {c.Value}", (Action)(() => ConfirmCandidate(path, c)))),
            T("VPX 10.8 mit INI-Overrides. ★ = historische lokale Testempfehlung; aktuelle Hardware/Version prüfen. Keine automatische Änderung.",
                "VPX 10.8 INI overrides. ★ = historical local test suggestion; verify current hardware/version. No automatic change."));
    }

    private void ConfirmCandidate(string path, OptimizationCandidate candidate) => Page("candidate-confirm", T("Testprofil exportieren?", "Export test profile?"), new (string, Action)[]
    {
        (T("Exportieren", "Export"), () =>
        {
            try { var dir = SafeOptimizer.Export(path, Path.Combine(CaptureWorker.DataFolder, "optimization"), candidate); OptimizationRun(dir); }
            catch (Exception ex) { status.Text = ex.Message; }
        }),
        (T("Abbrechen", "Cancel"), () => CandidateMenu(path))
    }, T("Erstellt eine separate INI-Datei, Backup und Manifest. Kein automatisches Überschreiben.", "Creates a separate INI, backup and manifest. No automatic overwrite."));

    private void OptimizationRuns(string table)
    {
        try
        {
            var root = Path.Combine(CaptureWorker.DataFolder, "optimization");
            Directory.CreateDirectory(root);
            var entries = new List<(string, Action)>();
            foreach (var dir in Directory.EnumerateDirectories(root).OrderByDescending(Directory.GetCreationTimeUtc))
            {
                try
                {
                    var m = SafeOptimizer.ReadManifest(dir);
                    if (string.Equals(m.Table, table, StringComparison.OrdinalIgnoreCase))
                        entries.Add(($"{m.CreatedUtc.ToLocalTime():dd.MM HH:mm} • {m.Candidate.Name}", () => OptimizationRun(dir)));
                }
                catch (Exception) { }
            }
            Page("optimization-runs", T("Gespeicherte Optimierungstests", "Saved optimization tests"), entries);
        }
        catch (Exception ex) { status.Text = ex.Message; }
    }

    private void OptimizationRun(string directory)
    {
        try
        {
            var m = SafeOptimizer.ReadManifest(directory);
            Page("optimization", m.Candidate.Name, new (string, Action)[]
            {
                (T("A: Originalkonfiguration messen", "A: Record original configuration"), () => ConfirmTrial(directory, false)),
                (T("B: Grafik-Testprofil übernehmen", "B: Apply graphics test profile"), () => ConfirmApply(directory, false)),
                (T("B: Testprofil messen", "B: Record test profile"), () => ConfirmTrial(directory, true)),
                (T("Original aus Backup wiederherstellen", "Restore original from backup"), () => ConfirmApply(directory, true)),
                (T("A/B-Ergebnisse vergleichen", "Compare A/B results"), () => TrialResults(directory))
            }, T("Vorläufiger VPX-10.8-Test: nur diese Grafikoption. A/B je zweimal spielen; gleiche Bedingungen verwenden.", "Experimental VPX 10.8 test: only this graphics option. Play each A/B twice under matching conditions."));
        }
        catch (Exception ex) { status.Text = ex.Message; }
    }

    private void ConfirmApply(string directory, bool restore) => Page("apply-confirm",
        restore ? T("Original wiederherstellen?", "Restore original?") : T("VPX 10.8: Grafikoption übernehmen?", "VPX 10.8: apply graphics option?"),
        new (string, Action)[]
        {
            (T("VPX ist geschlossen – bestätigen", "VPX is closed – confirm"), () =>
            {
                try
                {
                    foreach (var p in System.Diagnostics.Process.GetProcesses())
                    {
                        using (p)
                        {
                            if (p.ProcessName.StartsWith("VPinballX", StringComparison.OrdinalIgnoreCase))
                                throw new InvalidOperationException(T("VPX läuft noch.", "VPX is still running."));
                        }
                    }
                    if (!Directory.Exists(settings.TableFolder)) throw new InvalidOperationException(T("Tischverzeichnis fehlt.", "Table folder missing."));
                    SafeOptimizer.ApplyOrRestore(directory, settings.TableFolder, restore);
                    OptimizationRun(directory);
                    status.Text = T("Erfolgreich. Backup bleibt erhalten.", "Success. Backup retained.");
                }
                catch (Exception ex) { status.Text = ex.Message; }
            }),
            (T("Abbrechen", "Cancel"), () => OptimizationRun(directory))
        }, T("Nur bestätigen, wenn auch alle benutzerdefinierten VPX-Prozesse geschlossen sind und der Tisch VPX 10.8 mit INI-Overrides verwendet. Globale Einstellungen bleiben unverändert.",
               "Confirm only when all custom VPX processes are also closed and the table uses VPX 10.8 INI overrides. Global settings are unchanged."));

    private void ConfirmTrial(string directory, bool candidate) => Page("trial", T("Vergleichsmessung vorbereiten", "Prepare comparison recording"),
        new (string, Action)[]
        {
            (T("120 Sekunden messen / zurück zu Popper", "Record 120 seconds / return to Popper"), () =>
            {
                try
                {
                    var m = SafeOptimizer.ReadManifest(directory);
                    string ini = Path.ChangeExtension(m.Table, ".ini");
                    bool expectedExists = candidate || m.OriginalExists;
                    if (File.Exists(ini) != expectedExists || (expectedExists && SafeOptimizer.Hash(File.ReadAllBytes(ini)) !=
                        (candidate ? m.CandidateSha256 : m.OriginalSha256)))
                        throw new IOException(T("INI entspricht nicht dem gewählten Testzustand.", "INI does not match the chosen test state."));
                    if (!File.Exists(settings.PresentMonPath)) throw new FileNotFoundException("PresentMon missing.");
                    CaptureWorker.Launch(120, 30, candidate ? m.Candidate.Name : "Baseline", "AB:" + Path.GetFileName(directory));
                    Close();
                }
                catch (Exception ex) { status.Text = ex.Message; }
            }),
            (T("Abbrechen", "Cancel"), () => OptimizationRun(directory))
        }, T("Stoppe zuerst die automatische Spielmessung. Starte innerhalb von 30 Sekunden exakt diesen Tisch in Popper. Spiele vergleichbare Situationen. Treiber, VPX-Version, Bildschirm und sonstige Optionen nicht ändern.",
               "Stop automatic recording first. Launch exactly this table in Popper within 30 seconds. Play comparable situations. Keep driver, VPX version, display and other settings unchanged."));

    private void TrialResults(string directory)
    {
        try
        {
            var m = SafeOptimizer.ReadManifest(directory);
            var scores = LocalLearning.Rank(Benchmarks.Recent(5000), m.Table, "AB:" + Path.GetFileName(directory), "display", EffectiveHz, settings.Goal, settings.Goal == OptimizationGoal.Custom ? settings.CustomWeights : null, true);
            var complete = scores.Any(s => s.Profile == "Baseline") && scores.Any(s => s.Profile == m.Candidate.Name);
            Page("trial-results", T("A/B-Vergleich", "A/B comparison"), scores.Select(s =>
                ($"{s.Profile} • {s.Runs}x • P99 {s.MedianP99:F2} ms • {s.MedianSlowRate:P1} {(german ? "langsam" : "slow")}",
                 (Action)(() => status.Text = s.Profile))),
                complete ? T("Sortiert nach gewähltem Optimierungsziel. Nur Messindikatoren; Unterschiede und Spielsituationen prüfen. Entscheidung bleibt beim Nutzer.",
                    "Ranked by selected optimization goal. Check differences and workloads; user decides.")
                : T("Je mindestens zwei gültige, eindeutige A/B-Messungen benötigt.", "At least two valid unambiguous runs per A/B profile required."));
            if (complete) ShowComparison(scores.Single(s => s.Profile == "Baseline"), scores.Single(s => s.Profile == m.Candidate.Name));
        }
        catch (Exception ex) { status.Text = ex.Message; }
    }
}
