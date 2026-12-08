using System.Diagnostics;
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
    private record Rule(string Flag, string? ExeOverride = null);

    private static readonly (string match, Rule rule)[] Known =
    {
        ("chrome",   new Rule("--incognito")),
        ("brave",    new Rule("--incognito")),
        ("firefox",  new Rule("-private-window")),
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
