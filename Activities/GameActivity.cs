using Application = System.Windows.Application;
using System.Windows;
using System.Windows.Interop;
using NPCulator.Engine;

namespace NPCulator.Activities;

/// <summary>
/// Play a round of Pong — opens the in-app PongWindow and drives the left
/// paddle with real arrow-key input. Aim runs at human cadence (~5-8 Hz)
/// with reaction lag and occasional whiffs, so it reads as a person
/// playing, not a demo loop. Window is app-owned: cleanup is trivial.
/// </summary>
public sealed class GameActivity : IActivity
{
    public string Id => "game";
    public string Title => "playing a game";

    public async Task RunAsync(NpcContext ctx, CancellationToken ct)
    {
        var (win, hwnd) = await Application.Current.Dispatcher.InvokeAsync(() =>
        {
            var w = new Overlay.PongWindow(ctx.Rng.Next());
            w.Show();
            w.Activate();
            return (w, new WindowInteropHelper(w).Handle);
        });
        Drivers.Proc.Focus(hwnd);
        ctx.SpawnedWindows.Add(hwnd);
        try
        {
            await ctx.SleepAsync(500, ct);

            int play = ctx.Rng.Next(40_000, 110_000);
            ctx.Status($"NPC: playing pong ({play / 1000}s)");
            var until = DateTime.UtcNow.AddMilliseconds(play);

            while (DateTime.UtcNow < until && !ct.IsCancellationRequested)
            {
                // human-ish polling: glance every 120-260 ms
                await ctx.SleepAsync(ctx.Rng.Next(120, 260), ct);
                if (ct.IsCancellationRequested) break;

                double by = 0, py = 0, vx = 0;
                await Application.Current.Dispatcher.InvokeAsync(() =>
                { by = win.BallY; py = win.PaddleY; vx = win.BallVX; });

                // only bother tracking when the ball's coming our way, plus
                // reaction error so rallies aren't frame-perfect
                double target = vx < 0 ? by + (ctx.Rng.NextDouble() - 0.5) * 30
                                       : 200 + Math.Sin(Environment.TickCount / 900.0) * 60;
                double err = target - py;
                if (Math.Abs(err) < 14) continue;           // good enough — idle hands
                ushort key = err < 0 ? (ushort)0x26 : (ushort)0x28; // VK_UP / VK_DOWN
                // mash 1-3 times — bigger corrections get more taps, like a human
                int taps = err is > 80 or < -80 ? 3 : Math.Abs(err) > 35 ? 2 : 1;
                for (int i = 0; i < taps && !ct.IsCancellationRequested; i++)
                    await ctx.Input.KeyAsync(key, ct);
            }
        }
        finally
        {
            await Application.Current.Dispatcher.InvokeAsync(() => win.Close());
            ctx.SpawnedWindows.Remove(hwnd);
        }
    }
}
