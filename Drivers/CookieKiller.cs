using System.Windows.Automation;

namespace NPCulator.Drivers;

/// <summary>
/// Dismiss cookie/consent banners in the browser window: scan the UIA tree
/// for a button whose name reads like a consent action and invoke it.
/// Strong labels ("accept all", "agree", "consent") are preferred over weak
/// ones ("ok", "got it"). Everything is wrapped — UIA on a big page can be
/// slow or fail, and a missed banner just means we scroll past it.
/// </summary>
public static class CookieKiller
{
    private static readonly string[] Strong =
        { "accept", "agree", "consent", "allow", "akzeptieren", "zustimmen",
          "accepter", "alle akzeptieren", "accept all", "i understand" };
    // "close" is deliberately absent — browser chrome exposes tab-strip Close
    // buttons as UIA buttons, and invoking one kills the tab (seen on the bench).
    private static readonly string[] Weak =
        { "got it", "ok", "dismiss", "continue", "verstanden", "weiter" };

    /// <summary>Try to click a consent button in hwnd. Runs on a worker with a
    /// timeout because UIA tree walks can stall on heavy pages.</summary>
    public static async Task<bool> TryDismissAsync(IntPtr hwnd, int timeoutMs = 3500)
    {
        var task = Task.Run(() => ClickConsent(hwnd));
        return await Task.WhenAny(task, Task.Delay(timeoutMs)) == task
            && task.Result;
    }

    private static bool ClickConsent(IntPtr hwnd)
    {
        try
        {
            var win = AutomationElement.FromHandle(hwnd);
            if (win == null) return false;
            // Only scan inside the page document — the window tree also contains
            // browser chrome (tab strip close buttons, window controls) and
            // invoking those has real side effects.
            var doc = win.FindFirst(TreeScope.Descendants,
                new PropertyCondition(AutomationElement.ControlTypeProperty,
                    ControlType.Document));
            if (doc == null) return false;
            var buttons = doc.FindAll(TreeScope.Descendants,
                new PropertyCondition(AutomationElement.ControlTypeProperty,
                    ControlType.Button));
            AutomationElement? fallback = null;
            foreach (AutomationElement b in buttons)
            {
                string? name = null;
                try { name = b.Current.Name; } catch { continue; }
                if (string.IsNullOrWhiteSpace(name) || name.Length > 45) continue;
                string n = name.ToLowerInvariant();
                if (Strong.Any(s => n.Contains(s)))
                    return Invoke(b);
                if (fallback == null && Weak.Any(w => n.Contains(w)))
                    fallback = b;
            }
            return fallback != null && Invoke(fallback);
        }
        catch { return false; }
    }

    private static bool Invoke(AutomationElement el)
    {
        try
        {
            if (el.TryGetCurrentPattern(InvokePattern.Pattern, out var p))
            {
                ((InvokePattern)p).Invoke();
                return true;
            }
        }
        catch { }
        return false;
    }
}
