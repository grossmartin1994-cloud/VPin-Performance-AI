using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Runtime.InteropServices;
using Forms = System.Windows.Forms;

namespace VPinPerformanceAI.App;

internal sealed class AuxiliaryDisplay : Window
{
    private readonly TextBlock text;
    private readonly Forms.Screen screen;
    internal AuxiliaryDisplay(Forms.Screen screen, bool dmd)
    {
        this.screen = screen;
        WindowStyle = WindowStyle.None; ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.Manual; ShowInTaskbar = false;
        ShowActivated = false; Focusable = false; IsHitTestVisible = false;
        Background = new SolidColorBrush(Color.FromRgb(11, 17, 28));
        text = new TextBlock { TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap,
            Foreground = dmd ? Brushes.Orange : Brushes.LightSkyBlue, FontSize = dmd ? 42 : 36,
            FontWeight = FontWeights.Bold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(20) };
        Content = new Viewbox { Stretch = Stretch.Uniform, Child = text };
        SourceInitialized += (_, _) =>
        {
            var b = screen.Bounds;
            var hwnd = new WindowInteropHelper(this).Handle;
            var style = GetWindowLong(hwnd, -20);
            SetWindowLong(hwnd, -20, style | 0x08000000 | 0x80);
            SetWindowPos(hwnd, IntPtr.Zero, b.X, b.Y, b.Width, b.Height, 0x0014);
        };
    }
    internal void UpdateText(string value) => text.Text = value;
    [DllImport("user32.dll", EntryPoint="GetWindowLongW")] private static extern int GetWindowLong(IntPtr h, int index);
    [DllImport("user32.dll", EntryPoint="SetWindowLongW")] private static extern int SetWindowLong(IntPtr h, int index, int value);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int cx, int cy, uint flags);
}
