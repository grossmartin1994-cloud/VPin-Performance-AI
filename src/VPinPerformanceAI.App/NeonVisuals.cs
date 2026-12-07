using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using VPinPerformanceAI.Core;

namespace VPinPerformanceAI.App;

internal static class NeonVisuals
{
    internal static SolidColorBrush ColorBrush(string color) => new((Color)ColorConverter.ConvertFromString(color));
    internal static readonly Brush Background = ColorBrush("#080F1D");
    internal static readonly Brush Panel = ColorBrush("#101E30");
    internal static readonly Brush BorderColor = ColorBrush("#254967");
    internal static readonly Brush Cyan = ColorBrush("#32E7E8");
    internal static readonly Brush Blue = ColorBrush("#3398FF");
    internal static readonly Brush Muted = ColorBrush("#9CB3C8");
    internal static readonly Brush White = ColorBrush("#EDF7FF");

    internal static Border Card(UIElement content) => new()
    {
        Background = Panel, BorderBrush = BorderColor, BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(10), Padding = new Thickness(12),
        Margin = new Thickness(4), Child = content
    };

    internal static TextBlock Text(string text, double size, Brush? brush = null, bool bold = false) => new()
    {
        Text = text, FontSize = size, Foreground = brush ?? White,
        FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, TextWrapping = TextWrapping.Wrap
    };

    internal static FrameworkElement Logo(double height = 48)
    {
        var drawing = new DrawingGroup();
        using (var dc = drawing.Open())
        {
            var blue = new Pen(Blue, 3) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            var cyan = new Pen(Cyan, 3) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            dc.DrawEllipse(null, blue, new Point(32, 32), 28, 28);
            dc.DrawLine(cyan, new Point(9, 42), new Point(27, 49));
            dc.DrawLine(cyan, new Point(55, 42), new Point(37, 49));
            dc.DrawEllipse(new RadialGradientBrush(Colors.White, Color.FromRgb(30, 152, 223)), null, new Point(32, 24), 8, 8);
            dc.DrawLine(cyan, new Point(32, 35), new Point(43, 15));
        }
        var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(new Image { Source = new DrawingImage(drawing), Width = height, Height = height, Margin = new Thickness(0,0,12,0) });
        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var title = new TextBlock { FontSize = height * .45, FontWeight = FontWeights.Bold, Foreground = White };
        title.Inlines.Add(new System.Windows.Documents.Run("VPin Performance "));
        title.Inlines.Add(new System.Windows.Documents.Run("AI") { Foreground = Cyan });
        words.Children.Add(title);
        words.Children.Add(Text("FRAME INTELLIGENCE  /  CABINET", Math.Max(9, height * .18), Muted));
        row.Children.Add(words);
        return row;
    }

    internal static bool Animate => SystemParameters.ClientAreaAnimation && !SystemParameters.HighContrast;
}

internal sealed class PerformanceGauge : FrameworkElement
{
    private static readonly DependencyProperty NeedleProperty = DependencyProperty.Register(
        "Needle", typeof(double), typeof(PerformanceGauge),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    private double? score;
    private string caption = "";
    private string subtitle = "";

    internal PerformanceGauge()
    {
        MinWidth = 140; MinHeight = 130;
    }

    internal void SetMetrics(FrameMetrics? metrics, double hz, string heading, string noData, bool animate)
    {
        double? next = metrics is null ? null : PerformanceScore.Calculate(metrics, hz);
        caption = heading;
        subtitle = metrics is null ? noData : next is null ? noData :
            string.Format(CultureInfo.CurrentCulture, "{0:F1} FPS  •  P99 {1:F1} ms", metrics.AverageFps, metrics.P99Ms);
        double previous = (double)GetValue(NeedleProperty);
        bool changed = score != next;
        score = next;
        if (changed)
        {
            BeginAnimation(NeedleProperty, null);
            SetValue(NeedleProperty, next ?? 0);
            if (next.HasValue && animate && NeonVisuals.Animate)
                BeginAnimation(NeedleProperty, new DoubleAnimation(previous, next.Value, TimeSpan.FromMilliseconds(240))
                { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop });
        }
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if (ActualWidth < 20 || ActualHeight < 20) return;
        double scale = Math.Min(ActualWidth / 260, ActualHeight / 190);
        dc.PushTransform(new TranslateTransform((ActualWidth - 260 * scale) / 2, (ActualHeight - 190 * scale) / 2));
        dc.PushTransform(new ScaleTransform(scale, scale));
        var center = new Point(130, 102);
        double radius = 77;
        Point At(double angle, double r) => new(center.X + Math.Cos(angle * Math.PI / 180) * r, center.Y + Math.Sin(angle * Math.PI / 180) * r);
        for (int i = 0; i <= 50; i++)
        {
            double angle = 150 + i * 4.8;
            bool active = score.HasValue && i <= (double)GetValue(NeedleProperty) / 2;
            var pen = new Pen(active ? (i < 28 ? NeonVisuals.Blue : NeonVisuals.Cyan) : NeonVisuals.BorderColor, i % 5 == 0 ? 3 : 1.5)
            { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            dc.DrawLine(pen, At(angle, radius), At(angle, radius - (i % 5 == 0 ? 13 : 7)));
        }
        if (score.HasValue)
        {
            double angle = 150 + 2.4 * (double)GetValue(NeedleProperty);
            dc.DrawLine(new Pen(NeonVisuals.Cyan, 2), At(angle, radius - 20), At(angle, radius - 3));
        }
        void CenterText(string text, double y, double size, Brush brush, FontWeight weight)
        {
            var formatted = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, weight, FontStretches.Normal), size, brush,
                VisualTreeHelper.GetDpi(this).PixelsPerDip);
            formatted.MaxTextWidth = 250; formatted.TextAlignment = TextAlignment.Center;
            dc.DrawText(formatted, new Point(5, y));
        }
        CenterText(caption, 72, 12, NeonVisuals.Muted, FontWeights.SemiBold);
        CenterText(score.HasValue ? $"{(double)GetValue(NeedleProperty):F0}" : "—", 87, 38, NeonVisuals.Cyan, FontWeights.Bold);
        CenterText("/ 100", 132, 12, NeonVisuals.Muted, FontWeights.Normal);
        CenterText(subtitle, 164, 11, NeonVisuals.White, FontWeights.Normal);
        dc.Pop(); dc.Pop();
    }
}
