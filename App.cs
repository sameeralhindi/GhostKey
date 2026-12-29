using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Path = System.IO.Path;
using Microsoft.Win32;

[assembly: AssemblyTitle("GhostKey")]
[assembly: AssemblyProduct("GhostKey")]
[assembly: AssemblyDescription("Offline password manager")]
[assembly: AssemblyCompany("Wahaj x Sameer")] // the publisher in Task Manager
[assembly: AssemblyCopyright("Copyright 2026 Wahaj x Sameer")]
[assembly: AssemblyVersion("2026.12.29.1")]
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8", FrameworkDisplayName = ".NET Framework 4.8")]

public class Settings
{
    public string User { get; set; }
    public Hotkey Key { get; set; }
    public int LockMinutes { get; set; }
    public bool Dark { get; set; }
    public bool Professional { get; set; } // the look; false is Fantasy
    public int Fill { get; set; }             // what a click types: 0 the password, 1 the username, Tab and the password, 2 the same and Enter
    public int MakeLength { get; set; }
    public bool MakeSymbols { get; set; }
    public string BackupFolder { get; set; }  // null: off
    public int Opacity { get; set; }          // percent
    public double Width { get; set; }         // the size the user dragged it to; 0: as tall as what is in it
    public double Height { get; set; }
    public int? Left { get; set; }            // where the user dragged it to, in screen pixels; null: near the top of the screen in use
    public int? Top { get; set; }
    public Settings() { Opacity = 100; Key = new Hotkey { Vk = 0xA2, Scan = 0x1D, Presses = 2 }; LockMinutes = 15; MakeLength = 20; MakeSymbols = true; }

    public static Settings Load(string path)
    {
        foreach (var p in new[] { path, path + ".bak" }) try
        {
            var s = new JavaScriptSerializer().Deserialize<Settings>(File.ReadAllText(p));
            if (s != null && s.Key != null && s.Key.Vk > 0 && s.Key.Vk < 256 && s.Key.Presses >= 1 && s.Key.Presses <= 3 && s.LockMinutes >= 0)
            {
                if (!new[] { 12, 16, 20, 32 }.Contains(s.MakeLength)) s.MakeLength = 20;
                s.Opacity = Math.Max(30, Math.Min(100, s.Opacity)); // never too faint to find
                if (!(s.Width >= 200 && s.Width <= 10000 && s.Height >= 100 && s.Height <= 10000)) s.Width = s.Height = 0;
                return s;
            }
        }
        catch (Exception) { } // missing or damaged settings: start from the defaults, the vault is a separate file
        return new Settings();
    }
}

class App
{
    static readonly string Dir = AppDomain.CurrentDomain.BaseDirectory;
    static readonly string VaultPath = Path.Combine(Dir, "vault.ghost"), SettingsPath = Path.Combine(Dir, "settings.json");
    static readonly string RunCommand = "\"" + Assembly.GetExecutingAssembly().Location + "\" --hidden";
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    readonly Window win;
    readonly IntPtr hwnd;
    readonly Settings set;
    readonly KeyWatcher keys;
    readonly System.Windows.Forms.NotifyIcon tray;
    Vault vault;
    Entry editing;
    IntPtr target;
    string view;
    string kind;        // of the entry being added or edited: "", "Card", "Wifi" or "Note"
    string filter = ""; // what the list shows: "" everything, "*" favorites, "#Card" a kind, "/Work" a folder
    string made;        // the last generated password, so a new length or symbol choice can replace it
    string backupNote; bool backupFailed;
    ContextMenu menu;   // the last one opened by a button
    Task backing;       // the running backup, if any
    bool busy, loading, deleteArmed, lockPending;
    bool moving, sized;       // while the user drags the window, and whether an edge was dragged
    Win.RECT before;          // where it was when the drag began
    double natural, zoom;     // the width the look was drawn for, and how much larger or smaller it is shown
    DateTime lastUse = DateTime.UtcNow;

    T Get<T>(string name) where T : class { return (T)win.FindName(name); }
    TextBlock Text(string name) { return Get<TextBlock>(name); }
    TextBox Box(string name) { return Get<TextBox>(name); }
    PasswordBox Pass(string name) { return Get<PasswordBox>(name); }
    void Click(string name, Action a) { Get<Button>(name).Click += (s, e) => a(); }

    [STAThread]
    static void Main(string[] args)
    {
        string id;
        using (var h = SHA256.Create()) id = "GhostKey-" + BitConverter.ToString(h.ComputeHash(Encoding.UTF8.GetBytes(Dir.ToLowerInvariant())), 0, 8);
        bool first;
        EventWaitHandle wake;
        try { wake = new EventWaitHandle(false, EventResetMode.AutoReset, id, out first); }
        catch (UnauthorizedAccessException) { MessageBox.Show("GhostKey is already running as administrator. Use its hotkey or tray icon.", "GhostKey"); return; }
        if (!first) { wake.Set(); return; } // already running: ask that copy to show itself

        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        app.DispatcherUnhandledException += (s, e) => { MessageBox.Show(e.Exception.Message, "GhostKey", MessageBoxButton.OK, MessageBoxImage.Error); e.Handled = true; };
        App me;
        try { me = new App(); }
        catch (Exception x) { MessageBox.Show("GhostKey couldn't start. " + Explain(x), "GhostKey", MessageBoxButton.OK, MessageBoxImage.Error); return; }
        ThreadPool.RegisterWaitForSingleObject(wake, (o, t) => app.Dispatcher.BeginInvoke(new Action(() => me.Open(IntPtr.Zero))), null, -1, false);
        if (!args.Contains("--hidden") || !File.Exists(VaultPath)) app.Dispatcher.BeginInvoke(new Action(() => me.Open(IntPtr.Zero)));
        app.Run();
        if (me.backing != null) me.backing.Wait(5000); // let a running backup finish
        me.tray.Dispose();
    }

    /// A crash or a deleted file can leave only the backup; never mistake that for a first run.
    static void Recover() { if (!File.Exists(VaultPath) && File.Exists(VaultPath + ".bak")) File.Copy(VaultPath + ".bak", VaultPath); }

    App()
    {
        Recover();
        set = Settings.Load(SettingsPath);

        win = new Window();
        Dress();
        hwnd = new WindowInteropHelper(win).EnsureHandle();
        int round = 2; Win.DwmSetWindowAttribute(hwnd, 33, ref round, 4); // Windows 11 rounded corners and shadow

        Edges();
        WireWindow();
        keys = new KeyWatcher(set.Key, front => win.Dispatcher.BeginInvoke(new Action(() => Open(front))));

        System.Drawing.Icon icon;
        using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("ghostkey.ico")) icon = new System.Drawing.Icon(s, System.Windows.Forms.SystemInformation.SmallIconSize);
        tray = new System.Windows.Forms.NotifyIcon { Icon = icon, Visible = true, ContextMenuStrip = new System.Windows.Forms.ContextMenuStrip() };
        tray.MouseClick += (s, e) => { if (e.Button == System.Windows.Forms.MouseButtons.Left) Open(IntPtr.Zero); };
        tray.ContextMenuStrip.Items.Add("Open GhostKey", null, (s, e) => Open(IntPtr.Zero));
        tray.ContextMenuStrip.Items.Add("Lock now", null, (s, e) => Lock());
        tray.ContextMenuStrip.Items.Add("Reset size, position and opacity", null, (s, e) => ResetFrame());
        tray.ContextMenuStrip.Items.Add("Exit", null, (s, e) => { if (busy) return; Lock(); Application.Current.Shutdown(); });
        KeyChanged();

        new DispatcherTimer(TimeSpan.FromSeconds(5), DispatcherPriority.Normal, (s, e) =>
        {
            // An open form is often filled in while working in another window, so there only being away from the PC counts.
            var idle = view == "Edit" && win.IsVisible ? Win.Idle() : DateTime.UtcNow - lastUse;
            if (vault != null && !busy && set.LockMinutes > 0 && idle > TimeSpan.FromMinutes(set.LockMinutes)) Lock();
        }, win.Dispatcher).Start();
        SystemEvents.SessionSwitch += (s, e) => { if (e.Reason == SessionSwitchReason.SessionLock) win.Dispatcher.BeginInvoke(new Action(Lock)); };
        SystemEvents.PowerModeChanged += (s, e) => { if (e.Mode == PowerModes.Suspend) win.Dispatcher.Invoke(new Action(Lock)); };
    }

    /// Puts the chosen look on the one window. Both looks have the same named controls, so nothing else needs to know which is on.
    void Dress()
    {
        Window look;
        using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(set.Professional ? "Professional.xaml" : "Fantasy.xaml")) look = (Window)XamlReader.Load(s);
        var content = look.Content; look.Content = null;
        win.Content = null;
        win.Resources = look.Resources;
        foreach (var p in new[] { Control.FontFamilyProperty, Control.FontSizeProperty, FrameworkElement.UseLayoutRoundingProperty, TextOptions.TextFormattingModeProperty,
            Window.TitleProperty, Window.WindowStyleProperty, Window.ResizeModeProperty, Window.ShowInTaskbarProperty, Window.TopmostProperty })
            if (!Equals(win.GetValue(p), look.GetValue(p))) win.SetValue(p, look.GetValue(p));
        win.SetResourceReference(Control.BackgroundProperty, "Page"); win.SetResourceReference(Control.ForegroundProperty, "Ink");
        NameScope.SetNameScope(win, NameScope.GetNameScope(look));
        win.Content = content;
        natural = look.Width;
        win.Width = set.Width > 0 ? set.Width : natural;
        Zoom();
        look.Close();
        Theme();
        Wire();
    }

    void ChangeLook(bool professional)
    {
        if (busy || set.Professional == professional) return;
        ClearFields(); Get<ListBox>("List").ItemsSource = null; // the old controls must not keep any passwords
        set.Professional = professional;
        Dress();
        SaveSettings();
        Show("Settings");
        foreach (RadioButton b in Get<StackPanel>("Look").Children) if (b.IsChecked == true) b.Focus();
    }

    void WireWindow()
    {
        win.PreviewMouseMove += (s, e) => lastUse = DateTime.UtcNow;
        win.PreviewKeyDown += OnKey;
        win.IsVisibleChanged += (s, e) => Motion();
        win.DpiChanged += (s, e) => win.Dispatcher.BeginInvoke(new Action(Repaint)); // moved to a sharper or coarser screen
        win.SizeChanged += (s, e) => Zoom();
        // Any spot that is not a control moves the window. Controls handle the click themselves, so it never gets here.
        win.MouseLeftButtonDown += (s, e) => { if (e.ButtonState == MouseButtonState.Pressed) win.DragMove(); };
        win.Closing += (s, e) => { e.Cancel = true; Hide(); }; // Alt+F4 hides; Exit is in the tray menu
        // A half-typed entry or setting stays up while the user looks something up in another window.
        win.Deactivated += (s, e) =>
        {
            if (view == "Settings") KeyChanged(); // stop waiting for a hotkey: the next key belongs to another program
            win.Dispatcher.BeginInvoke(new Action(() => { if (!busy) Settle(); })); // a moment later: while the pop-up opens, Windows can pass the focus back and forth
        };
    }

    void Wire()
    {
        Click("CloseBtn", Hide); if (win.FindName("HideBtn") != null) Click("HideBtn", Hide); Click("LockBtn", Lock); Click("BackBtn", Back);
        Click("AddBtn", () => Edit(null)); Click("EmptyAdd", () => Edit(null)); Click("SettingsBtn", () => Show("Settings"));
        Click("SetupBtn", Setup); Click("UnlockBtn", Unlock); Click("SaveBtn", SaveEntry); Click("DelBtn", DeleteEntry);
        Click("Eye", () => Reveal(Box("EPwShown").Visibility != Visibility.Visible));
        Click("MakeBtn", Generate); Click("ShowBtn", PickFilter); Click("FolderPick", PickFolder); Click("BackupBtn", PickBackup); Click("ImportBtn", ChooseImport);
        Click("MasterBtn", () => Show("Setup"));
        Click("FolderBtn", () => Process.Start("explorer.exe", "/select,\"" + VaultPath + "\""));
        Click("KeyBtn", CaptureKey);

        foreach (var n in new[] { "SetupErr", "UnlockErr", "EditErr", "KeyNote", "BackupNote", "ImportNote" }) Text(n).SizeChanged += (s, e) => Fit(); // a message that wraps makes room for itself
        Pass("NewPw").PasswordChanged += (s, e) => Meter();
        var search = Box("Search");
        search.TextChanged += (s, e) => { Text("SearchHint").Visibility = search.Text == "" ? Visibility.Visible : Visibility.Collapsed; Fill(); };

        var list = Get<ListBox>("List");
        list.AddHandler(ButtonBase.ClickEvent, new RoutedEventHandler((s, e) => Edit((Entry)((FrameworkElement)e.OriginalSource).DataContext)));
        Entry pressed = null;
        list.PreviewMouseLeftButtonDown += (s, e) => pressed = Under(e);
        list.MouseLeftButtonUp += (s, e) => { var x = Under(e); if (x != null && x == pressed) Use(x); pressed = null; };
        list.GotKeyboardFocus += (s, e) => { var row = e.NewFocus as ListBoxItem; if (row != null) row.IsSelected = true; }; // so Enter and the menu key work on a row reached with Tab
        list.PreviewMouseRightButtonDown += (s, e) => list.SelectedItem = Under(e);
        list.ContextMenuOpening += (s, e) => { if (list.SelectedItem == null) e.Handled = true; else RowMenu(list.ContextMenu, (Entry)list.SelectedItem); };

        foreach (RadioButton r in Get<StackPanel>("Presses").Children) { var b = r; b.Checked += (s, e) => { if (loading) return; set.Key = With(set.Key, int.Parse((string)b.Tag)); keys.Key = set.Key; SaveSettings(); KeyChanged(); }; }
        foreach (RadioButton r in Get<StackPanel>("LockAfter").Children) { var b = r; b.Checked += (s, e) => { if (loading) return; set.LockMinutes = int.Parse((string)b.Tag); SaveSettings(); }; }
        foreach (RadioButton r in Get<StackPanel>("Look").Children) { var b = r; b.Checked += (s, e) => { if (!loading) win.Dispatcher.BeginInvoke(new Action(() => ChangeLook((string)b.Tag == "Professional"))); }; } // later: the click is still inside the controls being replaced
        foreach (RadioButton r in Get<StackPanel>("Fill").Children) { var b = r; b.Checked += (s, e) => { if (loading) return; set.Fill = int.Parse((string)b.Tag); SaveSettings(); }; }
        foreach (RadioButton r in Get<StackPanel>("Kinds").Children) { var b = r; b.Checked += (s, e) => { if (!loading) SetKind((string)b.Tag); }; }
        foreach (RadioButton r in Get<StackPanel>("Lengths").Children) { var b = r; b.Checked += (s, e) => { if (loading) return; set.MakeLength = int.Parse((string)b.Tag); SaveSettings(); Regenerate(); }; }
        var symbols = Get<CheckBox>("Symbols"); symbols.Click += (s, e) => { set.MakeSymbols = symbols.IsChecked == true; SaveSettings(); Regenerate(); };
        var dark = Get<CheckBox>("Dark"); dark.Click += (s, e) => { set.Dark = dark.IsChecked == true; Theme(); SaveSettings(); };
        var fade = Get<Slider>("Fade");
        fade.ValueChanged += (s, e) =>
        {
            Text("FadeText").Text = (int)fade.Value + "%";
            if (loading) return;
            set.Opacity = (int)fade.Value; Win.Fade(hwnd, set.Opacity);
            if (Mouse.LeftButton != MouseButtonState.Pressed) SaveSettings(); // with the keyboard; a drag saves once, at its end
        };
        fade.PreviewMouseLeftButtonUp += (s, e) => SaveSettings();
        var start = Get<CheckBox>("Startup");
        start.Click += (s, e) =>
        {
            using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
                if (start.IsChecked == true) k.SetValue("GhostKey", RunCommand);
                else k.DeleteValue("GhostKey", false);
        };
    }

    static Entry Under(MouseEventArgs e)
    {
        var d = e.OriginalSource as DependencyObject;
        while (d != null && !(d is ListBoxItem)) d = VisualTreeHelper.GetParent(d);
        return d == null ? null : (Entry)((ListBoxItem)d).DataContext;
    }

    // ---- showing, hiding, moving between views

    void Open(IntPtr front)
    {
        if (busy) return;
        if (!win.IsVisible)
        {
            if (vault == null) Recover();
            target = Win.IsTarget(front) ? front : IntPtr.Zero;
            filter = ""; // every opening starts with everything, so nothing seems to be missing
            Show(vault != null ? "List" : File.Exists(VaultPath) ? "Unlock" : "Setup");
            IntPtr near = front == IntPtr.Zero ? Win.GetForegroundWindow() : front;
            Win.Place(hwnd, near, set.Left, set.Top); Fit(); Win.Place(hwnd, near, set.Left, set.Top); // the screen it lands on limits its height
            if (set.Height == 0) Win.Lift(hwnd); // it may be taller now than when the user put it there
            Rise();
            win.Show();
        }
        else if (Win.IsTarget(front)) { target = front; if (view == "List") Status(); }
        lastUse = DateTime.UtcNow;
        Win.Activate(hwnd);
        win.Activate();
        FocusFirst();
    }

    void Hide()
    {
        keys.Capture(null);
        if (menu != null) menu.IsOpen = false; // menus are windows of their own and would stay
        if (Get<ListBox>("List").ContextMenu != null) Get<ListBox>("List").ContextMenu.IsOpen = false;
        win.Hide();
        ClearFields(); // no secrets left sitting in hidden text boxes
    }

    void Lock()
    {
        lockPending = busy;
        if (busy) return;
        if (vault != null) vault.Lock();
        vault = null;
        Get<ListBox>("List").ItemsSource = null;
        Hide();
    }

    /// Catches up on what happened while busy: a request to lock, or the user moving to another program.
    void Settle()
    {
        if (lockPending) Lock();
        else if (win.IsVisible && (view == "List" || view == "Unlock") && !Win.IsOurs(Win.GetForegroundWindow())) Hide();
    }

    void Back() { Show(view == "Setup" ? "Settings" : "List"); }

    void ClearFields()
    {
        foreach (var n in new[] { "Pw", "CurrentPw", "NewPw", "NewPw2", "EPw", "ECode" }) Pass(n).Clear();
        foreach (var n in new[] { "EPwShown", "ECodeShown", "ETitle", "EUser", "EExpiry", "ENote", "EFolder", "Search" }) Box(n).Clear();
        // Undo must not bring back the last entry. Later, because WPF refuses this while it is still handling a key press.
        win.Dispatcher.BeginInvoke(new Action(() => { foreach (var n in new[] { "EPwShown", "ECodeShown", "ETitle", "EUser", "EExpiry", "ENote", "EFolder" }) { Box(n).IsUndoEnabled = false; Box(n).IsUndoEnabled = true; } }), DispatcherPriority.Input);
        editing = null; made = null;
    }

    void Show(string v)
    {
        keys.Capture(null);
        ClearFields();
        view = v;
        foreach (var n in new[] { "Setup", "Unlock", "List", "Edit", "Settings" })
            ((FrameworkElement)win.FindName(n + "View")).Visibility = n == v ? Visibility.Visible : Visibility.Collapsed;
        bool open = vault != null, sub = open && v != "List";
        Get<Button>("BackBtn").Visibility = sub ? Visibility.Visible : Visibility.Collapsed;
        ((UIElement)win.FindName("Logo")).Visibility = sub ? Visibility.Collapsed : Visibility.Visible;
        Get<Border>("Bar").Visibility = v == "List" && !set.Professional ? Visibility.Collapsed : Visibility.Visible; // there the painting is the top
        Text("Head").Text = v == "Settings" ? "Settings" : v == "Setup" && open ? "Master login" : "GhostKey";

        if (!set.Professional)
        {
            Paint();
            Get<ScrollViewer>("SetupView").Margin = new Thickness(0, open ? 60 : 112, 12, 44);
        }

        if (v == "Setup")
        {
            Text("SetupErr").Text = "";
            Text("SetupTitle").Text = open ? "Change your master login" : "Create your master login";
            Get<StackPanel>("CurrentRow").Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            Get<Button>("SetupBtn").Content = open ? "Change master login" : "Create vault";
            Box("NewUser").Text = set.User ?? "";
            Meter();
        }
        if (v == "Unlock") { Text("UnlockErr").Text = ""; Box("User").Text = set.User ?? ""; }
        if (v == "List") { Fill(); Status(); }
        if (v == "Settings") LoadSettings();
        var page = win.FindName(v + "View") as ScrollViewer; if (page != null) page.ScrollToTop();
        Fit();
        if (win.IsVisible) FocusFirst();
    }

    /// Until the user drags an edge, the list shows up to 9 rows, then scrolls, and every other view is as tall as what is in it.
    void Fit()
    {
        if (view == null || moving) return;
        Win.RECT work = Win.Work(hwnd), was = Win.Rect(hwnd); double dpi = VisualTreeHelper.GetDpi(win).DpiScaleX, most = (work.B - work.T) / dpi;
        win.Width = set.Width > 0 ? Math.Min(set.Width, Math.Min(Widest(), (work.R - work.L) / dpi)) : natural;
        Zoom();
        if (set.Height > 0) { win.Height = Math.Min(most, Math.Max(Least(), set.Height)); return; }
        var v = (FrameworkElement)win.FindName(view + "View");
        if (view != "List") v.Measure(new Size(win.Width, double.PositiveInfinity));
        Func<string, double> size = k => (double)win.FindResource(k);
        int rows = vault == null ? 0 : vault.Entries.Count; // not the search result, so the window holds still while typing
        win.Height = Math.Min(most, view == "List" ? (rows == 0 ? size("EmptyHeight") : size("ListFrame") + size("RowHeight") * Math.Max(3, Math.Min(9, rows))) : Get<Border>("Bar").Height + Math.Ceiling(v.DesiredSize.Height));
        v.InvalidateMeasure(); // it was measured with endless room; if it has to scroll, it needs the real height
        if (win.IsVisible && Win.Rect(hwnd).B > was.B) Win.Lift(hwnd);
    }

    // ---- moving and resizing by hand

    /// The shortest window that still shows the top, two rows and the bottom.
    double Least() { return ((double)win.FindResource("ListFrame") + 2 * (double)win.FindResource("RowHeight")) * zoom; }

    /// Fantasy gets taller as it gets wider, so the screen's height limits its width.
    double Widest()
    {
        var work = Win.Work(hwnd);
        return set.Professional ? double.PositiveInfinity : natural * (work.B - work.T) / VisualTreeHelper.GetDpi(win).DpiScaleX / (Least() / zoom);
    }

    /// Fantasy is a painting, so all of it grows and shrinks with the width. Professional only shrinks; a wider window gives its lines more room.
    void Zoom()
    {
        double z = win.Width / natural; if (set.Professional) z = Math.Min(1, z);
        if (z == zoom && ((FrameworkElement)win.Content).LayoutTransform is ScaleTransform) return;
        zoom = z;
        var root = (FrameworkElement)win.Content;
        root.LayoutTransform = new ScaleTransform(z, z);
        TextOptions.SetTextFormattingMode(root, z == 1 ? TextFormattingMode.Display : TextFormattingMode.Ideal); // Display is only sharp at its own size
    }

    /// Reads the pictures again at the size they are now shown.
    void Repaint() { if (set.Professional || view == null) return; art.Clear(); win.Resources["Wood"] = Art("wood"); Paint(); }

    void ResetFrame()
    {
        set.Width = set.Height = 0; set.Left = set.Top = null; set.Opacity = 100;
        SaveSettings();
        Win.Fade(hwnd, 100);
        if (view == "Settings") LoadSettings();
        Fit(); Repaint();
        if (win.IsVisible) Win.Place(hwnd, hwnd, null, null);
    }

    void Edges() { HwndSource.FromHwnd(hwnd).AddHook(Frame); Win.Sizable(hwnd); Win.Fade(hwnd, set.Opacity); }

    /// The window has no Windows border, so this gives it edges to drag and remembers what the user did with them.
    IntPtr Frame(IntPtr h, int message, IntPtr w, IntPtr l, ref bool done)
    {
        if (message == 0x83 && w != IntPtr.Zero) done = true; // WM_NCCALCSIZE: the sizable style must not draw a border
        else if (message == 0x84) // WM_NCHITTEST
        {
            int at = (int)l.ToInt64(), edge = Win.Edge(h, (short)at, (short)(at >> 16), (int)(6 * VisualTreeHelper.GetDpi(win).DpiScaleX));
            if (edge != 0) { done = true; return (IntPtr)edge; }
        }
        else if (message == 0x231) { moving = true; sized = false; before = Win.Rect(h); } // WM_ENTERSIZEMOVE
        else if (message == 0x214) // WM_SIZING: not smaller than is usable
        {
            sized = true;
            var r = (Win.RECT)Marshal.PtrToStructure(l, typeof(Win.RECT));
            int side = (int)w.ToInt64(); double dpi = VisualTreeHelper.GetDpi(win).DpiScaleX; // side: 1 left, 2 right, 3 top, 6 bottom, corners are sums
            int width = (int)Math.Max(300 * dpi, Math.Min(r.R - r.L, Widest() * dpi)); double z = width / dpi / natural;
            int height = Math.Max(r.B - r.T, (int)Math.Ceiling(Least() / zoom * (set.Professional ? Math.Min(1, z) : z) * dpi));
            if (side == 1 || side == 4 || side == 7) r.L = r.R - width; else r.R = r.L + width;
            if (side >= 3 && side <= 5) r.T = r.B - height; else r.B = r.T + height;
            Marshal.StructureToPtr(r, l, false);
            done = true; return (IntPtr)1;
        }
        else if (message == 0x232) // WM_EXITSIZEMOVE
        {
            moving = false;
            var r = Win.Rect(h); double dpi = VisualTreeHelper.GetDpi(win).DpiScaleX; bool moved = r.L != before.L || r.T != before.T;
            if (sized) { set.Width = (r.R - r.L) / dpi; set.Height = (r.B - r.T) / dpi; Repaint(); }
            if (moved) { set.Left = r.L; set.Top = r.T; }
            if (sized || moved) SaveSettings();
            else Fit(); // a message may have changed the height during the drag
        }
        return IntPtr.Zero;
    }

    /// Fades the content in as the pop-up opens. Hiding never waits for it.
    void Rise()
    {
        if (!SystemParameters.ClientAreaAnimation) return;
        var g = Get<Grid>("Views"); var t = new TranslateTransform();
        Func<double, double, DoubleAnimation> to = (a, b) => new DoubleAnimation(a, b, TimeSpan.FromMilliseconds(120)) { EasingFunction = new CubicEase(), FillBehavior = FillBehavior.Stop };
        g.RenderTransform = t;
        g.BeginAnimation(UIElement.OpacityProperty, to(0, 1));
        t.BeginAnimation(TranslateTransform.YProperty, to(8, 0));
    }

    void FocusFirst()
    {
        Control c = view == "Setup" ? (vault != null ? (Control)Pass("CurrentPw") : Box("NewUser"))
            : view == "Unlock" ? (Box("User").Text == "" ? (Control)Box("User") : Pass("Pw"))
            : view == "List" ? Box("Search") : view != "Edit" ? null : editing == null && kind == "" ? (Control)(Box("EPwShown").IsVisible ? Box("EPwShown") : (Control)Pass("EPw")) : Box("ETitle"); // a new login needs only its password
        if (c != null) win.Dispatcher.BeginInvoke(new Action(() => c.Focus()), DispatcherPriority.Input);
    }

    void OnKey(object s, KeyEventArgs e)
    {
        lastUse = DateTime.UtcNow;
        bool ctrl = Keyboard.Modifiers == ModifierKeys.Control;
        if (e.Key == Key.Escape) { if (vault != null && view != "List") Back(); else Hide(); e.Handled = true; }
        else if (e.Key == Key.Enter && Keyboard.FocusedElement == Box("ENote") && !ctrl) { } // a new line in the note; Ctrl+Enter saves
        else if (e.Key == Key.Enter && !(Keyboard.FocusedElement is Button))
        {
            if (view == "Setup") Setup();
            else if (view == "Unlock") Unlock();
            else if (view == "Edit") SaveEntry();
            else if (view == "List" && Get<ListBox>("List").SelectedItem != null) Use((Entry)Get<ListBox>("List").SelectedItem);
            else return;
            e.Handled = true;
        }
        else if (view == "List" && !Get<ListBox>("List").IsKeyboardFocusWithin && (e.Key == Key.Down || e.Key == Key.Up)) // inside the list, WPF moves focus and selection together
        {
            var l = Get<ListBox>("List");
            if (l.Items.Count > 0) { l.SelectedIndex = Math.Max(0, Math.Min(l.Items.Count - 1, l.SelectedIndex + (e.Key == Key.Down ? 1 : -1))); l.ScrollIntoView(l.SelectedItem); }
            e.Handled = true;
        }
        else if (ctrl && e.Key == Key.N && view == "List") { Edit(null); e.Handled = true; }
        else if (ctrl && e.Key == Key.L && vault != null) { Lock(); e.Handled = true; }
    }

    // ---- master login

    /// 0 (too short) to 4, from length and variety only. It can't spot common words, so the label says what it measures.
    internal static int Strength(string p)
    {
        if (p.Length < 10) return 0;
        int pool = (p.Any(c => c >= 'a' && c <= 'z') ? 26 : 0) + (p.Any(c => c >= 'A' && c <= 'Z') ? 26 : 0) + (p.Any(c => c >= '0' && c <= '9') ? 10 : 0) + (p.Any(c => c < '0' || c > 'z' || c > '9' && c < 'A' || c > 'Z' && c < 'a') ? 32 : 0);
        int fresh = p.Where((c, i) => i == 0 || Math.Abs(c - p[i - 1]) > 1).Count(); // "aaaa" and "1234" add next to nothing
        double bits = Math.Min(fresh, p.Distinct().Count() * 2) * Math.Log(pool, 2);
        return bits < 45 ? 1 : bits < 65 ? 2 : bits < 90 ? 3 : 4;
    }

    void Meter()
    {
        int n = Pass("NewPw").SecurePassword.Length, level = Strength(Pass("NewPw").Password), i = 0;
        foreach (Border b in Get<UniformGrid>("Meter").Children) b.SetResourceReference(Border.BackgroundProperty, i++ >= level ? "Line" : level == 1 ? "Bad" : level == 2 ? "Warn" : "Good");
        Text("MeterText").Text = n == 0 ? "Longer is stronger" : level == 0 ? n == 9 ? "1 more character" : 10 - n + " more characters" : "Length and variety: " + new[] { "weak", "fair", "good", "strong" }[level - 1];
    }

    async void Setup()
    {
        if (busy) return;
        var err = Text("SetupErr");
        string user = Box("NewUser").Text.Trim(), pw = Pass("NewPw").Password, cur = Pass("CurrentPw").Password;
        err.Text = user == "" ? "Enter a username." : pw.Length < 10 ? "The master password needs at least 10 characters." : pw != Pass("NewPw2").Password ? "The two master passwords don't match." : "";
        if (err.Text != "") return;
        bool backupToo = true; var v = vault; string oldUser = set.User ?? "";
        bool done = await Work("SetupBtn", err, () =>
        {
            if (v == null) { v = Vault.Create(VaultPath, user, pw); return null; }
            if (!v.Check(oldUser, cur)) return "The current master password is wrong.";
            backupToo = v.ChangeMaster(user, pw);
            return null;
        });
        if (!done) { Settle(); return; }
        vault = v; set.User = user; SaveSettings();
        Show("List");
        if (!backupToo) tray.ShowBalloonTip(5000, "GhostKey", "Master login changed, but vault.ghost.bak still opens with the old one until you next save an entry.", System.Windows.Forms.ToolTipIcon.Warning);
        else if (set.BackupFolder != null) tray.ShowBalloonTip(5000, "GhostKey", "Master login changed. Backups from earlier days still open with the old one.", System.Windows.Forms.ToolTipIcon.Info);
        Backup();
        Settle();
    }

    async void Unlock()
    {
        if (busy) return;
        string user = Box("User").Text.Trim(), pw = Pass("Pw").Password;
        Vault v = null;
        bool done = await Work("UnlockBtn", Text("UnlockErr"), () =>
        {
            if ((v = Vault.Open(VaultPath, user, pw)) != null) return null;
            try
            {
                var b = Vault.Open(VaultPath + ".bak", user, pw);
                if (b != null) { b.Lock(); return "This login only opens the previous version, vault.ghost.bak. The main file is damaged, or its login was changed."; }
            }
            catch (Exception) { } // no usable backup
            return "Wrong username or master password.";
        });
        if (!done) { Pass("Pw").Clear(); Pass("Pw").Focus(); Settle(); return; }
        vault = v;
        if (set.User != user) { set.User = user; SaveSettings(); }
        Show("List");
        Backup(); // catches up if the folder was missing last time
        Settle();
    }

    /// Runs slow work off the window's thread. The work returns null or an error message.
    async Task<bool> Work(string button, TextBlock err, Func<string> work)
    {
        var b = Get<Button>(button); object label = b.Content;
        busy = true; b.IsEnabled = false; b.Content = "Working…"; err.Text = "";
        try { err.Text = await Task.Run(() => { try { return work(); } catch (Exception x) { return Explain(x); } }) ?? ""; }
        finally { busy = false; b.IsEnabled = true; b.Content = label; lastUse = DateTime.UtcNow; }
        return err.Text == "";
    }

    static string Explain(Exception x)
    {
        if (x is InvalidDataException) return "The vault file is damaged. The previous version is next to it as vault.ghost.bak.";
        if (x is UnauthorizedAccessException) return "Windows won't let GhostKey write to its folder. Move GhostKey to a folder you own, such as Documents.";
        return x.Message;
    }

    // ---- the list

    void Fill()
    {
        if (vault == null) return;
        string q = Box("Search").Text.Trim();
        Func<string, bool> has = t => (t ?? "").IndexOf(q, StringComparison.CurrentCultureIgnoreCase) >= 0;
        if (filter.StartsWith("/") && !Folders().Contains(filter.Substring(1))) filter = ""; // its last entry moved out
        var items = vault.Entries.Where(Shown).Where(e => has(e.Title) || has(e.User) || has(e.Folder) || has(e.Note)).OrderByDescending(e => e.Favorite).ThenBy(e => e.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
        var l = Get<ListBox>("List");
        l.ItemsSource = items;
        l.SelectedIndex = q != "" && items.Count > 0 ? 0 : -1;
        bool none = vault.Entries.Count == 0;
        Get<StackPanel>("Empty").Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Get<Button>("ShowBtn").Visibility = none ? Visibility.Collapsed : Visibility.Visible;
        Text("ShowText").Text = FilterName(filter);
        Text("EmptyTitle").Text = none ? "No passwords yet" : q == "" ? "Nothing here yet" : "No match";
        Text("EmptyText").Text = none ? "Add one, then click any " + FirstBox() + " box and press" : q == "" ? "Nothing is saved under " + FilterName(filter) + "." : filter == "" ? "Nothing is saved under that name." : "Nothing under " + FilterName(filter) + " matches. Choose All to search everything.";
        Get<Button>("EmptyAdd").Visibility = Get<Viewbox>("EmptyKeys").Visibility = none ? Visibility.Visible : Visibility.Collapsed;
        if (none) Get<Viewbox>("EmptyKeys").Child = Caps(Times());
    }

    string FirstBox() { return set.Fill > 0 ? "username" : "password"; } // where a click starts typing
    string Times() { return new[] { " once", " twice", " 3 times" }[set.Key.Presses - 1]; }
    string Presses() { return "press " + Win.KeyName(set.Key) + Times(); }

    /// The hotkey drawn as keycaps, with a few words after them.
    StackPanel Caps(string after)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal };
        Action<string> word = t => { var b = new TextBlock { Text = t, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 6, 2) }; b.SetResourceReference(TextBlock.ForegroundProperty, "Muted"); p.Children.Add(b); };
        foreach (var k in Win.KeyName(set.Key).Split(new[] { " + " }, StringSplitOptions.None))
        {
            if (p.Children.Count > 0) word("+");
            p.Children.Add(new ContentControl { Content = k, Style = (Style)win.FindResource("KeyCap") });
        }
        word(after.Trim());
        return p;
    }

    void Status(string problem = null)
    {
        var t = Text("Status");
        t.SetResourceReference(TextBlock.ForegroundProperty, problem == null ? "Muted" : "Bad");
        bool none = vault == null || vault.Entries.Count == 0; // the empty list already explains what to do
        t.Text = problem ?? (none ? "" : target == IntPtr.Zero ? "Click a " + FirstBox() + " box, then " + Presses() : "Types into " + Win.Title(target));
        var icon = Get<Image>("TargetIcon");
        icon.Source = problem == null && !none && target != IntPtr.Zero ? Win.ProgramIcon(target) : null;
        icon.Visibility = icon.Source == null ? Visibility.Collapsed : Visibility.Visible;
    }

    // ---- folders, favorites and kinds

    static readonly string[] Kinds = { "", "Card", "Wifi", "Note" }, KindNames = { "Logins", "Cards", "Wi-Fi", "Notes" };

    static string KindOf(Entry e) { return Kinds.Contains(e.Kind) ? e.Kind : ""; }
    List<string> Folders() { return vault.Entries.Select(e => e.Folder).Where(f => !string.IsNullOrEmpty(f)).Distinct().OrderBy(f => f, StringComparer.CurrentCultureIgnoreCase).ToList(); }
    bool Shown(Entry e) { return filter == "" || (filter == "*" ? e.Favorite : filter[0] == '#' ? KindOf(e) == filter.Substring(1) : e.Folder == filter.Substring(1)); }
    static string FilterName(string f) { return f == "" ? "All" : f == "*" ? "Favorites" : f[0] == '#' ? KindNames[Array.IndexOf(Kinds, f.Substring(1))] : f.Substring(1); }

    void Item(ItemsControl menu, string text, Action a)
    {
        var i = new MenuItem { Header = text };
        i.Click += (s, e) => { if (vault == null) return; lastUse = DateTime.UtcNow; a(); }; // it may have locked while the menu was open
        menu.Items.Add(i);
    }
    static void Line(ItemsControl menu) { menu.Items.Add(new Separator()); }

    /// An empty menu that opens under a button. It is not part of the window, so it gets the look's styles handed to it.
    ContextMenu Under(string button) { return menu = new ContextMenu { Resources = win.Resources, PlacementTarget = Get<Button>(button), Placement = PlacementMode.Bottom }; }

    void PickFilter() { var m = Under("ShowBtn"); FilterMenu(m); m.IsOpen = true; }
    void FilterMenu(ItemsControl m)
    {
        Action<string> add = f => Item(m, FilterName(f), () => { filter = f; Fill(); FocusFirst(); });
        add(""); add("*");
        foreach (var k in Kinds.Where(k => vault.Entries.Any(e => KindOf(e) == k))) add("#" + k);
        if (Folders().Count > 0) Line(m);
        foreach (var f in Folders()) add("/" + f);
    }

    void PickFolder()
    {
        var m = Under("FolderPick");
        foreach (var f in Folders()) { var name = f; Item(m, name, () => Box("EFolder").Text = name); }
        if (m.Items.Count == 0) m.Items.Add(new MenuItem { Header = "Type a name to make the first folder", IsEnabled = false });
        m.IsOpen = true;
    }

    void RowMenu(ItemsControl m, Entry e)
    {
        m.Items.Clear();
        string k = KindOf(e);
        Action<string, string> type = (label, text) => { if (!string.IsNullOrEmpty(text)) Item(m, label, () => TypeOut(false, text)); };
        if (k == "Card") { type("Type card number", e.Digits); type("Type name on card", e.User); type("Type expiry", e.Expiry); type("Type security code", e.Code); }
        else if (k != "Note") type("Type password", e.Password);
        if (k == "")
        {
            type("Type username", e.User);
            if (!string.IsNullOrEmpty(e.User)) { Item(m, "Type full login", () => TypeOut(false, e.User, e.Password)); Item(m, "Type full login, then Enter", () => TypeOut(true, e.User, e.Password)); }
        }
        if (m.Items.Count > 0) Line(m);
        Item(m, k == "Note" ? "Open" : "Edit", () => Edit(e));
        Item(m, e.Favorite ? "Remove from favorites" : "Add to favorites", () => Favor(e));
    }

    void Favor(Entry e)
    {
        var c = e.Copy(); c.Favorite = !e.Favorite;
        try { vault.Save(vault.Entries.Select(x => x == e ? c : x).ToList()); }
        catch (Exception x) { Status("Not saved. " + Explain(x)); return; }
        Fill();
        Get<ListBox>("List").SelectedItem = c;
        Backup();
    }

    /// A click or Enter on a row.
    void Use(Entry e)
    {
        string k = KindOf(e);
        if (k == "Note") Edit(e);
        else if (k == "Card") TypeOut(false, e.Digits);
        else if (k == "" && set.Fill > 0) { if (string.IsNullOrEmpty(e.User)) TypeOut(set.Fill == 2, e.Password); else TypeOut(set.Fill == 2, e.User, e.Password); }
        else TypeOut(false, e.Password);
    }

    async void TypeOut(bool enter, params string[] fields)
    {
        if (busy) return;
        if (fields.Any(string.IsNullOrEmpty)) { Status("Nothing is saved there for this entry."); return; }
        if (!Win.IsTarget(target)) { Status("Click the " + (fields.Length > 1 ? "username" : "password") + " box first, then " + Presses() + "."); return; }
        if (Win.RunsAboveUs(target)) { Status("That window runs as administrator, so Windows blocks typing into it. Exit GhostKey from the tray, then run it as administrator."); return; }
        IntPtr to = target;
        busy = true;
        string problem;
        try
        {
            Win.Activate(to);
            Hide();
            problem = await Task.Run(() => Win.Type(to, fields, enter));
        }
        finally { busy = false; lastUse = DateTime.UtcNow; }
        if (problem != null) tray.ShowBalloonTip(5000, "GhostKey", problem, System.Windows.Forms.ToolTipIcon.Warning);
        Settle();
    }

    // ---- add / edit / delete

    void Edit(Entry e)
    {
        Show("Edit");
        editing = e;
        // A new entry starts in the folder or kind the list was showing.
        if (e == null) e = new Entry { Kind = filter.StartsWith("#") ? filter.Substring(1) : "", Folder = filter.StartsWith("/") ? filter.Substring(1) : "", Favorite = filter == "*" };
        Text("EditErr").Text = "";
        Box("ETitle").Text = e.Title ?? ""; Box("EUser").Text = e.User ?? ""; Box("EExpiry").Text = e.Expiry ?? ""; Box("ENote").Text = e.Note ?? ""; Box("EFolder").Text = e.Folder ?? "";
        Get<CheckBox>("EFav").IsChecked = e.Favorite;
        Reveal(false); // before loading: hiding copies the shown boxes over the hidden ones
        Pass("EPw").Password = e.Password ?? ""; Pass("ECode").Password = e.Code ?? "";
        loading = true;
        foreach (RadioButton r in Get<StackPanel>("Kinds").Children) r.IsChecked = (string)r.Tag == KindOf(e);
        foreach (RadioButton r in Get<StackPanel>("Lengths").Children) r.IsChecked = (string)r.Tag == set.MakeLength.ToString();
        Get<CheckBox>("Symbols").IsChecked = set.MakeSymbols;
        loading = false;
        Get<Border>("KindRow").Visibility = editing == null ? Visibility.Visible : Visibility.Collapsed;
        SetKind(KindOf(e));
        if (win.IsVisible) FocusFirst(); // Show() ran before the kind was known
        deleteArmed = false;
        Get<Button>("DelBtn").Content = "Delete";
        Get<Button>("DelBtn").Visibility = editing == null ? Visibility.Collapsed : Visibility.Visible;
        Fit();
    }

    /// Shows the boxes this kind of entry has, and names them.
    void SetKind(string k)
    {
        kind = k;
        int i = Array.IndexOf(Kinds, k);
        Text("Head").Text = (editing == null ? "Add " : "Edit ") + new[] { "login", "card", "Wi-Fi", "note" }[i];
        Action<string, bool> show = (n, on) => ((UIElement)win.FindName(n)).Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        show("UserRow", k == "" || k == "Card"); show("SecretRow", k != "Note"); show("MakeRow", k == "" || k == "Wifi"); show("CardRow", k == "Card"); show("NoteRow", k == "Note" || editing != null && !string.IsNullOrEmpty(editing.Note)); // an imported login can have a note
        Box("ENote").Height = k == "Note" ? 180 : 76;
        Action<string, Control, string> name = (label, box, t) => { Text(label).Text = t; System.Windows.Automation.AutomationProperties.SetName(box, t); };
        name("CTitle", Box("ETitle"), new[] { "Site or app", "Label", "Network name", "Title" }[i] + ", optional");
        name("CUser", Box("EUser"), (k == "Card" ? "Name on card" : "Username or email") + ", optional");
        name("CPw", Pass("EPw"), k == "Card" ? "Card number" : "Password");
        System.Windows.Automation.AutomationProperties.SetName(Box("EPwShown"), Text("CPw").Text + ", shown");
        Reveal(Box("EPwShown").Visibility == Visibility.Visible); // names the eye button for this kind
        Text("EditErr").Text = "";
        Fit();
    }

    void Generate()
    {
        Reveal(true);
        Box("EPwShown").Text = made = Vault.Make(set.MakeLength, set.MakeSymbols);
    }

    /// Only replaces a password that was generated and not touched since.
    void Regenerate() { if (made != null && Secret("EPw") == made) Generate(); }

    string Secret(string n) { return Box(n + "Shown").Visibility == Visibility.Visible ? Box(n + "Shown").Text : Pass(n).Password; }

    void Reveal(bool on)
    {
        foreach (var n in new[] { "EPw", "ECode" })
        {
            var p = Pass(n); var t = Box(n + "Shown"); bool was = t.Visibility == Visibility.Visible;
            if (on && !was) t.Text = p.Password;
            else if (!on && was) { p.Password = t.Text; t.Clear(); }
            t.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            p.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        }
        var eye = Get<Button>("Eye");
        string label = (on ? "Hide " : "Show ") + (kind == "Card" ? "number and code" : "password");
        eye.Content = on ? "\uED1A" : "\uE7B3"; eye.ToolTip = label;
        System.Windows.Automation.AutomationProperties.SetName(eye, label);
    }

    void SaveEntry()
    {
        var e = new Entry { Title = Box("ETitle").Text.Trim(), Kind = kind, Folder = Box("EFolder").Text.Trim(), Favorite = Get<CheckBox>("EFav").IsChecked == true };
        if (kind == "Note") e.Note = Box("ENote").Text; else e.Password = Secret("EPw");
        if (kind == "" || kind == "Card") e.User = Box("EUser").Text.Trim();
        if (kind == "Card") { e.Password = e.Password.Trim(); e.Expiry = Box("EExpiry").Text.Trim(); e.Code = Secret("ECode").Trim(); }
        if (kind != "Note" && Box("ENote").Text.Trim() != "" && Get<StackPanel>("NoteRow").Visibility == Visibility.Visible) e.Note = Box("ENote").Text;
        if (string.IsNullOrEmpty(kind == "Note" ? e.Note : e.Password)) { Text("EditErr").Text = kind == "Note" ? "Write the note." : kind == "Card" ? "Enter the card number." : "Enter the password."; return; }
        if (e.Title == "") // "Password 1", or the next free number
        {
            string word = kind == "" ? "Password" : kind == "Wifi" ? "Wi-Fi" : kind;
            int n = 1; while (vault.Entries.Any(x => x != editing && (word + " " + n).Equals(x.Title, StringComparison.CurrentCultureIgnoreCase))) n++;
            e.Title = word + " " + n;
        }
        e.Folder = vault.Entries.Where(x => x != editing).Select(x => x.Folder).FirstOrDefault(f => e.Folder.Equals(f, StringComparison.CurrentCultureIgnoreCase)) ?? e.Folder; // "work" goes into "Work"
        Store(vault.Entries.Where(x => x != editing).Concat(new[] { e }).ToList());
    }

    void DeleteEntry()
    {
        if (!deleteArmed) { deleteArmed = true; Get<Button>("DelBtn").Content = "Click again to delete"; return; }
        Store(vault.Entries.Where(x => x != editing).ToList());
    }

    void Store(List<Entry> list)
    {
        try { vault.Save(list); }
        catch (Exception x) { Text("EditErr").Text = "Not saved. " + Explain(x); return; }
        Show("List");
        Backup();
    }

    // ---- backups

    /// Copies the encrypted vault to the backup folder, away from the window's thread because that folder may be slow or offline.
    void Backup()
    {
        string folder = set.BackupFolder;
        if (folder == null) return;
        byte[] f;
        try { f = File.ReadAllBytes(VaultPath); } // here, not later: reading it during a save would make the save fail
        catch (Exception x) { BackedUp(folder, x.Message); return; }
        backing = (backing ?? Task.FromResult(0)).ContinueWith(t =>
        {
            string problem = null;
            try { Vault.Backup(f, folder, DateTime.Now, 10); } catch (Exception x) { problem = x is DirectoryNotFoundException ? "The folder isn't there." : x.Message; }
            win.Dispatcher.BeginInvoke(new Action(() => BackedUp(folder, problem)));
        });
    }

    void BackedUp(string folder, string problem)
    {
        if (folder != set.BackupFolder) return; // changed meanwhile
        backupNote = problem == null ? "Backed up. One copy a day, the last 10 are kept." : "Not backed up. " + problem;
        if (problem != null && !backupFailed) tray.ShowBalloonTip(5000, "GhostKey", "Your vault is saved, but the backup didn't work. " + problem, System.Windows.Forms.ToolTipIcon.Warning);
        backupFailed = problem != null;
        if (view == "Settings") BackupRow();
    }

    void BackupRow()
    {
        string folder = set.BackupFolder;
        string name = folder == null ? "Choose a folder" : Path.GetFileName(folder.TrimEnd('\\'));
        Get<Button>("BackupBtn").Content = new TextBlock { Text = name == "" ? folder : name, TextTrimming = TextTrimming.CharacterEllipsis };
        Get<Button>("BackupBtn").ToolTip = folder;
        System.Windows.Automation.AutomationProperties.SetName(Get<Button>("BackupBtn"), folder == null ? "Backups: choose a folder" : "Backups: " + folder);
        var n = Text("BackupNote");
        n.SetResourceReference(TextBlock.ForegroundProperty, folder != null && backupFailed ? "Bad" : "Muted");
        n.Text = folder == null ? "Keeps encrypted copies in another folder, such as one in your cloud drive." : backupNote ?? "One copy a day, the last 10 are kept.";
    }

    void PickBackup()
    {
        if (set.BackupFolder == null) { ChooseBackup(); return; }
        var m = Under("BackupBtn"); BackupMenu(m); m.IsOpen = true;
    }
    void BackupMenu(ItemsControl m)
    {
        Item(m, "Open the folder", () => { if (Directory.Exists(set.BackupFolder)) Process.Start("explorer.exe", "\"" + set.BackupFolder + "\""); else BackedUp(set.BackupFolder, "The folder isn't there."); });
        Item(m, "Choose another folder", ChooseBackup);
        Line(m);
        Item(m, "Turn off", () => SetBackup(null));
    }

    class Owner : System.Windows.Forms.IWin32Window { public IntPtr Handle { get; set; } }

    void ChooseBackup()
    {
        using (var d = new System.Windows.Forms.FolderBrowserDialog { Description = "Where should GhostKey keep encrypted copies of your vault?", SelectedPath = set.BackupFolder ?? "" })
            if (d.ShowDialog(new Owner { Handle = hwnd }) == System.Windows.Forms.DialogResult.OK) SetBackup(d.SelectedPath);
    }

    void SetBackup(string folder)
    {
        set.BackupFolder = folder; backupNote = null; backupFailed = false;
        SaveSettings();
        if (view == "Settings") BackupRow();
        Backup();
    }

    // ---- importing

    void ChooseImport()
    {
        string path;
        using (var d = new System.Windows.Forms.OpenFileDialog { Title = "Choose the password file you exported", Filter = "Password export (*.csv)|*.csv" })
        {
            if (d.ShowDialog(new Owner { Handle = hwnd }) != System.Windows.Forms.DialogResult.OK || vault == null) return; // it may have locked meanwhile
            path = d.FileName;
        }
        lastUse = DateTime.UtcNow;
        if (!Import(path)) return;
        string all = Text("ImportNote").Text;
        if (MessageBox.Show(win, all + "\n\n" + Path.GetFileName(path) + " still shows every password to anyone who opens it. Delete that file for good now?", "GhostKey", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        try { File.Delete(path); ImportNote(all + " The exported file is deleted."); }
        catch (Exception x) { ImportNote("The exported file could not be deleted. " + x.Message, true); }
    }

    bool Import(string path)
    {
        int same, empty; List<Entry> found;
        try { found = Vault.Import(File.ReadAllText(path), vault.Entries, out same, out empty); }
        catch (Exception x) { ImportNote("Nothing was imported. " + x.Message, true); return false; }
        try { if (found.Count > 0) vault.Save(vault.Entries.Concat(found).ToList()); }
        catch (Exception x) { ImportNote("Nothing was imported. " + Explain(x), true); return false; }
        ImportNote("Imported " + found.Count + "." + (same > 0 ? " Already here: " + same + "." : "") + (empty > 0 ? " Left out because they have no password: " + empty + "." : ""));
        Backup();
        return true;
    }

    void ImportNote(string text, bool problem = false)
    {
        var n = Text("ImportNote");
        n.SetResourceReference(TextBlock.ForegroundProperty, problem ? "Bad" : "Muted");
        n.Text = text;
    }

    // ---- settings

    static Hotkey With(Hotkey k, int presses) { return new Hotkey { Vk = k.Vk, Scan = k.Scan, Ext = k.Ext, Mods = k.Mods, Presses = presses }; }

    void LoadSettings()
    {
        loading = true;
        foreach (RadioButton r in Get<StackPanel>("Presses").Children) r.IsChecked = (string)r.Tag == set.Key.Presses.ToString();
        foreach (RadioButton r in Get<StackPanel>("LockAfter").Children) r.IsChecked = (string)r.Tag == set.LockMinutes.ToString();
        foreach (RadioButton r in Get<StackPanel>("Look").Children) r.IsChecked = (string)r.Tag == (set.Professional ? "Professional" : "Fantasy");
        foreach (RadioButton r in Get<StackPanel>("Fill").Children) r.IsChecked = (string)r.Tag == set.Fill.ToString();
        Get<CheckBox>("Dark").IsChecked = set.Dark;
        Get<Slider>("Fade").Value = set.Opacity; Text("FadeText").Text = set.Opacity + "%";
        BackupRow();
        ImportNote("From Chrome, Edge, Firefox or another password manager: export your passwords there as a CSV file, then choose it here.");
        using (var k = Registry.CurrentUser.OpenSubKey(RunKey)) Get<CheckBox>("Startup").IsChecked = k != null && RunCommand.Equals(k.GetValue("GhostKey") as string, StringComparison.OrdinalIgnoreCase);
        var v = Assembly.GetExecutingAssembly().GetName().Version;
        Text("About").Text = string.Format("GhostKey {0}.{1}.{2}.{3:00}  ·  Created by Wahaj x Sameer", v.Major, v.Minor, v.Build, v.Revision);
        loading = false;
        KeyChanged();
    }

    void CaptureKey()
    {
        var kb = Get<Button>("KeyBtn");
        kb.Content = "Press a key…"; kb.SetResourceReference(Control.BorderBrushProperty, "Accent"); kb.BorderThickness = new Thickness(2);
        System.Windows.Automation.AutomationProperties.SetName(kb, "Press a key");
        var n = Text("KeyNote"); n.SetResourceReference(TextBlock.ForegroundProperty, "Muted"); n.Text = "Waiting for a key. To keep the current one, click Back.";
        keys.Capture(k => win.Dispatcher.BeginInvoke(new Action(() =>
        {
            set.Key = With(k, set.Key.Presses);
            keys.Key = set.Key;
            SaveSettings();
            KeyChanged();
        })));
    }

    void KeyChanged()
    {
        keys.Capture(null); // picking "Twice" while it waits for a key must not leave it waiting unseen
        var kb = Get<Button>("KeyBtn");
        kb.SetResourceReference(Control.BorderBrushProperty, "Edge"); kb.BorderThickness = new Thickness(1);
        kb.Content = new Viewbox { StretchDirection = StretchDirection.DownOnly, Child = new TextBlock { Text = Win.KeyName(set.Key) } };
        System.Windows.Automation.AutomationProperties.SetName(kb, "Hotkey: " + Win.KeyName(set.Key) + ". Change");
        string s = "GhostKey: " + Presses();
        tray.Text = s.Length > 63 ? s.Substring(0, 63) : s;
        // Keys used for writing: letters, digits, punctuation, numpad, space, Enter, Tab, Backspace, Delete, arrows.
        int vk = set.Key.Vk;
        bool writing = (set.Key.Mods & ~2) == 0 && (vk >= 0x30 && vk <= 0x5A || vk >= 0x60 && vk <= 0x6F || vk >= 0xBA && vk <= 0xE2 || vk >= 0x20 && vk <= 0x28 || vk == 0x2E || vk == 8 || vk == 9 || vk == 13);
        var n = Text("KeyNote");
        n.SetResourceReference(TextBlock.ForegroundProperty, writing ? "Bad" : "Muted");
        n.Text = !writing ? "Click the key button, then press any key or combination."
            : set.Key.Presses == 1 ? "This key will stop working for normal typing. Choose 2 or 3 presses, or another key."
            : "You use this key for typing, so GhostKey may pop up while you write.";
    }

    void SaveSettings()
    {
        try { Vault.WriteSafe(SettingsPath, Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(set))); }
        catch (Exception x) { MessageBox.Show(win, "Settings were not saved. " + Explain(x) + (set.User == null ? "" : "\n\nYour username is: " + set.User), "GhostKey"); }
    }

    void Theme()
    {
        var c = set.Professional
            ? set.Dark
            ? "Page=#1C1D1F Panel=#232427 Ink=#EDEEF0 Muted=#A3A6AB Line=#34363A Edge=#7E8187 Hover=#14FFFFFF Accent=#EDEEF0 OnAccent=#1C1D1F OnAccentMuted=#55585E Good=#5DB075 Warn=#D9A441 Bad=#FF8F85"
            : "Page=#FCFCFC Panel=#F5F5F6 Ink=#1A1B1D Muted=#5D6066 Line=#E3E4E6 Edge=#85888E Hover=#0D000000 Accent=#1A1B1D OnAccent=#FFFFFF OnAccentMuted=#B9BCC2 Good=#2A7D46 Warn=#A86500 Bad=#B3261E"
            : set.Dark
            ? "Page=#12201F Panel=#091314 Well=#0B1617 Ink=#F1EBD9 Muted=#A9B8AF Line=#294040 Edge=#76908A Hover=#12DDEBDD Accent=#E8B65A OnBrass=#231704 OnAccent=#231704 OnAccentMuted=#4A3510 Lamp=#6E4C1A GlowEdge=#A87C35 Frame=#6F6240 Good=#7DBB86 Warn=#E39A4C Bad=#FF9D88"
            : "Page=#F2EDDD Panel=#CBD7C7 Well=#FBF8EE Ink=#1F302D Muted=#4C5E58 Line=#D3D2BC Edge=#5F7167 Hover=#141F4A40 Accent=#8A5710 OnBrass=#2B1B03 OnAccent=#FFF8E4 OnAccentMuted=#F3DFB4 Lamp=#FFD27A GlowEdge=#D9A345 Frame=#B39A62 Good=#3A7A4B Warn=#A35F00 Bad=#A62D1C";
        foreach (var p in c.Split(' ')) { var kv = p.Split('='); var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(kv[1])); b.Freeze(); win.Resources[kv[0]] = b; }
        if (set.Professional) return;
        Func<string, Color> of = k => ((SolidColorBrush)win.Resources[k]).Color;
        Func<Color, byte, Color> thin = (x, a) => Color.FromArgb(a, x.R, x.G, x.B);
        // Lantern light on the chosen row: brightest at the flame, gone by the far end.
        var glow = new RadialGradientBrush { Center = new Point(0.05, 0.5), GradientOrigin = new Point(0.05, 0.5), RadiusX = 1, RadiusY = 3 };
        glow.GradientStops.Add(new GradientStop(of("Lamp"), 0)); glow.GradientStops.Add(new GradientStop(thin(of("Lamp"), 150), 0.35)); glow.GradientStops.Add(new GradientStop(thin(of("Lamp"), 60), 1));
        glow.Freeze(); win.Resources["Glow"] = glow;
        var brass = new LinearGradientBrush((Color)ColorConverter.ConvertFromString("#F3CB78"), (Color)ColorConverter.ConvertFromString("#DDA244"), 90); brass.Freeze(); win.Resources["Brass"] = brass;
        win.Resources["Wood"] = Art("wood");
        if (view != null) Paint();
    }

    // ---- the Fantasy scene

    readonly Dictionary<string, ImageSource> art = new Dictionary<string, ImageSource>();

    /// A picture from art/ for the current light or dark theme; null when that theme has none (no stars at dawn).
    ImageSource Art(string name)
    {
        name = (set.Dark ? "night-" : "dawn-") + name + ".png";
        int width = (int)Math.Min(920, Math.Ceiling(460 * zoom * VisualTreeHelper.GetDpi(win).DpiScaleX)); // no larger than this screen shows it: the pictures are most of the app's memory
        ImageSource known; if (art.TryGetValue(name + width, out known)) return known;
        using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
        {
            if (s == null) return null;
            var i = new BitmapImage(); i.BeginInit(); i.CacheOption = BitmapCacheOption.OnLoad; i.DecodePixelWidth = width; i.StreamSource = s; i.EndInit(); i.Freeze();
            return art[name + width] = Trim(i);
        }
    }

    /// Keeps only the painted part of a mostly empty layer, drawn where it was, so the layers need a fraction of the memory.
    static ImageSource Trim(BitmapSource b)
    {
        int w = b.PixelWidth, h = b.PixelHeight, l = w, t = h, r = -1, d = -1;
        var c = new FormatConvertedBitmap(b, PixelFormats.Pbgra32, null, 0);
        var px = new int[w * h]; c.CopyPixels(px, w * 4, 0);
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++) if (px[y * w + x] != 0) { if (x < l) l = x; if (x > r) r = x; if (y < t) t = y; d = y; }
        if (r < 0) return b;
        int cw = r - l + 1, ch = d - t + 1;
        var part = new int[cw * ch]; for (int y = 0; y < ch; y++) Array.Copy(px, (y + t) * w + l, part, y * cw, cw);
        var g = new DrawingGroup();
        g.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, w, h)))); // the full size, so nothing moves
        g.Children.Add(new ImageDrawing(BitmapSource.Create(cw, ch, 96, 96, PixelFormats.Pbgra32, null, part, cw * 4), new Rect(l, t, cw, ch)));
        var i = new DrawingImage(g); i.Freeze();
        return i;
    }

    void Paint()
    {
        string scene = view == "Unlock" ? "gate" : view == "List" || view == "Setup" && vault == null ? "valley" : "ridge"; // larger when there is little else on the screen
        foreach (var k in art.Keys.Where(k => !k.Contains("-" + scene) && !k.Contains("-wood")).ToList()) art.Remove(k); // reading one again takes a few hundredths of a second
        Get<Image>("Scene").Source = Art(scene);
        foreach (var p in new[] { "Stars1=stars1", "Stars2=stars2", "Mist1=mist", "Mist2=mist", "LampGlow=glow", "Body=body", "Blink=blink", "LampKey=key" })
        { var kv = p.Split('='); Get<Image>(kv[0]).Source = Art(scene + "-" + kv[1]); }
        Get<Image>("Blink").Opacity = 0;
        Motion();
    }

    /// Starts everything that moves while the pop-up is on screen, and stops all of it when it hides.
    void Motion()
    {
        if (set.Professional || view == null) return;
        bool on = win.IsVisible && SystemParameters.ClientAreaAnimation; // the Windows "Animation effects" setting
        bool gate = view == "Unlock", ridge = !gate && view != "List" && !(view == "Setup" && vault == null);
        // Where things are in each painting; the same numbers as in make_art.py: the ghost, its size, and the moon.
        double gx = gate ? 128 : ridge ? 262 : 150, gy = gate ? 122 : ridge ? 58 : 92, gs = gate ? .86 : ridge ? .3 : .5, mx = gate ? 300 : ridge ? 352 : 322, my = gate ? 78 : ridge ? 40 : 62;
        Action<IAnimatable, DependencyProperty, AnimationTimeline> run = (o, p, a) =>
        {
            if (on) Timeline.SetDesiredFrameRate(a, 30);
            o.BeginAnimation(p, on ? a : null);
        };
        Func<double, double, double, double, AnimationTimeline> sway = (from, to, seconds, start) => new DoubleAnimation(from, to, TimeSpan.FromSeconds(seconds)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }, BeginTime = TimeSpan.FromSeconds(-start) };
        Func<double, string, AnimationTimeline> frames = (seconds, points) => // "time:value time:value"
        {
            var a = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromSeconds(seconds), RepeatBehavior = RepeatBehavior.Forever };
            foreach (var p in points.Split(' ')) { var kv = p.Split(':'); a.KeyFrames.Add(new LinearDoubleKeyFrame(Num(kv[1]), KeyTime.FromTimeSpan(TimeSpan.FromSeconds(Num(kv[0]))))); }
            return a;
        };

        var drift = new TranslateTransform(); Get<Grid>("Keeper").RenderTransform = drift;
        run(drift, TranslateTransform.YProperty, sway(1.5 * gs, -7 * gs, 2, 0)); run(drift, TranslateTransform.XProperty, sway(-3 * gs, 3 * gs, 4, 1));
        var follow = new TranslateTransform(); Get<Image>("LampGlow").RenderTransform = follow;
        run(follow, TranslateTransform.YProperty, sway(1.5 * gs, -7 * gs, 2, 0)); run(follow, TranslateTransform.XProperty, sway(-3 * gs, 3 * gs, 4, 1));
        var swing = new RotateTransform(0, gx + 46 * gs, gy - 15 * gs); Get<Image>("LampKey").RenderTransform = swing;
        run(swing, RotateTransform.AngleProperty, sway(-5, 5, 1.6, .4));
        string flicker = "0:1 .3:.86 .5:.97 .9:.78 1.1:.94 1.6:1 2:.84 2.2:.96 2.9:.88 3.3:1 3.6:.74 3.8:.95 4:1";
        run(Get<Image>("LampGlow"), UIElement.OpacityProperty, frames(4, flicker));
        run(Get<Image>("Blink"), UIElement.OpacityProperty, frames(8, "0:0 2.9:0 2.95:1 3.07:1 3.12:0 6.4:0 6.45:1 6.55:1 6.6:0 6.75:0 6.8:1 6.9:1 6.95:0 8:0"));
        run(Get<Image>("Stars1"), UIElement.OpacityProperty, sway(.25, 1, 1.3, 0)); run(Get<Image>("Stars2"), UIElement.OpacityProperty, sway(1, .3, 1.9, 0));
        var wind = new TranslateTransform(); Get<Canvas>("Mist").RenderTransform = wind;
        run(wind, TranslateTransform.XProperty, new DoubleAnimation(0, -460, TimeSpan.FromSeconds(48)) { RepeatBehavior = RepeatBehavior.Forever });

        Canvas sparks = Get<Canvas>("Sparks"), bats = Get<Canvas>("Bats");
        sparks.Children.Clear(); bats.Children.Clear();
        if (!on) return;
        var r = new Random();
        for (int i = 0; i < 9; i++) // sparks from the lantern, rising and going out
        {
            double size = r.NextDouble() * 1.4 + 1.2, life = r.NextDouble() * 3 + 3.5, start = r.NextDouble() * life, x = gx + 46 * gs + (r.NextDouble() - .5) * 90 * gs, y = gy + (10 + r.NextDouble() * 40) * gs;
            var e = new Ellipse { Width = size, Height = size, Fill = new SolidColorBrush(set.Dark ? Color.FromRgb(0xFF, 0xD0, 0x7A) : Color.FromRgb(0xD8, 0x8A, 0x1E)), Opacity = 0 };
            Canvas.SetLeft(e, x); Canvas.SetTop(e, y); sparks.Children.Add(e);
            var t = new TranslateTransform(); e.RenderTransform = t;
            Func<double, double, AnimationTimeline> go = (a, b) => new DoubleAnimation(a, b, TimeSpan.FromSeconds(life)) { RepeatBehavior = RepeatBehavior.Forever, BeginTime = TimeSpan.FromSeconds(-start) };
            run(t, TranslateTransform.YProperty, go(0, -(50 + r.NextDouble() * 50) * gs)); run(t, TranslateTransform.XProperty, go(0, (r.NextDouble() - .3) * 60 * gs));
            var glint = frames(life, string.Format(System.Globalization.CultureInfo.InvariantCulture, "0:0 {0}:.95 {1}:.5 {2}:0", life * .25, life * .6, life)); glint.BeginTime = TimeSpan.FromSeconds(-start);
            run(e, UIElement.OpacityProperty, glint);
        }
        for (int i = 0; i < 4; i++) // bats leaving the tower and crossing the moon, then a quiet spell
        {
            double k = (gate ? .8 : ridge ? .42 : .6) * (1 - i * .12);
            var b = new System.Windows.Shapes.Path { Data = Geometry.Parse("M0,0 C2,-3 3,-2.4 3.4,-1.4 L4,-3 4.6,-1.4 5.4,-1.4 6,-3 6.6,-1.4 C7,-2.4 8,-3 10,0 C8.4,-.6 7.6,0 7,1.2 C6.2,.6 5.6,1 5,2.4 C4.4,1 3.8,.6 3,1.2 C2.4,0 1.6,-.6 0,0 Z"), Opacity = 0, RenderTransformOrigin = new Point(.5, .5) };
            b.SetResourceReference(Shape.FillProperty, set.Dark ? "Panel" : "Edge");
            var flap = new ScaleTransform(k * 1.3, k); var fly = new TranslateTransform(); var both = new TransformGroup(); both.Children.Add(flap); both.Children.Add(fly); b.RenderTransform = both;
            Canvas.SetLeft(b, mx); Canvas.SetTop(b, my); bats.Children.Add(b);
            run(flap, ScaleTransform.ScaleYProperty, new DoubleAnimation(k * 1.2, -k * .5, TimeSpan.FromSeconds(.13 + i * .015)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever });
            double w = 1.2 + i * .45, f = gate ? 1 : ridge ? .45 : .7;
            Func<string, AnimationTimeline> path = p => frames(16, p);
            Func<double, double, string> at = (t, v) => " " + (w + t).ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + (v * f).ToString(System.Globalization.CultureInfo.InvariantCulture);
            double wide = i * 7 - 10, high = (i % 2) * 9 - 5;
            run(fly, TranslateTransform.XProperty, path("0:" + (60 * f).ToString(System.Globalization.CultureInfo.InvariantCulture) + at(0, 60) + at(1.2, 25 + wide) + at(2.6, -25 + wide) + at(4.4, -95 + wide) + at(5.6, -150 + wide)));
            run(fly, TranslateTransform.YProperty, path("0:0" + at(0, 0) + at(1.2, -22 + high) + at(2.6, -8 + high) + at(4.4, -26 + high) + at(5.6, -18 + high)));
            run(b, UIElement.OpacityProperty, path("0:0" + at(0, 0) + at(.4, .9 / f) + at(4.4, .9 / f) + at(5.6, 0)));
        }
    }

    static double Num(string s) { return double.Parse(s, System.Globalization.CultureInfo.InvariantCulture); }
}
