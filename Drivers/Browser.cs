using System.Diagnostics;
using System.IO;
using Microsoft.Win32;
using static NPCulator.Drivers.Native;

namespace NPCulator.Drivers;

/// <summary>
/// Launch URLs in a *private* window of the machine's default browser — a
/// test machine's browsing history stays clean, and per-window private mode
/// is closer to how the bench wants the NPC to look. Falls back to Edge
/// InPrivate, which every Windows box has.
/// </summary>
public static class Browser
{
    private record Rule(string Flag, bool Cdp = true, string? ExeOverride = null);

    private static readonly (string match, Rule rule)[] Known =
    {
        ("chrome",   new Rule("--incognito")),
        ("brave",    new Rule("--incognito")),
        ("firefox",  new Rule("-private-window", Cdp: false)),
        ("msedge",   new Rule("--inprivate")),
        ("opera",    new Rule("--private")),
        ("vivaldi",  new Rule("--incognito")),
        ("arc",      new Rule("--incognito")),
    };

    /// <summary>Open url in a private window. Returns the spawned process when
    /// we launched the exe directly, null when the shell handled it.</summary>
    public static System.Diagnostics.Process? OpenPrivate(string url)
    {
        var progId = DefaultProgId();
        foreach (var (match, rule) in Known)
        {
            if (!progId.Contains(match, StringComparison.OrdinalIgnoreCase)) continue;
            string? exe = rule.ExeOverride ?? ResolveExe(progId);
            if (exe != null)
                return Proc.Start(exe, $"{rule.Flag} \"{url}\"");
            break;   // recognised browser but couldn't resolve exe → generic
        }
        // guaranteed fallback: Edge exists on every Windows 10/11 box
        var edge = Proc.Start("msedge.exe", $"--inprivate \"{url}\"");
        return edge ?? Proc.ShellOpen(url);
    }

    /// <summary>Open url like <see cref="OpenPrivate"/>, but on Chromium also
    /// return a live CDP debug port. The browser runs on an ISOLATED profile —
    /// essential, not just tidy: --remote-debugging-port is silently ignored
    /// when the flags get handed off to an already-running browser instance,
    /// and we must never expose a debug socket on the user's real profile.
    /// The same reason makes the port reusable across pages: later launches
    /// hand off into our instance and keep the original port.</summary>
    public static (Process? proc, int? cdpPort) OpenPrivateCdp(string url)
    {
        var progId = DefaultProgId();
        foreach (var (match, rule) in Known)
        {
            if (!progId.Contains(match, StringComparison.OrdinalIgnoreCase)) continue;
            string? exe = rule.ExeOverride ?? ResolveExe(progId);
            if (exe == null) break;
            if (!rule.Cdp)
                return (Proc.Start(exe, $"{rule.Flag} \"{url}\""), null);
            int port = FreeTcpPort();
            return (Proc.Start(exe, CdpArgs(rule.Flag, port, url)), port);
        }
        int p2 = FreeTcpPort();
        var edge = Proc.Start("msedge.exe", CdpArgs("--inprivate", p2, url));
        return edge is null ? (Proc.ShellOpen(url), null) : (edge, p2);
    }

    private static string CdpArgs(string privateFlag, int port, string url) =>
        $"{privateFlag} --user-data-dir=\"{Path.Combine(App.DataDir, "npc-browser-profile")}\" " +
        $"--remote-debugging-port={port} --no-first-run " +
        $"--no-default-browser-check \"{url}\"";

    private static int FreeTcpPort()
    {
        var l = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        l.Start();
        int p = ((System.Net.IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return p;
    }

    private static string DefaultProgId()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\Shell\Associations\UrlAssociations\http\UserChoice");
            return k?.GetValue("ProgId") as string ?? "";
        }
        catch { return ""; }
    }

    /// <summary>HKCR\&lt;progid&gt;\shell\open\command → extract the exe path.</summary>
    private static string? ResolveExe(string progId)
    {
        try
        {
            using var k = Registry.ClassesRoot.OpenSubKey($@"{progId}\shell\open\command");
            var cmd = k?.GetValue("") as string ?? "";
            var m = System.Text.RegularExpressions.Regex.Match(cmd, "\"([^\"]+\\.exe)\"");
            if (m.Success) return m.Groups[1].Value;
            var first = cmd.Split(' ')[0];
            return first.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? first : null;
        }
        catch { return null; }
    }

    /// <summary>Does this hwnd belong to a browser process? Used before sending
    /// Ctrl+W/WM_CLOSE — permission/save prompts die with the window, and we
    /// never touch a non-browser window that happens to be foreground.</summary>
    public static bool IsBrowserWindow(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || !IsWindow(hwnd)) return false;
        try
        {
            GetWindowThreadProcessId(hwnd, out uint pid);
            string name = Process.GetProcessById((int)pid).ProcessName;
            return BrowserNames.Any(b =>
                name.Contains(b, StringComparison.OrdinalIgnoreCase));
        }
        catch { return false; }
    }

    private static readonly string[] BrowserNames =
    {
        "msedge", "chrome", "firefox", "brave", "opera", "vivaldi",
        "duckduckgo", "arc", "iexplore", "browser",
    };
}
