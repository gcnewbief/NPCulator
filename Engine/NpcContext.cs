using System.Diagnostics;
using NPCulator.Config;
using NPCulator.Drivers;
using NPCulator.Logging;
using NPCulator.Net;
using Monitor = NPCulator.Sensors.Monitor;

namespace NPCulator.Engine;

public interface IActivity
{
    string Id { get; }
    string Title { get; }                      // shown in overlay + log
    Task RunAsync(NpcContext ctx, CancellationToken ct);
}

/// <summary>Everything an activity needs: seeded RNG, input, logging, network
/// state, process tracking. Passed to every IActivity.RunAsync.</summary>
public sealed class NpcContext
{
    public required Random Rng { get; init; }
    public required int Seed { get; init; }
    public required RunConfig Cfg { get; init; }
    public required RunLogger Log { get; init; }
    public required InputDriver Input { get; init; }
    public required ConnectivityWatchdog Net { get; init; }
    public required Monitor Sensors { get; init; }
    public required FakeNet FakeNet { get; init; }

    /// <summary>Set → NPC may inject input; cleared while a human is detected.</summary>
    public required ManualResetEventSlim Gate { get; init; }

    /// <summary>UI/overlay status line ("typing in notepad").</summary>
    public Action<string>? StatusChanged;

    /// <summary>Processes the NPC spawned — cleaned up at run end.</summary>
    public List<Process> Spawned { get; } = new();
    /// <summary>Explorer windows etc. that aren't Process objects.</summary>
    public List<IntPtr> SpawnedWindows { get; } = new();

    public string ScratchDir => Cfg.EffectiveScratch;

    public void Status(string s) => StatusChanged?.Invoke(s);

    /// <summary>Sleep that honours both cancellation and the human-pause gate —
    /// every multi-step activity should use this for its waits.</summary>
    public async Task SleepAsync(int ms, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < ms)
        {
            ct.ThrowIfCancellationRequested();
            if (!Gate.IsSet)
            {
                Status("paused — human on the machine");
                await Task.Run(() => Gate.Wait(ct), ct);
            }
            // the gate wait can eat the whole budget — clamp or Task.Delay throws
            int remain = ms - (int)sw.ElapsedMilliseconds;
            if (remain <= 0) break;
            await Task.Delay(Math.Min(200, remain), ct);
        }
    }

    /// <summary>Register a process for end-of-run cleanup.</summary>
    public Process? Track(Process? p) { if (p != null) Spawned.Add(p); return p; }
}
