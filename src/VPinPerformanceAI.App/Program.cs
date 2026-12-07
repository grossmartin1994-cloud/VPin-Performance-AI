using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using VPinPerformanceAI.Core;
using Forms = System.Windows.Forms;

namespace VPinPerformanceAI.App;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        if (args.Length == 1 && args[0] == "--watch-vpx") { Environment.ExitCode = SessionWatcher.Run(); return; }
        if (args.Length == 1 && args[0] == "--stop-watch") { Environment.ExitCode = SessionWatcher.RequestStop() ? 0 : 1; return; }
        if (args.Length > 0 && args[0] == "--capture-vpx") { Environment.ExitCode = CaptureWorker.Run(args); return; }
        if (args.Length == 1 && args[0] == "--stop-capture") { Environment.ExitCode = CaptureWorker.RequestStop(); return; }
        using var mutex = new Mutex(true, @"Local\VPinPerformanceAI", out bool first);
        if (!first) return;
        var app = new Application();
        app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/VPinPerformanceAI;component/NeonTheme.xaml", UriKind.Relative) });
        app.Run(new MainWindow(args.Contains("--cabinet", StringComparer.OrdinalIgnoreCase)));
    }
}

internal sealed partial class MainWindow : Window
{
    private readonly bool cabinet;
    private readonly SettingsStore store = new(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VPinPerformanceAI", "settings.json"));
    private LocalSettings settings = new();
    private bool german;
    private readonly ListBox list = new() { Background = Brushes.Transparent, Foreground = NeonVisuals.White, BorderThickness = new Thickness(0) };
    private readonly TextBlock heading = new() { FontWeight = FontWeights.Bold, Foreground = Brush("#78C7FF"), TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock status = new() { Foreground = Brushes.White, TextWrapping = TextWrapping.Wrap };
    private readonly Button confirm = new();
    private readonly Button back = new();
    private readonly List<Action> actions = new();
    private readonly List<string> capture = new();
    private bool mapping;
    private bool busy;
    private CancellationTokenSource? scanCancellation;
    private string page = "home";
    private static SolidColorBrush Brush(string hex) => new((Color)ColorConverter.ConvertFromString(hex));
    private string T(string de, string en) => german ? de : en;

    public MainWindow(bool cabinet)
    {
        this.cabinet = cabinet;
        string? loadError = null;
        try { settings = store.Load(); }
        catch (Exception ex) { loadError = ex.Message; }
        german = settings.Language == "de" || (settings.Language != "en" && CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "de");
        if (!ButtonMap.IsUnique(new[] { settings.Previous, settings.Next, settings.Confirm, settings.Back })
            || new[] { settings.Previous, settings.Next, settings.Confirm, settings.Back }.Any(k => !Enum.TryParse<Key>(k, out var v) || v == Key.None))
            settings = settings with { Previous = "LeftShift", Next = "RightShift", Confirm = "Return", Back = "Escape" };
        Title = "VPin Performance AI • 0.4.0 Preview 1";
        Width = 1200; Height = 820; MinWidth = 480; MinHeight = 400;
        Background = NeonVisuals.Background; Foreground = NeonVisuals.White;
        FontSize = cabinet ? 26 : 17;
        heading.FontSize = cabinet ? 40 : 30;
        var layout = new DockPanel { Margin = new Thickness(24) };
        DockPanel.SetDock(heading, Dock.Top); layout.Children.Add(heading);
        var bottom = new StackPanel();
        DockPanel.SetDock(bottom, Dock.Bottom);
        status.Margin = new Thickness(0, 14, 0, 12);
        bottom.Children.Add(status);
        var controls = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var button in new[] { confirm, back })
        {
            button.Padding = new Thickness(16, 8, 16, 8); button.Margin = new Thickness(0, 0, 12, 0);
            controls.Children.Add(button);
        }
        confirm.Click += (_, _) => Activate(); back.Click += (_, _) => GoBack();
        bottom.Children.Add(controls); layout.Children.Add(bottom);
        list.Margin = new Thickness(0, 18, 0, 0);
        list.ItemContainerStyle = (Style)Application.Current.FindResource(typeof(ListBoxItem));
        list.MouseDoubleClick += (_, _) => Activate();
        layout.Children.Add(list); Content = layout;
        PreviewKeyDown += OnKey;
        Closed += (_, _) => scanCancellation?.Cancel();
        if (cabinet)
        {
            WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize;
            WindowStartupLocation = WindowStartupLocation.Manual;
            Cursor = Cursors.None;
            SourceInitialized += (_, _) => PlaceCabinet();
        }
        InitializeCabinetFeatures(layout);
        InitializeNeonLayout(layout);
        Home();
        if (loadError is not null) status.Text = T("Einstellungen konnten nicht geladen werden: ", "Settings could not be loaded: ") + loadError;
        Loaded += (_, _) => list.Focus();
    }

    private void PlaceCabinet()
    {
        var screen = Forms.Screen.AllScreens.FirstOrDefault(s => s.DeviceName == settings.PlayfieldDevice)
            ?? Forms.Screen.PrimaryScreen;
        if (screen is null) return;
        var b = screen.Bounds;
        SetWindowPos(new WindowInteropHelper(this).Handle, IntPtr.Zero, b.X, b.Y, b.Width, b.Height, 0x0004 | 0x0010);
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

    private void Page(string id, string title, IEnumerable<(string Label, Action Run)> entries, string? message = null)
    {
        page = id; actions.Clear(); list.Items.Clear();
        HideLiveChart();
        heading.Text = title;
        foreach (var (label, run) in entries) { list.Items.Add(label); actions.Add(run); }
        if (list.Items.Count > 0) list.SelectedIndex = 0;
        status.Text = message ?? $"{settings.Previous} / {settings.Next}   •   {settings.Confirm}   •   {settings.Back}";
        confirm.Content = T("Auswählen", "Select"); back.Content = T("Zurück", "Back");
        list.Focus();
        UpdateNeonPage(id);
    }

    private void Home() => Page("home", "VPIN PERFORMANCE AI", new (string, Action)[]
    {
        (T("Systemübersicht", "System overview"), ShowHardware),
        (T("Tischverwaltung", "Table library"), ShowTables),
        (T("VPX-Performance aufzeichnen", "Record VPX performance"), CaptureMenu),
        (T("Automatische Spielmessung", "Automatic session recording"), WatchMenu),
        (T("Optimierungsziel", "Optimization goal"), GoalMenu),
        (T("Performance-CSV auswerten", "Analyze performance CSV"), CsvMenu),
        (T("Live-Performance", "Live performance"), LiveMenu),
        (T("Benchmark-Historie", "Benchmark history"), HistoryMenu),
        (T("Joystick konfigurieren", "Configure joystick"), StartJoystickMapping),
        (T("Backglass / DMD zuordnen", "Assign backglass / DMD"), AuxMenu),
        (T("Ziel-Hz einstellen", "Set target refresh rate"), TargetHzMenu),
        (T("Tischverzeichnis", "Table directory"), FolderMenu),
        (T("Cabinet-Buttons konfigurieren", "Configure cabinet buttons"), StartMapping),
        (T("Playfield zuordnen", "Assign playfield"), DisplayMenu),
        (T("Sprache wechseln", "Change language"), ToggleLanguage),
        (T("Projektstatus / Hilfe", "Project status / help"), Help),
        (T("Beenden / zurück zu PinUP Popper", "Exit / return to PinUP Popper"), Close)
    });

    private void Activate()
    {
        if (!busy && !mapping && !joystickMapping && list.SelectedIndex >= 0 && list.SelectedIndex < actions.Count)
            actions[list.SelectedIndex]();
    }

    private void GoBack()
    {
        if (joystickMapping) { joystickMapping = false; joystickCapture.Clear(); Home(); return; }
        if (mapping) { mapping = false; capture.Clear(); }
        if (busy) { scanCancellation?.Cancel(); return; }
        if (page == "home") Close(); else Home();
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        var key = (e.Key == Key.System ? e.SystemKey : e.Key).ToString();
        if (mapping)
        {
            e.Handled = true;
            if (e.IsRepeat) return;
            if (key is "None" or "ImeProcessed" or "DeadCharProcessed") return;
            if (capture.Contains(key, StringComparer.OrdinalIgnoreCase))
            { status.Text = T("Taste bereits zugewiesen. ", "Key already assigned. ") + Prompt(); return; }
            capture.Add(key);
            if (capture.Count == 4)
            {
                mapping = false;
                Save(settings with { Previous = capture[0], Next = capture[1], Confirm = capture[2], Back = capture[3] });
                return;
            }
            status.Text = Prompt(); return;
        }
        if (key == settings.Previous || key == settings.Next)
        {
            e.Handled = true;
            if (list.Items.Count > 0)
            {
                list.SelectedIndex = (Math.Max(0, list.SelectedIndex) + (key == settings.Previous ? -1 : 1) + list.Items.Count) % list.Items.Count;
                list.ScrollIntoView(list.SelectedItem);
            }
        }
        else if (key == settings.Confirm || key == settings.Back)
        {
            e.Handled = true;
            if (!e.IsRepeat) { if (key == settings.Confirm) Activate(); else GoBack(); }
        }
    }

    private string Prompt() => new[] { T("Linken Flipper drücken", "Press left flipper"), T("Rechten Flipper drücken", "Press right flipper"), T("Start drücken", "Press start"), T("Exit drücken", "Press exit") }[capture.Count];

    private void StartMapping()
    {
        capture.Clear(); mapping = true;
        Page("mapping", T("Button-Konfiguration", "Button mapping"), Array.Empty<(string, Action)>(), Prompt());
    }

    private void Save(LocalSettings proposed)
    {
        try { store.Save(proposed); settings = proposed; Home(); }
        catch (Exception ex) { Home(); status.Text = T("Speichern fehlgeschlagen: ", "Save failed: ") + ex.Message; }
    }

    private void ToggleLanguage()
    {
        german = !german;
        Save(settings with { Language = german ? "de" : "en" });
    }

    private void DisplayMenu() => Page("display", T("Playfield auswählen", "Select playfield"),
        Forms.Screen.AllScreens.Select(s => ($"{s.DeviceName} • {s.Bounds.Width} × {s.Bounds.Height}", (Action)(() =>
        { Save(settings with { PlayfieldDevice = s.DeviceName }); if (cabinet) PlaceCabinet(); }))));

    private void FolderMenu()
    {
        var entries = new List<(string, Action)>();
        foreach (var drive in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed))
        {
            foreach (var suffix in new[] { @"vPinball\VisualPinball\Tables", @"Visual Pinball\Tables" })
            {
                var folder = Path.Combine(drive.RootDirectory.FullName, suffix);
                if (Directory.Exists(folder)) entries.Add((folder, () => Save(settings with { TableFolder = folder })));
            }
        }
        if (!cabinet) entries.Add((T("Ordner manuell auswählen", "Choose folder manually"), () =>
        {
            using var dialog = new Forms.FolderBrowserDialog();
            if (dialog.ShowDialog() == Forms.DialogResult.OK) Save(settings with { TableFolder = dialog.SelectedPath });
        }));
        Page("folder", T("Tischverzeichnis", "Table directory"), entries,
            T("Individuelle Pfade können im Desktop-Modus gewählt werden.", "Custom paths can be selected in desktop mode."));
    }

    private async void ShowHardware()
    {
        busy = true;
        Page("hardware", T("Hardware wird gelesen…", "Reading hardware…"), Array.Empty<(string, Action)>());
        try
        {
            var rows = await Task.Run(() => HardwareProbe.Read(german));
            Page("hardware", T("Systemübersicht", "System overview"), rows.Select(s => (s, (Action)(() => { status.Text = s; }))));
        }
        catch (Exception ex) { status.Text = ex.Message; }
        finally { busy = false; }
    }

    private async void ShowTables()
    {
        if (!Directory.Exists(settings.TableFolder)) { FolderMenu(); return; }
        busy = true;
        using var cts = new CancellationTokenSource(); scanCancellation = cts;
        Page("tables", T("Tische werden gesucht…", "Scanning tables…"), Array.Empty<(string, Action)>());
        try
        {
            var paths = await Task.Run(() => TableScanner.Scan(settings.TableFolder, cts.Token));
            Page("tables", $"{T("Tische", "Tables")} • {paths.Length}", paths.Select(p => (Path.GetFileNameWithoutExtension(p), (Action)(() => TableDetails(p)))));
        }
        catch (OperationCanceledException) { Home(); }
        catch (Exception ex) { status.Text = ex.Message; }
        finally { scanCancellation = null; busy = false; }
    }

    private void CaptureMenu()
    {
        var entries = new List<(string, Action)>
        {
            (T("30 Sekunden messen", "Record 30 seconds"), () => CaptureDelayMenu(30)),
            (T("60 Sekunden messen", "Record 60 seconds"), () => CaptureDelayMenu(60)),
            (T("120 Sekunden messen", "Record 120 seconds"), () => CaptureDelayMenu(120)),
            (T("300 Sekunden messen", "Record 300 seconds"), () => CaptureDelayMenu(300)),
            (T("Aufzeichnung abbrechen", "Cancel recording"), () =>
            {
                try { status.Text = CaptureWorker.RequestStop() == 0 ? T("Abbruch angefordert.", "Cancellation requested.") : T("Keine aktive Messung.", "No active recording."); }
                catch (Exception ex) { status.Text = ex.Message; }
            }),
            (T("Letzter Aufzeichnungsstatus", "Last recording status"), () =>
            {
                try { status.Text = File.Exists(CaptureWorker.StatusFile) ? File.ReadAllText(CaptureWorker.StatusFile) : T("Keine Messung vorhanden.", "No recording yet."); }
                catch (Exception ex) { status.Text = ex.Message; }
            }),
            (T("Messdateien auswerten", "Analyze recordings"), CsvMenu)
        };
        if (!cabinet) entries.Insert(0, (T("PresentMon-EXE auswählen", "Choose PresentMon EXE"), () =>
        {
            var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "Executable (*.exe)|*.exe", CheckFileExists = true };
            if (dialog.ShowDialog(this) == true) Save(settings with { PresentMonPath = dialog.FileName });
        }));
        Page("capture", T("VPX-Aufzeichnung", "VPX recording"), entries,
            File.Exists(settings.PresentMonPath) ? settings.PresentMonPath :
                T("Zuerst im Desktop-Modus die offizielle PresentMon-Konsolen-EXE auswählen.", "Choose the official PresentMon console EXE in Desktop Mode first."));
    }

    private void CaptureDelayMenu(int seconds) => Page("capture-delay", T("Vorlauf zum Tischstart", "Delay before recording"),
        new[] { 0, 15, 30, 60 }.Select(delay => ($"{delay} s", (Action)(() => ConfirmCapture(seconds, delay)))),
        T("Wähle genügend Zeit zum Starten des Tisches über Popper.", "Allow enough time to launch the table through Popper."));

    private void ConfirmCapture(int seconds, int delay) => Page("capture-confirm", T("Aufzeichnung starten?", "Start recording?"),
        new (string, Action)[]
        {
            (T("Starten und Anwendung verlassen", "Start and exit application"), () =>
            {
                if (!File.Exists(settings.PresentMonPath)) { status.Text = T("PresentMon fehlt.", "PresentMon is missing."); return; }
                try { CaptureWorker.Launch(seconds, delay); Close(); }
                catch (Exception ex) { status.Text = ex.Message; }
            }),
            (T("Abbrechen", "Cancel"), CaptureMenu)
        }, T("Die Oberfläche schliesst sich. Starte jetzt deinen Tisch wie gewohnt in PinUP Popper. Keine automatische Änderung von Einstellungen.",
              "The UI closes. Launch your table normally in PinUP Popper. No automatic settings changes.") + $" {seconds} s / {delay} s.");

    private void CsvMenu()
    {
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VPinPerformanceAI", "captures");
        try
        {
            Directory.CreateDirectory(dir);
            var entries = Directory.EnumerateFiles(dir, "*.csv").OrderBy(x => x, StringComparer.OrdinalIgnoreCase)
                .Select(p => (Path.GetFileName(p), (Action)(() => RefreshMenu(p)))).ToList();
            if (!cabinet) entries.Insert(0, (T("CSV-Datei auswählen", "Choose CSV file"), () =>
            {
                var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "CSV (*.csv)|*.csv", CheckFileExists = true };
                if (dialog.ShowDialog(this) == true) RefreshMenu(dialog.FileName);
            }));
            Page("csv", T("PresentMon-Messdatei", "PresentMon capture file"), entries, dir);
        }
        catch (Exception ex) { status.Text = ex.Message; }
    }

    private void RefreshMenu(string path) => Page("refresh", T("Ziel-Bildwiederholrate", "Target refresh rate"),
        new[] { 60, 75, 100, 120, 144, 165, 180, 200, 240 }.Select(hz => ($"{hz} Hz", (Action)(() => ReadCapture(path, hz)))));

    private async void ReadCapture(string path, double hz)
    {
        busy = true;
        using var cts = new CancellationTokenSource(); scanCancellation = cts;
        Page("csv", T("Messdatei wird gelesen…", "Reading capture…"), Array.Empty<(string, Action)>());
        try
        {
            var streams = await Task.Run(() => PresentMonCsv.Read(path, cts.Token), cts.Token);
            Page("streams", T("Prozess / Swapchain auswählen", "Select process / swapchain"),
                streams.Select(s => ($"{s.Application} • PID {s.ProcessId} • {s.SwapChain} • {s.PresentIntervals.Count}", (Action)(() => MetricMenu(s, hz)))),
                T("Playfield-Swapchain manuell wählen; Zuordnung nicht automatisch geprüft.", "Choose the playfield swapchain manually; mapping is not automatically verified."));
        }
        catch (OperationCanceledException) { Home(); }
        catch (Exception ex) { status.Text = ex.Message; }
        finally { scanCancellation = null; busy = false; }
    }

    private void MetricMenu(FrameStream stream, double hz) => Page("metrics", T("Messart auswählen", "Choose metric"), new (string, Action)[]
    {
        (T("Present-Aufrufe", "Present calls"), () => ShowMetrics(stream.PresentIntervals, stream.InvalidPresent, hz, T("Present-Aufrufe", "Present calls"))),
        (T("Angezeigte Frames", "Displayed frames"), () => ShowMetrics(stream.DisplayIntervals, stream.MissingDisplay, hz, T("Angezeigte Frames", "Displayed frames")))
    });

    private void ShowMetrics(IReadOnlyList<double> samples, int excluded, double hz, string metric)
    {
        if (samples.Count == 0) { status.Text = T("Keine gültigen Messwerte.", "No valid samples."); return; }
        var m = FrameAnalysis.Calculate(samples, hz);
        var lines = new[]
        {
            $"{T("Durchschnitt", "Average")}: {m.AverageFps:F2} FPS",
            $"1% Low: {m.OnePercentLowFps:F2} FPS",
            $"P50: {m.MedianMs:F2} ms",
            $"P95: {m.P95Ms:F2} ms",
            $"P99: {m.P99Ms:F2} ms",
            $"P99.9: {m.P999Ms:F2} ms • 0.1% Low: {m.PointOnePercentLowFps:F2} FPS",
            $"{T("Ruckler-Episoden", "Slow-frame episodes")}: {m.StutterEpisodes} • {m.EpisodesPerMinute:F1}/min",
            $"{T("Längste Serie langsamer Frames", "Longest slow-frame run")}: {m.LongestSlowRun}",
            $"{T("Langsame Frames", "Slow frames")} > {m.SlowThresholdMs:F2} ms: {m.SlowFrames}",
            $"{T("Gültige Intervalle", "Valid intervals")}: {m.Samples}",
            $"{T("Ausgeschlossene / fehlende Intervalle", "Excluded / missing intervals")}: {excluded}"
        };
        Page("results", $"{metric} • {hz} Hz", lines.Select(s => (s, (Action)(() => status.Text = s))),
            T("Importierte Messung, kein Live-Benchmark. Langsame Frames sind kein Nachweis eines Engpasses.", "Imported capture, not a live benchmark. Slow frames do not prove a bottleneck."));
        SetLiveGauge(m, hz, false);
    }

    private void Help() => Page("help", T("Entwicklungsstand 0.4 Preview", "Development status 0.4 Preview"), new (string, Action)[]
    {
        (T("Lokale Daten • Keine Cloud", "Local data • No cloud"), () => status.Text = T("Keine Community-Datenbank.", "No community database.")),
        (T("Automatische Optimierung: Testprofile verfügbar", "Automatic optimization: candidate profiles available"), () => status.Text = T("Keine simulierten Messwerte.", "No simulated measurements."))
    });
}
