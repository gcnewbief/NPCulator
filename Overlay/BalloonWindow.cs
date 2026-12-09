using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using FontFamily = System.Windows.Media.FontFamily;
using Point = System.Windows.Point;
using SolidColorBrush = System.Windows.Media.SolidColorBrush;

namespace NPCulator.Overlay;

/// <summary>
/// Memory-balloon visual: a party balloon on a floor pump. Every 32 MB
/// chunk the activity allocates strokes the pump and the envelope swells —
/// balloon size tracks real held bytes, so the window *is* the memory
/// pressure. On release the balloon pops. Animation on
/// CompositionTarget.Rendering (vsync-synced, like HoloWindow).
/// </summary>
public sealed class BalloonWindow : Window
{
    private const int W = 380, H = 500;
    private const double KnotY = 352;             // balloon knot anchor point
    private const double Cx = 200;                // balloon centre x

    private readonly Ellipse _balloon = new();
    private readonly Ellipse _shine = new();
    private readonly Polygon _knot = new();
    private readonly Polyline _string = new();
    private readonly Ellipse _ring1 = new();
    private readonly Ellipse _ring2 = new();
    // steam-cylinder pump: flywheel + spokes + connecting rod + piston rod
    private readonly Ellipse _wheel = new();
    private readonly Ellipse _hub = new();
    private readonly Line _spoke1 = new();
    private readonly Line _spoke2 = new();
    private readonly Line _conRod = new();
    private readonly Ellipse _pin = new();
    private readonly System.Windows.Shapes.Rectangle _rod = new();
    private readonly System.Windows.Shapes.Rectangle _piston = new();
    private readonly System.Windows.Shapes.Rectangle _cyl = new();
    private readonly System.Windows.Shapes.Rectangle _barFill = new();
    private readonly TextBlock _mb = new();
    private readonly TextBlock _label = new();

    private double _targetFill;                   // 0..1 fraction of target
    private double _fill;                         // eased toward _targetFill
    private double _kick;                         // 1 on chunk, fast decay (jiggle)
    private double _wheelVel = 2.2;               // rad/s, boosted per chunk
    private double _wheelAngle;
    private int _heldMb, _targetMb;
    private bool _popping;
    private double _popT;

    public BalloonWindow()
    {
        Title = "Memory Balloon";
        Width = W; Height = H;
        ResizeMode = ResizeMode.CanMinimize;
        Background = new SolidColorBrush(Color.FromRgb(0x04, 0x08, 0x06));

        var canvas = new Canvas();
        Content = canvas;

        // HUD
        _label.Text = "MEMORY LIFT";
        _label.Foreground = new SolidColorBrush(Color.FromRgb(0x69, 0xf0, 0xae));
        _label.FontFamily = new FontFamily("Consolas");
        _label.FontSize = 12; _label.FontWeight = FontWeights.Bold;
        Canvas.SetLeft(_label, 14); Canvas.SetTop(_label, 10);
        canvas.Children.Add(_label);
        _mb.Foreground = new SolidColorBrush(Color.FromRgb(0x00, 0xe6, 0x76));
        _mb.FontFamily = new FontFamily("Consolas");
        _mb.FontSize = 16;
        Canvas.SetLeft(_mb, 14); Canvas.SetTop(_mb, 28);
        canvas.Children.Add(_mb);

        // gauge bar under the counter
        var barBg = new System.Windows.Shapes.Rectangle
        {
            Width = W - 28, Height = 6, RadiusX = 3, RadiusY = 3,
            Fill = new SolidColorBrush(Color.FromRgb(0x1d, 0x2b, 0x1d)),
        };
        Canvas.SetLeft(barBg, 14); Canvas.SetTop(barBg, 54);
        canvas.Children.Add(barBg);
        _barFill.Height = 6; _barFill.RadiusX = 3; _barFill.RadiusY = 3;
        _barFill.Fill = new SolidColorBrush(Color.FromRgb(0x00, 0xe6, 0x76));
        Canvas.SetLeft(_barFill, 14); Canvas.SetTop(_barFill, 54);
        canvas.Children.Add(_barFill);

        // pop shockwave rings (hidden until Pop)
        foreach (var r in new[] { _ring1, _ring2 })
        {
            r.Fill = Brushes.Transparent;
            r.Stroke = new SolidColorBrush(Color.FromRgb(0x69, 0xf0, 0xae));
            r.StrokeThickness = 2;
            r.Visibility = Visibility.Hidden;
            canvas.Children.Add(r);
        }

        // balloon body + gloss highlight + knot
        _balloon.Fill = new RadialGradientBrush(
            Color.FromRgb(0x4a, 0xf0, 0x9a), Color.FromRgb(0x0a, 0x8a, 0x44))
        { RadiusX = 0.7, RadiusY = 0.7 };
        _balloon.Stroke = new SolidColorBrush(Color.FromRgb(0x02, 0x3a, 0x1c));
        _balloon.StrokeThickness = 1.5;
        canvas.Children.Add(_balloon);
        _shine.Fill = new SolidColorBrush(Color.FromArgb(0x60, 0xff, 0xff, 0xff));
        canvas.Children.Add(_shine);
        _knot.Fill = new SolidColorBrush(Color.FromRgb(0x0a, 0x8a, 0x44));
        canvas.Children.Add(_knot);

        // hose down to the pump — thick enough to read as a hose
        _string.Stroke = new SolidColorBrush(Color.FromRgb(0x6f, 0x8f, 0x76));
        _string.StrokeThickness = 4.5;
        _string.StrokeLineJoin = PenLineJoin.Round;
        _string.StrokeStartLineCap = PenLineCap.Round;
        _string.StrokeEndLineCap = PenLineCap.Round;
        canvas.Children.Add(_string);

        // steam-cylinder pump: horizontal brass cylinder, flywheel with
        // spokes, connecting rod driving a piston rod into the cylinder
        var iron = new SolidColorBrush(Color.FromRgb(0x2a, 0x34, 0x2a));
        var brass = new SolidColorBrush(Color.FromRgb(0xa8, 0x8a, 0x3a));
        var steel = new SolidColorBrush(Color.FromRgb(0x8f, 0x9f, 0x8f));
        _cyl.Width = 95; _cyl.Height = 30; _cyl.RadiusX = 6;
        _cyl.Fill = iron; _cyl.Stroke = brass; _cyl.StrokeThickness = 2;
        Canvas.SetLeft(_cyl, 215); Canvas.SetTop(_cyl, 418);
        canvas.Children.Add(_cyl);
        // piston sliding inside the bore (drawn over the cylinder shell)
        _piston.Width = 14; _piston.Height = 22;
        _piston.Fill = new SolidColorBrush(Color.FromRgb(0xa8, 0x8a, 0x3a));
        _piston.Stroke = new SolidColorBrush(Color.FromRgb(0x3a, 0x2e, 0x10));
        canvas.Children.Add(_piston);
        _wheel.Width = _wheel.Height = 36;
        _wheel.Fill = Brushes.Transparent;
        _wheel.Stroke = steel; _wheel.StrokeThickness = 3;
        Canvas.SetLeft(_wheel, 142); Canvas.SetTop(_wheel, 415);
        canvas.Children.Add(_wheel);
        _hub.Width = _hub.Height = 8; _hub.Fill = steel;
        Canvas.SetLeft(_hub, 156); Canvas.SetTop(_hub, 429);
        canvas.Children.Add(_hub);
        foreach (var s in new[] { _spoke1, _spoke2 })
        {
            s.Stroke = steel; s.StrokeThickness = 2;
            canvas.Children.Add(s);
        }
        _conRod.Stroke = brass; _conRod.StrokeThickness = 3;
        canvas.Children.Add(_conRod);
        _pin.Width = _pin.Height = 6; _pin.Fill = brass;
        canvas.Children.Add(_pin);
        _rod.Height = 7;
        _rod.Fill = steel;
        canvas.Children.Add(_rod);

        TimeSpan last = TimeSpan.Zero;
        double t = 0;
        EventHandler onRender = (_, args) =>
        {
            var e = (RenderingEventArgs)args;
            double dt = last == TimeSpan.Zero ? 0.016
                : Math.Min((e.RenderingTime - last).TotalSeconds, 0.05);
            last = e.RenderingTime;
            t += dt;
            _kick = Math.Max(0, _kick - dt * 2);
            // flywheel spins continuously; each chunk boosts it, then it
            // decays back to idle speed — smooth steam-engine motion
            _wheelVel += (2.2 - _wheelVel) * Math.Min(1, dt * 1.2);
            _wheelAngle += _wheelVel * dt;
            // fill eases toward target so growth is smooth between chunks
            _fill += (_targetFill - _fill) * Math.Min(1, dt * 4);
            Draw(t);
        };
        CompositionTarget.Rendering += onRender;
        Closed += (_, _) => CompositionTarget.Rendering -= onRender;
    }

    /// <summary>Call on the UI thread after each chunk is allocated.</summary>
    public void Report(int heldMb, int targetMb)
    {
        _heldMb = heldMb; _targetMb = targetMb;
        _targetFill = targetMb <= 0 ? 0 : Math.Min(1, heldMb / (double)targetMb);
        _wheelVel += 7;                             // stroke surge
        _kick = 1;
    }

    /// <summary>Pop the balloon — call on the UI thread when memory drops.</summary>
    public void Pop()
    {
        if (_popping) return;
        _popping = true;
        _ring1.Visibility = _ring2.Visibility = Visibility.Visible;
    }

    private void Draw(double t)
    {
        // eased size: balloon radius grows with held bytes
        double rx = 26 + _fill * 96, ry = rx * 1.18;
        double wobble = Math.Sin(t * 1.7) * 3 + _kick * -6;
        double bob = Math.Sin(t * 0.9) * 5 - _kick * 8;
        double cy = KnotY - ry + bob;

        if (_popping)
        {
            _popT += 0.05;
            if (_popT < 1)
            {
                double s = 1 + _popT * 0.45;
                _balloon.Width = rx * 2 * s; _balloon.Height = ry * 2 * s;
                Canvas.SetLeft(_balloon, Cx - rx * s + wobble * 0.5);
                Canvas.SetTop(_balloon, cy - ry * s);
                _balloon.Opacity = 1 - _popT;
                foreach (var (r, lag) in new[] { (_ring1, 0.0), (_ring2, 0.25) })
                {
                    double p = Math.Max(0, _popT - lag);
                    double rr = rx * (0.6 + p * 2.2);
                    r.Width = r.Height = rr * 2;
                    Canvas.SetLeft(r, Cx - rr); Canvas.SetTop(r, cy - rr);
                    r.Opacity = Math.Max(0, 0.8 - p);
                }
            }
            else
            {
                _balloon.Visibility = _shine.Visibility =
                    _knot.Visibility = _ring1.Visibility =
                    _ring2.Visibility = Visibility.Hidden;
            }
        }
        else if (_balloon.Visibility == Visibility.Visible || _fill > 0)
        {
            _balloon.Visibility = _shine.Visibility =
                _knot.Visibility = Visibility.Visible;
            _balloon.Width = rx * 2; _balloon.Height = ry * 2;
            Canvas.SetLeft(_balloon, Cx - rx + wobble);
            Canvas.SetTop(_balloon, cy - ry);
            _shine.Width = rx * 0.5; _shine.Height = ry * 0.4;
            Canvas.SetLeft(_shine, Cx - rx * 0.55 + wobble);
            Canvas.SetTop(_shine, cy - ry * 0.75);
            _knot.Points = new PointCollection
            {
                new Point(Cx - 5 + wobble, cy + ry - 2),
                new Point(Cx + 5 + wobble, cy + ry - 2),
                new Point(Cx + wobble * 0.6, cy + ry + 8),
            };
        }

        // wavy string knot → pump mouth
        _string.Points = new PointCollection
        {
            new Point(Cx + wobble * 0.6, cy + ry + 8),
            new Point(Cx - 6 + Math.Sin(t * 2.2) * 5, KnotY + 24),
            new Point(Cx + 4 + Math.Sin(t * 2.7 + 1) * 5, KnotY + 52),
            new Point(262, 418),                    // into the cylinder top
        };

        // flywheel: spokes rotate; crank pin drives the connecting rod →
        // crosshead → piston rod → piston sliding in the bore. Crosshead
        // stays left of the cylinder mouth (x=215); piston maps the same
        // travel inside the bore (218..252).
        const double wcx = 160, wcy = 433, crankR = 15, rodLen = 30;
        double pinX = wcx + crankR * Math.Cos(_wheelAngle);
        double pinY = wcy + crankR * Math.Sin(_wheelAngle);
        double crossX = pinX + Math.Sqrt(
            Math.Max(0, rodLen * rodLen - (pinY - wcy) * (pinY - wcy)));
        double pistonX = 218 + (crossX - 171);

        _spoke1.X1 = wcx - Math.Cos(_wheelAngle) * 13;
        _spoke1.Y1 = wcy - Math.Sin(_wheelAngle) * 13;
        _spoke1.X2 = wcx + Math.Cos(_wheelAngle) * 13;
        _spoke1.Y2 = wcy + Math.Sin(_wheelAngle) * 13;
        _spoke2.X1 = wcx - Math.Cos(_wheelAngle + Math.PI / 2) * 13;
        _spoke2.Y1 = wcy - Math.Sin(_wheelAngle + Math.PI / 2) * 13;
        _spoke2.X2 = wcx + Math.Cos(_wheelAngle + Math.PI / 2) * 13;
        _spoke2.Y2 = wcy + Math.Sin(_wheelAngle + Math.PI / 2) * 13;

        Canvas.SetLeft(_pin, pinX - 3); Canvas.SetTop(_pin, pinY - 3);
        _conRod.X1 = pinX; _conRod.Y1 = pinY;
        _conRod.X2 = crossX; _conRod.Y2 = wcy;
        _rod.Width = Math.Max(0, pistonX - crossX);
        Canvas.SetLeft(_rod, crossX); Canvas.SetTop(_rod, wcy - 3.5);
        Canvas.SetLeft(_piston, pistonX); Canvas.SetTop(_piston, wcy - 11);

        _mb.Text = $"{_heldMb:N0} / {_targetMb:N0} MB";
        _barFill.Width = (W - 28) * _fill;
    }
}
