using System.IO;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

namespace NPCulator.Drivers;

/// <summary>
/// Cookie/consent dismissal via the Chrome DevTools Protocol — the reliable
/// path vs UIA button-scraping. Attaches to the browser endpoint, turns on
/// flattened auto-attach, and every page target (existing AND future tabs)
/// gets <see cref="SweepJs"/> injected at document-start plus a one-shot run.
/// The script self-arms a MutationObserver, so banners that load late — the
/// case a one-shot scan always missed — die on appearance. Shadow DOM
/// (Usercentrics v2), same-origin iframes and scroll-lock overlays handled.
///
/// Non-Chromium browsers have no CDP; callers fall back to CookieKiller (UIA).
/// Keep the session alive for the whole browse action — closing the socket
/// un-registers auto-attach, so later tabs would go unarmed.
/// </summary>
public sealed class ConsentKiller : IDisposable
{
    private readonly ClientWebSocket _ws;
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _pump;
    private int _nextId;

    public bool Alive => _ws.State == WebSocketState.Open;

    private ConsentKiller(ClientWebSocket ws)
    {
        _ws = ws;
        _pump = Task.Run(PumpAsync);
    }

    /// <summary>Connect to the browser endpoint and arm every page target.
    /// Returns null when the port isn't a live CDP socket.</summary>
    public static async Task<ConsentKiller?> ConnectAsync(int port, CancellationToken ct)
    {
        try
        {
            using var http = new System.Net.Http.HttpClient
                { Timeout = TimeSpan.FromSeconds(3) };
            string? wsUrl = null;
            // the debug socket takes a moment after process start
            for (int i = 0; i < 25 && !ct.IsCancellationRequested; i++)
            {
                try
                {
                    var ver = await http.GetStringAsync(
                        $"http://127.0.0.1:{port}/json/version", ct);
                    wsUrl = JsonDocument.Parse(ver).RootElement
                        .GetProperty("webSocketDebuggerUrl").GetString();
                    if (wsUrl != null) break;
                }
                catch { await Task.Delay(400, ct); }
            }
            if (wsUrl == null) return null;

            var ws = new ClientWebSocket();
            await ws.ConnectAsync(new Uri(wsUrl), ct);
            var ck = new ConsentKiller(ws);

            await ck.SendAsync("Target.setDiscoverTargets", new { discover = true });
            await ck.SendAsync("Target.setAutoAttach",
                new { autoAttach = true, waitForDebuggerOnStart = false, flatten = true });

            // pages already open before the session started
            var targets = await http.GetStringAsync($"http://127.0.0.1:{port}/json", ct);
            foreach (var t in JsonDocument.Parse(targets).RootElement.EnumerateArray())
            {
                if (t.TryGetProperty("type", out var ty) && ty.GetString() == "page"
                    && t.TryGetProperty("targetId", out var id))
                {
                    await ck.SendAsync("Target.attachToTarget",
                        new { targetId = id.GetString(), flatten = true });
                }
            }
            return ck;
        }
        catch { return null; }
    }

    /// <summary>Receive loop: every attach (auto or manual) delivers a
    /// sessionId — inject the dismissal script into that session.</summary>
    private async Task PumpAsync()
    {
        var buf = new byte[64 * 1024];
        var ms = new MemoryStream();
        try
        {
            while (!_cts.IsCancellationRequested && _ws.State == WebSocketState.Open)
            {
                ms.SetLength(0);
                WebSocketReceiveResult r;
                do
                {
                    r = await _ws.ReceiveAsync(buf, _cts.Token);
                    if (r.MessageType == WebSocketMessageType.Close) return;
                    ms.Write(buf, 0, r.Count);
                } while (!r.EndOfMessage);

                using var doc = JsonDocument.Parse(ms.ToArray());
                var root = doc.RootElement;
                string? sessionId = null;
                if (root.TryGetProperty("method", out var m)
                    && m.GetString() == "Target.attachedToTarget"
                    && root.TryGetProperty("params", out var pr))
                    sessionId = pr.GetProperty("sessionId").GetString();
                else if (root.TryGetProperty("result", out var res)
                    && res.TryGetProperty("sessionId", out var sid))
                    sessionId = sid.GetString();

                if (sessionId != null) _ = InjectAsync(sessionId);
            }
        }
        catch { }
    }

    private async Task InjectAsync(string sessionId)
    {
        try
        {
            await SendAsync("Page.addScriptToEvaluateOnNewDocument",
                new { source = SweepJs }, sessionId);
            await SendAsync("Runtime.evaluate",
                new { expression = SweepJs }, sessionId);
        }
        catch { }
    }

    private async Task SendAsync(string method, object? prms = null,
        string? sessionId = null)
    {
        var msg = new Dictionary<string, object?>
        {
            ["id"] = ++_nextId,
            ["method"] = method,
            ["params"] = prms ?? new { },
        };
        if (sessionId != null) msg["sessionId"] = sessionId;
        var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(msg));
        await _ws.SendAsync(bytes, WebSocketMessageType.Text, true, _cts.Token);
    }

    public void Dispose()
    {
        try { _cts.Cancel(); } catch { }
        try { _ws.Abort(); } catch { }
        try { _ws.Dispose(); } catch { }
    }

    /// <summary>Runs at document-start in every frame: click known CMP accept
    /// buttons, or a consent-scoped button whose label reads like acceptance
    /// (the ancestor-scope check keeps ordinary OK/Continue buttons safe),
    /// then unlock scroll + strip underlays. Observer keeps it firing for
    /// late-loading banners; the interval is a bounded startup safety net.</summary>
    private const string SweepJs = """
(() => {
  if (window.__npcCk) return; window.__npcCk = 1;
  const SEL = [
    '#onetrust-accept-btn-handler', '#accept-recommended-btn-handler',
    '#onetrust-pc-btn-handler', '.optanon-allow-all', '#cookielaw_accept',
    '#CybotCookiebotDialogBodyLevelButtonLevelOptinAllowAll',
    '#CybotCookiebotDialogBodyButtonAccept',
    '#truste-consent-button', '.truste-consent-button',
    '.qc-cmp2-summary-buttons button[mode="primary"]',
    '#qc-cmp2-ui button[mode="primary"]',
    '#didomi-notice-agree-button', '.Cmp__action--yes',
    '.osano-cm-accept-all', '.cky-btn-accept', '[data-cky-tag="accept-button"]',
    'button[data-testid="uc-accept-all-button"]', '#uc-btn-accept-banner',
    '.cc-accept', '.cc-dismiss', '#axeptio_overlay [data-testid="accept-all"]',
    '[id*="sp_message"] button[title*="ccept" i]',
    'button[jsname="b3VHJd"]', '#AcceptCookies'
  ];
  const RX = /^(accept all|accept|i accept|agree|i agree|agree and continue|allow all|allow|consent|got it|continue|tout accepter|accepter|alle akzeptieren|akzeptieren|zustimmen|accetta|accetto|aceptar|aceitar|verstanden)$/i;
  const SCOPE = 'dialog,[role="dialog"],[aria-modal="true"],[id*="cookie" i],[id*="consent" i],[id*="gdpr" i],[id*="privacy" i],[id*="onetrust" i],[id*="didomi" i],[id*="qc-cmp" i],[id*="cybot" i],[id*="truste" i],[id*="banner" i],[class*="cookie" i],[class*="consent" i],[class*="gdpr" i],[class*="banner" i],[class*="modal" i],[id*="modal" i]';
  // Inside a CMP iframe (Sourcepoint sp_message_*, TrustArc, etc.) the whole
  // document IS the consent UI — the ancestor-scope check would never match.
  // frameElement.src throws SecurityError cross-origin — guard it.
  let feSrc = '';
  try { feSrc = (window.frameElement && window.frameElement.src) || ''; } catch (x) {}
  const inCmpFrame = window !== window.top &&
    /sp_message|sourcepoint|cmp|consent|privacy|truste|didomi|quantcast|onetrust|cookie|gdpr|axeptio|osano|usercentrics|cookiebot/i
      .test(feSrc + ' ' + location.href);
  const hit = (root) => {
    for (const s of SEL) {
      try { const e = root.querySelector(s); if (e) { e.click(); return 'sel'; } } catch (x) {}
    }
    const els = root.querySelectorAll('button,a,[role="button"],input[type="button"],input[type="submit"]');
    for (const e of els) {
      const t = ((e.textContent || e.value || '') + '').trim();
      if (t && t.length < 40 && RX.test(t) && (inCmpFrame || e.closest(SCOPE))) { e.click(); return 'txt'; }
    }
    return null;
  };
  const unlock = () => {
    try {
      document.documentElement.style.overflow = 'auto';
      if (document.body) document.body.style.overflow = 'auto';
      for (const s of ['.onetrust-pc-dark-filter', '.qc-cmp2-container',
                       '.truste_overlay', '#CybotCookiebotDialogBodyUnderlay'])
        document.querySelectorAll(s).forEach(e => e.remove());
    } catch (x) {}
  };
  const sweep = () => {
    let r = hit(document);
    if (!r) for (const h of document.querySelectorAll('*')) {
      if (h.shadowRoot && (r = hit(h.shadowRoot))) break;
    }
    if (!r) for (const f of document.querySelectorAll('iframe')) {
      try { if (f.contentDocument && (r = hit(f.contentDocument))) break; } catch (x) {}
    }
    if (r) unlock();
    return r;
  };
  let armed = 0, pending = false;
  const go = () => {
    if (pending) return; pending = true;
    setTimeout(() => { pending = false; if (sweep()) armed++; }, 250);
  };
  try {
    new MutationObserver(go).observe(document.documentElement,
      { childList: true, subtree: true });
  } catch (x) {}
  let n = 0;
  const iv = setInterval(() => {
    if (sweep()) armed++;
    if (++n >= 60 || (armed > 0 && n >= 24)) clearInterval(iv);
  }, 500);
  if (sweep()) armed++;
})();
""";
}
