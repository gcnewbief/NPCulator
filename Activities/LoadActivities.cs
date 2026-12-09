using System.IO;
using System.Net.Http;
using System.Net.Sockets;
using System.Windows.Interop;
using Application = System.Windows.Application;
using NPCulator.Drivers;
using NPCulator.Engine;

namespace NPCulator.Activities;

/// <summary>Load generators — the "someone's actually using this" pressures.
/// All durations/sizes seeded.</summary>
public static class LoadActivities
{
    /// <summary>All-core spin for 10–45 s — thermal + power-delivery soak.</summary>
    public sealed class ComputeBurst : IActivity
    {
        public string Id => "compute";
        public string Title => "number crunching (cpu burst)";

        public async Task RunAsync(NpcContext ctx, CancellationToken ct)
        {
            int ms = ctx.Rng.Next(10_000, 45_000);
            ctx.Status($"NPC: cpu burst {ms / 1000}s");
            var end = DateTime.UtcNow + TimeSpan.FromMilliseconds(ms);
            var tasks = Enumerable.Range(0, Environment.ProcessorCount).Select(_ =>
                Task.Run(() =>
                {
                    ulong h = 1469598103934665603UL;
                    while (DateTime.UtcNow < end && !ct.IsCancellationRequested)
                        for (int i = 0; i < 100_000; i++)
                            h = (h ^ (ulong)i) * 1099511628211UL;
                    return h;
                }, ct)).ToArray();
            try { await Task.WhenAll(tasks); }
            catch (OperationCanceledException) { throw; }
        }
    }

    /// <summary>Write + read + delete a 50–300 MB file — disk + AV + indexer.</summary>
    public sealed class DiskChurn : IActivity
    {
        public string Id => "disk";
        public string Title => "hammering the disk";

        public async Task RunAsync(NpcContext ctx, CancellationToken ct)
        {
            Directory.CreateDirectory(ctx.ScratchDir);
            int mb = ctx.Rng.Next(50, 300);
            string f = Path.Combine(ctx.ScratchDir, "npc-churn.tmp");
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var chunk = new byte[1024 * 1024];

            using (var fs = new FileStream(f, FileMode.Create, FileAccess.Write,
                       FileShare.None, chunk.Length, FileOptions.SequentialScan))
                for (int i = 0; i < mb; i++)
                {
                    ctx.Rng.NextBytes(chunk);
                    await fs.WriteAsync(chunk, ct);
                }
            double wmb = mb / Math.Max(sw.Elapsed.TotalSeconds, 0.01);
            ctx.Log.Info($"disk churn wrote {mb}MB at {wmb:0}MB/s", "dim");

            using (var fs = new FileStream(f, FileMode.Open, FileAccess.Read,
                       FileShare.None, chunk.Length, FileOptions.SequentialScan))
                while (await fs.ReadAsync(chunk, ct) > 0) { }
            try { File.Delete(f); } catch { }
        }
    }

    /// <summary>Grow to 20–60% of physical RAM, hold, release — marginal-RAM
    /// and pagefile behaviour under pressure.</summary>
    public sealed class MemoryBalloon : IActivity
    {
        public string Id => "memory";
        public string Title => "inflating memory";

        public async Task RunAsync(NpcContext ctx, CancellationToken ct)
        {
            var m = new Native.MEMORYSTATUSEX
            { dwLength = (uint)System.Runtime.InteropServices.Marshal.SizeOf<Native.MEMORYSTATUSEX>() };
            Native.GlobalMemoryStatusEx(ref m);
            int targetMb = (int)(m.ullTotalPhys / 1024 / 1024 * (0.2 + ctx.Rng.NextDouble() * 0.4));

            var (win, hwnd) = await Application.Current.Dispatcher.InvokeAsync(() =>
            {
                var w = new Overlay.BalloonWindow();
                w.Show();
                w.Activate();
                return (w, new WindowInteropHelper(w).Handle);
            });
            Drivers.Proc.Focus(hwnd);
            ctx.SpawnedWindows.Add(hwnd);

            var held = new List<byte[]>();
            try
            {
                for (int i = 0; i < targetMb / 32; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    var b = new byte[32 * 1024 * 1024];
                    b[0] = 1; b[^1] = 1;              // touch pages so it's real
                    held.Add(b);
                    int mb = held.Count * 32;
                    await Application.Current.Dispatcher.InvokeAsync(
                        () => win.Report(mb, targetMb));
                    ctx.Status($"NPC: memory balloon {mb}MB");
                    await ctx.SleepAsync(120, ct);
                }
                await ctx.SleepAsync(ctx.Rng.Next(5_000, 30_000), ct);
            }
            finally
            {
                held.Clear();
                await Application.Current.Dispatcher.InvokeAsync(() => win.Pop());
                try { await Task.Delay(650, ct); }    // let the pop play out
                catch (OperationCanceledException) { }
                await Application.Current.Dispatcher.InvokeAsync(() => win.Close());
                ctx.SpawnedWindows.Remove(hwnd);
            }
        }
    }

    /// <summary>Repeated sizable downloads — sustained NIC load, throughput
    /// logged per fetch. Falls back to the fake-net blob when WAN is down.</summary>
    public sealed class DownloadFlood : IActivity
    {
        public string Id => "download";
        public string Title => "downloading files";

        private static readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(60) };

        // extra mirrors tried in rotation — a single dead DNS/blocked host
        // shouldn't zero out the NIC-load test
        private static readonly string[] WanFallbacks =
        {
            "https://speed.cloudflare.com/__down?bytes=50000000",
            "https://nbg1-speed.hetzner.com/100MB.bin",
            "https://fsn1-speed.hetzner.com/100MB.bin",
        };

        public async Task RunAsync(NpcContext ctx, CancellationToken ct)
        {
            var dead = new HashSet<string>();     // hosts that failed DNS this action
            int fetches = ctx.Rng.Next(3, 10);
            for (int i = 0; i < fetches; i++)
            {
                ct.ThrowIfCancellationRequested();
                bool wan = ctx.Net.State == Net.NicState.Online;
                var mirrors = new[] { ctx.Cfg.WanDownloadUrl }
                    .Concat(WanFallbacks)
                    .Where(u => !dead.Contains(new Uri(u).Host))
                    .ToArray();               // dead DNS hosts stay skipped
                string url = wan && mirrors.Length > 0
                    ? mirrors[(i + ctx.Rng.Next(mirrors.Length)) % mirrors.Length]
                    : $"{ctx.FakeNet.BaseUrl}/blob?size={ctx.Rng.Next(8, 64) * 1024 * 1024}";
                ctx.Status($"NPC: download {i + 1}/{fetches} ({(wan ? "wan" : "fake-net")})");

                var sw = System.Diagnostics.Stopwatch.StartNew();
                long got = 0;
                try
                {
                    using var resp = await _http.GetAsync(url,
                        HttpCompletionOption.ResponseHeadersRead, ct);
                    resp.EnsureSuccessStatusCode();
                    using var s = await resp.Content.ReadAsStreamAsync(ct);
                    var buf = new byte[256 * 1024];
                    int r;
                    while ((r = await s.ReadAsync(buf, ct)) > 0)
                    {
                        got += r;
                        if (got > 120L * 1024 * 1024) break;    // cap big files
                    }
                    double mbps = got / 1024.0 / 1024 / Math.Max(sw.Elapsed.TotalSeconds, 0.01);
                    ctx.Log.Info($"download {got / 1024 / 1024}MB at {mbps:0.0}MB/s", "dim");
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception e)
                {
                    var se = e as SocketException
                        ?? e.InnerException as SocketException;
                    if (se?.SocketErrorCode is SocketError.HostNotFound
                        or SocketError.NoData)
                    {
                        dead.Add(new Uri(url).Host);
                        ctx.Log.Info(
                            $"download: DNS failed for {new Uri(url).Host} — skipping it",
                            "orange");
                    }
                    else ctx.Log.Info($"download: {e.Message}", "orange");
                }
                await ctx.SleepAsync(ctx.Rng.Next(500, 3000), ct);
            }
        }
    }
}
