using System;
using System.Collections.Generic;

public struct KeyEv
{
    public ushort Vk, Scan; public bool Ext, Up;
    public KeyEv(int vk, int scan, bool ext, bool up) { Vk = (ushort)vk; Scan = (ushort)scan; Ext = ext; Up = up; }
}

public class Hotkey
{
    public int Vk { get; set; }
    public int Scan { get; set; }
    public bool Ext { get; set; }
    public int Mods { get; set; }    // 1 Ctrl, 2 Shift, 4 Alt, 8 Win
    public int Presses { get; set; } // 1..3

    public static int ModOf(int vk)
    {
        switch (vk)
        {
            case 0x11: case 0xA2: case 0xA3: return 1;
            case 0x10: case 0xA0: case 0xA1: return 2;
            case 0x12: case 0xA4: case 0xA5: return 4;
            case 0x5B: case 0x5C: return 8;
        }
        return 0;
    }
    // Some laptop special keys all report code 0xFF and differ only by scan code.
    public bool Is(KeyEv e) { return e.Vk == Vk && (Vk != 0xFF || e.Scan == Scan); }
}

/// Counts presses of the hotkey. No Windows calls in here, so the tests can drive it.
/// A plain key's early presses are held back and replayed if the sequence isn't finished,
/// otherwise double-tapping a key would leave a stray character in the password box.
public class Taps
{
    public const int Gap = 450, Stale = 1500; // a held key repeats within a second, so a longer silence means its release was missed
    public Hotkey Key;
    public Action Fire;
    public Action<List<KeyEv>> Inject;
    public Action<bool> Timer;          // true: (re)start a Gap-long timer that calls Expire; false: stop it
    public Func<int> ModsHeld;
    public Func<bool> MouseUsed;        // has a mouse button been pressed since the last call?

    static readonly KeyEv MaskDown = new KeyEv(0xE8, 0, false, false), MaskUp = new KeyEv(0xE8, 0, false, true);
    readonly List<KeyEv> pending = new List<KeyEv>();
    int count; long last, seen; bool down, swallowed, clean;

    public bool Idle(long now) { return pending.Count == 0 && (!down || now - seen > Stale); }

    /// Returns true when the event must be hidden from other programs.
    public bool On(KeyEv e, long now, bool ownWindow)
    {
        if (!Key.Is(e)) return Other(e);
        bool repeat = !e.Up && down && now - seen <= Stale;
        if (!e.Up && !repeat) swallowed = false;
        seen = now;
        down = !e.Up;
        return Hotkey.ModOf(Key.Vk) != 0 ? Modifier(e, now, repeat, ownWindow) : Plain(e, now, repeat, ownWindow);
    }

    bool Plain(KeyEv e, long now, bool repeat, bool ownWindow)
    {
        if (e.Up)
        {
            if (!swallowed) return false;
            swallowed = false;
            if (pending.Count > 0) pending.Add(e);
            return true;
        }
        if (repeat) return swallowed;
        if (ownWindow || ModsHeld() != Key.Mods) { Flush(); return false; }
        if (now - last > Gap) count = 0;
        last = now;
        if (++count >= Key.Presses) 
        {
            Reset(); swallowed = true;
            if (Key.Mods != 0) Inject(new List<KeyEv> { MaskDown, MaskUp }); // or Windows sees Win or Alt tapped alone
            Fire();
            return true;
        }
        if (Key.Mods != 0) return false; // combinations don't type a character, let the early ones through
        pending.Add(e);
        swallowed = true;
        Timer(true);
        return true;
    }

    bool Modifier(KeyEv e, long now, bool repeat, bool ownWindow)
    {
        if (!e.Up)
        {
            if (repeat) return false;
            clean = !ownWindow && ModsHeld() == 0;
            MouseUsed();
            if (now - last > Gap) count = 0;
            last = now;
            if (pending.Count > 0) Timer(true); // this press is under way, let its release decide
            return false;
        }
        if (!clean || now - last > Gap || MouseUsed()) { count = 0; clean = false; return false; }
        clean = false;
        last = now;
        bool side = (Hotkey.ModOf(e.Vk) & 12) != 0; // Alt opens menus and Win opens Start when tapped alone
        bool done = ++count >= Key.Presses;
        if (done) Reset();
        if (side)
        {
            Inject(new List<KeyEv> { MaskDown, MaskUp, e });
            if (!done) { pending.Add(new KeyEv(e.Vk, e.Scan, e.Ext, false)); pending.Add(e); Timer(true); }
        }
        if (done) Fire();
        return side;
    }

    bool Other(KeyEv e)
    {
        if (!e.Up) clean = false;
        if (pending.Count > 0)
        {
            if (e.Up && Hotkey.ModOf(Key.Vk) != 0) return false;
            Flush();
            Inject(new List<KeyEv> { e }); // behind the replayed keys, to keep the typing order
            return true;
        }
        if (!e.Up && Hotkey.ModOf(e.Vk) == 0) count = 0;
        return false;
    }

    public void Expire() { Flush(); }

    void Flush()
    {
        var keys = new List<KeyEv>(pending);
        bool drop = down && Hotkey.ModOf(Key.Vk) != 0; // replaying a tap would release a modifier being held right now
        Reset();
        if (pending.Count == 0) swallowed = false;
        if (keys.Count > 0 && !drop) Inject(keys);
    }

    void Reset() { pending.Clear(); count = 0; Timer(false); }
}
