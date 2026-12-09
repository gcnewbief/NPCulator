namespace NPCulator.Drivers;

/// <summary>
/// SendInput wrapper with human-ish cadence. Everything injected here is
/// flagged LLMHF_INJECTED/LLKHF_INJECTED, which is what lets the
/// HumanInputDetector tell us apart from a real person.
/// </summary>
public sealed class InputDriver
{
    private readonly Func<int, CancellationToken, Task> _delay;

    /// <param name="delay">async sleep that also honours the pause gate</param>
    public InputDriver(Func<int, CancellationToken, Task> delay) => _delay = delay;

    // ---------- keyboard ----------

    /// <summary>Type text with per-key jitter and occasional typos that get
    /// backspaced out — reads as a person typing, not a paste.</summary>
    public async Task TypeTextAsync(string text, Random rng, CancellationToken ct,
        double wpm = 55, double typoRate = 0.04)
    {
        int baseMs = Math.Max(30, (int)(60000.0 / (wpm * 5)));   // ~ms/char
        foreach (char c in text)
        {
            ct.ThrowIfCancellationRequested();

            if (rng.NextDouble() < typoRate && char.IsLetter(c))
            {
                char wrong = (char)('a' + rng.Next(26));
                await TapCharAsync(wrong, ct);
                await _delay(rng.Next(120, 420), ct);            // "notice the mistake"
                await KeyAsync(0x08, ct);                        // VK_BACK
            }

            if (c is '\r') continue;
            if (c is '\n') { await KeyAsync(0x0D, ct); }         // VK_RETURN
            else await TapCharAsync(c, ct);

            // occasional "thinking" pause after punctuation
            int pause = (c is '.' or '!' or '?' or ',' or ';')
                ? baseMs * rng.Next(1, 6)
                : (int)(baseMs * (0.4 + rng.NextDouble() * 1.4));
            await _delay(pause, ct);
        }
    }

    public Task TapCharAsync(char c, CancellationToken ct)
    {
        if (c is '\n') return KeyAsync(0x0D, ct);
        var down = Key(Native.KEYEVENTF_UNICODE, (ushort)c, 0);
        var up = Key(Native.KEYEVENTF_UNICODE | Native.KEYEVENTF_KEYUP, (ushort)c, 0);
        Native.SendInput(2, new[] { down, up }, System.Runtime.InteropServices.Marshal.SizeOf<Native.INPUT>());
        return Task.CompletedTask;
    }

    public Task KeyAsync(ushort vk, CancellationToken ct)
    {
        var down = Key(0, 0, vk);
        var up = Key(Native.KEYEVENTF_KEYUP, 0, vk);
        Native.SendInput(2, new[] { down, up }, System.Runtime.InteropServices.Marshal.SizeOf<Native.INPUT>());
        return Task.CompletedTask;
    }

    /// <summary>Hold modifier(s), tap key, release — e.g. Ctrl+S.</summary>
    public Task ComboAsync(ushort vk, CancellationToken ct, params ushort[] mods)
    {
        var seq = new List<Native.INPUT>();
        foreach (var m in mods) seq.Add(Key(0, 0, m));
        seq.Add(Key(0, 0, vk));
        seq.Add(Key(Native.KEYEVENTF_KEYUP, 0, vk));
        foreach (var m in mods.Reverse()) seq.Add(Key(Native.KEYEVENTF_KEYUP, 0, m));
        Native.SendInput((uint)seq.Count, seq.ToArray(),
            System.Runtime.InteropServices.Marshal.SizeOf<Native.INPUT>());
        return Task.CompletedTask;
    }

    // ---------- mouse ----------

    /// <summary>Move in visible interpolated steps — watching testers see the
    /// cursor travel, not teleport.</summary>
    public async Task MouseMoveToAsync(int x, int y, CancellationToken ct, int steps = 12)
    {
        Native.GetCursorPos(out var from);
        for (int i = 1; i <= steps; i++)
        {
            ct.ThrowIfCancellationRequested();
            // slight ease-out so it doesn't look robotic
            double t = 1 - Math.Pow(1 - (double)i / steps, 1.7);
            Native.SetCursorPos(
                from.x + (int)((x - from.x) * t),
                from.y + (int)((y - from.y) * t));
            await _delay(12, ct);   // gate-aware — pauses under human input
        }
    }

    public Task ClickAsync(CancellationToken ct)
    {
        var down = Mouse(Native.MOUSEEVENTF_LEFTDOWN);
        var up = Mouse(Native.MOUSEEVENTF_LEFTUP);
        Native.SendInput(2, new[] { down, up }, System.Runtime.InteropServices.Marshal.SizeOf<Native.INPUT>());
        return Task.CompletedTask;
    }

    /// <summary>Single button event — compose a drag with MouseMoveToAsync.</summary>
    public Task MouseBtnAsync(uint flags)
    {
        var e = Mouse(flags);
        Native.SendInput(1, new[] { e }, System.Runtime.InteropServices.Marshal.SizeOf<Native.INPUT>());
        return Task.CompletedTask;
    }

    public Task ScrollAsync(int notches, CancellationToken ct)
    {
        var e = Mouse(Native.MOUSEEVENTF_WHEEL, (uint)(120 * notches));
        Native.SendInput(1, new[] { e }, System.Runtime.InteropServices.Marshal.SizeOf<Native.INPUT>());
        return Task.CompletedTask;
    }

    // ---------- marshalling ----------

    private static Native.INPUT Key(uint flags, ushort scan, ushort vk) => new()
    {
        type = Native.INPUT_KEYBOARD,
        u = new Native.INPUTUNION { ki = new Native.KEYBDINPUT { wVk = vk, wScan = scan, dwFlags = flags } }
    };

    private static Native.INPUT Mouse(uint flags, uint data = 0) => new()
    {
        type = Native.INPUT_MOUSE,
        u = new Native.INPUTUNION { mi = new Native.MOUSEINPUT { dwFlags = flags, mouseData = data } }
    };
}
