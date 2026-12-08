using Application = System.Windows.Application;
using System.Windows;
using System.Windows.Interop;
using NPCulator.Engine;

namespace NPCulator.Activities;

/// <summary>
/// Show the HoloSim window — a Viewport3D "AI core" hologram that pushes
/// real frames through the D3D path. The NPC mostly watches; it sometimes
/// toggles maximized so the scene re-rasterizes at a different resolution.
/// App-owned window: cleanup is a Close() away.
/// </summary>
public sealed class HoloActivity : IActivity
{
    public string Id => "holo";
    public string Title => "running a holo sim";

    public async Task RunAsync(NpcContext ctx, CancellationToken ct)
    {
        var (win, hwnd) = await Application.Current.Dispatcher.InvokeAsync(() =>
        {
            var w = new Overlay.HoloWindow(ctx.Rng.Next());
            w.Show();
            w.Activate();
            return (w, new WindowInteropHelper(w).Handle);
        });
        Drivers.Proc.Focus(hwnd);
        ctx.SpawnedWindows.Add(hwnd);
        try
        {
            int watch = ctx.Rng.Next(40_000, 120_000);
            ctx.Status($"NPC: running holo sim ({watch / 1000}s)");
            var until = DateTime.UtcNow.AddMilliseconds(watch);
            bool maxed = false;
            while (DateTime.UtcNow < until && !ct.IsCancellationRequested)
            {
                await ctx.SleepAsync(ctx.Rng.Next(6_000, 15_000), ct);
                if (ct.IsCancellationRequested) break;
                if (ctx.Rng.NextDouble() < 0.35)
                {
                    maxed = !maxed;
                    await Application.Current.Dispatcher.InvokeAsync(() =>
                        win.WindowState = maxed ? WindowState.Maximized
                                                : WindowState.Normal);
                }
            }
        }
        finally
        {
            await Application.Current.Dispatcher.InvokeAsync(() => win.Close());
            ctx.SpawnedWindows.Remove(hwnd);
        }
    }
}
