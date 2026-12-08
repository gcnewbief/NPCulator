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

        int pages = ctx.Rng.Next(1, 4);
        for (int i = 0; i < pages; i++)
        {
            string url = PickUrl(ctx, useWan);
            ctx.Status($"NPC: browsing {(useWan ? url : "fake-net " + url)}");
            var p = ctx.Track(Drivers.Browser.OpenPrivate(url));
            await ctx.SleepAsync(ctx.Rng.Next(4000, 8000), ct);   // page "reads"

            // scroll around like a skimmer — focus first so keys land there
            if (p is { HasExited: false })
            {
                var hwnd = await Drivers.Proc.WaitMainWindowAsync(p, 3000, ct);
                if (hwnd != IntPtr.Zero)
                {
                    Drivers.Proc.Focus(hwnd);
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
        // browser stays open on purpose — people leave it running; the
        // window-dance activity or run cleanup will close it eventually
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
