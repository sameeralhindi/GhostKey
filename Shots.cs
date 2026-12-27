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

    static void Shot(string name)
    {
        Layout();
        foreach (var n in new[] { "SetupView", "UnlockView", "EditView", "SettingsView" })
        {
            var v = El<FrameworkElement>(n);
            if (v.Visibility == Visibility.Visible) Check(v.DesiredSize.Height <= win.Height - 44 + 0.5, name + " is cut off");
        }
        var b = new RenderTargetBitmap((int)win.Width * 2, (int)win.Height * 2, 192, 192, PixelFormats.Pbgra32);
        var back = new DrawingVisual();
        using (var d = back.RenderOpen()) d.DrawRectangle(win.Background, null, new Rect(0, 0, win.Width, win.Height));
        b.Render(back); b.Render((Visual)win.Content);
        var p = new PngBitmapEncoder(); p.Frames.Add(BitmapFrame.Create(b));
        using (var f = File.Create(Path.Combine(dir, theme + "-" + name + ".png"))) p.Save(f);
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
        bool film = args.Length > 1;
        dir = args.Length > 0 ? args[0] : Path.Combine(Path.GetTempPath(), "ghostkey-shots");
        Directory.CreateDirectory(dir);
        string vaultFile = Path.Combine(dir, "sample.ghost"); File.Delete(vaultFile); File.Delete(vaultFile + ".bak");

        Check(App.Strength("short1!") == 0 && App.Strength("aaaaaaaaaaaaaaaa") == 1 && App.Strength("1234567890") == 1, "weak passwords");
        Check(App.Strength("Tr4il-Mo0n&Copper!Lid") == 4 && App.Strength("مرحبا بالعالم") > 0, "strong and non-Latin passwords");

        ImageSource icon; string browser = @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe"; // stands in for the program the user came from
        using (var i = System.Drawing.Icon.ExtractAssociatedIcon(File.Exists(browser) ? browser : Path.Combine(Environment.SystemDirectory, "notepad.exe")))
            icon = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(i.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());

        var vault = Vault.Create(vaultFile, "sample", "sample-password");
        var many = Enumerable.Range(1, 200).Select(i => new Entry { Title = "Server " + i.ToString("000"), User = "admin" + i, Password = "x" }).ToList();
        var some = new List<Entry> {
            new Entry { Title = "Adobe", User = "studio@example.com", Password = "x" }, new Entry { Title = "Bank portal", User = "4417 2280", Password = "x" },
            new Entry { Title = "Company VPN for the regional office and all branch locations", User = "a.very.long.user.name.that.keeps.going@subdomain.example.com", Password = "x" },
            new Entry { Title = "GitHub", User = "sample-dev", Password = "x" }, new Entry { Title = "Home router", User = "", Password = "x" },
            new Entry { Title = "Outlook", User = "sample@example.com", Password = "x" }, new Entry { Title = "البريد الإلكتروني", User = "المستخدم الرئيسي", Password = "x" } };

        foreach (var pro in film ? new[] { false } : new[] { false, true }) foreach (var dark in film ? new[] { true } : new[] { false, true })
        {
            theme = (pro ? "professional-" : "fantasy-") + (dark ? "dark" : "light");
            app = (App)FormatterServices.GetUninitializedObject(typeof(App)); // skips the constructor: no hook, no tray icon
            win = new Window();
            var set = new Settings { Professional = pro, Dark = dark, User = "sample" };
            Put("win", win); Put("set", set); Put("art", new Dictionary<string, ImageSource>()); Put("tray", new System.Windows.Forms.NotifyIcon());
            Put("keys", FormatterServices.GetUninitializedObject(typeof(KeyWatcher)));
            Do("Dress");
            foreach (var t in new[] { "Ink", "Muted", "Bad" }) { Contrast(t, "Page", 4.5); Contrast(t, "Panel", 4.5); }
            if (!pro) { Contrast("Ink", "Lamp", 4.5); Contrast("Ink", "Well", 4.5); Contrast("Muted", "Well", 4.5); }
            Contrast("OnAccent", "Accent", 4.5); Contrast("OnAccentMuted", "Accent", 4.5); Contrast("Edge", "Panel", 3); Contrast("Edge", "Page", 3); Contrast("Accent", "Page", 3); Contrast("Accent", "Panel", 3); Contrast("Good", "Page", 3); Contrast("Warn", "Page", 3);

            Put("vault", null);
            Do("Show", "Setup"); El<PasswordBox>("NewPw").Password = "Copper-lid-1984"; Flag(El<UIElement>("NewPw"), "IsKeyboardFocused", true); Shot("setup");
            Flag(El<UIElement>("NewPw"), "IsKeyboardFocused", false);
            El<PasswordBox>("NewPw").Password = "abc123"; El<TextBlock>("SetupErr").Text = "Windows won't let GhostKey write to its folder. Move GhostKey to a folder you own, such as Documents."; Shot("setup-error");
            Do("Show", "Unlock"); Shot("unlock");
            El<TextBlock>("UnlockErr").Text = "The vault file is damaged. The previous version is next to it as vault.ghost.bak."; Shot("unlock-error");

            Put("vault", vault);
            vault.Save(new List<Entry>()); Do("Show", "List"); Shot("list-empty");
            vault.Save(some.Take(1).ToList()); Do("Show", "List"); Shot("list-one");
            vault.Save(some); Do("Show", "List"); El<ListBox>("List").SelectedIndex = 1; Layout();
            Flag(Row(3), "IsMouseOver", true); Flag(El<UIElement>("Search"), "IsKeyboardFocused", true);
            El<Image>("TargetIcon").Source = icon; El<Image>("TargetIcon").Visibility = Visibility.Visible; El<TextBlock>("Status").Text = "Types into " + string.Join(" ", Enumerable.Repeat("Sign in to your account", 1)) + " - Microsoft Edge"; Shot("list");
            Do("Status", "That window runs as administrator, so Windows blocks typing into it. Run GhostKey as administrator to use it there."); Shot("list-problem");
            El<TextBox>("Search").Text = "zzz"; Shot("list-nomatch");
            vault.Save(many); Do("Show", "List"); Layout(); El<ListBox>("List").SelectedIndex = 120; ((ScrollViewer)((Decorator)VisualTreeHelper.GetChild(El<ListBox>("List"), 0)).Child).ScrollToVerticalOffset(117); Shot("list-200");
            int made = Enumerable.Range(0, 200).Count(i => Row(i) != null);
            Check(made < 60, "the list built " + made + " rows, so it is not virtualized");

            Do("Edit", some[2]); Shot("edit");
            Do("DeleteEntry"); Do("Reveal", true); El<TextBlock>("EditErr").Text = "Not saved. Windows won't let GhostKey write to its folder. Move GhostKey to a folder you own, such as Documents."; Shot("edit-error");
            Do("Show", "Settings"); Shot("settings");
            set.Key = new Hotkey { Vk = 0xAB, Mods = 15, Presses = 1 }; Do("Show", "Settings"); Shot("settings-combo");
            set.Key = new Hotkey { Vk = 0x47, Scan = 0x22, Presses = 1 }; Do("Show", "Settings"); Shot("settings-warning");
            Do("CaptureKey"); Shot("settings-capture");
            Do("Show", "Setup"); Shot("change-master");
        }

        if (film) { Film(vault, some); return; }

        // A real window: the opening motion ends by itself, the height fits, and arrow keys can scroll to a far row.
        win.ShowActivated = false; win.WindowStartupLocation = WindowStartupLocation.Manual; win.Left = win.Top = -20000;
        Do("Rise"); win.Show(); Wait(400);
        var setup = El<FrameworkElement>("SetupView");
        Check(El<Grid>("Views").Opacity == 1 && ((TranslateTransform)El<Grid>("Views").RenderTransform).Y == 0, "the opening motion did not finish");
        Check(Math.Abs(win.ActualHeight - 44 - setup.DesiredSize.Height) < 1.5, "the window height does not fit its content");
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
            Check(win.ActualWidth == (pro ? 440 : 460) && Math.Abs(win.ActualHeight - 44 - El<FrameworkElement>("SettingsView").DesiredSize.Height) < 1.5, "the window does not fit the new look");
            El<Button>("BackBtn").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); Wait(100);
            Check(El<ListBox>("List").Items.Count == many.Count, "the list is empty after changing the look");
        }
        win.Hide(); Check(!win.IsVisible, "hiding");
        File.Delete(vaultFile); File.Delete(vaultFile + ".bak");
        Console.WriteLine("Saved to " + dir);
    }
}
