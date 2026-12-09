using System.Diagnostics;
using System.IO;
using NPCulator.Drivers;
using NPCulator.Engine;
using static NPCulator.Drivers.Native;

namespace NPCulator.Activities;

/// <summary>
/// Type real keystrokes into a real text window: LibreOffice Writer when
/// installed (isolated profile, hard-killed at the end — kill + --norestore
/// is deliberate: it exercises the unclean-shutdown path), WordPad, or
/// Notepad as the always-there fallback with a clean save.
/// </summary>
public sealed class TypingActivity : IActivity
{
    public string Id => "typing";
    public string Title => "typing a document";

    public async Task RunAsync(NpcContext ctx, CancellationToken ct)
    {
        var soffice = LibreOffice.FindSoffice();
        bool useLo = soffice != null && ctx.Rng.NextDouble() < 0.45;
        bool useWordpad = !useLo && soffice == null &&
                          File.Exists(@"C:\Program Files\Windows NT\Accessories\wordpad.exe") &&
                          ctx.Rng.NextDouble() < 0.5;

        Process? proc;
        string? scratchFile = null;
        string app;

        if (useLo)
        {
            app = "libreoffice";
            proc = ctx.Track(Proc.Start(LibreOffice.FindSofficeBin()!,
                LibreOffice.WriterArgs()));
        }
        else if (useWordpad)
        {
            app = "wordpad";
            proc = ctx.Track(Proc.Start(
                @"C:\Program Files\Windows NT\Accessories\wordpad.exe"));
        }
        else
        {
            app = "notepad";
            // pre-create the file so Ctrl+S saves silently with no dialog
            Directory.CreateDirectory(ctx.ScratchDir);
            scratchFile = Path.Combine(ctx.ScratchDir,
                $"npc-note-{DateTime.Now:HHmmss}.txt");
            File.WriteAllText(scratchFile, "");
            proc = ctx.Track(Proc.Start("notepad.exe", $"\"{scratchFile}\""));
        }

        if (proc is null)
        {
            ctx.Log.Info($"{app} failed to launch", "orange");
            return;
        }

        var hwnd = await Proc.WaitMainWindowAsync(proc, useLo ? 30000 : 15000, ct);
        if (hwnd == IntPtr.Zero)
        {
            ctx.Log.Info($"{app} never showed a window", "orange");
            await Proc.CloseGracefullyAsync(proc);
            return;
        }

        Proc.Focus(hwnd);
        await ctx.SleepAsync(1600, ct);  // window-settle — first chars were
        Proc.Focus(hwnd);              // being eaten at 900ms; focus twice
        await ctx.SleepAsync(300, ct);
        await Proc.DismissDialogsAsync(proc, hwnd, ctx.Input, ct);

        // verify foreground before every burst — after a human pause or a
        // stolen focus, SendInput lands in whatever window the user is in
        async Task<bool> GuardAsync()
        {
            if (GetForegroundWindow() == hwnd) return true;
            await Proc.DismissDialogsAsync(proc, hwnd, ctx.Input, ct);
            if (await Proc.EnsureForegroundAsync(hwnd, 6000, ct)) return true;
            ctx.Log.Info($"{app} lost foreground — input aborted", "orange");
            return false;
        }

        int paras = ctx.Rng.Next(1, 4);
        for (int i = 0; i < paras; i++)
        {
            if (!await GuardAsync()) return;
            var text = Corpus.Paragraphs[ctx.Rng.Next(Corpus.Paragraphs.Length)];
            ctx.Status($"NPC: typing in {app} (paragraph {i + 1}/{paras})");
            await ctx.Input.TypeTextAsync(text, ctx.Rng, ct,
                wpm: 35 + ctx.Rng.Next(45));
            await ctx.Input.KeyAsync(0x0D, ct);        // Enter
            await ctx.Input.KeyAsync(0x0D, ct);
            await ctx.SleepAsync(ctx.Rng.Next(500, 2500), ct);
        }

        if (scratchFile != null)
        {
            Proc.Focus(hwnd);                              // a popup may have
            await ctx.SleepAsync(200, ct);                 // stolen focus — a
            await ctx.Input.ComboAsync(0x53, ct, 0x11);    // stray Ctrl+S in the
            await ctx.SleepAsync(800, ct);                 // browser = Save As dlg
        }

        if (useLo)
        {
            // deliberate hard close — the NPC isn't a careful user, and
            // --norestore keeps the recovery dialog out of the next launch
            try { if (!proc.HasExited) proc.Kill(true); } catch { }
            ctx.Log.Info("killed soffice (unclean shutdown is part of the test)", "dim");
        }
        else
        {
            await Proc.CloseGracefullyAsync(proc);
            // WordPad may prompt to save an untitled doc — nudge "Don't Save"
            await ctx.SleepAsync(600, ct);
            if (!proc.HasExited && useWordpad)
            {
                await ctx.Input.ComboAsync(0x4E, ct, 0x12);   // Alt+N ("Don't save")
                await Proc.CloseGracefullyAsync(proc);
            }
        }
        ctx.Spawned.Remove(proc);
    }
}
