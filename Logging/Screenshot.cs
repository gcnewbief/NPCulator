using System.IO;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using static NPCulator.Drivers.Native;

namespace NPCulator.Logging;

/// <summary>Full-primary-screen capture → PNG via BitBlt + WPF encoders.
/// No System.Drawing dependency.</summary>
public static class Screenshot
{
    public static string? Take(string dir)
    {
        IntPtr deskDc = IntPtr.Zero, memDc = IntPtr.Zero, hBmp = IntPtr.Zero;
        try
        {
            int w = GetSystemMetrics(SM_CXSCREEN), h = GetSystemMetrics(SM_CYSCREEN);
            deskDc = GetDC(IntPtr.Zero);
            memDc = CreateCompatibleDC(deskDc);
            hBmp = CreateCompatibleBitmap(deskDc, w, h);
            if (hBmp == IntPtr.Zero) return null;
            var old = SelectObject(memDc, hBmp);
            BitBlt(memDc, 0, 0, w, h, deskDc, 0, 0, SRCCOPY);
            SelectObject(memDc, old);

            var src = Imaging.CreateBitmapSourceFromHBitmap(
                hBmp, IntPtr.Zero, System.Windows.Int32Rect.Empty,
                BitmapSizeOptions.FromEmptyOptions());
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(src));
            Directory.CreateDirectory(dir);
            string file = Path.Combine(dir, $"shot-{DateTime.Now:HHmmss}.png");
            using (var fs = File.Create(file)) enc.Save(fs);
            return file;
        }
        catch { return null; }
        finally
        {
            if (hBmp != IntPtr.Zero) DeleteObject(hBmp);
            if (memDc != IntPtr.Zero) DeleteDC(memDc);
            if (deskDc != IntPtr.Zero) ReleaseDC(IntPtr.Zero, deskDc);
        }
    }
}
