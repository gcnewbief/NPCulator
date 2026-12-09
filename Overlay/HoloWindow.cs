using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using FontFamily = System.Windows.Media.FontFamily;
using Point = System.Windows.Point;
using SolidColorBrush = System.Windows.Media.SolidColorBrush;

namespace NPCulator.Overlay;

/// <summary>
/// Sci-fi "AI core" hologram — Viewport3D renders a tessellated emissive
/// sphere with two orbiting ring tori and a starfield while the camera
/// orbits. Real D3D path, per-pixel lighting, ~60 fps — a genuine GPU
/// workout in a small window. HUD text overlays the viewport for flavor.
/// </summary>
public sealed class HoloWindow : Window
{
    private const int W = 720, H = 460, Side = 190;

    private readonly Viewport3D _vp = new();
    private readonly ModelVisual3D _spin = new();       // rotating core group
    private readonly ModelVisual3D _ring1 = new();
    private readonly ModelVisual3D _ring2 = new();
    private readonly ModelVisual3D _wave = new();       // spectral wave band
    private readonly AxisAngleRotation3D _spinRot, _ring1Rot, _ring2Rot;
    private readonly PerspectiveCamera _cam;
    private readonly TextBlock _hud = new();
    private readonly TextBlock _tLat = new();
    private readonly TextBlock _tLon = new();
    private readonly TextBlock _tRot = new();
    private readonly TextBlock _tOrb = new();
    private readonly TextBlock _tVel = new();
    private readonly TextBlock _tAlt = new();
    private readonly TextBlock _tSync = new();
    private readonly SolidColorBrush _waveBrush =
        new(Color.FromRgb(0xff, 0x20, 0x20));
    private readonly Random _rng;
    private double _angle, _camOrbit, _pulse;
    private double _waveLon, _waveLat = -35, _waveDir = 1;
    private int _orbits;

    public HoloWindow(int seed)
    {
        _rng = new Random(seed);
        Title = "HoloSim — AI core";
        Width = W + Side; Height = H;
        ResizeMode = ResizeMode.CanMinimize;
        Background = new SolidColorBrush(Color.FromRgb(0x02, 0x05, 0x0c));

        _cam = new PerspectiveCamera(new Point3D(0, 0, 9),
            new Vector3D(0, 0, -1), new Vector3D(0, 1, 0), 55);

        // green emissive sphere — the "core", with a procedural texture so
        // the rotation reads as a planet with surface detail
        var texBrush = new ImageBrush(CoreTexture(_rng));
        var sphereMat = new MaterialGroup();
        sphereMat.Children.Add(new DiffuseMaterial(texBrush));
        sphereMat.Children.Add(new EmissiveMaterial(
            new SolidColorBrush(Color.FromArgb(0x2e, 0x20, 0x48, 0x90))));
        sphereMat.Children.Add(new SpecularMaterial(Brushes.White, 40));
        _spin.Content = new GeometryModel3D(Sphere(2.0, 48, 32), sphereMat);
        // rotations driven by DoubleAnimation (compositor-clock, jitter-free)
        // — each body gets its own period/direction
        _spinRot = new AxisAngleRotation3D(new Vector3D(0.2, 1, 0.1), 0);
        _spin.Transform = new RotateTransform3D(_spinRot);
        _ring1Rot = new AxisAngleRotation3D(new Vector3D(1, 0.35, 0), 0);
        _ring1.Transform = new RotateTransform3D(_ring1Rot);
        _ring2Rot = new AxisAngleRotation3D(new Vector3D(0.3, 0, 1), 0);
        _ring2.Transform = new RotateTransform3D(_ring2Rot);

        // two tilted ring tori — icy debris color to match the planet
        var ringMat = new MaterialGroup();
        ringMat.Children.Add(new DiffuseMaterial(
            new SolidColorBrush(Color.FromRgb(0x8a, 0xa4, 0xc8))));
        ringMat.Children.Add(new EmissiveMaterial(
            new SolidColorBrush(Color.FromArgb(0x30, 0x9a, 0xc0, 0xe0))));
        _ring1.Content = new GeometryModel3D(Torus(3.1, 0.09, 72, 8), ringMat);
        _ring2.Content = new GeometryModel3D(Torus(3.8, 0.06, 72, 8), ringMat);

        // spectral wave band — a partial torus riding the sphere surface;
        // travels around the planet and cycles hue as it goes
        var waveMat = new MaterialGroup();
        waveMat.Children.Add(new DiffuseMaterial(_waveBrush));
        waveMat.Children.Add(new EmissiveMaterial(_waveBrush));
        _wave.Content = new GeometryModel3D(
            WaveFront(2.02, 0.30, 0.55, 1.6, 56, 16), waveMat)
        { BackMaterial = waveMat };

        var scene = new Model3DGroup();
        scene.Children.Add(new AmbientLight(Color.FromRgb(0x14, 0x1e, 0x30)));
        scene.Children.Add(new DirectionalLight(
            Color.FromRgb(0xe8, 0xf0, 0xff), new Vector3D(-1, -2, -3)));
        scene.Children.Add(new DirectionalLight(
            Color.FromRgb(0x20, 0x30, 0x55), new Vector3D(2, 1, 3)));
        // starfield: dim tiny cubes scattered on a shell
        var starMat = new DiffuseMaterial(
            new SolidColorBrush(Color.FromRgb(0x88, 0x99, 0xbb)));
        for (int i = 0; i < 140; i++)
        {
            double th = _rng.NextDouble() * Math.PI * 2;
            double ph = Math.Acos(_rng.NextDouble() * 2 - 1);
            double r = 22 + _rng.NextDouble() * 14;
            var star = new GeometryModel3D(Cube(0.07 + _rng.NextDouble() * 0.1), starMat);
            star.Transform = new TranslateTransform3D(
                r * Math.Sin(ph) * Math.Cos(th),
                r * Math.Sin(ph) * Math.Sin(th),
                r * Math.Cos(ph));
            scene.Children.Add(star);
        }
        var world = new ModelVisual3D { Content = scene };
        _vp.Children.Add(world);
        _vp.Children.Add(_spin);
        _vp.Children.Add(_ring1);
        _vp.Children.Add(_ring2);
        _vp.Children.Add(_wave);
        _vp.Camera = _cam;

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Side) });
        grid.Children.Add(_vp);
        // HUD chrome — plain overlay text, no 3D cost
        _hud.Foreground = new SolidColorBrush(Color.FromRgb(0x40, 0xc8, 0xff));
        _hud.FontFamily = new FontFamily("Consolas");
        _hud.FontSize = 13;
        _hud.Margin = new Thickness(14, 10, 0, 0);
        _hud.HorizontalAlignment = System.Windows.HorizontalAlignment.Left;
        _hud.VerticalAlignment = VerticalAlignment.Top;
        grid.Children.Add(_hud);
        var scan = new System.Windows.Shapes.Rectangle
        {
            Height = 1.5,
            Fill = new SolidColorBrush(Color.FromArgb(0x30, 0x40, 0xc8, 0xff)),
            HorizontalAlignment = System.Windows.HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Top,
            RenderTransform = new TranslateTransform(),
        };
        grid.Children.Add(scan);
        grid.Children.Add(SidePanel());
        Content = grid;

        // CompositionTarget.Rendering fires once per render frame, synced to
        // vsync — much smoother than a DispatcherTimer (which jitters).
        // All motion is delta-time based so speed is frame-rate independent.
        TimeSpan last = TimeSpan.Zero;
        double t = 0;
        EventHandler onRender = (_, args) =>
        {
            var e = (RenderingEventArgs)args;
            double dt = last == TimeSpan.Zero ? 0.016
                : Math.Min((e.RenderingTime - last).TotalSeconds, 0.05);
            last = e.RenderingTime;
            t += dt;
            _angle += 42 * dt; _camOrbit += 15 * dt; _pulse = Math.Sin(t * 3);

            // wave band: travels around the sphere (longitude) while its
            // latitude drifts pole-to-pole; hue sweeps the spectrum
            _waveLon += 108 * dt;
            _waveLat += 13 * dt * _waveDir;
            if (_waveLat > 55 || _waveLat < -55) _waveDir *= -1;
            if (_waveLon >= 360) { _waveLon -= 360; _orbits++; }
            _wave.Transform = new Transform3DGroup
            {
                Children =
                {
                    new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(0, 0, 1), _waveLat)),
                    new RotateTransform3D(new AxisAngleRotation3D(new Vector3D(0, 1, 0), _waveLon)),
                }
            };
            _waveBrush.Color = Hsv((_waveLon * 2 + _angle) % 360, 0.9, 1.0);

            _tLat.Text = $"{_waveLat:+00.0;-00.0}°";
            _tLon.Text = $"{_waveLon:000.0}°";
            _tRot.Text = $"{_angle % 360:000.0}°";
            _tOrb.Text = $"{_orbits} ({(t / 6):0} rev)";
            _tVel.Text = $"{(0.73 + Math.Sin(t * 1.3) * 0.06):0.00} rad/s";
            _tAlt.Text = $"{(2120 + Math.Sin(t * 0.7) * 40):0} km";
            _tSync.Text = $"{(97 + Math.Sin(t * 0.9) * 2.4):0.0}%";
            double cr = 9 + Math.Sin(t * 0.4) * 1.2;
            _cam.Position = new Point3D(
                Math.Sin(_camOrbit * 0.02 * 60) * cr * 0.35, Math.Sin(t * 0.23) * 1.6, cr);
            _cam.LookDirection = new Vector3D(-_cam.Position.X, -_cam.Position.Y, -_cam.Position.Z);
            ((TranslateTransform)scan.RenderTransform).Y = (t * 90) % H;
            _hud.Text = $"AI CORE // SIM {(_angle * 10 % 99999):00000}\n" +
                        $"render {W}×{H}  core {(_pulse * 50 + 50):00}%";
        };
        CompositionTarget.Rendering += onRender;
        Closed += (_, _) => CompositionTarget.Rendering -= onRender;

        // continuous spins on the compositor clock — each body gets a random
        // seeded period (5-17 s) and direction, so motion never depends on
        // frame rate and each window's spin differs
        BeginSpin(_spinRot, 0, 360, 9 + _rng.NextDouble() * 8);
        BeginSpin(_ring1Rot, 0, _rng.Next(2) == 0 ? 360 : -360,
            5 + _rng.NextDouble() * 10);
        BeginSpin(_ring2Rot, 0, _rng.Next(2) == 0 ? 360 : -360,
            5 + _rng.NextDouble() * 10);
    }

    private static void BeginSpin(AxisAngleRotation3D rot, double from, double to, double secs) =>
        rot.BeginAnimation(AxisAngleRotation3D.AngleProperty,
            new System.Windows.Media.Animation.DoubleAnimation(from, to,
                new Duration(TimeSpan.FromSeconds(secs)))
            { RepeatBehavior = System.Windows.Media.Animation.RepeatBehavior.Forever });

    /// <summary>Procedural planet texture: deep-blue oceans, value-noise
    /// continents (grass → desert → rock by latitude and a second octave),
    /// ice caps at the poles and sparse cloud streaks. Seeded — same seed
    /// paints the same world.</summary>
    private static BitmapSource CoreTexture(Random rng)
    {
        const int w = 512, h = 256;
        var land = Noise(rng, 10, 6);      // continents
        var detail = Noise(rng, 24, 12);   // biome variation
        var cloud = Noise(rng, 20, 10);    // cloud bands
        var px = new byte[w * h * 4];      // BGRA
        for (int y = 0; y < h; y++)
        {
            double v = y / (double)h;
            double lat = Math.Abs(v - 0.5) * 2;          // 0 eq … 1 poles
            for (int x = 0; x < w; x++)
            {
                double u = x / (double)w;
                double c = Sample(land, u, v) * 0.72 + Sample(detail, u, v) * 0.28;
                double polar = Math.Pow(lat, 7);          // sharp ice caps
                int r, g, b;
                if (polar > 0.35)                         // ice
                { r = 225; g = 235; b = 245; }
                else if (c > 0.56)                        // land
                {
                    double d = Sample(detail, u * 3 % 1, v * 2 % 1);
                    if (lat < 0.35 && d > 0.55)           // desert belt
                    { r = 178; g = 148; b = 92; }
                    else if (d > 0.62)                    // rock/highland
                    { r = 118; g = 104; b = 84; }
                    else                                  // grass/forest
                    { r = 52 + (int)(d * 30); g = 118 + (int)(d * 40); b = 58; }
                }
                else                                      // ocean, lighter near coasts
                {
                    double depth = (0.56 - c) / 0.56;
                    r = 14 + (int)(depth * 8); g = 52 + (int)((1 - depth) * 55);
                    b = 122 + (int)((1 - depth) * 60);
                }
                if (Sample(cloud, u, v * 1.6 % 1) > 0.72) // thin cloud veil
                { r = Math.Min(r + 90, 255); g = Math.Min(g + 95, 255); b = Math.Min(b + 100, 255); }
                int i = (y * w + x) * 4;
                px[i] = (byte)b; px[i + 1] = (byte)g;
                px[i + 2] = (byte)r; px[i + 3] = 255;
            }
        }
        var bmp = new WriteableBitmap(w, h, 96, 96, PixelFormats.Bgra32, null);
        bmp.WritePixels(new Int32Rect(0, 0, w, h), px, w * 4, 0);
        bmp.Freeze();
        return bmp;
    }

    private static double[,] Noise(Random rng, int gw, int gh)
    {
        var g = new double[gw, gh];
        for (int y = 0; y < gh; y++)
            for (int x = 0; x < gw; x++) g[x, y] = rng.NextDouble();
        return g;
    }

    /// <summary>Smooth-interpolated value-noise sample; u wraps (texture
    /// seam), v clamps at the poles.</summary>
    private static double Sample(double[,] g, double u, double v)
    {
        int gw = g.GetLength(0), gh = g.GetLength(1);
        double fx = u * gw, fy = Math.Min(v * gh, gh - 0.001);
        int x0 = ((int)fx % gw + gw) % gw, x1 = (x0 + 1) % gw;
        int y0 = (int)fy, y1 = Math.Min(y0 + 1, gh - 1);
        double tx = fx - Math.Floor(fx), ty = fy - y0;
        tx = tx * tx * (3 - 2 * tx); ty = ty * ty * (3 - 2 * ty);
        double a = g[x0, y0] + (g[x1, y0] - g[x0, y0]) * tx;
        double b = g[x0, y1] + (g[x1, y1] - g[x0, y1]) * tx;
        return a + (b - a) * ty;
    }

    /// <summary>Right-hand telemetry column — fake live readouts that update
    /// with the sim (wave lat/lon, rotation, orbits, velocity, altitude).</summary>
    private Grid SidePanel()
    {
        var panel = new Grid();
        Grid.SetColumn(panel, 1);
        panel.Background = new SolidColorBrush(Color.FromRgb(0x05, 0x0a, 0x14));

        var border = new System.Windows.Shapes.Rectangle
        {
            Width = 1,
            Fill = new SolidColorBrush(Color.FromRgb(0x1a, 0x2a, 0x40)),
            HorizontalAlignment = System.Windows.HorizontalAlignment.Left,
        };
        panel.Children.Add(border);

        var stack = new StackPanel { Margin = new Thickness(14, 12, 10, 0) };
        var head = new TextBlock
        {
            Text = "TELEMETRY",
            Foreground = new SolidColorBrush(Color.FromRgb(0x6a, 0xd0, 0xf0)),
            FontFamily = new FontFamily("Consolas"), FontSize = 12,
            FontWeight = FontWeights.Bold, Margin = new Thickness(0, 0, 0, 10),
        };
        stack.Children.Add(head);

        (string label, TextBlock val)[] rows =
        {
            ("WAVE LAT", _tLat), ("WAVE LON", _tLon),
            ("CORE ROT", _tRot), ("ORBITS", _tOrb),
            ("ANG VEL", _tVel), ("WAVE ALT", _tAlt), ("SYNC", _tSync),
        };
        foreach (var (label, val) in rows)
        {
            stack.Children.Add(new TextBlock
            {
                Text = label,
                Foreground = new SolidColorBrush(Color.FromRgb(0x6f, 0x88, 0xa8)),
                FontFamily = new FontFamily("Consolas"), FontSize = 10,
            });
            val.Foreground = new SolidColorBrush(Color.FromRgb(0x40, 0xc8, 0xff));
            val.FontFamily = new FontFamily("Consolas");
            val.FontSize = 14;
            val.Margin = new Thickness(0, 0, 0, 8);
            stack.Children.Add(val);
        }
        panel.Children.Add(stack);
        return panel;
    }

    /// <summary>Breaking-wave sheet — an arc front spanning arcRad of the
    /// planet's circumference. The cross-section rises off the surface and
    /// curls forward over itself (~240° hook), reading as a cresting wave
    /// rolling around the sphere, not a tube. The arc lies in the XZ plane;
    /// tilt+spin transforms make it travel the planet and drift latitude.</summary>
    private static MeshGeometry3D WaveFront(double r0, double curl, double lean,
        double arcRad, int seg, int steps)
    {
        var m = new MeshGeometry3D();
        for (int i = 0; i <= seg; i++)
        {
            double u = arcRad * (i / (double)seg - 0.5);          // centred on u=0
            var radial = new Vector3D(Math.Cos(u), 0, Math.Sin(u));
            var travel = new Vector3D(-Math.Sin(u), 0, Math.Cos(u));
            for (int j = 0; j <= steps; j++)
            {
                double s = j / (double)steps;
                double phi = s * 4.2;                             // ~240° hook
                double rho = curl * (1 - 0.35 * s);
                double fwd = Math.Sin(phi) * rho + lean * s * s;  // curl + lean
                double up = (1 - Math.Cos(phi)) * rho + s * 0.22; // rise off surface
                var p = radial * (r0 + 0.02 + up) + travel * fwd;
                m.Positions.Add(new Point3D(p.X, p.Y, p.Z));
                m.Normals.Add(radial);
            }
        }
        for (int i = 0; i < seg; i++)
            for (int j = 0; j < steps; j++)
            {
                int a = i * (steps + 1) + j, b = a + steps + 1;
                m.TriangleIndices.Add(a); m.TriangleIndices.Add(b); m.TriangleIndices.Add(a + 1);
                m.TriangleIndices.Add(a + 1); m.TriangleIndices.Add(b); m.TriangleIndices.Add(b + 1);
            }
        return m;
    }

    /// <summary>HSV→RGB for the spectral wave (h 0-360, s/v 0-1).</summary>
    private static Color Hsv(double h, double s, double v)
    {
        double c = v * s, x = c * (1 - Math.Abs(h / 60 % 2 - 1)), m = v - c;
        var (r, g, b) = h switch
        {
            < 60 => (c, x, 0.0), < 120 => (x, c, 0.0), < 180 => (0.0, c, x),
            < 240 => (0.0, x, c), < 300 => (x, 0.0, c), _ => (c, 0.0, x),
        };
        return Color.FromRgb((byte)((r + m) * 255), (byte)((g + m) * 255), (byte)((b + m) * 255));
    }

    private static MeshGeometry3D Sphere(double r, int seg, int rings)
    {
        var m = new MeshGeometry3D();
        for (int y = 0; y <= rings; y++)
        {
            double ph = Math.PI * y / rings;
            for (int x = 0; x <= seg; x++)
            {
                double th = 2 * Math.PI * x / seg;
                var p = new Point3D(r * Math.Sin(ph) * Math.Cos(th),
                                    r * Math.Cos(ph),
                                    r * Math.Sin(ph) * Math.Sin(th));
                m.Positions.Add(p);
                m.Normals.Add(new Vector3D(p.X / r, p.Y / r, p.Z / r));
                m.TextureCoordinates.Add(new Point(x / (double)seg, y / (double)rings));
            }
        }
        for (int y = 0; y < rings; y++)
            for (int x = 0; x < seg; x++)
            {
                int a = y * (seg + 1) + x, b = a + seg + 1;
                m.TriangleIndices.Add(a); m.TriangleIndices.Add(b); m.TriangleIndices.Add(a + 1);
                m.TriangleIndices.Add(a + 1); m.TriangleIndices.Add(b); m.TriangleIndices.Add(b + 1);
            }
        return m;
    }

    private static MeshGeometry3D Torus(double R, double r, int seg, int tube)
    {
        var m = new MeshGeometry3D();
        for (int i = 0; i <= seg; i++)
        {
            double u = 2 * Math.PI * i / seg;
            for (int j = 0; j <= tube; j++)
            {
                double v = 2 * Math.PI * j / tube;
                m.Positions.Add(new Point3D(
                    (R + r * Math.Cos(v)) * Math.Cos(u),
                    r * Math.Sin(v),
                    (R + r * Math.Cos(v)) * Math.Sin(u)));
                m.Normals.Add(new Vector3D(
                    Math.Cos(v) * Math.Cos(u), Math.Sin(v), Math.Cos(v) * Math.Sin(u)));
            }
        }
        for (int i = 0; i < seg; i++)
            for (int j = 0; j < tube; j++)
            {
                int a = i * (tube + 1) + j, b = a + tube + 1;
                m.TriangleIndices.Add(a); m.TriangleIndices.Add(b); m.TriangleIndices.Add(a + 1);
                m.TriangleIndices.Add(a + 1); m.TriangleIndices.Add(b); m.TriangleIndices.Add(b + 1);
            }
        return m;
    }

    private static MeshGeometry3D Cube(double s)
    {
        var m = new MeshGeometry3D();
        double h = s / 2;
        foreach (var (x, y, z) in new[]
        { (-h,-h,-h),(h,-h,-h),(h,h,-h),(-h,h,-h),(-h,-h,h),(h,-h,h),(h,h,h),(-h,h,h) })
            m.Positions.Add(new Point3D(x, y, z));
        int[] idx = {0,2,1,0,3,2, 4,5,6,4,6,7, 0,1,5,0,5,4,
                     2,3,7,2,7,6, 0,4,7,0,7,3, 1,2,6,1,6,5};
        foreach (var i in idx) m.TriangleIndices.Add(i);
        return m;
    }
}
