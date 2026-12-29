using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

static class Win
{
    public static readonly IntPtr Mine = (IntPtr)0x47484F53; // marks keys we send ourselves

    [StructLayout(LayoutKind.Sequential)] struct KEYBDINPUT { public ushort vk, scan; public uint flags, time; public IntPtr extra; }
    [StructLayout(LayoutKind.Sequential)] struct MOUSEINPUT { public int dx, dy; public uint data, flags, time; public IntPtr extra; }
    [StructLayout(LayoutKind.Explicit)] struct UNION { [FieldOffset(0)] public KEYBDINPUT k; [FieldOffset(0)] public MOUSEINPUT m; }
    [StructLayout(LayoutKind.Sequential)] struct INPUT { public uint type; public UNION u; }
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
    [StructLayout(LayoutKind.Sequential)] struct MONITORINFO { public int size; public RECT monitor, work; public uint flags; }

    [DllImport("user32.dll", SetLastError = true)] static extern uint SendInput(uint n, INPUT[] i, int size);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool AttachThreadInput(uint a, uint b, bool on);
    [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] public static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetKeyNameText(int l, StringBuilder s, int n);
    [DllImport("user32.dll")] static extern uint MapVirtualKey(uint c, uint t);
    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int t, uint flags);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr h, uint f);
    [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr m, ref MONITORINFO i);
    [DllImport("comctl32.dll", EntryPoint = "#410")] static extern bool SetWindowSubclass(IntPtr h, SubclassProc proc, IntPtr id, IntPtr data);
    [DllImport("comctl32.dll", EntryPoint = "#413")] static extern IntPtr DefSubclassProc(IntPtr h, int message, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromRect(ref RECT r, uint f);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr h, int i, int v);
    [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(IntPtr h, uint key, byte alpha, uint flags);
    [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr h, int a, ref int v, int size);
    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("advapi32.dll")] static extern bool OpenProcessToken(IntPtr p, uint access, out IntPtr t);
    [DllImport("advapi32.dll")] static extern bool GetTokenInformation(IntPtr t, int cls, out int v, int len, out int ret);

    public static void Send(IEnumerable<KeyEv> keys)
    {
        var a = keys.Select(k => new INPUT { type = 1, u = new UNION { k = new KEYBDINPUT { vk = k.Vk, scan = k.Scan, flags = (k.Ext ? 1u : 0) | (k.Up ? 2u : 0), extra = Mine } } }).ToArray();
        SendInput((uint)a.Length, a, Marshal.SizeOf(typeof(INPUT)));
    }

    static bool SendChar(char c)
    {
        var down = new INPUT { type = 1, u = new UNION { k = new KEYBDINPUT { scan = c, flags = 4, extra = Mine } } };
        var up = new INPUT { type = 1, u = new UNION { k = new KEYBDINPUT { scan = c, flags = 4 | 2, extra = Mine } } };
        return SendInput(2, new[] { down, up }, Marshal.SizeOf(typeof(INPUT))) == 2;
    }

    static void Press(ushort vk)
    {
        ushort scan = (ushort)MapVirtualKey(vk, 0);
        Send(new[] { new KeyEv(vk, scan, false, false), new KeyEv(vk, scan, false, true) });
    }

    public static int ModsHeld()
    {
        Func<int, bool> on = vk => (GetAsyncKeyState(vk) & 0x8000) != 0;
        return (on(0x11) ? 1 : 0) | (on(0x10) ? 2 : 0) | (on(0x12) ? 4 : 0) | (on(0x5B) || on(0x5C) ? 8 : 0);
    }

    public static bool IsOurs(IntPtr h) { uint pid; GetWindowThreadProcessId(h, out pid); return pid == (uint)Process.GetCurrentProcess().Id; }

    /// A real window someone could be typing in: not the desktop, the taskbar or ourselves.
    public static bool IsTarget(IntPtr h)
    {
        if (h == IntPtr.Zero || !IsWindow(h) || IsOurs(h)) return false;
        var s = new StringBuilder(64); GetClassName(h, s, 64);
        return !new[] { "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "Progman", "WorkerW", "TopLevelWindowForOverflowXamlIsland", "NotifyIconOverflowWindow" }.Contains(s.ToString());
    }

    [StructLayout(LayoutKind.Sequential)] struct LASTINPUTINFO { public int size; public uint time; }
    [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LASTINPUTINFO i);
    /// Time since the keyboard or mouse was last used in any program.
    public static TimeSpan Idle()
    {
        var i = new LASTINPUTINFO { size = Marshal.SizeOf(typeof(LASTINPUTINFO)) };
        return GetLastInputInfo(ref i) ? TimeSpan.FromMilliseconds(unchecked((uint)Environment.TickCount - i.time)) : TimeSpan.MaxValue;
    }

    /// The icon of the program a window belongs to, or null.
    public static System.Windows.Media.ImageSource ProgramIcon(IntPtr h)
    {
        try
        {
            uint pid; GetWindowThreadProcessId(h, out pid);
            using (var p = Process.GetProcessById((int)pid))
            using (var i = System.Drawing.Icon.ExtractAssociatedIcon(p.MainModule.FileName))
                return System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(i.Handle, System.Windows.Int32Rect.Empty, System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
        }
        catch (Exception) { return null; } // protected or already closed: the title alone will do
    }

    public static string Title(IntPtr h) { var s = new StringBuilder(200); GetWindowText(h, s, 200); return s.ToString(); }

    /// Windows silently discards keys sent from a normal program to one running as administrator.
    public static bool RunsAboveUs(IntPtr h)
    {
        uint pid; GetWindowThreadProcessId(h, out pid);
        return Elevated(pid) && !Elevated((uint)Process.GetCurrentProcess().Id);
    }

    static bool Elevated(uint pid)
    {
        IntPtr p = OpenProcess(0x1000, false, pid), t;
        if (p == IntPtr.Zero) return true;
        try
        {
            if (!OpenProcessToken(p, 8, out t)) return true;
            int v, ret;
            bool ok = GetTokenInformation(t, 20, out v, 4, out ret);
            CloseHandle(t);
            return !ok || v != 0;
        }
        finally { CloseHandle(p); }
    }

    public static bool Activate(IntPtr h)
    {
        if (SetForegroundWindow(h) && GetForegroundWindow() == h) return true;
        // Windows blocks background programs from taking focus unless they share input state with the front window.
        uint pid, front = GetWindowThreadProcessId(GetForegroundWindow(), out pid), me = GetCurrentThreadId();
        if (front == 0 || front == me) return SetForegroundWindow(h);
        AttachThreadInput(me, front, true);
        try { SetForegroundWindow(h); } finally { AttachThreadInput(me, front, false); }
        return GetForegroundWindow() == h;
    }

    /// Puts the window in the upper middle of the screen that `near` is on.
    public static void Place(IntPtr h, IntPtr near, int? left, int? top)
    {
        var i = new MONITORINFO { size = Marshal.SizeOf(typeof(MONITORINFO)) };
        if (left != null && top != null)
        {
            RECT s = Rect(h), grip = new RECT { L = left.Value + 40, T = top.Value + 10, R = left.Value + s.R - s.L - 40, B = top.Value + 40 };
            if (MonitorFromRect(ref grip, 0) != IntPtr.Zero) { SetWindowPos(h, IntPtr.Zero, left.Value, top.Value, 0, 0, 0x15); return; } // where the user put it, if its top can still be reached
        }
        if (!GetMonitorInfo(MonitorFromWindow(near, 1), ref i)) return;
        SetWindowPos(h, IntPtr.Zero, i.work.L + 40, i.work.T + 40, 0, 0, 0x15); // first onto that screen, so its scaling applies
        RECT r; GetWindowRect(h, out r);
        SetWindowPos(h, IntPtr.Zero, i.work.L + (i.work.R - i.work.L - (r.R - r.L)) / 2, i.work.T + Math.Max(0, (i.work.B - i.work.T - (r.B - r.T)) / 4), 0, 0, 0x15);
    }

    public static RECT Rect(IntPtr h) { RECT r; GetWindowRect(h, out r); return r; }

    /// The part of the window's screen that the taskbar leaves free.
    public static RECT Work(IntPtr h)
    {
        var i = new MONITORINFO { size = Marshal.SizeOf(typeof(MONITORINFO)) };
        GetMonitorInfo(MonitorFromWindow(h, 1), ref i);
        return i.work;
    }

    /// Moves the window up if its bottom is below the screen.
    public static void Lift(IntPtr h)
    {
        RECT r = Rect(h), w = Work(h);
        if (r.B > w.B && r.T > w.T) SetWindowPos(h, IntPtr.Zero, r.L, Math.Max(w.T, w.B - (r.B - r.T)), 0, 0, 0x15);
    }

    /// Which edge or corner a point on the screen is on, as WM_NCHITTEST wants it; 0 for none.
    public static int Edge(IntPtr h, int x, int y, int band)
    {
        RECT r = Rect(h);
        int near = band * 2; // corners are easier to catch than edges
        bool l = x < r.L + band, t = y < r.T + band, rt = x >= r.R - band, b = y >= r.B - band;
        if (!l && !t && !rt && !b) return 0;
        bool cl = x < r.L + near, ct = y < r.T + near, cr = x >= r.R - near, cb = y >= r.B - near;
        return ct && cl ? 13 : ct && cr ? 14 : cb && cl ? 16 : cb && cr ? 17 : l ? 10 : rt ? 11 : t ? 12 : 15;
    }

    /// Windows ignores a drag on an edge unless the window has this style.
    public static void Sizable(IntPtr h)
    {
        SetWindowSubclass(h, keep, (IntPtr)1, IntPtr.Zero);
        SetWindowLong(h, -16, GetWindowLong(h, -16)); // keep() adds it
        SetWindowPos(h, IntPtr.Zero, 0, 0, 0, 0, 0x37);
    }

    /// Makes the whole window see-through. WPF's own way needs a kind of window that is slow to animate and has no shadow.
    public static void Fade(IntPtr h, int percent)
    {
        see = percent < 100;
        SetWindowLong(h, -20, GetWindowLong(h, -20) & ~Layered); // keep() puts it back if wanted
        if (percent < 100) SetLayeredWindowAttributes(h, 0, (byte)(percent * 255 / 100), 2);
    }
    const int Layered = 0x80000;
    static bool see;
    delegate IntPtr SubclassProc(IntPtr h, int message, IntPtr w, IntPtr l, IntPtr id, IntPtr data);
    /// Runs after WPF whenever a style is being set (WM_STYLECHANGING). WPF takes the see-through style off every ordinary window; this puts it back.
    static readonly SubclassProc keep = (h, message, w, l, id, data) =>
    {
        var result = DefSubclassProc(h, message, w, l);
        if (message == 0x7C && w.ToInt64() == -20 && see) Marshal.WriteInt32(l, 4, Marshal.ReadInt32(l, 4) | Layered);
        if (message == 0x7C && w.ToInt64() == -16) Marshal.WriteInt32(l, 4, Marshal.ReadInt32(l, 4) | 0x40000); // WS_THICKFRAME
        return result;
    };

    /// Types each field into the target, with Tab between them and Enter at the end if wanted.
    /// Stops at once if another window comes to the front. Returns null or what went wrong.
    public static string Type(IntPtr target, string[] fields, bool enter)
    {
        var sw = Stopwatch.StartNew();
        SetForegroundWindow(target);
        while (GetForegroundWindow() != target || ModsHeld() != 0 || (GetAsyncKeyState(0x0D) & 0x8000) != 0)
        {
            if (sw.ElapsedMilliseconds > 1500) return "Couldn't get back to that window. Nothing was typed.";
            Thread.Sleep(10);
        }
        Thread.Sleep(80); // let the program give focus back to its text box
        const string left = "Another window came to the front, so typing stopped.";
        for (int i = 0; i < fields.Length; i++)
        {
            if (i > 0)
            {
                if (GetForegroundWindow() != target) return left;
                Press(0x09);
                Thread.Sleep(120); // let the next box take focus
            }
            foreach (char c in fields[i])
            {
                if (GetForegroundWindow() != target) return left;
                if (!SendChar(c)) return "Windows blocked the typing.";
                Thread.Sleep(6); // some programs drop characters that arrive in one burst
            }
        }
        if (!enter) return null;
        Thread.Sleep(60);
        if (GetForegroundWindow() != target) return left;
        Press(0x0D);
        return null;
    }

    public static string KeyName(Hotkey k)
    {
        var s = "";
        if ((k.Mods & 1) != 0) s += "Ctrl + ";
        if ((k.Mods & 2) != 0) s += "Shift + ";
        if ((k.Mods & 4) != 0) s += "Alt + ";
        if ((k.Mods & 8) != 0) s += "Win + ";
        switch (k.Vk)
        {
            case 0xA0: return s + "Left Shift";
            case 0xA1: return s + "Right Shift";
            case 0xA2: return s + "Left Ctrl";
            case 0xA3: return s + "Right Ctrl";
            case 0xA4: return s + "Left Alt";
            case 0xA5: return s + "Right Alt";
            case 0x5B: return s + "Left Win";
            case 0x5C: return s + "Right Win";
            case 0x13: return s + "Pause";
        }
        int scan = k.Scan != 0 ? k.Scan : (int)MapVirtualKey((uint)k.Vk, 0);
        var b = new StringBuilder(64);
        bool media = k.Vk >= 0xA6 && k.Vk <= 0xB7; // media keys have misleading scan-code names
        if (!media && k.Vk != 0xFF && GetKeyNameText(scan << 16 | (k.Ext ? 1 << 24 : 0), b, 64) > 0)
            return s + (b.Length > 1 && b.ToString() == b.ToString().ToUpper() && b.Length > 3 ? System.Globalization.CultureInfo.InvariantCulture.TextInfo.ToTitleCase(b.ToString().ToLower()) : b.ToString());
        if (k.Vk == 0xFF) return s + "Special key " + k.Scan;
        return s + System.Text.RegularExpressions.Regex.Replace(((System.Windows.Forms.Keys)k.Vk).ToString(), "(?<=[a-z])(?=[A-Z])", " ");
    }
}

/// Watches the keyboard from its own thread, so a busy window never delays the user's typing.
class KeyWatcher
{
    delegate IntPtr Proc(int code, IntPtr w, IntPtr l);
    [StructLayout(LayoutKind.Sequential)] struct KBD { public int vk, scan, flags, time; public IntPtr extra; }
    [DllImport("user32.dll", SetLastError = true)] static extern IntPtr SetWindowsHookEx(int id, Proc p, IntPtr mod, uint thread);
    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr h, int code, IntPtr w, IntPtr l);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string n);

    readonly Taps taps;
    readonly Proc proc;
    IntPtr hook;
    volatile Hotkey next;               // set by the UI, picked up on the watcher thread
    volatile Action<Hotkey> capture;
    int capMods; KeyEv capMod;
    bool altGr; // the fake Ctrl of an AltGr layout is down

    public KeyWatcher(Hotkey key, Action<IntPtr> fired)
    {
        proc = OnKey;
        taps = new Taps { Key = key, Inject = Win.Send, ModsHeld = ModsHeld, MouseUsed = MouseUsed, Fire = () => fired(Win.GetForegroundWindow()) };
        var t = new Thread(Run) { IsBackground = true, Name = "keys", Priority = ThreadPriority.Highest };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
    }

    public Hotkey Key { set { next = value; } }
    /// The next key or combination goes to `done` instead of to Windows. Null cancels.
    public void Capture(Action<Hotkey> done) { capMods = 0; capture = done; }

    static long Now { get { return Environment.TickCount & 0x7FFFFFFF; } }

    int ModsHeld()
    {
        int m = Win.ModsHeld();
        return altGr && Win.GetAsyncKeyState(0xA3) >= 0 ? m & ~1 : m;
    }

    void Run()
    {
        var tap = new System.Windows.Forms.Timer { Interval = Taps.Gap };
        tap.Tick += (s, e) => taps.Expire();
        taps.Timer = on => { tap.Stop(); if (on) tap.Start(); };
        Hook();
        // Windows drops a hook without telling anyone if it is ever slow to answer (sleep, heavy load), so renew it.
        var renew = new System.Windows.Forms.Timer { Interval = 30000, Enabled = true };
        renew.Tick += (s, e) => { if (taps.Idle(Now) && capture == null) Hook(); };
        System.Windows.Forms.Application.Run();
    }

    void Hook()
    {
        IntPtr old = hook;
        IntPtr h = SetWindowsHookEx(13, proc, GetModuleHandle(null), 0);
        if (h == IntPtr.Zero) return;
        hook = h;
        if (old != IntPtr.Zero) UnhookWindowsHookEx(old);
    }

    static bool MouseUsed()
    {
        bool used = false;
        foreach (int b in new[] { 1, 2, 4, 5, 6 }) used |= Win.GetAsyncKeyState(b) != 0;
        return used;
    }

    IntPtr OnKey(int code, IntPtr w, IntPtr l)
    {
        if (code == 0)
        {
            var k = (KBD)Marshal.PtrToStructure(l, typeof(KBD));
            var e = new KeyEv(k.vk, k.scan, (k.flags & 1) != 0, (k.flags & 0x80) != 0);
            bool ctrlOfAltGr = k.vk == 0xA2 && k.scan == 0x21D; // some layouts send a fake Ctrl with the right Alt key
            if (k.vk == 0xA2) altGr = ctrlOfAltGr && !e.Up;
            if (k.extra != Win.Mine && k.vk != 0xE7 && !ctrlOfAltGr)
            {
                var cap = capture;
                if (cap != null) { if (Captured(e, cap)) return (IntPtr)1; }
                else
                {
                    if (next != null && taps.Idle(Now)) { taps.Key = next; next = null; }
                    if (taps.On(e, Now, Win.IsOurs(Win.GetForegroundWindow()))) return (IntPtr)1;
                }
            }
        }
        return CallNextHookEx(IntPtr.Zero, code, w, l);
    }

    bool Captured(KeyEv e, Action<Hotkey> done)
    {
        if (!e.Up && Win.GetAsyncKeyState(e.Vk) < 0) return false; // auto-repeat of a key Windows already saw go down
        int mod = Hotkey.ModOf(e.Vk);
        if (mod != 0 && !e.Up) { capMods |= mod; capMod = e; return true; }
        if (e.Up && (mod == 0 || (capMods & mod) == 0)) return false; // released a key pressed before we started
        capture = null;
        done(mod != 0
            ? new Hotkey { Vk = capMod.Vk, Scan = capMod.Scan, Ext = capMod.Ext }
            : new Hotkey { Vk = e.Vk, Scan = e.Scan, Ext = e.Ext, Mods = capMods | ModsHeld() });
        return true;
    }
}
