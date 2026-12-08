using static NPCulator.Drivers.Native;

namespace NPCulator.Drivers;

/// <summary>
/// Low-level keyboard/mouse hooks on a dedicated message-pump thread.
/// Our own SendInput arrives flagged LLKHF_INJECTED / LLMHF_INJECTED — anything
/// WITHOUT the flag is a real human touching the machine, which fires
/// HumanInput (auto-pause) and feeds the triple-Esc panic-stop counter.
/// </summary>
public sealed class HumanInputDetector : IDisposable
{
    public event Action? HumanInput;        // throttled, ≥400 ms apart
    public event Action? PanicStop;         // 3 real Esc presses inside 2 s

    private Thread? _thread;
    private uint _threadId;
    private IntPtr _kbdHook, _mouseHook;
    private LowLevelProc? _kbdProc, _mouseProc;   // keep delegates rooted
    private DateTime _lastFire = DateTime.MinValue;
    private readonly Queue<DateTime> _escPresses = new();
    private volatile bool _running;

    public void Start()
    {
        _running = true;
        var ready = new ManualResetEventSlim();
        _thread = new Thread(() => HookLoop(ready)) { IsBackground = true, Name = "npc-input-watch" };
        _thread.Start();
        ready.Wait(3000);
    }

    private void HookLoop(ManualResetEventSlim ready)
    {
        _threadId = GetCurrentThreadId();
        _kbdProc = KbdProc;
        _mouseProc = MouseProc;
        IntPtr mod = GetModuleHandle(null);
        _kbdHook = SetWindowsHookEx(WH_KEYBOARD_LL, _kbdProc, mod, 0);
        _mouseHook = SetWindowsHookEx(WH_MOUSE_LL, _mouseProc, mod, 0);
        ready.Set();

        while (_running && GetMessage(out var msg, IntPtr.Zero, 0, 0))
        {
            TranslateMessage(in msg);
            DispatchMessage(in msg);
        }

        if (_kbdHook != IntPtr.Zero) UnhookWindowsHookEx(_kbdHook);
        if (_mouseHook != IntPtr.Zero) UnhookWindowsHookEx(_mouseHook);
    }

    private IntPtr KbdProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            var s = System.Runtime.InteropServices.Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
            if ((s.flags & LLKHF_INJECTED) == 0)
            {
                if ((int)wParam is WM_KEYDOWN or WM_SYSKEYDOWN)
                {
                    FireHuman();
                    if (s.vkCode == 0x1B) TrackEsc();   // VK_ESCAPE
                }
            }
        }
        return CallNextHookEx(_kbdHook, nCode, wParam, lParam);
    }

    private IntPtr MouseProc(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0)
        {
            var s = System.Runtime.InteropServices.Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
            const int WM_MOUSEMOVE = 0x200;
            if ((s.flags & (LLMHF_INJECTED | LLMHF_LOWER_IL_INJECTED)) == 0
                && (int)wParam != WM_MOUSEMOVE)     // pure moves are too noisy; clicks/wheel count
            {
                FireHuman();
            }
        }
        return CallNextHookEx(_mouseHook, nCode, wParam, lParam);
    }

    private void FireHuman()
    {
        var now = DateTime.UtcNow;
        if (now - _lastFire < TimeSpan.FromMilliseconds(400)) return;
        _lastFire = now;
        try { HumanInput?.Invoke(); } catch { }
    }

    private void TrackEsc()
    {
        var now = DateTime.UtcNow;
        _escPresses.Enqueue(now);
        while (_escPresses.Count > 0 && now - _escPresses.Peek() > TimeSpan.FromSeconds(2))
            _escPresses.Dequeue();
        if (_escPresses.Count >= 3)
        {
            _escPresses.Clear();
            try { PanicStop?.Invoke(); } catch { }
        }
    }

    public void Dispose()
    {
        _running = false;
        if (_threadId != 0) PostThreadMessage(_threadId, 0x0012 /*WM_QUIT*/, IntPtr.Zero, IntPtr.Zero);
        _thread?.Join(2000);
    }
}
