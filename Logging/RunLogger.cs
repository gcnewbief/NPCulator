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
    public int ErrorCount { get; private set; }
    public Dictionary<string, int> ActionsById { get; } = new();
    public Dictionary<string, int> ErrorsById { get; } = new();
    private readonly Dictionary<string, double> _secsById = new();
    private readonly List<string> _findings = new();

    // sensor aggregates across the whole run (for the report)
    private int _mCount;
    private double _cpuSum, _cpuMax, _ramMax, _nicMax, _tempMax = double.MinValue;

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

    public void Metrics(Metrics m)
    {
        Emit("metrics", m);
        _mCount++;
        _cpuSum += m.CpuPct;
        _cpuMax = Math.Max(_cpuMax, m.CpuPct);
        _ramMax = Math.Max(_ramMax, m.RamPct);
        _nicMax = Math.Max(_nicMax, m.NicKbps);
        if (m.CpuTempC is { } tc) _tempMax = Math.Max(_tempMax, tc);
    }

    public void ActionStart(string id, string title)
    {
        Emit("action_start", new { id, title });
        UiLine?.Invoke("teal", $"» {title}");
    }

    public void ActionEnd(string id, TimeSpan dur, string result)
    {
        ActionCount++;
        ActionsById[id] = ActionsById.GetValueOrDefault(id) + 1;
        _secsById[id] = _secsById.GetValueOrDefault(id) + dur.TotalSeconds;
        if (result.StartsWith("error"))
        {
            ErrorCount++;
            ErrorsById[id] = ErrorsById.GetValueOrDefault(id) + 1;
        }
        Emit("action_end", new { id, secs = Math.Round(dur.TotalSeconds, 1), result });
        if (result != "ok") UiLine?.Invoke("orange", $"  {id}: {result}");
    }

    public void NicTransition(string from, string to) =>
        Emit("nic", new { from, to });

    public void Finding(string what, string detail)
    {
        FindingCount++;
        _findings.Add($"{what} — {detail}");
        Emit("finding", new { what, detail });
        UiLine?.Invoke("red", $"FAULT {what} — {detail}");
    }

    public void Snap()
    {
        var f = Screenshot.Take(Path.Combine(RunDir, "screenshots"));
        Emit("screenshot", f ?? "failed");
    }

    /// <summary>Final summary — call once when the run ends.</summary>
    public void WriteSummary(int seed, string persona, string mode,
        int nicDrops, TimeSpan nicDowntime, Metrics last)
    {
        Emit("summary", new { actions = ActionCount, findings = FindingCount });
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"NPCulator run {_started:yyyy-MM-dd HH:mm:ss} → {DateTime.Now:HH:mm:ss}");
        sb.AppendLine($"seed {seed}   persona {persona}   mode {mode}");
        sb.AppendLine($"uptime {DateTime.Now - _started:hh\\:mm\\:ss}   actions {ActionCount}   findings {FindingCount}");
        foreach (var kv in ActionsById.OrderByDescending(k => k.Value))
            sb.AppendLine($"  {kv.Key,-16} × {kv.Value}");
        sb.AppendLine($"NIC drops {nicDrops}   downtime {nicDowntime:hh\\:mm\\:ss}");
        sb.AppendLine($"last metrics: cpu {last.CpuPct}%  ram {last.RamPct}%  " +
                      $"diskfree {last.DiskFreeGb}GB  batt {last.BatteryPct}%  nic {last.NicKbps}kB/s");
        File.WriteAllText(Path.Combine(RunDir, "summary.txt"), sb.ToString());
        WriteReport(seed, persona, mode, nicDrops, nicDowntime);
    }

    /// <summary>Diagnostic certificate — a print/hand-off friendly stability
    /// verdict for the bench ticket: machine, run shape, per-activity results,
    /// sensor extremes, every finding, and a PASS/ATTENTION/FAIL verdict.
    /// Also emitted as report.json for tooling.</summary>
    private void WriteReport(int seed, string persona, string mode, int nicDrops, TimeSpan nicDowntime)
    {
        var end = DateTime.Now;
        var up = end - _started;
        string verdict = FindingCount > 0 ? "FAIL — findings recorded"
                       : ErrorCount > 0 ? "ATTENTION — activity errors"
                       : "PASS — stable";

        var sb = new System.Text.StringBuilder();
        sb.AppendLine("==============================================================");
        sb.AppendLine(" NPCULATOR — SOAK DIAGNOSTIC REPORT");
        sb.AppendLine("==============================================================");
        sb.AppendLine($" run        {_started:yyyy-MM-dd HH:mm:ss} → {end:HH:mm:ss}   ({up:hh\\:mm\\:ss})");
        sb.AppendLine($" seed       {seed}      persona {persona}   mode {mode}");
        sb.AppendLine($" machine    {Environment.MachineName} · {Environment.OSVersion} · " +
                      $"{Environment.ProcessorCount} cores");
        sb.AppendLine($" verdict    {verdict}");
        sb.AppendLine("--------------------------------------------------------------");
        sb.AppendLine($" actions    {ActionCount} run · {ErrorCount} errors · {FindingCount} findings");
        foreach (var kv in ActionsById.OrderByDescending(k => k.Value))
        {
            int errs = ErrorsById.GetValueOrDefault(kv.Key);
            sb.AppendLine($"   {kv.Key,-14} ×{kv.Value,-3} {_secsById[kv.Key],6:0}s total" +
                          (errs > 0 ? $"   {errs} ERR" : "   ok"));
        }
        double cpuAvg = Math.Max(0, _mCount > 0 ? _cpuSum / _mCount : 0);
        sb.AppendLine("--------------------------------------------------------------");
        sb.AppendLine($" sensors    cpu avg {cpuAvg:0}% max {_cpuMax:0}% · ram max {_ramMax:0}% · " +
                      $"nic peak {_nicMax:0}kB/s" +
                      (_tempMax > double.MinValue ? $" · cpu temp max {_tempMax:0}°C" : ""));
        sb.AppendLine($" nic        {nicDrops} drops · downtime {nicDowntime:hh\\:mm\\:ss}");
        sb.AppendLine($" findings   {(_findings.Count == 0 ? "none" : "")}");
        foreach (var f in _findings) sb.AppendLine($"   ! {f}");
        sb.AppendLine("==============================================================");
        File.WriteAllText(Path.Combine(RunDir, "report.txt"), sb.ToString());

        var json = JsonSerializer.Serialize(new
        {
            verdict,
            started = _started, ended = end, uptimeSeconds = up.TotalSeconds,
            seed, persona, mode,
            machine = Environment.MachineName, os = Environment.OSVersion.ToString(),
            cores = Environment.ProcessorCount,
            actions = ActionCount, errors = ErrorCount, findings = FindingCount,
            byActivity = ActionsById.ToDictionary(k => k.Key,
                k => new { count = k.Value, secs = Math.Round(_secsById[k.Key], 1),
                           errors = ErrorsById.GetValueOrDefault(k.Key) }),
            sensors = new
            {
                cpuAvgPct = Math.Round(cpuAvg, 1), cpuMaxPct = Math.Round(_cpuMax, 1),
                ramMaxPct = Math.Round(_ramMax, 1), nicPeakKbps = Math.Round(_nicMax, 1),
                cpuTempMaxC = _tempMax > double.MinValue ? Math.Round(_tempMax, 1) : (double?)null,
            },
            nic = new { drops = nicDrops, downtimeSecs = nicDowntime.TotalSeconds },
            findingList = _findings,
        }, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(Path.Combine(RunDir, "report.json"), json);

        try
        {
            ReportPdf.Write(Path.Combine(RunDir, "report.pdf"), new ReportData(
                verdict, _started, end, seed, persona, mode,
                ActionCount, ErrorCount, FindingCount,
                ActionsById.OrderByDescending(k => k.Value)
                    .Select(k => (k.Key, k.Value, _secsById[k.Key],
                                  ErrorsById.GetValueOrDefault(k.Key)))
                    .ToList(),
                Math.Round(cpuAvg, 1), Math.Round(_cpuMax, 1), Math.Round(_ramMax, 1),
                Math.Round(_nicMax, 1),
                _tempMax > double.MinValue ? Math.Round(_tempMax, 1) : (double?)null,
                nicDrops, nicDowntime.TotalSeconds, _findings));
        }
        catch (Exception ex)
        {
            UiLine?.Invoke("orange", $"report pdf failed: {ex.Message}");
            File.WriteAllText(Path.Combine(RunDir, "report-pdf-error.txt"), ex.ToString());
        }
    }

    public void Dispose()
    {
        _shotTimer?.Dispose();
        lock (_lock) _w.Dispose();
    }
}
