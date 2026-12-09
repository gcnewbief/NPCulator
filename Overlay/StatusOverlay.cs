using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Shapes;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using FontFamily = System.Windows.Media.FontFamily;
using Orientation = System.Windows.Controls.Orientation;
using SolidColorBrush = System.Windows.Media.SolidColorBrush;

namespace NPCulator.Overlay;

/// <summary>
/// Always-on-top status strip — the "what is the NPC doing right now" line for
/// anyone watching the bench. Code-built (Reclaim learned: child windows don't
/// inherit Window.Resources, so brushes get set explicitly anyway).
/// </summary>
public sealed class StatusOverlay : Window
{
    private readonly TextBlock _status = new();
    private readonly TextBlock _temp = new();
    private readonly TextBlock _stats = new();
    private readonly Ellipse _nic = new() { Width = 10, Height = 10, Margin = new(0, 0, 8, 0) };

    private static readonly Brush Bg = new SolidColorBrush(Color.FromRgb(0x0a, 0x0e, 0x0a));
    private static readonly Brush Bord = new SolidColorBrush(Color.FromRgb(0x1d, 0x2b, 0x1d));
    private static readonly Brush Green = new SolidColorBrush(Color.FromRgb(0x00, 0xe6, 0x76));
    private static readonly Brush Teal = new SolidColorBrush(Color.FromRgb(0x69, 0xf0, 0xae));
    private static readonly Brush Dim = new SolidColorBrush(Color.FromRgb(0x6f, 0x8f, 0x76));
    private static readonly Brush Red = new SolidColorBrush(Color.FromRgb(0xff, 0x52, 0x52));
    private static readonly Brush Orange = new SolidColorBrush(Color.FromRgb(0xff, 0xab, 0x40));

    public StatusOverlay()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        Left = 18; Top = 18;

        var border = new Border
        {
            Background = Bg,
            BorderBrush = Bord,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(12, 7, 12, 7),
            Opacity = 0.92,
        };
        var stack = new StackPanel();
        var top = new StackPanel { Orientation = Orientation.Horizontal };
        _nic.VerticalAlignment = VerticalAlignment.Center;
        _nic.Fill = Dim;
        var tag = new TextBlock
        {
            Text = "NPC",
            Foreground = Green,
            FontFamily = new FontFamily("Consolas"),
            FontWeight = FontWeights.Bold,
            FontSize = 13,
            Margin = new Thickness(0, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        _status.Foreground = Teal;
        _status.FontFamily = new FontFamily("Consolas");
        _status.FontSize = 13;
        _status.VerticalAlignment = VerticalAlignment.Center;
        _temp.FontFamily = new FontFamily("Consolas");
        _temp.FontSize = 13;
        _temp.FontWeight = FontWeights.Bold;
        _temp.Margin = new Thickness(10, 0, 0, 0);
        _temp.VerticalAlignment = VerticalAlignment.Center;
        top.Children.Add(_nic);
        top.Children.Add(tag);
        top.Children.Add(_status);
        top.Children.Add(_temp);
        _stats.Foreground = Dim;
        _stats.FontFamily = new FontFamily("Consolas");
        _stats.FontSize = 11;
        _stats.Margin = new Thickness(18, 2, 0, 0);
        stack.Children.Add(top);
        stack.Children.Add(_stats);
        border.Child = stack;
        Content = border;

        MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); };
    }

    public void SetStatus(string s) => _status.Text = s;
    public void SetStats(string s) => _stats.Text = s;

    /// <summary>Colour-coded CPU temp — green cool, orange warm, red at
    /// throttle territory. Hidden while the thermal source is unavailable.</summary>
    public void SetTemp(double? c)
    {
        _temp.Text = c is { } t ? $"{t:0}°C" : "";
        _temp.Foreground = c switch
        {
            null => Dim,
            < 70 => Green,
            < 90 => Orange,
            _ => Red,
        };
    }

    public void SetNic(bool? online) => _nic.Fill = online switch
    {
        true => Green,
        false => Red,
        null => Orange,    // degraded/unknown
    };
}
