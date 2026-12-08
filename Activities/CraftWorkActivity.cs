using System.Diagnostics;
using NPCulator.Drivers;
using NPCulator.Engine;
using static NPCulator.Drivers.Native;

namespace NPCulator.Activities;

/// <summary>
/// Drives the bundled ArtCraft apps (wordcraft/gridcraft/cadcraft) with real
/// input — the "heavy native app" tier above Notepad. wordcraft gets typed
/// paragraphs, gridcraft gets numbers + navigation, cadcraft gets canvas
/// mouse work. Skips cleanly when no craft app is bundled/installed.
/// </summary>
public sealed class CraftWorkActivity : IActivity
{
    public string Id => "craft";
    public string Title => "working in a craft app";

    public async Task RunAsync(NpcContext ctx, CancellationToken ct)
    {
        var apps = CraftApps.Installed();               // bundled wins
        var available = new[] { "wordcraft", "gridcraft", "cadcraft" }
            .Where(a => apps.ContainsKey(a)).ToList();
        if (available.Count == 0)
        {
            ctx.Log.Info("no craft apps bundled/installed — skipping", "dim");
            await ctx.SleepAsync(1500, ct);
            return;
        }

        string app = available[ctx.Rng.Next(available.Count)];
        ctx.Log.Info($"craft: launching {app}", "dim");
        var p = ctx.Track(CraftApps.Launch(app));
        if (p is null) { ctx.Log.Info($"{app} failed to launch", "orange"); return; }

        var hwnd = await Proc.WaitMainWindowAsync(p, 20000, ct);   // Rust apps can take a beat
        if (hwnd == IntPtr.Zero)
        {
            ctx.Log.Info($"{app} never showed a window", "orange");
            await Proc.CloseGracefullyAsync(p);
            ctx.Spawned.Remove(p);
            return;
        }

        Proc.Focus(hwnd);
        await ctx.SleepAsync(1500, ct);   // let first-run dialogs settle

        ctx.Status($"NPC: working in {app}");
        switch (app)
        {
            case "wordcraft":
                int paras = ctx.Rng.Next(1, 3);
                for (int i = 0; i < paras; i++)
                {
                    await ctx.Input.TypeTextAsync(
                        Corpus.Paragraphs[ctx.Rng.Next(Corpus.Paragraphs.Length)],
                        ctx.Rng, ct, wpm: 40 + ctx.Rng.Next(35));
                    await ctx.Input.KeyAsync(0x0D, ct);
                    await ctx.Input.KeyAsync(0x0D, ct);
                    await ctx.SleepAsync(ctx.Rng.Next(800, 3000), ct);
                }
                break;

            case "gridcraft":
                int cells = ctx.Rng.Next(15, 60);
                for (int i = 0; i < cells; i++)
                {
                    // numbers, sometimes a formula-looking string
                    string cell = ctx.Rng.NextDouble() < 0.1
                        ? $"={ctx.Rng.Next(1, 50)}+{ctx.Rng.Next(1, 50)}"
                        : ctx.Rng.Next(0, 10000).ToString();
                    await ctx.Input.TypeTextAsync(cell, ctx.Rng, ct, wpm: 90, typoRate: 0.01);
                    // move: mostly Enter down, sometimes Tab across
                    await ctx.Input.KeyAsync(
                        ctx.Rng.NextDouble() < 0.75 ? (ushort)0x0D : (ushort)0x09, ct);
                    await ctx.SleepAsync(ctx.Rng.Next(150, 700), ct);
                }
                break;

            case "cadcraft":
                // canvas-ish mouse work: drags + clicks inside the window rect
                GetWindowRect(hwnd, out var r);
                int gestures = ctx.Rng.Next(6, 18);
                for (int i = 0; i < gestures; i++)
                {
                    int x = r.Left + (r.Right - r.Left) / 4
                        + ctx.Rng.Next((r.Right - r.Left) / 2);
                    int y = r.Top + (r.Bottom - r.Top) / 4
                        + ctx.Rng.Next((r.Bottom - r.Top) / 2);
                    await ctx.Input.MouseMoveToAsync(x, y, ct);
                    if (ctx.Rng.NextDouble() < 0.5)
                        await ctx.Input.ClickAsync(ct);
                    await ctx.SleepAsync(ctx.Rng.Next(300, 1200), ct);
                }
                break;
        }

        await ctx.SleepAsync(ctx.Rng.Next(1000, 4000), ct);
        await Proc.CloseGracefullyAsync(p);
        ctx.Spawned.Remove(p);
    }
}
