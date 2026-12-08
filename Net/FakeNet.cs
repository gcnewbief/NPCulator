using System.Net;
using System.Text;

namespace NPCulator.Net;

/// <summary>
/// Loopback "internet": a deterministic set of interlinked pages generated
/// from the run seed, so browsing continues usefully when the WAN is down.
/// NOTE: loopback never leaves the TCP stack — it does NOT exercise the NIC
/// driver. Point a second machine's RunConfig.FakeNetHost at this port to get
/// fake-net traffic across a real (possibly flaky) adapter.
/// </summary>
public sealed class FakeNet : IDisposable
{
    private readonly HttpListener _listener = new();
    private readonly int _port;
    private readonly int _seed;
    private CancellationTokenSource? _cts;
    private Task? _loop;

    public int PageCount { get; } = 30;
    public string BaseUrl => $"http://127.0.0.1:{_port}";
    public bool Running { get; private set; }

    public FakeNet(int port, int seed) { _port = port; _seed = seed; }

    public void Start()
    {
        _listener.Prefixes.Add($"http://127.0.0.1:{_port}/");
        _listener.Prefixes.Add($"http://localhost:{_port}/");
        _listener.Start();
        Running = true;
        _cts = new CancellationTokenSource();
        _loop = Task.Run(() => Loop(_cts.Token));
    }

    private async Task Loop(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested && _listener.IsListening)
        {
            HttpListenerContext c;
            try { c = await _listener.GetContextAsync(); }
            catch { break; }
            _ = Task.Run(() => Serve(c), ct);
        }
    }

    private void Serve(HttpListenerContext c)
    {
        try
        {
            string path = c.Request.Url?.AbsolutePath ?? "/";
            byte[] body =
                path.StartsWith("/blob") ? Blob(c.Request.QueryString["size"])
                : Encoding.UTF8.GetBytes(Page(path));
            c.Response.ContentType = path.StartsWith("/blob")
                ? "application/octet-stream" : "text/html; charset=utf-8";
            c.Response.ContentLength64 = body.Length;
            c.Response.OutputStream.Write(body);
            c.Response.OutputStream.Close();
        }
        catch { try { c.Response.Abort(); } catch { } }
    }

    /// <summary>Big binary endpoint for the download activity — seeded content
    /// so a given run always fetches the same bytes.</summary>
    private byte[] Blob(string? sizeParam)
    {
        int size = int.TryParse(sizeParam, out int s) ? Math.Clamp(s, 1024, 512 * 1024 * 1024)
                                                     : 8 * 1024 * 1024;
        var buf = new byte[size];
        new Random(_seed ^ 0xB10B).NextBytes(buf);
        return buf;
    }

    /// <summary>Deterministic pseudo-site: same seed → same pages, every page
    /// links to others so the NPC can "click around".</summary>
    private string Page(string path)
    {
        int n = 0;
        if (path.StartsWith("/page/") && int.TryParse(path[6..], out int p)) n = p;
        var r = new Random(_seed ^ (n * 7919));
        var title = Words(r, r.Next(2, 5));
        var sb = new StringBuilder(4096);
        sb.Append($"<html><head><title>{title}</title><style>")
          .Append("body{font-family:Verdana;margin:40px;background:#f4f4ef;color:#222}")
          .Append("h1{color:#1b5e20} a{color:#0b6bcb}</style></head><body>")
          .Append($"<h1>{title}</h1><p><i>npc-fakenet page {n}</i></p>");
        int paras = r.Next(3, 9);
        for (int i = 0; i < paras; i++)
            sb.Append("<p>").Append(Words(r, r.Next(25, 80))).Append("</p>");
        sb.Append("<hr><p>");
        int links = r.Next(2, 6);
        for (int i = 0; i < links; i++)
        {
            int target = r.Next(PageCount);
            sb.Append($"<a href=\"/page/{target}\">{Words(r, r.Next(2, 4))}</a> &middot; ");
        }
        sb.Append("</p></body></html>");
        return sb.ToString();
    }

    private static readonly string[] WordBank =
        ("refurb bench invoice thermal repaste hinge bezel sata nvme chassis " +
         "customer warranty diagnostic intake estimate queue courier refurbish " +
         "battery cell cycle keyboard palmrest fan heatsink mainboard socket " +
         "firmware update driver install pickup dispatch shelving stock " +
         "lorem ipsum coffee break schedule roster shift invoice payment").Split(' ');

    private static string Words(Random r, int count)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < count; i++)
        {
            sb.Append(WordBank[r.Next(WordBank.Length)]);
            sb.Append(i == count - 1 ? '.' : ' ');
            if (i == 0) sb[0] = char.ToUpper(sb[0]);
        }
        return sb.ToString();
    }

    public void Dispose()
    {
        Running = false;
        _cts?.Cancel();
        try { _listener.Stop(); } catch { }
        _listener.Close();
    }
}
