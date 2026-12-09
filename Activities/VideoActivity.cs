using System.Diagnostics;
using System.IO;
using NPCulator.Engine;

namespace NPCulator.Activities;

/// <summary>
/// Play a bundled test video — exercises the media engine/GPU decode path.
/// Prefers the bundled portable player (player\mpv.exe, fetched by
/// fetch-craft.py) so bench machines don't need a codec-aware default app;
/// falls back to ShellOpen (file association) when mpv isn't bundled.
/// Video: assets\test-video.* next to the exe, or RunConfig.VideoPath.
/// Skips cleanly when no video is found.
/// </summary>
public sealed class VideoActivity : IActivity
{
    public string Id => "video";
    public string Title => "watching a video";

    public async Task RunAsync(NpcContext ctx, CancellationToken ct)
    {
        string? file = FindVideo(ctx);
        if (file is null)
        {
            ctx.Log.Info("no test video found (assets\\test-video.* or config VideoPath) — skipping",
                "dim");
            await ctx.SleepAsync(1500, ct);
            return;
        }

        string? player = FindPlayer();
        Process? p;
        if (player is not null)
        {
            ctx.Log.Info($"video: playing {Path.GetFileName(file)} in mpv", "dim");
            var psi = new ProcessStartInfo(player,
                $"--title=\"NPC video\" --loop=inf --mute=yes \"{file}\"")
            { UseShellExecute = false };
            p = ctx.Track(Process.Start(psi));
        }
        else
        {
            ctx.Log.Info($"video: no bundled player — opening {Path.GetFileName(file)} with association",
                "dim");
            p = ctx.Track(Drivers.Proc.ShellOpen(file));
        }
        if (p is null) { ctx.Log.Info("video open failed", "orange"); return; }

        var hwnd = await Drivers.Proc.WaitMainWindowAsync(p, 8000, ct);
        if (hwnd != IntPtr.Zero)
        {
            Drivers.Proc.Focus(hwnd);
            if (ctx.Rng.NextDouble() < 0.3)   // sometimes "goes fullscreen" (mpv f) or toggles play
                await ctx.Input.KeyAsync((ushort)(ctx.Rng.Next(2) == 0 ? 0x20 : 0x46), ct); // space or f
        }

        int watch = ctx.Rng.Next(25_000, 140_000);
        ctx.Status($"NPC: watching video ({watch / 1000}s)");
        await ctx.SleepAsync(watch, ct);
        await Drivers.Proc.CloseGracefullyAsync(p);
        ctx.Spawned.Remove(p);
    }

    private static string? FindPlayer()
    {
        string p = Path.Combine(AppContext.BaseDirectory, "player", "mpv.exe");
        return File.Exists(p) ? p : null;
    }

    private static string? FindVideo(NpcContext ctx)
    {
        var candidates = new List<string>();
        if (!string.IsNullOrWhiteSpace(ctx.Cfg.VideoPath))
            candidates.Add(ctx.Cfg.VideoPath!);
        string baseDir = AppContext.BaseDirectory;
        foreach (var ext in new[] { "mp4", "mkv", "wmv", "avi" })
            candidates.Add(Path.Combine(baseDir, "assets", $"test-video.{ext}"));
        return candidates.FirstOrDefault(File.Exists);
    }
}
