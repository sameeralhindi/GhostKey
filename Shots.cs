// Dev only, not in build.bat: draws every view of the real UI to PNG files. No tray icon, no keyboard hook;
// the one window it opens at the end is far off-screen and never takes focus.
// To run: compile with the csc line in build.bat, plus Shots.cs, with /target:exe /main:Shots and /out: in a temp folder.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

static class Shots
{
    const BindingFlags All = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
    static App app; static Window win; static string dir, theme;

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool GetLayeredWindowAttributes(IntPtr h, out uint key, out byte alpha, out uint how);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);

    static void Put(string f, object v) { typeof(App).GetField(f, All).SetValue(app, v); }
    static void Do(string m, params object[] a) { typeof(App).GetMethod(m, All).Invoke(app, a); }
    static T El<T>(string n) { return (T)win.FindName(n); }
    static void Check(bool ok, string what) { if (!ok) throw new Exception("FAILED: " + what); }

    // Hover and keyboard focus need a real on-screen window, so switch their read-only flags on directly.
    static void Flag(UIElement e, string name, bool on)
    {
        var k = (DependencyPropertyKey)typeof(UIElement).GetField(name + "PropertyKey", BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);
        e.SetValue(k, on);
    }

    static void Layout()
    {
        var root = (FrameworkElement)win.Content;
        for (int i = 0; i < 3; i++) // a wrapped message changes the height, which needs another pass
        {
            root.Measure(new Size(win.Width, win.Height)); root.Arrange(new Rect(0, 0, win.Width, win.Height)); root.UpdateLayout();
            win.Dispatcher.Invoke(new Action(() => { }), DispatcherPriority.Loaded);
        }
    }

    static void Wait(int ms)
    {
        var f = new DispatcherFrame();
        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
        t.Tick += (s, e) => { t.Stop(); f.Continue = false; }; t.Start();
        Dispatcher.PushFrame(f);
    }

    static double Most() { var w = Win.Work(IntPtr.Zero); return (w.B - w.T) / VisualTreeHelper.GetDpi(win).DpiScaleX; }

    static void Shot(string name)
    {
        Layout();
        foreach (var n in new[] { "SetupView", "UnlockView", "EditView", "SettingsView" })
        {
            var v = El<FrameworkElement>(n);
            var s = (ScrollViewer)v; if (v.Visibility == Visibility.Visible && !name.StartsWith("small")) Check(s.ScrollableHeight < 1 || win.Height >= Most() - 1, name + " needs scrolling by " + s.ScrollableHeight);
        }
        var b = new RenderTargetBitmap((int)win.Width * 2, (int)win.Height * 2, 192, 192, PixelFormats.Pbgra32);
        var back = new DrawingVisual();
        using (var d = back.RenderOpen()) d.DrawRectangle(win.Background, null, new Rect(0, 0, win.Width, win.Height));
        b.Render(back); b.Render((Visual)win.Content);
        var p = new PngBitmapEncoder(); p.Frames.Add(BitmapFrame.Create(b));
        using (var f = File.Create(Path.Combine(dir, theme + "-" + name + ".png"))) p.Save(f);
    }

    /// Draws a menu without opening it, since an open one would appear on the real screen.
    static void Menu(string name, Action<ContextMenu> fill)
    {
        var m = new ContextMenu { Resources = win.Resources, FontFamily = win.FontFamily, FontSize = win.FontSize }; fill(m);
        m.Measure(new Size(600, 900)); m.Arrange(new Rect(m.DesiredSize)); m.UpdateLayout();
        var b = new RenderTargetBitmap((int)Math.Ceiling(m.ActualWidth * 2), (int)Math.Ceiling(m.ActualHeight * 2), 192, 192, PixelFormats.Pbgra32); b.Render(m);
        var p = new PngBitmapEncoder(); p.Frames.Add(BitmapFrame.Create(b)); using (var f = File.Create(Path.Combine(dir, theme + "-" + name + ".png"))) p.Save(f);
    }

    static ListBoxItem Row(int i) { return (ListBoxItem)El<ListBox>("List").ItemContainerGenerator.ContainerFromIndex(i); }

    static double Lum(string key)
    {
        var c = ((SolidColorBrush)win.Resources[key]).Color;
        Func<byte, double> f = x => { double v = x / 255.0; return v <= 0.03928 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4); };
        return 0.2126 * f(c.R) + 0.7152 * f(c.G) + 0.0722 * f(c.B);
    }
    static void Contrast(string a, string b, double min)
    {
        double x = Lum(a), y = Lum(b), r = (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
        Check(r >= min, theme + " contrast " + a + " on " + b + " is " + r.ToString("0.00"));
    }

    /// Records the moving Fantasy look, one PNG per frame, and prints how much of one processor core it uses.
    static void Film(Vault vault, List<Entry> some)
    {
        win.ShowActivated = false; win.WindowStartupLocation = WindowStartupLocation.Manual; win.Left = win.Top = -20000;
        vault.Save(some); ((Settings)typeof(App).GetField("set", All).GetValue(app)).Professional = true; Do("ChangeLook", false);
        win.IsVisibleChanged += (s, e) => Do("Motion");
        foreach (var n in new[] { "Search", "User", "Pw" }) El<Control>(n).Focusable = false; // never take the keyboard from whoever is using this PC
        win.Show();
        foreach (var v in new[] { "Unlock", "List" })
        {
            Put("vault", v == "List" ? vault : null); Do("Show", v); if (v == "List") El<ListBox>("List").SelectedIndex = 1;
            Wait(300);
            var me = System.Diagnostics.Process.GetCurrentProcess(); var cpu = me.TotalProcessorTime; var sw = System.Diagnostics.Stopwatch.StartNew(); Wait(4000); me.Refresh();
            Console.WriteLine(v + " motion: " + ((me.TotalProcessorTime - cpu).TotalMilliseconds / sw.ElapsedMilliseconds * 100).ToString("0") + "% of one core");
            Do("Motion"); sw.Restart();
            var shots = new List<RenderTargetBitmap>();
            for (int n = 0; n < 96; n++)
            {
                do Wait(5); while (sw.ElapsedMilliseconds < n * 83); // the clock behind the motion only runs while waiting
                var b = new RenderTargetBitmap((int)win.Width, (int)win.Height, 96, 96, PixelFormats.Pbgra32);
                var back = new DrawingVisual(); using (var d = back.RenderOpen()) d.DrawRectangle(win.Background, null, new Rect(0, 0, win.Width, win.Height));
                b.Render(back); b.Render((Visual)win.Content); shots.Add(b);
            }
            Console.WriteLine(v + " filmed in " + sw.ElapsedMilliseconds + " ms");
            for (int n = 0; n < shots.Count; n++)
            {
                var p = new PngBitmapEncoder(); p.Frames.Add(BitmapFrame.Create(shots[n])); using (var f = File.Create(Path.Combine(dir, "film-" + v + n.ToString("-000") + ".png"))) p.Save(f);
            }
        }
        win.Hide(); Wait(200);
        var idle = System.Diagnostics.Process.GetCurrentProcess(); var c0 = idle.TotalProcessorTime; Wait(3000); idle.Refresh();
        Console.WriteLine("hidden: " + ((idle.TotalProcessorTime - c0).TotalMilliseconds / 30).ToString("0") + "% of one core");
        Check(!El<Image>("Body").HasAnimatedProperties && El<Canvas>("Sparks").Children.Count == 0, "the motion goes on while hidden");
    }

    [STAThread]
    static void Main(string[] args)
    {
        string only = args.Length > 1 ? args[1] : ""; bool film = only == "film"; // also "fantasy" or "professional", so the looks can be checked side by side
        dir = args.Length > 0 ? args[0] : Path.Combine(Path.GetTempPath(), "ghostkey-shots");
        Directory.CreateDirectory(dir);
        string vaultFile = Path.Combine(dir, "sample" + only + ".ghost"); File.Delete(vaultFile); File.Delete(vaultFile + ".bak");

        Check(App.Strength("short1!") == 0 && App.Strength("aaaaaaaaaaaaaaaa") == 1 && App.Strength("1234567890") == 1, "weak passwords");
        Check(App.Strength("Tr4il-Mo0n&Copper!Lid") == 4 && App.Strength("مرحبا بالعالم") > 0, "strong and non-Latin passwords");

        ImageSource icon; string browser = @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe"; // stands in for the program the user came from
        using (var i = System.Drawing.Icon.ExtractAssociatedIcon(File.Exists(browser) ? browser : Path.Combine(Environment.SystemDirectory, "notepad.exe")))
            icon = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(i.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());

        var vault = Vault.Create(vaultFile, "sample", "sample-password");
        var many = Enumerable.Range(1, 200).Select(i => new Entry { Title = "Server " + i.ToString("000"), User = "admin" + i, Password = "x" }).ToList();
        var some = new List<Entry> {
            new Entry { Title = "Adobe", User = "studio@example.com", Password = "x", Folder = "Work" }, new Entry { Title = "Bank portal", User = "4417 2280", Password = "x" },
            new Entry { Title = "Company VPN for the regional office and all branch locations", User = "a.very.long.user.name.that.keeps.going@subdomain.example.com", Password = "x" },
            new Entry { Title = "GitHub", User = "sample-dev", Password = "x", Favorite = true, Folder = "Work" }, new Entry { Title = "Home router", User = "", Password = "x" },
            new Entry { Title = "Everyday Visa", Kind = "Card", User = "Sample Person", Password = "4111 1111 1111 1111", Expiry = "08/29", Code = "123", Folder = "Home" },
            new Entry { Title = "Office", Kind = "Wifi", Password = "x", Folder = "Work" }, new Entry { Title = "Door codes", Kind = "Note", Note = "Front gate 0000\r\nParking level 2, bay 14\r\n\r\nAsk reception for the spare fob.", Folder = "Home" }, new Entry { Title = "البريد الإلكتروني", User = "المستخدم الرئيسي", Password = "x" } };

        foreach (var pro in film || only == "fantasy" ? new[] { false } : only == "professional" ? new[] { true } : new[] { false, true }) foreach (var dark in film ? new[] { true } : new[] { false, true })
        {
            theme = (pro ? "professional-" : "fantasy-") + (dark ? "dark" : "light");
            app = (App)FormatterServices.GetUninitializedObject(typeof(App)); // skips the constructor: no hook, no tray icon
            win = new Window();
            var set = new Settings { Professional = pro, Dark = dark, User = "sample" };
            Put("win", win); Put("set", set); Put("art", new Dictionary<string, ImageSource>()); Put("tray", new System.Windows.Forms.NotifyIcon());
            Put("filter", ""); Put("keys", FormatterServices.GetUninitializedObject(typeof(KeyWatcher)));
            Do("Dress");
            foreach (var t in new[] { "Ink", "Muted", "Bad" }) { Contrast(t, "Page", 4.5); Contrast(t, "Panel", 4.5); }
            if (!pro) { Contrast("Ink", "Lamp", 4.5); Contrast("Ink", "Well", 4.5); Contrast("Muted", "Well", 4.5); }
            Contrast("OnAccent", "Accent", 4.5); Contrast("OnAccentMuted", "Accent", 4.5); Contrast("Edge", "Panel", 3); Contrast("Edge", "Page", 3); Contrast("Accent", "Page", 3); Contrast("Accent", "Panel", 3); Contrast("Good", "Page", 3); Contrast("Warn", "Page", 3);

            Put("vault", null);
            Do("Show", "Setup"); El<PasswordBox>("NewPw").Password = "Copper-lid-1984"; Flag(El<UIElement>("NewPw"), "IsKeyboardFocused", true); Shot("setup");
            Flag(El<UIElement>("NewPw"), "IsKeyboardFocused", false);
            El<PasswordBox>("NewPw").Password = "abc123"; El<TextBlock>("SetupErr").Text = "Windows won't let GhostKey write to its folder. Move GhostKey to a folder you own, such as Documents."; Shot("setup-error");
            var draw = System.Diagnostics.Stopwatch.StartNew(); Do("Show", "Unlock"); Do("Show", "Settings"); Do("Show", "Unlock"); if (!pro) Console.WriteLine(theme + " scene change " + draw.ElapsedMilliseconds / 3 + " ms"); Shot("unlock");
            El<TextBlock>("UnlockErr").Text = "The vault file is damaged. The previous version is next to it as vault.ghost.bak."; Shot("unlock-error");

            Put("vault", vault);
            vault.Save(new List<Entry>()); Do("Show", "List"); Shot("list-empty");
            vault.Save(some.Take(1).ToList()); Do("Show", "List"); Shot("list-one");
            vault.Save(some); Do("Show", "List"); El<ListBox>("List").SelectedIndex = 1; Layout();
            Flag(Row(3), "IsMouseOver", true); Flag(El<UIElement>("Search"), "IsKeyboardFocused", true);
            El<Image>("TargetIcon").Source = icon; El<Image>("TargetIcon").Visibility = Visibility.Visible; El<TextBlock>("Status").Text = "Types into " + string.Join(" ", Enumerable.Repeat("Sign in to your account", 1)) + " - Microsoft Edge"; Shot("list");
            Do("Status", "That window runs as administrator, so Windows blocks typing into it. Run GhostKey as administrator to use it there."); Shot("list-problem");
            El<TextBox>("Search").Text = "zzz"; Shot("list-nomatch"); El<TextBox>("Search").Text = "reception"; Check(El<ListBox>("List").Items.Count == 1, "searching inside notes");
            vault.Save(many); Do("Show", "List"); Layout(); El<ListBox>("List").SelectedIndex = 120; ((ScrollViewer)((Decorator)VisualTreeHelper.GetChild(El<ListBox>("List"), 0)).Child).ScrollToVerticalOffset(117); Shot("list-200");
            int made = Enumerable.Range(0, 200).Count(i => Row(i) != null);
            Check(made < 60, "the list built " + made + " rows, so it is not virtualized");

            Do("Edit", some[2]); Shot("edit");
            Do("DeleteEntry"); Do("Reveal", true); El<TextBlock>("EditErr").Text = "Not saved. Windows won't let GhostKey write to its folder. Move GhostKey to a folder you own, such as Documents."; Shot("edit-error");
            Do("Edit", new object[] { null }); El<TextBox>("ETitle").Text = "Cloud storage"; El<TextBox>("EUser").Text = "sample@example.com"; Do("Generate"); El<TextBox>("EPwShown").Text = "sq7Rk=Vt9fW2_bXe4mHz"; Shot("edit-new");
            Do("Edit", new object[] { null }); Do("SetKind", "Card"); Shot("edit-new-card");
            vault.Save(some); foreach (var word in new[] { "Password 1", "Password 2" })
            {
                Do("Edit", new object[] { null }); Do("SaveEntry"); Check(El<TextBlock>("EditErr").Text == "Enter the password.", "an empty entry was saved");
                El<PasswordBox>("EPw").Password = "only this"; Do("SaveEntry");
                var e = vault.Entries.Last(); Check(e.Title == word && e.Password == "only this" && e.User == "", "saving only a password gave " + e.Title);
            }
            Do("Edit", vault.Entries.Last()); Do("SaveEntry"); Check(vault.Entries.Last().Title == "Password 2" && vault.Entries.Count == some.Count + 2, "saving it again renamed or doubled it");
            Shot("list-unnamed");
            Do("Edit", some[5]); Check(El<PasswordBox>("ECode").Password == "123", "the card code did not load"); Shot("edit-card");
            Do("Reveal", true); Check(El<TextBox>("ECodeShown").Text == "123" && El<TextBox>("EPwShown").Text.StartsWith("4111"), "showing a card"); Shot("edit-card-shown");
            Do("Edit", some[6]); Shot("edit-wifi"); Do("Edit", some[7]); Shot("edit-note");
            vault.Save(some); Put("filter", "/Work"); Do("Show", "List"); El<ListBox>("List").SelectedIndex = 0; Shot("list-folder"); Check(El<ListBox>("List").Items.Count == 3, "the folder shows the wrong entries");
            foreach (var k in new[] { "*=1", "#=6", "#Card=1", "#Note=1", "=" + some.Count }) { Put("filter", k.Split('=')[0]); Do("Fill"); Check(El<ListBox>("List").Items.Count.ToString() == k.Split('=')[1], "filter " + k + " shows " + El<ListBox>("List").Items.Count); }
            Check(((Entry)El<ListBox>("List").Items[0]).Title == "GitHub", "favorites come first");
            Menu("menu-filter", m => Do("FilterMenu", m)); Menu("menu-login", m => Do("RowMenu", m, some[3])); Menu("menu-card", m => Do("RowMenu", m, some[5])); Menu("menu-note", m => Do("RowMenu", m, some[7]));
            vault.Save(many);
            Do("Show", "Settings"); Shot("settings");
            set.BackupFolder = @"G:\My Drive\GhostKey backups"; Do("BackedUp", set.BackupFolder, null); Do("BackedUp", set.BackupFolder, "The folder isn't there."); Shot("settings-backup"); Menu("menu-backup", m => Do("BackupMenu", m)); set.BackupFolder = null;
            set.Key = new Hotkey { Vk = 0xAB, Mods = 15, Presses = 1 }; Do("Show", "Settings"); Shot("settings-combo");
            set.Key = new Hotkey { Vk = 0x47, Scan = 0x22, Presses = 1 }; Do("Show", "Settings"); Shot("settings-warning");
            Do("CaptureKey"); Shot("settings-capture");
            Do("Show", "Setup"); Shot("change-master");

            // Importing, and a login that came with a note keeps it when saved.
            string csv = Path.Combine(dir, "import" + only + ".csv"); File.WriteAllText(csv, "name,url,username,password,note\nImported site,https://site.example/,sam,pw one,PIN 0000\nNo password,https://b.example/,sam,,\n");
            vault.Save(some); Do("Show", "Settings"); Do("Import", csv); Shot("settings-imported");
            var got = vault.Entries.Last(); Check(vault.Entries.Count == some.Count + 1 && got.Password == "pw one", "import"); Check(El<TextBlock>("ImportNote").Text == "Imported 1. Left out because they have no password: 1.", El<TextBlock>("ImportNote").Text);
            Do("Import", csv); Check(vault.Entries.Count == some.Count + 1, "importing twice doubled an entry");
            File.WriteAllText(csv, "not an export"); Do("Import", csv); Check(vault.Entries.Count == some.Count + 1 && El<TextBlock>("ImportNote").Text.StartsWith("Nothing was imported"), "a wrong file"); File.Delete(csv);
            Do("Edit", got); Shot("edit-imported"); Do("SaveEntry"); Check(vault.Entries.Last().Note == got.Note && got.Note.Contains("PIN 0000"), "saving a login lost its note");

            // Sizes the user might drag it to.
            foreach (var size in new[] { "small=330x300", "wide=900x700", "tall=460x900" })
            {
                var p = size.Split('=', 'x'); set.Width = double.Parse(p[1]); set.Height = double.Parse(p[2]);
                foreach (var v in new[] { "List", "Settings" }) { Do("Show", v); if (v == "List") El<ListBox>("List").SelectedIndex = 1; Layout(); if (p[0] != "tall") Do("Repaint"); Shot((p[0] == "small" ? "small" : p[0] == "wide" ? "small-not" : "small-tall") + "-" + v); Check(win.Width == set.Width, "the window ignores the user's width"); }
                Check(Row(0) != null, "no rows in a " + size + " window");
            }
            set.Width = set.Height = 0; vault.Save(many); Do("Show", "List"); Check(win.Width == (pro ? 440 : 460), "back to its own size");
        }

        if (film) { Film(vault, some); return; }

        // A real window: the opening motion ends by itself, the height fits, and arrow keys can scroll to a far row.
        win.ShowActivated = false; win.WindowStartupLocation = WindowStartupLocation.Manual; win.Left = win.Top = -20000;
        var hwnd = new System.Windows.Interop.WindowInteropHelper(win).EnsureHandle(); Put("hwnd", hwnd);
        Do("Edges"); bool sizing = false;
        System.Windows.Interop.HwndSource.FromHwnd(hwnd).AddHook((IntPtr h, int m, IntPtr w, IntPtr l, ref bool d) => { if (m == 0x231) sizing = true; return IntPtr.Zero; });
        Do("Rise"); win.Show(); Wait(400);
        var setup = El<FrameworkElement>("SetupView");
        Check(El<Grid>("Views").Opacity == 1 && ((TranslateTransform)El<Grid>("Views").RenderTransform).Y == 0, "the opening motion did not finish");
        Check(((ScrollViewer)setup).ScrollableHeight < 1, "the window height does not fit its content");
        Do("Show", "List"); Wait(100); El<ListBox>("List").ScrollIntoView(many[150]); Wait(100);
        Check(Row(150) != null, "scrolling to a far row");
        Row(150).RaiseEvent(new System.Windows.Input.KeyboardFocusChangedEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, 0, null, Row(150)) { RoutedEvent = System.Windows.Input.Keyboard.GotKeyboardFocusEvent });
        Check(El<ListBox>("List").SelectedIndex == 150, "a row reached with Tab is selected");
        // Switching the look on a visible, unlocked window: same window, still unlocked, right size, all controls live.
        foreach (var pro in new[] { false, true, false })
        {
            Do("Show", "Settings"); Do("ChangeLook", pro); Wait(100);
            Check((win.FindName("Scene") == null) == pro && win.IsVisible && El<FrameworkElement>("SettingsView").Visibility == Visibility.Visible, "the look did not change");
            Check(((RadioButton)El<StackPanel>("Look").Children[pro ? 1 : 0]).IsChecked == true, "the look setting shows the wrong choice");
            Check(win.ActualWidth == (pro ? 440 : 460) && (El<ScrollViewer>("SettingsView").ScrollableHeight < 1 || win.ActualHeight >= Most() - 1), "the window does not fit the new look");
            El<Button>("BackBtn").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); Wait(100);
            Check(El<ListBox>("List").Items.Count == many.Count, "the list is empty after changing the look");
        }
        // Hiding in the middle of a key press, which is when Enter does it, and no way back to a cleared password.
        El<TextBox>("Search").BeginChange(); El<TextBox>("EPwShown").BeginChange(); Do("Hide"); El<TextBox>("EPwShown").EndChange(); El<TextBox>("Search").EndChange();
        Do("Show", "Edit"); El<TextBox>("EPwShown").Text = "secret"; El<TextBox>("ENote").Text = "secret"; Do("Show", "List"); Wait(200);
        foreach (var n in new[] { "EPwShown", "ENote" }) { El<TextBox>(n).Undo(); Check(El<TextBox>(n).Text == "", "undo brings back " + n); }
        // Opacity stays on although WPF removes it from ordinary windows, and full opacity makes it an ordinary window again.
        var conf = (Settings)typeof(App).GetField("set", All).GetValue(app); byte alpha; uint key, how;
        conf.Opacity = 60; Win.Fade(hwnd, 60); win.Topmost = false; win.Topmost = true;
        Check(GetLayeredWindowAttributes(hwnd, out key, out alpha, out how) && alpha == 153, "the window is not see-through");
        conf.Opacity = 100; Win.Fade(hwnd, 100); Check(!GetLayeredWindowAttributes(hwnd, out key, out alpha, out how), "full opacity is still see-through");
        // Edges, and the smallest size.
        var at = Win.Rect(hwnd); int mid = (at.T + at.B) / 2;
        Func<int, int, int> hit = (x, y) => (int)SendMessage(hwnd, 0x84, IntPtr.Zero, (IntPtr)((y & 0xFFFF) << 16 | x & 0xFFFF));
        Check(hit(at.L + 1, mid) == 10 && hit(at.R - 2, mid) == 11 && hit(at.R - 2, at.B - 2) == 17 && hit(at.L + 60, mid) == 1, "the edges cannot be dragged");
        PostMessage(hwnd, 0xA1, (IntPtr)17, (IntPtr)((at.B - 2 & 0xFFFF) << 16 | at.R - 2 & 0xFFFF)); PostMessage(hwnd, 0x1F, IntPtr.Zero, IntPtr.Zero); Wait(300); // a mouse press on the corner, and an immediate cancel
        Check(sizing, "Windows ignores a drag on the edge"); Check(!(bool)typeof(App).GetField("moving", All).GetValue(app), "a cancelled drag never ends");
        Check(win.ActualHeight == ((FrameworkElement)win.Content).ActualHeight * (double)typeof(App).GetField("zoom", All).GetValue(app), "the sizable style draws a border");
        SendMessage(hwnd, 0x231, IntPtr.Zero, IntPtr.Zero);
        var mem = System.Runtime.InteropServices.Marshal.AllocHGlobal(16); System.Runtime.InteropServices.Marshal.StructureToPtr(new Win.RECT { L = at.L, T = at.T, R = at.L + 10, B = at.T + 10 }, mem, false);
        SendMessage(hwnd, 0x214, (IntPtr)8, mem); var least = (Win.RECT)System.Runtime.InteropServices.Marshal.PtrToStructure(mem, typeof(Win.RECT));
        Check(least.L == at.L && least.T == at.T && least.R - least.L >= 300 && least.B - least.T >= 220, "it can be made too small to use");
        System.Runtime.InteropServices.Marshal.StructureToPtr(new Win.RECT { L = at.L, T = at.T, R = at.L + 9000, B = at.T + 100 }, mem, false);
        SendMessage(hwnd, 0x214, (IntPtr)2, mem); least = (Win.RECT)System.Runtime.InteropServices.Marshal.PtrToStructure(mem, typeof(Win.RECT)); var room = Win.Work(hwnd);
        Check(least.B - least.T <= room.B - room.T + 1, "pulling it wide pushes the bottom off the screen");
        Put("moving", false);
        win.Hide(); Check(!win.IsVisible, "hiding");
        File.Delete(vaultFile); File.Delete(vaultFile + ".bak");
        Console.WriteLine("Saved to " + dir);
    }
}
