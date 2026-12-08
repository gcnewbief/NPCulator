using System.Diagnostics;
using NPCulator.Drivers;
using NPCulator.Engine;
using static NPCulator.Drivers.Native;

namespace NPCulator.Activities;

/// <summary>
/// The window-chaos test: spawn several notepads, then shuffle them —
/// move, resize, minimize, restore, close. Hammers DWM, focus handling,
/// and the shell. This is the activity that looks most obviously "haunted"
/// to a watching customer, which is the point.
/// </summary>
public sealed class WindowDanceActivity : IActivity
{
    public string Id => "windows";
    public string Title => "shuffling windows around";

    public async Task RunAsync(NpcContext ctx, CancellationToken ct)
    {
        int n = ctx.Rng.Next(3, 7);
        var procs = new List<(Process p, IntPtr hwnd)>();
        for (int i = 0; i < n; i++)
        {
            var p = ctx.Track(Proc.Start("notepad.exe"));
            if (p != null)
            {
                var hwnd = await Proc.WaitMainWindowAsync(p, 8000, ct);
                if (hwnd != IntPtr.Zero) procs.Add((p, hwnd));
            }
            await ctx.SleepAsync(ctx.Rng.Next(150, 600), ct);
        }

        int screenW = GetSystemMetrics(SM_CXSCREEN), screenH = GetSystemMetrics(SM_CYSCREEN);
        int moves = ctx.Rng.Next(8, 20);
        for (int i = 0; i < moves && procs.Count > 0; i++)
        {
            ct.ThrowIfCancellationRequested();
            var (p, hwnd) = procs[ctx.Rng.Next(procs.Count)];
            if (p.HasExited || !IsWindow(hwnd)) { procs.Remove((p, hwnd)); continue; }

            switch (ctx.Rng.Next(5))
            {
                case 0:   // fling to a random spot
                    ShowWindow(hwnd, SW_RESTORE);
                    MoveWindow(hwnd,
                        ctx.Rng.Next(0, Math.Max(1, screenW - 500)),
                        ctx.Rng.Next(0, Math.Max(1, screenH - 350)),
                        ctx.Rng.Next(300, 700), ctx.Rng.Next(200, 450), true);
                    break;
                case 1: ShowWindow(hwnd, SW_MINIMIZE); break;
                case 2: ShowWindow(hwnd, SW_RESTORE); Proc.Focus(hwnd); break;
                case 3: ShowWindow(hwnd, SW_MAXIMIZE); break;
                case 4:   // close it like a person closing a finished window
                    await Proc.CloseGracefullyAsync(p);
                    procs.Remove((p, hwnd));
                    ctx.Spawned.Remove(p);
                    break;
            }
            await ctx.SleepAsync(ctx.Rng.Next(120, 700), ct);
        }

        foreach (var (p, _) in procs)
        {
            await Proc.CloseGracefullyAsync(p);
            ctx.Spawned.Remove(p);
        }
    }
}
