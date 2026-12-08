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

    /// <summary>Apps bundled with this package: &lt;exe-dir&gt;\craft\&lt;app&gt;\.
    /// fetch-craft.py drops the portable builds there; publish ships them
    /// alongside NPCulator.exe, so test machines need nothing installed.</summary>
    public static Dictionary<string, string> Bundled()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string root = Path.Combine(AppContext.BaseDirectory, "craft");
        if (!Directory.Exists(root)) return map;
        foreach (var appDir in Directory.GetDirectories(root))
        {
            string app = Path.GetFileName(appDir);
            var exe = PickGuiExe(app, appDir);
            if (exe != null) map[app] = exe;
        }
        return map;
    }

    /// <summary>The <c>&lt;app&gt;-cli.exe</c> from a bundled app dir — the
    /// tier-2 external-drive surface (scriptable without input injection).</summary>
    public static string? CliExe(string app)
    {
        foreach (var dir in new[] { Path.Combine(AppContext.BaseDirectory, "craft", app),
                                    Path.Combine(VersionsDir, app) })
            if (Directory.Exists(dir))
            {
                var cli = Directory.GetFiles(dir, "*.exe", SearchOption.AllDirectories)
                    .FirstOrDefault(e => Path.GetFileName(e)
                        .Equals($"{app}-cli.exe", StringComparison.OrdinalIgnoreCase));
                if (cli != null) return cli;
            }
        return null;
    }

    /// <summary>GUI exe = basename matching the app, else any non-cli exe.</summary>
    private static string? PickGuiExe(string app, string dir)
    {
        var exes = Directory.GetFiles(dir, "*.exe", SearchOption.AllDirectories)
            .Where(e => !Path.GetFileName(e)
                .Contains("unins", StringComparison.OrdinalIgnoreCase))
            .ToList();
        return exes.FirstOrDefault(e => Path.GetFileNameWithoutExtension(e)
                   .Equals(app, StringComparison.OrdinalIgnoreCase))
            ?? exes.FirstOrDefault(e => !Path.GetFileNameWithoutExtension(e)
                   .EndsWith("-cli", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Installed apps → newest exe path under versions\<app>\<ver>\.
    /// Bundled copies win — they're what the package was tested with.</summary>
    public static Dictionary<string, string> Installed()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (Directory.Exists(VersionsDir))
            foreach (var appDir in Directory.GetDirectories(VersionsDir))
            {
                string app = Path.GetFileName(appDir);
                var exe = Directory.GetDirectories(appDir)
                    .OrderByDescending(d => d)          // version dirs sort newest-first
                    .Select(d => PickGuiExe(app, d))
                    .FirstOrDefault(e => e != null);
                if (exe != null) map[app] = exe;
            }
        foreach (var kv in Bundled()) map[kv.Key] = kv.Value;   // bundled wins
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
