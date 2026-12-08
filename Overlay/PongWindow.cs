using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using FontFamily = System.Windows.Media.FontFamily;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using Rectangle = System.Windows.Shapes.Rectangle;
using SolidColorBrush = System.Windows.Media.SolidColorBrush;

namespace NPCulator.Overlay;

/// <summary>
/// Self-contained Pong — the NPC's mini-game. Left paddle is driven by real
/// arrow-key input (NPC SendInput or a human who grabs the keyboard), right
/// paddle is CPU AI with capped speed + aim noise so rallies look played,
/// not scripted. BallY/PaddleY exposed for the activity's aim logic.
/// </summary>
public sealed class PongWindow : Window
{
    private const int W = 640, H = 400, PadW = 12, PadH = 72, Ball = 12;

    private readonly Canvas _cv = new() { Width = W, Height = H };
    private readonly Rectangle _padL = new() { Width = PadW, Height = PadH };
    private readonly Rectangle _padR = new() { Width = PadW, Height = PadH };
    private readonly Ellipse _ball = new() { Width = Ball, Height = Ball };
    private readonly TextBlock _score = new();
    private readonly Random _rng;

    private double _py = H / 2.0, _cy = H / 2.0;         // paddle Y (top edge)
    private double _lVel;                              // NPC paddle momentum (decays)
    private double _bx, _by, _vx, _vy;                 // ball
    private int _npcScore, _cpuScore;

    public double BallY => _by + Ball / 2.0;
    public double PaddleY => _py + PadH / 2.0;
    public double BallVX => _vx;

    public PongWindow(int seed)
    {
        _rng = new Random(seed);
        Title = "Pong";
        Width = W + 16; Height = H + 39;
        ResizeMode = ResizeMode.NoResize;
        Background = new SolidColorBrush(Color.FromRgb(0x08, 0x0c, 0x08));
        Content = _cv;

        Brush green = new SolidColorBrush(Color.FromRgb(0x00, 0xe6, 0x76));
        Brush teal = new SolidColorBrush(Color.FromRgb(0x69, 0xf0, 0xae));
        _padL.Fill = green; _padR.Fill = teal; _ball.Fill = Brushes.White;
        Canvas.SetLeft(_padL, 18); Canvas.SetLeft(_padR, W - 18 - PadW);
        _score.Foreground = green;
        _score.FontFamily = new FontFamily("Consolas");
        _score.FontSize = 22;
        Canvas.SetLeft(_score, W / 2.0 - 40); Canvas.SetTop(_score, 8);

        for (int y = 0; y < H; y += 24)               // centre dashes
        {
            var d = new Rectangle { Width = 3, Height = 12, Fill = new SolidColorBrush(Color.FromRgb(0x1d, 0x2b, 0x1d)) };
            Canvas.SetLeft(d, W / 2.0 - 1.5); Canvas.SetTop(d, y);
            _cv.Children.Add(d);
        }
        _cv.Children.Add(_padL); _cv.Children.Add(_padR);
        _cv.Children.Add(_ball); _cv.Children.Add(_score);

        Serve(1);
        var tick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        tick.Tick += (_, _) => Step();
        tick.Start();
    }

    /// <summary>Arrow-key impulse — each key event kicks the paddle's
    /// momentum rather than teleporting it, so motion glides like a human
    /// flicking keys instead of jumping in steps.</summary>
    public void Nudge(int dir) => _lVel = Math.Clamp(_lVel + dir * 6.5, -11, 11);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Up) Nudge(-1);
        else if (e.Key == Key.Down) Nudge(1);
        else return;
        e.Handled = true;
    }

    private void Serve(int dir)
    {
        _bx = W / 2.0 - Ball / 2; _by = H / 2.0 - Ball / 2;
        _vx = 4.2 * dir;
        _vy = (_rng.NextDouble() * 3.2 + 1) * (_rng.Next(2) == 0 ? -1 : 1);
    }

    private void Step()
    {
        // CPU paddle: track ball with capped speed + lazy aim error
        double aim = _by + Ball / 2.0 - PadH / 2.0
                   + Math.Sin(_bx / 40.0) * 18;
        double want = Math.Clamp(aim - _cy, -3.6, 3.6);
        _cy = Math.Clamp(_cy + want, 0, H - PadH);

        // NPC paddle: momentum from key impulses, friction-decayed
        _lVel *= 0.90;
        if (Math.Abs(_lVel) < 0.15) _lVel = 0;
        _py = Math.Clamp(_py + _lVel, 0, H - PadH);

        _bx += _vx; _by += _vy;
        if (_by <= 0) { _by = 0; _vy = -_vy; }
        if (_by >= H - Ball) { _by = H - Ball; _vy = -_vy; }

        // paddle bounces
        if (_vx < 0 && _bx <= 18 + PadW && _bx >= 18 - _vx
            && _by + Ball >= _py && _by <= _py + PadH)
        {
            _vx = Math.Min(-_vx * 1.04, 9);
            _vy = ((_by + Ball / 2) - (_py + PadH / 2)) / (PadH / 2.0) * 6;
        }
        if (_vx > 0 && _bx + Ball >= W - 18 - PadW && _bx + Ball <= W - 18 - PadW + _vx
            && _by + Ball >= _cy && _by <= _cy + PadH)
        {
            _vx = Math.Max(-_vx * 1.04, -9);
            _vy = ((_by + Ball / 2) - (_cy + PadH / 2)) / (PadH / 2.0) * 6;
        }

        if (_bx < -Ball) { _cpuScore++; Serve(1); }
        else if (_bx > W + Ball) { _npcScore++; Serve(-1); }
        _score.Text = $"{_npcScore} : {_cpuScore}";

        Canvas.SetTop(_padL, _py); Canvas.SetTop(_padR, _cy);
        Canvas.SetLeft(_ball, _bx); Canvas.SetTop(_ball, _by);
    }
}
