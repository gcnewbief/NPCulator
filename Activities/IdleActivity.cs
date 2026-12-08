using NPCulator.Engine;

namespace NPCulator.Activities;

/// <summary>Coffee break — the machine just sits. Long idles exercise
/// suspend/screensaver/power-management paths that constant load never hits.</summary>
public sealed class IdleActivity : IActivity
{
    public string Id => "idle";
    public string Title => "afk — coffee break";

    public async Task RunAsync(NpcContext ctx, CancellationToken ct)
    {
        int ms = ctx.Rng.Next(20_000, 180_000);
        ctx.Status($"NPC: idle ({ms / 1000}s)");
        await ctx.SleepAsync(ms, ct);
    }
}
