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
            // UseShellExecute=false: with shell resolution, soffice.bin is
            // treated as a .bin *document* (no association → "Open with" picker)
            var psi = new ProcessStartInfo(exe, args)
            { UseShellExecute = false, WorkingDirectory = workDir ?? "" };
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

    /// <summary>Focus hwnd and verify it actually became the foreground
    /// window — SetForegroundWindow can silently lose to foreground-lock,
    /// and typing without this check injects into whatever IS foreground
    /// (seen: NPC typing a paragraph into the IDE).</summary>
    public static async Task<bool> EnsureForegroundAsync(IntPtr hwnd,
        int timeoutMs, CancellationToken ct)
    {
        var until = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (DateTime.UtcNow < until)
        {
            if (!IsWindow(hwnd)) return false;
            if (GetForegroundWindow() == hwnd) return true;
            Focus(hwnd);
            try { await Task.Delay(250, ct); }
            catch (OperationCanceledException) { return false; }
        }
        return GetForegroundWindow() == hwnd;
    }

    /// <summary>Visible top-level windows owned by pid, excluding one hwnd —
    /// used to find modal dialogs blocking the main window.</summary>
    public static List<IntPtr> ProcessWindows(uint pid, IntPtr except)
    {
        var found = new List<IntPtr>();
        EnumWindows((h, _) =>
        {
            if (h != except && IsWindowVisible(h))
            {
                GetWindowThreadProcessId(h, out uint wpid);
                if (wpid == pid) found.Add(h);
            }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    public static string WindowTitle(IntPtr hwnd)
    {
        var sb = new System.Text.StringBuilder(256);
        GetWindowTextW(hwnd, sb, sb.Capacity);
        return sb.ToString();
    }

    /// <summary>Dismiss modal dialogs owned by the process (missing-fonts,
    /// tips, update nags): focus each extra window and send Esc, then Enter —
    /// CAD/office apps accept either. Two passes, then verify gone.</summary>
    public static async Task<int> DismissDialogsAsync(Process p, IntPtr mainHwnd,
        InputDriver input, CancellationToken ct)
    {
        int dismissed = 0;
        for (int pass = 0; pass < 2 && !p.HasExited; pass++)
        {
            var dlgs = ProcessWindows((uint)p.Id, mainHwnd);
            if (dlgs.Count == 0) break;
            foreach (var d in dlgs)
            {
                Focus(d);
                try
                {
                    await input.KeyAsync(0x1B, ct);          // Esc
                    await Task.Delay(350, ct);
                    if (IsWindow(d)) { Focus(d); await input.KeyAsync(0x0D, ct); } // Enter
                    await Task.Delay(350, ct);
                }
                catch (OperationCanceledException) { return dismissed; }
                if (!IsWindow(d)) dismissed++;
            }
        }
        return dismissed;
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
