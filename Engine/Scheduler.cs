using System.Diagnostics;
using NPCulator.Activities;

namespace NPCulator.Engine;

/// <summary>
/// The NPC's brain: seeded weighted pick with a repeat penalty and rare chaos
/// picks, think-time between activities, periodic metrics snapshots. Same
/// seed + same persona = same action sequence — a fault at hour 3 can be
/// replayed. Chaos picks preserve the "emergent weirdness" without giving up
/// reproducibility (they come from the same seeded stream).
/// </summary>
public sealed class Scheduler
{
    private readonly NpcContext _ctx;
    private readonly List<IActivity> _acts;
    private string _lastId = "";
    private bool _repeatPenalty = true;

    public Scheduler(NpcContext ctx, string? onlyActivity = null)
    {
        _ctx = ctx;
        _acts = new List<IActivity>
        {
            new TypingActivity(), new BrowseActivity(), new VideoActivity(),
            new CraftWorkActivity(), new GameActivity(), new HoloActivity(),
            new FileJuggleActivity(), new WindowDanceActivity(),
            new LoadActivities.ComputeBurst(), new LoadActivities.DiskChurn(),
            new LoadActivities.MemoryBalloon(), new LoadActivities.DownloadFlood(),
            new IdleActivity(),
        };
        if (onlyActivity != null)
        {
            var keep = _acts.Where(a => a.Id.Equals(onlyActivity,
                StringComparison.OrdinalIgnoreCase)).ToList();
            if (keep.Count > 0)
            {
                _acts = keep;
                _repeatPenalty = false;  // --only means "just this, forever"
            }
        }
    }

    public async Task RunAsync(CancellationToken ct)
    {
        var persona = Persona.All.TryGetValue(_ctx.Cfg.Persona, out var p)
            ? p : Persona.All["office"];
        _ctx.Log.Info($"seed={_ctx.Seed} persona={persona.Name} " +
                      $"activities={_acts.Count}", "dim");

        var metricsEvery = TimeSpan.FromSeconds(Math.Max(10, _ctx.Cfg.MetricsIntervalSec));
        var nextMetrics = DateTime.MinValue;
        bool seq = _ctx.Cfg.SequenceMode;
        int loops = 0;
        _ctx.Log.Info(seq ? "mode: sequence (constant loop, in order)"
                          : "mode: weighted random (seeded)", "dim");
        if (_ctx.Cfg.MaxLoops is { } ml) _ctx.Log.Info($"loop cap: {ml} actions", "dim");

        while (!ct.IsCancellationRequested &&
               (_ctx.Cfg.MaxLoops is null || loops < _ctx.Cfg.MaxLoops))
        {
            if (DateTime.Now >= nextMetrics)
            {
                _ctx.Log.Metrics(_ctx.Sensors.Snapshot());
                nextMetrics = DateTime.Now + metricsEvery;
            }

            var a = seq ? _acts[loops % _acts.Count] : Pick(persona);
            _ctx.Status($"NPC: {a.Title}");
            _ctx.Log.ActionStart(a.Id, a.Title);
            var sw = Stopwatch.StartNew();
            try
            {
                await a.RunAsync(_ctx, ct);
                _ctx.Log.ActionEnd(a.Id, sw.Elapsed, "ok");
            }
            catch (OperationCanceledException)
            {
                _ctx.Log.ActionEnd(a.Id, sw.Elapsed, "stopped");
                throw;
            }
            catch (Exception ex)
            {
                _ctx.Log.ActionEnd(a.Id, sw.Elapsed, $"error: {ex.Message}");
                _ctx.Log.Finding($"activity {a.Id} threw", ex.Message);
            }
            _lastId = a.Id;
            loops++;

            int think = _ctx.Rng.Next(persona.ThinkMinMs, persona.ThinkMaxMs);
            await _ctx.SleepAsync(think, ct);
        }
    }

    private IActivity Pick(Persona p)
    {
        var rng = _ctx.Rng;

        // rare chaos pick — flat distribution, ignores the persona entirely
        if (rng.NextDouble() < 0.06)
            return _acts[rng.Next(_acts.Count)];

        double total = 0;
        var eff = new double[_acts.Count];
        for (int i = 0; i < _acts.Count; i++)
        {
            double w = p.Weights.GetValueOrDefault(_acts[i].Id, 1);
            if (_repeatPenalty && _acts[i].Id == _lastId)
                w *= 0.35;                           // people don't do the same thing twice
            eff[i] = w;
            total += w;
        }
        double roll = rng.NextDouble() * total;
        for (int i = 0; i < _acts.Count; i++)
        {
            roll -= eff[i];
            if (roll <= 0) return _acts[i];
        }
        return _acts[^1];
    }
}
