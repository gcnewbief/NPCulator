using System.Diagnostics;
using static NPCulator.Drivers.Native;

namespace NPCulator.Drivers;

/// <summary>Launch/focus/close helpers for the apps the NPC drives.
/// Everything the NPC spawns is tracked so a run can clean up after itself.</summary>
public static class Proc
{
    static Proc() => AllowSetForegroundWindow(ASFW_ANY);   // let us raise target windows

    public static Process? Start(string exe, string args = "", string? workDir = null)
    {
        try
        {
            var psi = new ProcessStartInfo(exe, args)
            { UseShellExecute = true, WorkingDirectory = workDir ?? "" };
            return Process.Start(psi);
        }
        catch { return null; }
    }

    /// <summary>Open a URL/path with the shell default handler (browser, player).</summary>
    public static Process? ShellOpen(string target)
    {
        try
        {
            return Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
        }
        catch { return null; }
    }

    /// <summary>Wait until the process has a visible main window; returns hwnd or 0.</summary>
    public static async Task<IntPtr> WaitMainWindowAsync(Process p, int timeoutMs, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < timeoutMs && !ct.IsCancellationRequested)
        {
            p.Refresh();
            if (p.MainWindowHandle != IntPtr.Zero) return p.MainWindowHandle;
            if (p.HasExited) return IntPtr.Zero;
            await Task.Delay(200, ct);
        }
        return IntPtr.Zero;
    }

    /// <summary>Raise + focus a window. AttachThreadInput sidesteps the
    /// foreground-lock rules that make bare SetForegroundWindow flaky.</summary>
    public static bool Focus(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || !IsWindow(hwnd)) return false;
        ShowWindow(hwnd, SW_RESTORE);
        BringWindowToTop(hwnd);
        uint our = GetCurrentThreadId();
        uint theirs = GetWindowThreadProcessId(hwnd, out _);
        bool attached = theirs != our && AttachThreadInput(our, theirs, true);
        try
        {
            SetActiveWindow(hwnd);
            return SetForegroundWindow(hwnd);
        }
        finally
        {
            if (attached) AttachThreadInput(our, theirs, false);
        }
    }

    /// <summary>WM_CLOSE → wait → kill fallback. Kills are logged by callers.</summary>
    public static async Task CloseGracefullyAsync(Process p, int waitMs = 4000)
    {
        try
        {
            p.Refresh();
            if (p.HasExited) return;
            var hwnd = p.MainWindowHandle;
            if (hwnd != IntPtr.Zero) PostMessage(hwnd, WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
            else p.CloseMainWindow();
            using var cts = new CancellationTokenSource(waitMs);
            await p.WaitForExitAsync(cts.Token).ContinueWith(_ => { });
            if (!p.HasExited) p.Kill(true);
        }
        catch { try { if (!p.HasExited) p.Kill(true); } catch { } }
    }
}
