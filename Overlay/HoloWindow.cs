using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using System.Windows.Threading;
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
    private const int W = 720, H = 460;

    private readonly Viewport3D _vp = new();
    private readonly ModelVisual3D _spin = new();       // rotating core group
    private readonly ModelVisual3D _ring1 = new();
    private readonly ModelVisual3D _ring2 = new();
    private readonly PerspectiveCamera _cam;
    private readonly TextBlock _hud = new();
    private readonly Random _rng;
    private double _angle, _camOrbit, _pulse;

    public HoloWindow(int seed)
    {
        _rng = new Random(seed);
        Title = "HoloSim — AI core";
        Width = W; Height = H;
        ResizeMode = ResizeMode.CanMinimize;
        Background = new SolidColorBrush(Color.FromRgb(0x04, 0x08, 0x06));

        _cam = new PerspectiveCamera(new Point3D(0, 0, 9),
            new Vector3D(0, 0, -1), new Vector3D(0, 1, 0), 55);

        // green emissive sphere — the "core", with a procedural texture so
        // the rotation reads as a planet with surface detail
        var texBrush = new ImageBrush(CoreTexture(_rng));
        var sphereMat = new MaterialGroup();
        sphereMat.Children.Add(new DiffuseMaterial(texBrush));
        sphereMat.Children.Add(new EmissiveMaterial(
            new SolidColorBrush(Color.FromArgb(0x55, 0x00, 0xe6, 0x76))));
        sphereMat.Children.Add(new SpecularMaterial(Brushes.White, 40));
        _spin.Content = new GeometryModel3D(Sphere(2.0, 48, 32), sphereMat);

        // two tilted ring tori, teal
        var ringMat = new MaterialGroup();
        ringMat.Children.Add(new DiffuseMaterial(
            new SolidColorBrush(Color.FromRgb(0x2a, 0xa8, 0x7c))));
        ringMat.Children.Add(new EmissiveMaterial(
            new SolidColorBrush(Color.FromArgb(0x44, 0x69, 0xf0, 0xae))));
        _ring1.Content = new GeometryModel3D(Torus(3.1, 0.09, 72, 8), ringMat);
        _ring1.Transform = new RotateTransform3D(
            new AxisAngleRotation3D(new Vector3D(1, 0, 0), 68));
        _ring2.Content = new GeometryModel3D(Torus(3.8, 0.06, 72, 8), ringMat);
        _ring2.Transform = new RotateTransform3D(
            new AxisAngleRotation3D(new Vector3D(0, 0, 1), 52));

        var scene = new Model3DGroup();
        scene.Children.Add(new AmbientLight(Color.FromRgb(0x18, 0x2a, 0x1e)));
        scene.Children.Add(new DirectionalLight(
            Color.FromRgb(0xcf, 0xff, 0xe2), new Vector3D(-1, -2, -3)));
        scene.Children.Add(new DirectionalLight(
            Color.FromRgb(0x20, 0x60, 0x44), new Vector3D(2, 1, 3)));
        // starfield: dim tiny cubes scattered on a shell
        var starMat = new DiffuseMaterial(
            new SolidColorBrush(Color.FromRgb(0x44, 0x66, 0x55)));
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
        _vp.Camera = _cam;

        var grid = new Grid();
        grid.Children.Add(_vp);
        // HUD chrome — plain overlay text, no 3D cost
        _hud.Foreground = new SolidColorBrush(Color.FromRgb(0x00, 0xe6, 0x76));
        _hud.FontFamily = new FontFamily("Consolas");
        _hud.FontSize = 13;
        _hud.Margin = new Thickness(14, 10, 0, 0);
        _hud.HorizontalAlignment = System.Windows.HorizontalAlignment.Left;
        _hud.VerticalAlignment = VerticalAlignment.Top;
        grid.Children.Add(_hud);
        var scan = new System.Windows.Shapes.Rectangle
        {
            Height = 1.5,
            Fill = new SolidColorBrush(Color.FromArgb(0x30, 0x00, 0xe6, 0x76)),
            HorizontalAlignment = System.Windows.HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Top,
            RenderTransform = new TranslateTransform(),
        };
        grid.Children.Add(scan);
        Content = grid;

        var tick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        double t = 0;
        tick.Tick += (_, _) =>
        {
            t += 0.016; _angle += 0.7; _camOrbit += 0.25; _pulse = Math.Sin(t * 3);
            _spin.Transform = new RotateTransform3D(
                new AxisAngleRotation3D(new Vector3D(0.2, 1, 0.1), _angle));
            _ring1.Transform = new RotateTransform3D(
                new AxisAngleRotation3D(new Vector3D(1, 0.35, 0), 68 + _angle * 1.6));
            _ring2.Transform = new RotateTransform3D(
                new AxisAngleRotation3D(new Vector3D(0.3, 0, 1), 52 - _angle * 1.1));
            double cr = 9 + Math.Sin(t * 0.4) * 1.2;
            _cam.Position = new Point3D(
                Math.Sin(_camOrbit * 0.02 * 60) * cr * 0.35, Math.Sin(t * 0.23) * 1.6, cr);
            _cam.LookDirection = new Vector3D(-_cam.Position.X, -_cam.Position.Y, -_cam.Position.Z);
            ((TranslateTransform)scan.RenderTransform).Y = (t * 90) % H;
            _hud.Text = $"AI CORE // SIM {(_angle * 10 % 99999):00000}\n" +
                        $"render {W}×{H}  core {(_pulse * 50 + 50):00}%";
        };
        tick.Start();
    }

    /// <summary>Procedural planet texture: dark green base, horizontal
    /// energy bands, scattered data flecks, cyan glow at the poles.</summary>
    private static BitmapSource CoreTexture(Random rng)
    {
        const int w = 512, h = 256;
        var px = new byte[w * h * 4]; // BGRA
        for (int y = 0; y < h; y++)
        {
            double v = y / (double)h;
            double band = Math.Sin(y * 0.11) * 0.5 + Math.Sin(y * 0.031) * 0.5;
            double polar = Math.Pow(Math.Abs(v - 0.5) * 2, 3); // glow at poles
            for (int x = 0; x < w; x++)
            {
                int i = (y * w + x) * 4;
                int g = 60 + (int)(band * 70) + rng.Next(28);
                int b = 30 + (int)(band * 30) + (int)(polar * 90) + rng.Next(14);
                int r_ = 8 + (int)(polar * 60);
                // sparse "data flecks" — bright cyan/white dots
                if (rng.NextDouble() < 0.012) { g = 230; b = 255; r_ = 180; }
                // thin bright energy lines
                if (band > 0.82) { g = Math.Min(g + 90, 255); }
                px[i] = (byte)Math.Min(b, 255);       // B
                px[i + 1] = (byte)Math.Min(g, 255);   // G
                px[i + 2] = (byte)Math.Min(r_, 255);  // R
                px[i + 3] = 255;                      // A
            }
        }
        var bmp = new WriteableBitmap(w, h, 96, 96, PixelFormats.Bgra32, null);
        bmp.WritePixels(new Int32Rect(0, 0, w, h), px, w * 4, 0);
        bmp.Freeze();
        return bmp;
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
