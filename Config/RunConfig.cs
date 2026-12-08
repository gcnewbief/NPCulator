using System.IO;
using System.Text.Json;

namespace NPCulator.Config;

/// <summary>
/// Persisted run settings. Lives at %LOCALAPPDATA%\NPCulator\config.json —
/// edit by hand or via the dashboard; unknown fields are ignored on load.
/// </summary>
public sealed class RunConfig
{
    public static string PathOnDisk =>
        Path.Combine(App.DataDir, "config.json");

    // ---- run shape ----
    public int? Seed { get; set; }                 // null = fresh seed each run
    public string Persona { get; set; } = "office";
    public int? MaxRunMinutes { get; set; }        // null = until STOP
    public int? MaxLoops { get; set; }             // null = no action-count cap
    public bool SequenceMode { get; set; }         // true = cycle activities in
                                                 // fixed order (constant loop),
                                                 // false = weighted random

    // ---- behaviour toggles ----
    public bool PauseOnHumanInput { get; set; } = true;
    public int HumanPauseSeconds { get; set; } = 20;
    public bool PreventSleep { get; set; } = true;
    public bool ShowOverlay { get; set; } = true;
    public bool AllowCraftInstall { get; set; } = false;   // still asks each time
    public bool EscPanicStop { get; set; } = true;         // 3 real Esc presses = stop

    // ---- network ----
    public int FakeNetPort { get; set; } = 8741;
    /// <summary>Optional remote host:port serving a fake-net instance. When set,
    /// the NPC browses THERE instead of its own loopback server, so the NIC still
    /// gets exercised while the WAN is down/untrusted.</summary>
    public string? FakeNetHost { get; set; }
    public int NicProbeSeconds { get; set; } = 5;
    public string WanProbeUrl { get; set; } = "https://example.com/";
    public string WanDownloadUrl { get; set; } = "https://speed.hetzner.de/100MB.bin";

    // ---- telemetry ----
    public int ScreenshotIntervalMin { get; set; } = 10;
    public int MetricsIntervalSec { get; set; } = 30;

    // ---- assets ----
    public string? VideoPath { get; set; }         // null = look for assets\test-video.*
    public string ScratchDir { get; set; } = "";

    public List<string> WanUrls { get; set; } = new()
    {
        "https://en.wikipedia.org/wiki/Special:Random",
        "https://www.bbc.co.uk/news",
        "https://github.com/explore",
        "https://www.reddit.com/r/technology/",
        "https://weather.com/",
        "https://stackoverflow.com/questions",
        "https://en.wikipedia.org/wiki/Laptop",
        "https://duckduckgo.com/?q=computer+repair",
        "https://news.ycombinator.com/",
        "https://www.youtube.com/results?search_query=lofi",
    };

    public string EffectiveScratch =>
        string.IsNullOrWhiteSpace(ScratchDir)
            ? Path.Combine(App.DataDir, "scratch")
            : ScratchDir;

    public static RunConfig Load()
    {
        try
        {
            if (File.Exists(PathOnDisk))
            {
                var cfg = JsonSerializer.Deserialize<RunConfig>(
                    File.ReadAllText(PathOnDisk),
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                if (cfg is not null) return cfg;
            }
        }
        catch { /* corrupt config -> defaults, never block a test run */ }
        return new RunConfig();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(App.DataDir);
            File.WriteAllText(PathOnDisk, JsonSerializer.Serialize(this,
                new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }
}
