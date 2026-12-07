using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using VPinPerformanceAI.Core;
using Forms = System.Windows.Forms;
using Path = System.IO.Path;

namespace VPinPerformanceAI.App;

internal sealed partial class MainWindow
{
    private Border? dashboard;
    private StackPanel? dashboardBody;
    private PerformanceGauge? dashboardGauge;
    private PerformanceGauge? liveGauge;
    private Border? comparisonPanel;
    private string[]? cachedHardware;
    private Task<string[]>? hardwareTask;
    private int visualGeneration;
    private string previousVisualPage = "";

    private void InitializeNeonLayout(DockPanel layout)
    {
        var logo = NeonVisuals.Logo(cabinet ? 52 : 42);
        logo.Margin = new Thickness(4,0,0,14);
        DockPanel.SetDock(logo, Dock.Top);
        layout.Children.Insert(0, logo);
        dashboardBody = new StackPanel();
        dashboard = NeonVisuals.Card(new ScrollViewer { Content = dashboardBody, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        dashboard.Visibility = Visibility.Collapsed;
        DockPanel.SetDock(dashboard, Dock.Right);
        layout.Children.Insert(layout.Children.Count - 1, dashboard);
        comparisonPanel = NeonVisuals.Card(new StackPanel());
        comparisonPanel.Visibility = Visibility.Collapsed;
        DockPanel.SetDock(comparisonPanel, Dock.Top);
        layout.Children.Insert(layout.Children.Count - 1, comparisonPanel);
        liveGauge = new PerformanceGauge { Height = 156, Visibility = Visibility.Collapsed };
        DockPanel.SetDock(liveGauge, Dock.Top);
        layout.Children.Insert(layout.Children.Count - 1, liveGauge);
        SizeChanged += (_, _) => ResizeDashboard();
    }

    private void ResizeDashboard()
    {
        if (dashboard is null) return;
        // Preserve a readable, fully scrollable menu even on narrow / portrait screens.
        dashboard.Width = Math.Min(500, Math.Max(300, ActualWidth * .42));
        dashboard.Visibility = (page == "home" || page == "hardware") && ActualWidth >= 850
            ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateNeonPage(string id)
    {
        int generation = ++visualGeneration;
        if (comparisonPanel is not null) comparisonPanel.Visibility = Visibility.Collapsed;
        if (liveGauge is not null) liveGauge.Visibility = Visibility.Collapsed;
        ResizeDashboard();
        if (id != previousVisualPage && IsLoaded && IsActive && NeonVisuals.Animate)
        {
            list.BeginAnimation(OpacityProperty, new DoubleAnimation(.40, 1, TimeSpan.FromMilliseconds(150))
                { FillBehavior = FillBehavior.Stop });
            var slide = new TranslateTransform();
            list.RenderTransform = slide;
            slide.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(12, 0, TimeSpan.FromMilliseconds(150))
                { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } });
        }
        previousVisualPage = id;
        if (id is "home" or "hardware") _ = PopulateDashboard(generation);
    }

    private async Task PopulateDashboard(int generation)
    {
        if (dashboardBody is null) return;
        dashboardBody.Children.Clear();
        dashboardBody.Children.Add(NeonVisuals.Text(T("SYSTEM & PERFORMANCE", "SYSTEM & PERFORMANCE"), 16, NeonVisuals.Cyan, true));
        dashboardGauge = new PerformanceGauge { Height = 185 };
        dashboardGauge.SetMetrics(null, 60, T("FRAME-SCORE", "FRAME SCORE"), T("Keine Messung", "No measurement"), false);
        dashboardBody.Children.Add(dashboardGauge);
        dashboardBody.Children.Add(NeonVisuals.Text(T("Letzte wahrscheinliche Playfield-Messung", "Latest probable playfield measurement"), 12, NeonVisuals.Muted));
        var tiles = new UniformGrid { Columns = 2 };
        dashboardBody.Children.Add(tiles);
        try
        {
            hardwareTask ??= Task.Run(() => HardwareProbe.Read(german));
            var hardware = cachedHardware ??= await hardwareTask;
            if (generation != visualGeneration || (page != "home" && page != "hardware")) return;
            string Value(string key)
            {
                var line = hardware.FirstOrDefault(s => s.StartsWith(key + ": ", StringComparison.Ordinal));
                return line is null ? T("Nicht verfügbar", "Unavailable") : line[(key.Length + 2)..];
            }
            AddTile(tiles, "CPU", Value("CPU"));
            AddTile(tiles, "GPU", Value("GPU"));
            AddTile(tiles, "RAM", Value("RAM"));
            var screen = Forms.Screen.AllScreens.FirstOrDefault(s => s.DeviceName == settings.PlayfieldDevice) ?? Forms.Screen.PrimaryScreen;
            AddTile(tiles, "PLAYFIELD", screen is null ? "—" : $"{screen.Bounds.Width} × {screen.Bounds.Height}");
            AddTile(tiles, T("ZIEL-FREQUENZ", "TARGET REFRESH"), $"{EffectiveHz:0.##} Hz" + (settings.AutoRefreshHz ? " • Auto" : ""));
            AddTile(tiles, "PRESENTMON", System.IO.File.Exists(settings.PresentMonPath) ? T("Konfiguriert", "Configured") : T("Nicht konfiguriert", "Not configured"));
            var last = await Task.Run(() => Benchmarks.Recent(200).FirstOrDefault(r => r.Metric == "display" && r.Attribution?.Role == "playfield-candidate"));
            if (generation != visualGeneration || dashboardGauge is null || dashboardBody is null) return;
            if (last is not null)
            {
                dashboardGauge.SetMetrics(last.Metrics, last.Hz, T("FRAME-SCORE", "FRAME SCORE"),
                    T("Zu wenige Messwerte", "Insufficient samples"), IsActive);
                dashboardBody.Children.Add(NeonVisuals.Card(NeonVisuals.Text(
                    $"{(string.IsNullOrWhiteSpace(last.Table) ? T("Unbekannter Tisch", "Unknown table") : Path.GetFileNameWithoutExtension(last.Table))}\n{last.Metric} • {last.Hz:0.##} Hz\n{last.RecordedAt.ToLocalTime():dd.MM.yyyy HH:mm}", 13, NeonVisuals.Muted)));
            }
            dashboardBody.Children.Add(NeonVisuals.Text(T("Frame-Score: Ziel-FPS 60 %, P99 25 %, langsame Frames 15 %. Keine Hardware- oder Latenzbewertung.",
                "Frame score: target FPS 60%, P99 25%, slow frames 15%. Not a hardware or latency rating."), 11, NeonVisuals.Muted));
        }
        catch (Exception)
        {
            if (generation == visualGeneration) dashboardBody.Children.Add(NeonVisuals.Text(T("Daten derzeit nicht verfügbar.", "Data unavailable."), 13, NeonVisuals.Muted));
        }
    }

    private static void AddTile(Panel panel, string title, string value)
    {
        var body = new StackPanel();
        body.Children.Add(NeonVisuals.Text(title, 11, NeonVisuals.Cyan, true));
        var text = NeonVisuals.Text(value, 15, NeonVisuals.White, true);
        text.Margin = new Thickness(0,6,0,0);
        body.Children.Add(text);
        panel.Children.Add(NeonVisuals.Card(body));
    }

    private void SetLiveGauge(FrameMetrics? metrics, double hz, bool live = true)
    {
        if (liveGauge is null) return;
        liveGauge.Visibility = metrics is null ? Visibility.Collapsed : Visibility.Visible;
        liveGauge.SetMetrics(metrics, hz, live ? T("LIVE FRAME-SCORE", "LIVE FRAME SCORE") : "FRAME-SCORE", T("Zu wenige Messwerte", "Insufficient samples"), IsActive);
    }

    private void ShowComparison(ProfileEvidence baseline, ProfileEvidence candidate)
    {
        if (comparisonPanel is null) return;
        var body = new StackPanel();
        body.Children.Add(NeonVisuals.Text(T("VORHER / NACHHER · MEDIAN", "BEFORE / AFTER · MEDIAN"), 15, NeonVisuals.Cyan, true));
        var grid = new UniformGrid { Columns = 3 };
        body.Children.Add(grid);
        AddComparison(grid, "FPS", baseline.MedianFps, candidate.MedianFps, "", false);
        AddComparison(grid, "P99", baseline.MedianP99, candidate.MedianP99, " ms", true);
        AddComparison(grid, T("Langsame Frames", "Slow frames"), baseline.MedianSlowRate * 100, candidate.MedianSlowRate * 100, " %", true);
        body.Children.Add(NeonVisuals.Text(T("Grau: Original • Türkis: Testprofil. Gleiche Messbedingungen vorausgesetzt.",
            "Grey: baseline • Cyan: candidate. Comparable workload assumed."), 11, NeonVisuals.Muted));
        comparisonPanel.Child = body;
        comparisonPanel.Visibility = Visibility.Visible;
    }

    private void AddComparison(Panel target, string title, double before, double after, string unit, bool lowerBetter)
    {
        var body = new StackPanel();
        body.Children.Add(NeonVisuals.Text(title, 13, NeonVisuals.White, true));
        double max = Math.Max(1e-9, Math.Max(before, after));
        foreach (var (label, value, fill) in new[] { (T("Vorher", "Before"), before, NeonVisuals.Muted), (T("Nachher", "After"), after, NeonVisuals.Cyan) })
        {
            body.Children.Add(NeonVisuals.Text($"{label}: {value:F2}{unit}", 12, fill));
            var bar = new ProgressBar { Height = 8, Minimum = 0, Maximum = max, Value = Math.Clamp(value,0,max),
                Foreground = fill, Background = NeonVisuals.Background, BorderThickness = new Thickness(0), Margin = new Thickness(0,3,0,5) };
            body.Children.Add(bar);
        }
        if (before > 0)
        {
            double delta = (after - before) / before * 100;
            bool improvement = lowerBetter ? delta < 0 : delta > 0;
            body.Children.Add(NeonVisuals.Text($"{delta:+0.0;-0.0;0.0} %", 14,
                delta == 0 ? NeonVisuals.Muted : improvement ? NeonVisuals.Cyan : NeonVisuals.ColorBrush("#FF9C92"), true));
        }
        target.Children.Add(NeonVisuals.Card(body));
    }
}
