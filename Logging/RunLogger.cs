using System.IO;
using System.Text.Json;
using NPCulator.Sensors;
using Timer = System.Threading.Timer;

namespace NPCulator.Logging;

/// <summary>
/// Per-run journal under %LOCALAPPDATA%\NPCulator\runs\&lt;stamp&gt;-seed&lt;n&gt;\:
///   events.jsonl   — every action/metric/NIC transition/finding, flush-per-line
///   screenshots\   — timed captures
///   summary.txt    — written on stop: counts, uptime, NIC downtime, findings
/// The JSONL is the source of truth for correlating a fault with "what was
/// the machine doing at 14:32".
/// </summary>
public sealed class RunLogger : IDisposable
{
    public event Action<string, string>? UiLine;   // (level, text) → dashboard log

    public string RunDir { get; }
    public int ActionCount { get; private set; }
    public int FindingCount { get; private set; }
    public Dictionary<string, int> ActionsById { get; } = new();

    private readonly StreamWriter _w;
    private readonly object _lock = new();
    private readonly DateTime _started = DateTime.Now;
    private readonly int _screenshotMin;
    private Timer? _shotTimer;

    public RunLogger(int seed, int screenshotMin)
    {
        _screenshotMin = screenshotMin;
        RunDir = Path.Combine(App.DataDir, "runs",
            $"{_started:yyyyMMdd-HHmmss}-seed{seed}");
        Directory.CreateDirectory(RunDir);
        _w = new StreamWriter(Path.Combine(RunDir, "events.jsonl"),
            append: true) { AutoFlush = true };
        if (screenshotMin > 0)
            _shotTimer = new Timer(_ => Snap(), null,
                TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(screenshotMin));
    }

    private void Emit(string kind, object data)
    {
        var line = JsonSerializer.Serialize(new
        {
            ts = DateTime.Now.ToString("HH:mm:ss.fff"),
            kind,
            data
        });
        lock (_lock) _w.WriteLine(line);
    }

    public void Info(string msg, string level = "info")
    {
        Emit("info", msg);
        UiLine?.Invoke(level, msg);
    }

    public void Metrics(Metrics m) => Emit("metrics", m);

    public void ActionStart(string id, string title)
    {
        Emit("action_start", new { id, title });
        UiLine?.Invoke("teal", $"» {title}");
    }

    public void ActionEnd(string id, TimeSpan dur, string result)
    {
        ActionCount++;
        ActionsById[id] = ActionsById.GetValueOrDefault(id) + 1;
        Emit("action_end", new { id, secs = Math.Round(dur.TotalSeconds, 1), result });
        if (result != "ok") UiLine?.Invoke("orange", $"  {id}: {result}");
    }

    public void NicTransition(string from, string to) =>
        Emit("nic", new { from, to });

    public void Finding(string what, string detail)
    {
        FindingCount++;
        Emit("finding", new { what, detail });
        UiLine?.Invoke("red", $"FAULT {what} — {detail}");
    }

    public void Snap()
    {
        var f = Screenshot.Take(Path.Combine(RunDir, "screenshots"));
        Emit("screenshot", f ?? "failed");
    }

    /// <summary>Final summary — call once when the run ends.</summary>
    public void WriteSummary(int seed, string persona,
        int nicDrops, TimeSpan nicDowntime, Metrics last)
    {
        Emit("summary", new { actions = ActionCount, findings = FindingCount });
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"NPCulator run {_started:yyyy-MM-dd HH:mm:ss} → {DateTime.Now:HH:mm:ss}");
        sb.AppendLine($"seed {seed}   persona {persona}");
        sb.AppendLine($"uptime {DateTime.Now - _started:hh\\:mm\\:ss}   actions {ActionCount}   findings {FindingCount}");
        foreach (var kv in ActionsById.OrderByDescending(k => k.Value))
            sb.AppendLine($"  {kv.Key,-16} × {kv.Value}");
        sb.AppendLine($"NIC drops {nicDrops}   downtime {nicDowntime:hh\\:mm\\:ss}");
        sb.AppendLine($"last metrics: cpu {last.CpuPct}%  ram {last.RamPct}%  " +
                      $"diskfree {last.DiskFreeGb}GB  batt {last.BatteryPct}%  nic {last.NicKbps}kB/s");
        File.WriteAllText(Path.Combine(RunDir, "summary.txt"), sb.ToString());
    }

    public void Dispose()
    {
        _shotTimer?.Dispose();
        lock (_lock) _w.Dispose();
    }
}
