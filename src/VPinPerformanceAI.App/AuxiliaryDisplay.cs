using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Media;
using System.Runtime.InteropServices;
using VPinPerformanceAI.Core;
using Forms = System.Windows.Forms;

namespace VPinPerformanceAI.App;

internal sealed class AuxiliaryDisplay : Window
{
    private readonly TextBlock text;
    private readonly TextBlock fps;
    private readonly TextBlock p99;
    private readonly TextBlock slow;
    private readonly PerformanceGauge? gauge;
    private readonly StackPanel metrics;
    private readonly bool dmd;
    internal AuxiliaryDisplay(Forms.Screen screen, bool dmd)
    {
        this.dmd = dmd;
        WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.Manual; ShowInTaskbar = false;
        ShowActivated = false; Focusable = false; IsHitTestVisible = false;
        Background = NeonVisuals.Background;
        var body = new StackPanel { Margin = new Thickness(18), Width = dmd ? 720 : 920 };
        body.Children.Add(NeonVisuals.Logo(dmd ? 54 : 68));
        text = NeonVisuals.Text("", dmd ? 25 : 22, NeonVisuals.Cyan, true);
        text.Margin = new Thickness(4, 15, 4, 12);
        body.Children.Add(text);
        metrics = new StackPanel { Visibility = Visibility.Collapsed };
        body.Children.Add(metrics);
        if (!dmd)
        {
            gauge = new PerformanceGauge { Height = 235 };
            metrics.Children.Add(NeonVisuals.Card(gauge));
        }
        var tiles = new UniformGrid { Columns = 3 };
        fps = MetricTile(tiles, "FPS");
        p99 = MetricTile(tiles, "P99 / ms");
        slow = MetricTile(tiles, dmd ? "SLOW / %" : "SLOW FRAMES / %");
        metrics.Children.Add(tiles);
        var panel = NeonVisuals.Card(body);
        Content = new Viewbox { Stretch = Stretch.Uniform, Child = panel, Margin = new Thickness(14) };
        SourceInitialized += (_, _) =>
        {
            var b = screen.Bounds;
            var hwnd = new WindowInteropHelper(this).Handle;
            var style = GetWindowLong(hwnd, -20);
            SetWindowLong(hwnd, -20, style | 0x08000000 | 0x80);
            SetWindowPos(hwnd, IntPtr.Zero, b.X, b.Y, b.Width, b.Height, 0x0014);
        };
    }

    private TextBlock MetricTile(Panel panel, string label)
    {
        var box = new StackPanel();
        box.Children.Add(NeonVisuals.Text(label, dmd ? 23 : 20, NeonVisuals.Muted, true));
        var value = NeonVisuals.Text("—", dmd ? 54 : 42, NeonVisuals.Cyan, true);
        if (dmd) value.FontFamily = new FontFamily("Consolas");
        box.Children.Add(value);
        panel.Children.Add(NeonVisuals.Card(box));
        return value;
    }

    internal void UpdateText(string value)
    {
        text.Text = value;
        metrics.Visibility = Visibility.Collapsed;
        gauge?.SetMetrics(null, 60, "", "", false);
    }

    internal void UpdateMetrics(FrameMetrics m, double hz, bool live, bool german)
    {
        text.Text = (live ? (german ? "LIVE • PRESENT-AUFRUFE" : "LIVE • PRESENT CALLS")
            : (german ? "GESPEICHERTE MESSUNG" : "SAVED MEASUREMENT")) + $"  /  {hz:0.##} Hz";
        fps.Text = $"{m.AverageFps:F1}";
        p99.Text = $"{m.P99Ms:F1}";
        slow.Text = $"{100.0 * m.SlowFrames / Math.Max(1, m.Samples):F1}";
        metrics.Visibility = Visibility.Visible;
        gauge?.SetMetrics(m, hz, "FRAME-SCORE", german ? "Zu wenige Messwerte" : "Insufficient samples", true);
    }

    [DllImport("user32.dll", EntryPoint="GetWindowLongW")] private static extern int GetWindowLong(IntPtr h, int index);
    [DllImport("user32.dll", EntryPoint="SetWindowLongW")] private static extern int SetWindowLong(IntPtr h, int index, int value);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
}
