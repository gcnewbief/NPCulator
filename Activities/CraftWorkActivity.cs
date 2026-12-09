using System.Diagnostics;
using System.IO;
using System.Text;
using NPCulator.Drivers;
using NPCulator.Engine;
using static NPCulator.Drivers.Native;

namespace NPCulator.Activities;

/// <summary>
/// Two-tier craft-app work: each app's bundled CLI first creates a real
/// scratch document (exercises the headless tier + disk), then the GUI opens
/// it by path — bypassing start screens, and making Ctrl+S a silent save so
/// the close is clean. wordcraft gets typed paragraphs, gridcraft gets
/// numbers + navigation, cadcraft gets canvas mouse work. Skips cleanly when
/// no craft app is bundled/installed.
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

        // tier-2: build a scratch document via the app's own CLI so the GUI
        // opens straight into an editor (wordcraft's start screen would eat
        // the typing) and Ctrl+S saves to a real path instead of prompting
        string? file = await MakeScratchDocAsync(app, ctx);
        string args = file != null ? $"\"{file}\"" : "";

        ctx.Log.Info($"craft: launching {app}{(file != null ? $" on {Path.GetFileName(file)}" : "")}", "dim");
        var p = ctx.Track(CraftApps.Launch(app, args));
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

        // modals block the main window (wordcraft's missing-fonts prompt
        // etc.) — dismiss before trusting any input
        int dlg = await Proc.DismissDialogsAsync(p, hwnd, ctx.Input, ct);
        if (dlg > 0) ctx.Log.Info($"craft: dismissed {dlg} dialog(s) in {app}", "dim");

        // never type unless our window is actually foreground — focus can
        // silently lose to foreground-lock and then SendInput lands in the
        // IDE/desktop (seen live)
        if (!await Proc.EnsureForegroundAsync(hwnd, 8000, ct))
        {
            ctx.Log.Info($"{app} never took foreground — skipping input", "orange");
            await Proc.CloseGracefullyAsync(p);
            ctx.Spawned.Remove(p);
            return;
        }

        // the window has focus but the caret isn't in the page yet — click
        // the document body first or the typing goes nowhere (wordcraft)
        if (app is "wordcraft" or "cadcraft")
        {
            GetWindowRect(hwnd, out var wr);
            await ctx.Input.MouseMoveToAsync(
                (wr.Left + wr.Right) / 2, (wr.Top + wr.Bottom) / 2, ct);
            await ctx.Input.ClickAsync(ct);
            await ctx.SleepAsync(600, ct);
        }

        ctx.Status($"NPC: working in {app}");

        // after a human pause (or a late modal) focus can be somewhere else —
        // re-verify before every input burst or we type into the wrong window
        async Task<bool> GuardAsync()
        {
            if (GetForegroundWindow() == hwnd) return true;
            int d = await Proc.DismissDialogsAsync(p, hwnd, ctx.Input, ct);
            if (d > 0)
                ctx.Log.Info($"craft: dismissed {d} dialog(s) in {app}", "dim");
            if (await Proc.EnsureForegroundAsync(hwnd, 6000, ct)) return true;
            ctx.Log.Info($"{app} lost foreground — input aborted (typing would land elsewhere)", "orange");
            return false;
        }

        switch (app)
        {
            case "wordcraft":
                int paras = ctx.Rng.Next(1, 3);
                for (int i = 0; i < paras; i++)
                {
                    if (!await GuardAsync()) return;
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
                    if (i % 10 == 0 && !await GuardAsync()) return;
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
                // actually draw shapes: type the command alias (cadcraft's
                // command line picks it up like AutoCAD) then pick points
                // on the canvas — rec/circle/line, real visible drawing.
                // winit apps can report a helper window as MainWindowHandle
                // (seen: clicks at (0,0) hit the desktop's Recycle Bin) —
                // draw on the biggest visible window the process owns.
                var canvasHwnd = Proc.ProcessWindows((uint)p.Id, IntPtr.Zero)
                    .Select(w =>
                    {
                        GetWindowRect(w, out RECT rr);
                        return (w, area: (rr.Right - rr.Left) * (rr.Bottom - rr.Top));
                    })
                    .OrderByDescending(t => t.area)
                    .Select(t => t.w).FirstOrDefault(hwnd);
                int shapes = ctx.Rng.Next(3, 7);
                for (int i = 0; i < shapes; i++)
                {
                    if (!await GuardAsync()) return;
                    GetWindowRect(canvasHwnd, out var r);
                    int wpx = r.Right - r.Left, hpx = r.Bottom - r.Top;
                    if (wpx < 400 || hpx < 300)
                    {
                        ctx.Log.Info($"cadcraft canvas too small ({wpx}x{hpx}) — skipping draws", "orange");
                        break;
                    }
                    // middle band with generous margins — clicks must never
                    // hit title bar, toolbars or resize edges
                    int cl = r.Left + (int)(wpx * 0.25);
                    int ct2 = r.Top + (int)(hpx * 0.40);
                    int cw = (int)(wpx * 0.50), ch = (int)(hpx * 0.35);
                    int x1 = cl + ctx.Rng.Next(cw), y1 = ct2 + ctx.Rng.Next(ch);
                    int x2 = cl + ctx.Rng.Next(cw), y2 = ct2 + ctx.Rng.Next(ch);
                    switch (ctx.Rng.Next(3))
                    {
                        case 0:     // rectangle — type rec, drag corner→corner
                            await ctx.Input.TypeTextAsync("rec", ctx.Rng, ct, wpm: 55);
                            await ctx.Input.KeyAsync(0x0D, ct);
                            await ctx.SleepAsync(500, ct);
                            await ctx.Input.MouseMoveToAsync(x1, y1, ct);
                            await ctx.Input.MouseBtnAsync(MOUSEEVENTF_LEFTDOWN);
                            await ctx.Input.MouseMoveToAsync(x2, y2, ct, steps: 22);
                            await ctx.Input.MouseBtnAsync(MOUSEEVENTF_LEFTUP);
                            break;
                        case 1:     // circle — type c, click centre then edge
                            await ctx.Input.TypeTextAsync("c", ctx.Rng, ct, wpm: 55);
                            await ctx.Input.KeyAsync(0x0D, ct);
                            await ctx.SleepAsync(500, ct);
                            await ctx.Input.MouseMoveToAsync(x1, y1, ct);
                            await ctx.Input.ClickAsync(ct);
                            await ctx.SleepAsync(300, ct);
                            await ctx.Input.MouseMoveToAsync(
                                x1 + 30 + ctx.Rng.Next(60), y1, ct);
                            await ctx.Input.ClickAsync(ct);
                            break;
                        default:    // line — type l, click, click, Esc
                            await ctx.Input.TypeTextAsync("l", ctx.Rng, ct, wpm: 55);
                            await ctx.Input.KeyAsync(0x0D, ct);
                            await ctx.SleepAsync(500, ct);
                            await ctx.Input.MouseMoveToAsync(x1, y1, ct);
                            await ctx.Input.ClickAsync(ct);
                            await ctx.SleepAsync(250, ct);
                            await ctx.Input.MouseMoveToAsync(x2, y2, ct, steps: 18);
                            await ctx.Input.ClickAsync(ct);
                            await ctx.Input.KeyAsync(0x1B, ct);   // end the command
                            break;
                    }
                    await ctx.SleepAsync(ctx.Rng.Next(400, 1100), ct);
                }
                break;
        }

        // file-backed doc → Ctrl+S is a silent write, then the close is clean.
        // If it still prompts (fresh doc, modal) the kill fallback ends it —
        // an unanswered dialog would otherwise outlive the activity.
        Proc.Focus(hwnd);
        await ctx.Input.ComboAsync(0x53, ct, 0x11);       // Ctrl+S
        await ctx.SleepAsync(ctx.Rng.Next(1200, 3000), ct);
        await Proc.CloseGracefullyAsync(p);
        ctx.Spawned.Remove(p);
    }

    /// <summary>Create a scratch document with the app's own CLI. Returns the
    /// path, or null when the CLI is absent/fails (GUI still launches bare).</summary>
    private static async Task<string?> MakeScratchDocAsync(string app, NpcContext ctx)
    {
        string? cli = CraftApps.CliExe(app);
        if (cli is null) return null;
        Directory.CreateDirectory(ctx.ScratchDir);
        string tag = DateTime.Now.ToString("HHmmss");
        string dir = ctx.ScratchDir;
        string path;

        // seed real content via the CLI — the GUI then opens a document that
        // already has data in it, and we don't depend on the app's save path
        // to leave something on disk
        string args;
        switch (app)
        {
            case "wordcraft":
                path = $"{dir}\\npc-craft-{tag}.docx";
                var p1 = Corpus.Paragraphs[ctx.Rng.Next(Corpus.Paragraphs.Length)]
                    .Replace("\r", " ").Replace("\n", " ").Replace("\"", "'");
                args = $"run --cmd file.new " +
                       $"--cmd \"text.insert={{\\\"text\\\":\\\"{p1}\\\"}}\" " +
                       $"--cmd text.newParagraph " +
                       $"--save \"{path}\"";
                break;
            case "gridcraft":
                path = $"{dir}\\npc-craft-{tag}.xlsx";
                string csv = $"{dir}\\npc-craft-{tag}.csv";
                var lines = new List<string> { "date,part,qty,price" };
                for (int i = 0; i < ctx.Rng.Next(6, 15); i++)
                    lines.Add($"2026-01-{ctx.Rng.Next(1, 29):00}," +
                              $"part{ctx.Rng.Next(1000)},{ctx.Rng.Next(1, 40)}," +
                              $"{ctx.Rng.Next(5, 500)}.{ctx.Rng.Next(10, 100)}");
                File.WriteAllLines(csv, lines);
                args = $"convert \"{csv}\" \"{path}\"";
                break;
            case "cadcraft":
                // a quick schematic rig: border, two bays, a bore circle,
                // section line, label — seeded jitter keeps each file unique
                path = $"{dir}\\npc-craft-{tag}.dxf";
                int j = ctx.Rng.Next(-6, 7);
                int bays = ctx.Rng.Next(2, 5);
                var cmds = new StringBuilder(
                    "run --metric ");
                cmds.Append("--cmd \"rectang {\\\"p1\\\":[0,0],\\\"p2\\\":[160,100]}\" ");
                for (int b = 1; b < bays; b++)
                {
                    int bx = 160 * b / bays;
                    cmds.Append($"--cmd \"line {{\\\"points\\\":[[{bx},0],[{bx},100]]}}\" ");
                }
                cmds.Append($"--cmd \"circle {{\\\"center\\\":[80,{50 + j}],\\\"radius\\\":{18 + ctx.Rng.Next(4, 14)}}}\" ");
                cmds.Append($"--cmd \"polygon {{\\\"sides\\\":6,\\\"center\\\":[30,{30 + j}],\\\"radius\\\":14}}\" ");
                cmds.Append($"--cmd \"dimlinear {{\\\"p1\\\":[0,0],\\\"p2\\\":[160,0],\\\"at\\\":[80,-14]}}\" ");
                cmds.Append($"--cmd \"text {{\\\"at\\\":[6,108],\\\"text\\\":\\\"NPC TEST RIG {tag}\\\",\\\"height\\\":7}}\" ");
                args = cmds.Append($"--save \"{path}\"").ToString();
                break;
            default:
                return null;
        }
        try
        {
            var psi = new ProcessStartInfo(cli, args)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            using var proc = Process.Start(psi);
            if (proc is null) return null;
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await proc.WaitForExitAsync(cts.Token);
            if (proc.ExitCode == 0 && File.Exists(path))
            {
                ctx.Log.Info($"craft: {Path.GetFileName(path)} built via {app}-cli", "dim");
                return path;
            }
            ctx.Log.Info($"{app}-cli scratch build failed (exit {proc.ExitCode})", "orange");
        }
        catch (Exception e) { ctx.Log.Info($"{app}-cli: {e.Message}", "orange"); }
        return null;
    }
}
