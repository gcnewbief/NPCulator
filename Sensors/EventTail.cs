using System.Diagnostics.Eventing.Reader;
using Timer = System.Threading.Timer;

namespace NPCulator.Sensors;

/// <summary>
/// Polls the System + Application event logs for fault-shaped entries that
/// appear while the NPC works: WHEA, disk/Ntfs errors, unexpected shutdowns,
/// app crashes/hangs, thermal events. Every hit becomes a run-log finding —
/// this is the paper trail that ties a hardware fault to "what the machine
/// was doing at the time".
/// </summary>
public sealed class EventTail : IDisposable
{
    public event Action<string, string>? Finding;   // (provider, message)

    private static readonly string[] Providers =
    {
        "Microsoft-Windows-WHEA-Logger",
        "Application Error", "Application Hang", "Windows Error Reporting",
        "disk", "Disk", "Ntfs", "volmgr",
        "Microsoft-Windows-Kernel-Power",
        "Microsoft-Windows-Thermal-Zone", "Microsoft-Windows-Kernel-Processor-Power",
        "bowser", "mrxsmb", "tcpip", "netbt",
        "Microsoft-Windows-WLAN-AutoConfig",
        "e1dexpress", "Netwtw10", "Netwtw12", "Netwtw14",   // common NIC drivers
    };

    private readonly Timer _timer;
    private readonly int _pollSec;
    private DateTime _lastPoll = DateTime.Now.AddMinutes(-1);

    public EventTail(int pollSec = 60)
    {
        _pollSec = pollSec;
        _timer = new Timer(_ => Poll(), null,
            TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(pollSec));
    }

    private void Poll()
    {
        try
        {
            // timediff(@SystemTime) = "event happened in the last N ms" — the
            // documented XPath form; direct SystemTime comparisons are picky
            // about fractional-second formats
            long windowMs = (long)(DateTime.Now - _lastPoll).TotalMilliseconds + 15_000;
            string xpath = $"*[System[TimeCreated[timediff(@SystemTime) <= {windowMs}] " +
                           "and (Level=1 or Level=2)]]";
            foreach (var log in new[] { "System", "Application" })
            {
                var q = new EventLogQuery(log, PathType.LogName, xpath);
                using var reader = new EventLogReader(q);
                for (var rec = reader.ReadEvent(); rec != null; rec = reader.ReadEvent())
                {
                    using (rec)
                    {
                        var prov = rec.ProviderName ?? "?";
                        if (!Providers.Any(p =>
                                prov.Equals(p, StringComparison.OrdinalIgnoreCase)))
                            continue;
                        string msg;
                        try { msg = (rec.FormatDescription() ?? "").Trim(); }
                        catch { msg = "(unformattable)"; }
                        msg = $"#{rec.Id} " + msg.ReplaceLineEndings(" ");
                        Finding?.Invoke(prov, msg[..Math.Min(msg.Length, 400)]);
                    }
                }
            }
            _lastPoll = DateTime.Now;
        }
        catch { /* event log access is best-effort */ }
    }

    public void Dispose() => _timer.Dispose();
}
