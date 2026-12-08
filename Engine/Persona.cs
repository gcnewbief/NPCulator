namespace NPCulator.Engine;

/// <summary>
/// A persona = activity weights + think-time range. Weights needn't sum to 1 —
/// they're relative. Transitions get a mild repeat-penalty in the Scheduler so
/// runs wander naturally instead of oscillating.
/// </summary>
public sealed record Persona(
    string Name,
    Dictionary<string, double> Weights,
    int ThinkMinMs,
    int ThinkMaxMs)
{
    public static readonly Dictionary<string, Persona> All = new()
    {
        ["office"] = new("office", new()
        {
            ["typing"] = 26, ["browse"] = 20, ["files"] = 13, ["video"] = 6,
            ["craft"] = 10, ["windows"] = 8, ["compute"] = 4, ["disk"] = 4,
            ["memory"] = 3, ["download"] = 4, ["idle"] = 5, ["game"] = 3,
            ["holo"] = 3,
        }, 800, 6000),

        ["browsy"] = new("browsy", new()
        {
            ["browse"] = 38, ["video"] = 15, ["typing"] = 8, ["download"] = 8,
            ["craft"] = 5, ["files"] = 4, ["windows"] = 5, ["idle"] = 10,
            ["compute"] = 2, ["disk"] = 2, ["memory"] = 4, ["game"] = 6, ["holo"] = 4,
        }, 500, 4000),

        ["couch"] = new("couch", new()
        {
            ["video"] = 36, ["browse"] = 18, ["idle"] = 16, ["typing"] = 7,
            ["craft"] = 3, ["files"] = 6, ["windows"] = 4, ["compute"] = 4,
            ["disk"] = 2, ["memory"] = 2, ["download"] = 2, ["game"] = 14, ["holo"] = 8,
        }, 1500, 9000),

        ["chaos"] = new("chaos", new()
        {
            ["windows"] = 24, ["compute"] = 16, ["disk"] = 14, ["memory"] = 12,
            ["typing"] = 8, ["craft"] = 6, ["files"] = 10, ["browse"] = 8,
            ["download"] = 8, ["video"] = 4, ["idle"] = 2, ["game"] = 6, ["holo"] = 4,
        }, 150, 1500),
    };
}
