using NPCulator.Engine;

namespace NPCulator.Activities;

/// <summary>
/// Open URLs in the default browser and visibly scroll them. Prefers real WAN
/// sites (stresses NIC/DNS/TLS); when the watchdog says the network is down —
/// or by coin flip — it browses the fake-net instead, so a flaky NIC changes
/// the scenery without killing the session.
/// </summary>
public sealed class BrowseActivity : IActivity
{
    public string Id => "browse";
    public string Title => "browsing the web";

    public async Task RunAsync(NpcContext ctx, CancellationToken ct)
    {
        bool wanUp = ctx.Net.State == Net.NicState.Online;
        bool useWan = wanUp && (ctx.Cfg.FakeNetHost == null || ctx.Rng.NextDouble() < 0.7);

        // pages open as tabs in ONE private window — track its hwnd across
        // the activity and close the whole window once at the end (an Esc
        // first drops any permission popup / save dialog so WM_CLOSE lands)
        IntPtr hwnd = IntPtr.Zero;
        Drivers.ConsentKiller? cdp = null;
        try
        {
            int pages = ctx.Rng.Next(1, 4);
            for (int i = 0; i < pages; i++)
            {
                string url = PickUrl(ctx, useWan);
                ctx.Status($"NPC: browsing {(useWan ? url : "fake-net " + url)}");
                System.Diagnostics.Process? p;
                if (useWan)
                {
                    var (proc, port) = Drivers.Browser.OpenPrivateCdp(url);
                    p = ctx.Track(proc);
                    // first launch owns the instance+port; later launches hand
                    // off as tabs — auto-attach means they're covered already
                    if (port is int pp && cdp is not { Alive: true })
                    {
                        cdp = await Drivers.ConsentKiller.ConnectAsync(pp, ct);
                        if (cdp != null)
                            ctx.Log.Info("browse: consent auto-dismiss armed (CDP)", "dim");
                    }
                }
                else p = ctx.Track(Drivers.Browser.OpenPrivate(url));
                await ctx.SleepAsync(ctx.Rng.Next(4000, 8000), ct);   // page "reads"

                // find the window: reuse the tracked hwnd while it lives,
                // else the spawned proc's main window, else fg browser
                if (hwnd == IntPtr.Zero || !Drivers.Native.IsWindow(hwnd))
                {
                    hwnd = IntPtr.Zero;
                    if (p is { HasExited: false })
                        hwnd = await Drivers.Proc.WaitMainWindowAsync(p, 3000, ct);
                    if (hwnd == IntPtr.Zero || !Drivers.Browser.IsBrowserWindow(hwnd))
                    {
                        var fg = Drivers.Native.GetForegroundWindow();
                        if (Drivers.Browser.IsBrowserWindow(fg)) hwnd = fg;
                    }
                }
                if (hwnd != IntPtr.Zero)
                {
                    Drivers.Proc.Focus(hwnd);
                    if (useWan && cdp == null
                        && await Drivers.CookieKiller.TryDismissAsync(hwnd))
                        ctx.Log.Info("browse: dismissed a cookie/consent banner", "dim");
                    int scrolls = ctx.Rng.Next(3, 10);
                    for (int s = 0; s < scrolls; s++)
                    {
                        await ctx.Input.KeyAsync(0x22, ct);          // PageDown
                        await ctx.SleepAsync(ctx.Rng.Next(900, 3200), ct);
                        if (ctx.Rng.NextDouble() < 0.15)
                            await ctx.Input.KeyAsync(0x21, ct);      // sometimes back up
                    }
                }
            }
        }
        finally
        {
            cdp?.Dispose();
            if (hwnd != IntPtr.Zero && Drivers.Native.IsWindow(hwnd))
            {
                Drivers.Proc.Focus(hwnd);
                try { await ctx.Input.KeyAsync(0x1B, ct); }        // Esc — popups
                catch (OperationCanceledException) { }
                Drivers.Native.PostMessage(hwnd, Drivers.Native.WM_CLOSE,
                    IntPtr.Zero, IntPtr.Zero);
            }
        }
    }

    private static string PickUrl(NpcContext ctx, bool wan)
    {
        if (wan && ctx.Net.State == Net.NicState.Online)
            return ctx.Cfg.WanUrls[ctx.Rng.Next(ctx.Cfg.WanUrls.Count)];

        string host = ctx.Cfg.FakeNetHost ?? ctx.FakeNet.BaseUrl;
        if (!host.StartsWith("http")) host = "http://" + host;
        return $"{host}/page/{ctx.Rng.Next(ctx.FakeNet.PageCount)}";
    }
}
