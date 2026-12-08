using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Timer = System.Threading.Timer;

namespace NPCulator.Net;

public enum NicState { Unknown, Online, Degraded, Offline }

public readonly record struct NicReading(
    NicState State, bool GatewayPing, bool DnsOk, bool WanOk, long RttMs);

/// <summary>
/// Periodic connectivity probe: gateway ping → DNS resolve → WAN HTTPS HEAD.
/// Three consecutive failures = Offline. Transitions (and every probe) feed
/// the run log — a flaky NIC is a finding, not a test failure.
/// </summary>
public sealed class ConnectivityWatchdog : IDisposable
{
    public event Action<NicReading>? Reading;
    public event Action<NicState, NicState>? Transition;

    public NicState State { get; private set; } = NicState.Unknown;
    public int DropCount { get; private set; }
    public TimeSpan TotalDowntime { get; private set; }

    private readonly int _intervalSec;
    private readonly string _wanUrl;
    private Timer? _timer;
    private int _failStreak;
    private DateTime _wentDown;
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(6) };

    public ConnectivityWatchdog(int intervalSec, string wanUrl)
    {
        _intervalSec = Math.Max(2, intervalSec);
        _wanUrl = wanUrl;
        NetworkChange.NetworkAvailabilityChanged += OnAvailChanged;
    }

    public void Start() =>
        _timer = new Timer(_ => _ = ProbeOnce(), null, 0, _intervalSec * 1000);

    private void OnAvailChanged(object? s, NetworkAvailabilityEventArgs e)
    {
        // nudge an immediate probe on OS-level availability flips
        _ = ProbeOnce();
    }

    public async Task<NicReading> ProbeOnce()
    {
        var gw = GatewayPing();
        var dns = DnsProbe();
        var (wan, rtt) = await WanProbe();

        var state = (gw, dns, wan) switch
        {
            (_, _, true) => NicState.Online,
            (true, _, _) => NicState.Degraded,   // LAN alive, WAN broken
            _ => NicState.Offline,
        };
        if (!wan && !gw) state = NicState.Offline;

        if (state == NicState.Online) _failStreak = 0;
        else if (++_failStreak < 3 && State != NicState.Unknown)
            state = State;                     // hysteresis: need 3 strikes to declare down

        var reading = new NicReading(state, gw, dns, wan, rtt);
        Reading?.Invoke(reading);

        if (state != State)
        {
            var old = State;
            if (State is NicState.Offline or NicState.Degraded
                && state == NicState.Online && _wentDown != default)
                TotalDowntime += DateTime.UtcNow - _wentDown;
            if (state is NicState.Offline or NicState.Degraded)
            {
                if (State == NicState.Online) DropCount++;
                _wentDown = DateTime.UtcNow;
            }
            State = state;
            Transition?.Invoke(old, state);
        }
        return reading;
    }

    private bool GatewayPing()
    {
        try
        {
            var gw = NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up
                            && n.NetworkInterfaceType is not NetworkInterfaceType.Loopback)
                .SelectMany(n => n.GetIPProperties().GatewayAddresses)
                .Select(g => g.Address)
                .FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork);
            if (gw is null) return false;
            return new Ping().Send(gw, 1500).Status == IPStatus.Success;
        }
        catch { return false; }
    }

    private bool DnsProbe()
    {
        try
        {
            var host = new Uri(_wanUrl).Host;
            return Dns.GetHostAddresses(host).Length > 0;
        }
        catch { return false; }
    }

    private async Task<(bool ok, long rtt)> WanProbe()
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Head, _wanUrl);
            using var resp = await _http.SendAsync(req);
            return (true, sw.ElapsedMilliseconds);
        }
        catch { return (false, sw.ElapsedMilliseconds); }
    }

    public void Dispose()
    {
        _timer?.Dispose();
        _http.Dispose();
        NetworkChange.NetworkAvailabilityChanged -= OnAvailChanged;
    }
}
