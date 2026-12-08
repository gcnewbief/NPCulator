using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace NPCulator.Drivers;

/// <summary>
/// Discovers the ArtCraft suite via the launcher's own state files:
///   %LOCALAPPDATA%\ArtCraft Launcher\feed.json      — catalog of known apps
///   %LOCALAPPDATA%\ArtCraft Launcher\releases.json  — what's actually installed
///   %LOCALAPPDATA%\ArtCraft\versions\<app>\<ver>\   — payload location
/// The launcher is GUI-only (no install CLI), so "install" = ask the user and
/// open the launcher for a human click — the NPC never silently installs.
/// </summary>
public static class CraftApps
{
    private static string LauncherDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ArtCraft Launcher");
    private static string VersionsDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "ArtCraft", "versions");

    /// <summary>App ids the launcher knows about, installed or not.</summary>
    public static List<string> Catalog()
    {
        var apps = new List<string>();
        try
        {
            using var doc = JsonDocument.Parse(
                File.ReadAllText(Path.Combine(LauncherDir, "feed.json")));
            if (doc.RootElement.TryGetProperty("release_info", out var ri)
                && ri.TryGetProperty("apps", out var a) && a.ValueKind == JsonValueKind.Object)
                apps.AddRange(a.EnumerateObject().Select(p => p.Name));
        }
        catch { }
        return apps;
    }

    /// <summary>Installed apps → newest exe path under versions\<app>\<ver>\.</summary>
    public static Dictionary<string, string> Installed()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!Directory.Exists(VersionsDir)) return map;
        foreach (var appDir in Directory.GetDirectories(VersionsDir))
        {
            string app = Path.GetFileName(appDir);
            var exes = Directory.GetDirectories(appDir)
                .OrderByDescending(d => d)          // version dirs sort newest-first
                .SelectMany(d => Directory.GetFiles(d, "*.exe", SearchOption.AllDirectories))
                .Where(e => !Path.GetFileName(e).Contains("unins", StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (exes.Count > 0) map[app] = exes[0];
        }
        return map;
    }

    public static string? LauncherExe()
    {
        foreach (var c in new[]
        {
            @"C:\Apps\ArtCraft Launcher\artcraft-launcher.exe",
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Programs", "ai.storyteller.artcraft-launcher", "artcraft-launcher.exe"),
        })
            if (File.Exists(c)) return c;
        return null;
    }

    /// <summary>Open the launcher so the operator can click Install.
    /// Returns false when no launcher is present.</summary>
    public static bool OpenLauncherForInstall()
    {
        var exe = LauncherExe();
        if (exe is null) return false;
        Proc.ShellOpen(exe);
        return true;
    }

    /// <summary>Launch an installed craft app. Pass-through for a future
    /// CLI/MCP surface — the skills repo advertises external driveability.</summary>
    public static Process? Launch(string app, string args = "")
        => Installed().TryGetValue(app, out var exe) ? Proc.Start(exe, args) : null;
}
