using System.IO;
using NPCulator.Engine;

namespace NPCulator.Activities;

/// <summary>
/// Play a bundled test video in the default handler — exercises the media
/// engine/GPU decode path. Looks for assets\test-video.* next to the exe,
/// then RunConfig.VideoPath. Skips cleanly when no video is bundled.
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

        var p = ctx.Track(Drivers.Proc.ShellOpen(file));
        if (p is null) { ctx.Log.Info("video open failed", "orange"); return; }

        var hwnd = await Drivers.Proc.WaitMainWindowAsync(p, 8000, ct);
        if (hwnd != IntPtr.Zero)
        {
            Drivers.Proc.Focus(hwnd);
            if (ctx.Rng.NextDouble() < 0.3)   // sometimes "goes fullscreen"
                await ctx.Input.KeyAsync(0x20, ct);   // space toggles play in most players — harmless either way
        }

        int watch = ctx.Rng.Next(25_000, 140_000);
        ctx.Status($"NPC: watching video ({watch / 1000}s)");
        await ctx.SleepAsync(watch, ct);
        await Drivers.Proc.CloseGracefullyAsync(p);
        ctx.Spawned.Remove(p);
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
