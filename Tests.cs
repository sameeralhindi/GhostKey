using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

static class Tests
{
    static int n;
    static void Ok(bool c, string what) { n++; if (!c) { Console.WriteLine("FAIL: " + what); Environment.Exit(1); } }

    // Tests.exe [vault|taps]: the two halves are independent, so they can be run side by side
    static void Main(string[] args)
    {
        if (args.Contains("taps")) { TapTests(); Console.WriteLine("taps OK, " + n + " checks"); return; }
        string dir = Path.Combine(Path.GetTempPath(), "ghostkey-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try { VaultTests(Path.Combine(dir, "vault.ghost")); BackupTests(Directory.CreateDirectory(Path.Combine(dir, "copies")).FullName); } finally { Directory.Delete(dir, true); }
        ImportTests();
        if (args.Length == 0) TapTests();
        Console.WriteLine("OK, " + n + " checks");
    }

    static void VaultTests(string p)
    {
        const string secret = "S3cr\u00e9t-\u0645\u0631\u062d\u0628\u0627-\U0001F511";
        var v = Vault.Create(p, "Sam", "correct horse battery");
        v.Save(new List<Entry> { new Entry { Title = "Mail", User = "sam@x", Password = secret } });
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var o = Vault.Open(p, " sAM ", "correct horse battery");
        Console.WriteLine("unlock " + sw.ElapsedMilliseconds + " ms");
        Ok(o != null && o.Entries.Single().Password == secret, "round trip, username case-insensitive");
        Ok(Vault.Open(p, "Sam", "correct horse batterY") == null, "wrong password");
        Ok(Vault.Open(p, "Sun", "correct horse battery") == null, "wrong username");
        string raw = Encoding.UTF8.GetString(File.ReadAllBytes(p));
        Ok(!raw.Contains("Mail") && !raw.Contains("sam@x") && !raw.Contains("S3cr"), "nothing readable in the file");

        byte[] good = File.ReadAllBytes(p);
        var spots = new[] { 12, 45, 60, good.Length - 1 };
        var refused = spots.AsParallel().Select(at =>
        {
            var bad = (byte[])good.Clone(); bad[at] ^= 1; File.WriteAllBytes(p + at, bad);
            return Vault.Open(p + at, "Sam", "correct horse battery") == null;
        }).ToArray();
        Ok(refused.All(x => x), "tampering is refused");
        File.WriteAllBytes(p, new byte[5]);
        try { Vault.Open(p, "Sam", "x"); Ok(false, "damaged file"); } catch (InvalidDataException) { }
        File.WriteAllBytes(p, good);

        try { Vault.Create(p, "a", "b"); Ok(false, "must not overwrite a vault"); } catch (IOException) { }
        using (new FileStream(p, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            try { o.Save(new List<Entry>()); Ok(false, "save on a held file"); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            Ok(o.Entries.Count == 1, "failed save keeps the list");
        }
        Ok(o.Check("sam", "correct horse battery") && !o.Check("sam", "no"), "check");
        try { o.ChangeMaster("Sam", "abcdefghijk\uD83D"); Ok(false, "invalid text"); } catch (ArgumentException) { }
        o.Save(o.Entries);
        Ok(Vault.Open(p, "Sam", "correct horse battery") != null, "a failed change of login leaves the old one working");
        try { v.Save(new List<Entry>()); Ok(false, "stale copy must not overwrite"); } catch (IOException) { }
        o.ChangeMaster("Sam", "a brand new phrase");
        Ok(Vault.Open(p, "Sam", "correct horse battery") == null, "old password dead");
        Ok(Vault.Open(p + ".bak", "Sam", "correct horse battery") == null, "old password dead on the backup");
        Ok(Vault.Open(p, "Sam", "a brand new phrase").Entries.Count == 1, "new password works");
        File.Delete(p);
        try { Vault.Create(p, "a", "b"); Ok(false, "must not start over beside a backup"); } catch (IOException) { }
    }

    static void BackupTests(string dir)
    {
        // An entry saved before cards and folders existed still opens as a login, and the new parts survive a round trip.
        string p = Path.Combine(dir, "kinds.ghost");
        var v = Vault.Create(p, "a", "b");
        v.Save(new List<Entry> { new Entry { Title = "Old", User = "me", Password = "x" }, new Entry { Title = "Visa", Kind = "Card", Password = "4111 1111-1111 1234", Expiry = "12/29", Code = "007", Folder = "Money", Favorite = true }, new Entry { Title = "Door", Kind = "Note", Note = "one\r\ntwo" } });
        var e = Vault.Open(p, "a", "b").Entries;
        Ok(e[0].Kind == null && e[0].Detail == "me" && !e[0].Favorite, "a login stays a login");
        Ok(e[1].Digits == "4111111111111234" && e[1].Detail == "Card 1234" && e[1].Code == "007" && e[1].Expiry == "12/29" && e[1].Folder == "Money" && e[1].Favorite, "card round trip");
        Ok(e[2].Note == "one\r\ntwo" && e[2].Detail == "Note", "note round trip");
        Ok(!Encoding.UTF8.GetString(File.ReadAllBytes(p)).Contains("4111"), "card number is encrypted");

        string start = Path.Combine(dir, "GhostKey " + Environment.MachineName + " ");
        string stranger = Path.Combine(dir, "GhostKey OTHER-PC 2020-01-01.ghost"), mine = start + "old one.ghost";
        File.WriteAllText(stranger, "keep"); File.WriteAllText(mine, "keep");
        var day = new DateTime(2026, 1, 1);
        Func<byte, byte, byte[]> file = (salt, body) => { var f = new byte[60]; f[10] = salt; f[59] = body; return f; };
        for (byte i = 0; i < 14; i++) Vault.Backup(file(1, i), dir, day.AddDays(i), 10);
        var left = Directory.GetFiles(dir, "GhostKey " + Environment.MachineName + " 20*.ghost").OrderBy(x => x).ToArray();
        Ok(left.Length == 10 && left[0].EndsWith("2026-01-05 010000.ghost") && File.ReadAllBytes(left[9])[59] == 13, "the newest 10 days are kept");
        Ok(File.Exists(stranger) && File.Exists(mine), "other files in the folder are left alone");
        Vault.Backup(file(1, 99), dir, day.AddDays(13), 10);
        Ok(File.ReadAllBytes(left[9])[59] == 99 && File.Exists(left[0]), "a second change on one day updates that day's copy");
        Vault.Backup(file(1, 99), dir, day.AddDays(20), 10);
        Ok(File.Exists(left[0]) && !File.Exists(start + "2026-01-21 010000.ghost"), "no copy when nothing changed");
        for (byte i = 0; i < 14; i++) Vault.Backup(file(2, i), dir, day.AddDays(13 + i), 10);
        Ok(left.All(File.Exists) && File.ReadAllBytes(left[9])[59] == 99, "a new vault never replaces or pushes out the old one's copies");
        Vault.Backup(file(1, 5), dir, day.AddDays(-30), 10);
        Ok(File.Exists(start + "2025-12-02 010000.ghost"), "a clock set back does not delete the new copy");
        try { Vault.Backup(file(1, 1), Path.Combine(dir, "gone"), day, 10); Ok(false, "missing folder"); } catch (DirectoryNotFoundException) { }

        var made = Enumerable.Range(0, 3000).Select(i => Vault.Make(12, true)).ToList();
        Ok(made.All(m => m.Length == 12 && m.Any(char.IsLower) && m.Any(char.IsUpper) && m.Any(char.IsDigit) && m.Any(c => !char.IsLetterOrDigit(c))), "every generated password has all four kinds");
        Ok(made.Distinct().Count() == 3000 && !made.Any(m => m.IndexOfAny("lI1O0".ToCharArray()) >= 0), "generated passwords differ and have no look-alikes");
        Ok(Vault.Make(32, false).All(char.IsLetterOrDigit) && Vault.Make(32, false).Length == 32, "no symbols when not wanted");
        var each = string.Concat(Enumerable.Range(0, 2000).Select(i => Vault.Make(32, true))).GroupBy(c => c).Select(g => g.Count()).ToList();
        Ok(each.Count == 70 && each.Min() > 700 && each.Max() < 1130, "all characters are about equally likely");
    }

    static void ImportTests()
    {
        int same, empty; var none = new List<Entry>();
        // Chrome, Edge and passwords.google.com. The password has a comma, quotes, spaces at both ends and Arabic in it.
        string chrome = "name,url,username,password,note\r\nexample.com,https://www.example.com/login,sam@x,\" a,\"\"b\"\" \u0645\u0631 \",\r\nMy bank,https://bank.example/in,77,p2,\"line 1\r\nline 2\"\r\n,android://hash@com.shop.app/,sam,p3,\r\nold.example,https://old.example/,sam,,\r\n";
        var l = Vault.Import(chrome, none, out same, out empty);
        Ok(l.Count == 3 && same == 0 && empty == 1, "chrome rows, one without a password");
        Ok(l[0].Title == "example.com" && l[0].User == "sam@x" && l[0].Password == " a,\"b\" \u0645\u0631 " && l[0].Note == null && l[0].Kind == "", "password kept exactly");
        Ok(l[1].Note == "line 1\r\nline 2\r\nhttps://bank.example/in", "note with a line break, and the address when the name doesn't show it");
        Ok(l[2].Title == "com.shop.app", "no name: named after the site");
        Ok(Vault.Import(chrome, l, out same, out empty).Count == 0 && same == 3, "importing again adds nothing");
        Ok(Vault.Import(chrome + "example.com,https://www.example.com/login,sam@x,other,", l, out same, out empty).Single().Password == "other", "a different password for the same login is kept, last line without an end");
        l = Vault.Import("\"url\",\"username\",\"password\",\"httpRealm\",\"guid\"\n\"https://a.example\",\"u\",\"\"\"\",\"\",\"{1}\"\n\n", none, out same, out empty);
        Ok(l.Single().Title == "a.example" && l[0].Password == "\"", "firefox, a password that is one quote");
        l = Vault.Import("folder,favorite,type,name,notes,fields,reprompt,login_uri,login_username,login_password,login_totp\nWork,1,login,Git,,recovery: 1234,0,https://git.example,dev,pw,SEED\n,,note,Door,code 0000,,0,,,,\n", none, out same, out empty);
        Ok(l[0].Folder == "Work" && l[0].Favorite && l[0].Note == "fields: recovery: 1234\r\nlogin_totp: SEED\r\nhttps://git.example" && l[1].Kind == "Note" && l[1].Note == "code 0000" && l[1].Password == null, "bitwarden folder, favorite, key and secure note");
        l = Vault.Import("\"Account\",\"Login Name\",\"Password\",\"Web Site\",\"Comments\"\r\n\"Kee\",\"k\",\"ab\\\"c\\\\d\",\"\",\"\"\r\n", none, out same, out empty);
        Ok(l.Single().Password == "ab\"c\\d", "keepass writes quotes and backslashes its own way");
        Ok(Vault.Import("name,password\nx,\"a\\\"", none, out same, out empty).Single().Password == "a\\", "elsewhere a backslash is just a backslash");
        l = Vault.Import("name,url,email,username,password,note,totp\nP,,me@mail,nick,pw,,\n", none, out same, out empty);
        Ok(l[0].User == "nick" && l[0].Note == "email: me@mail", "a second login name is kept");
        l = Vault.Import("name,url,username,password,note,cardholdername,cardnumber,cvc,expirydate,type\nVisa,,,,,Sam,4111111111111111,123,08/29,credit_card\n", none, out same, out empty);
        Ok(l.Single().Kind == "Card" && l[0].Password == "4111111111111111" && l[0].Code == "123" && l[0].Expiry == "08/29" && l[0].User == "Sam" && l[0].Note == null, "nordpass card");
        foreach (var bad in new[] { "", "a,b\n1,2", "name,password\nx,\"cut" })
            try { Vault.Import(bad, none, out same, out empty); Ok(false, "accepted a file that is not an export"); } catch (FormatException) { n++; }
    }

    static void TapTests()
    {
        const int F8 = 0x77, A = 0x41, Ctrl = 0xA2, Win = 0x5B;
        // plain key x2
        var r = new Rig(F8, 0, 2);
        r.Tap(F8, 0); Ok(r.Fired == 0 && r.Sent == "", "first press waits");
        r.Tap(F8, 200); Ok(r.Fired == 1 && r.Sent == "" && r.Passed == "", "second press fires, nothing leaks");
        r.Tap(F8, 1000); r.T.Expire(); Ok(r.Fired == 1 && r.Sent == "77+77-", "lone press is replayed");
        r.Clear(); r.Tap(F8, 3000); r.Tap(A, 3100); Ok(r.Sent == "77+77-41+" && r.Passed == "41-", "order kept when another key follows");
        r.Tap(F8, 3200); Ok(r.Fired == 1, "other key resets the count");
        // holding a key is one press
        r = new Rig(F8, 0, 2);
        r.Down(F8, 0); r.Down(F8, 100); r.Down(F8, 200); Ok(r.Fired == 0, "auto-repeat is not a press");
        r.T.Expire(); r.Clear(); r.Down(F8, 500); Ok(r.Passed == "77+", "held key repeats normally after replay");
        // x1 and x3
        r = new Rig(F8, 0, 1); r.Tap(F8, 0); Ok(r.Fired == 1 && r.Passed == "", "single press");
        r = new Rig(F8, 0, 3); r.Tap(F8, 0); r.Tap(F8, 200); Ok(r.Fired == 0, "two of three"); r.Tap(F8, 400); Ok(r.Fired == 1, "three of three");
        // our own window: the key types normally
        r = new Rig(A, 0, 1) { Own = true }; r.Tap(A, 0); Ok(r.Fired == 0 && r.Passed == "41+41-", "usable inside the app");
        // Ctrl x2
        r = new Rig(Ctrl, 0, 2); r.Tap(Ctrl, 0); r.Tap(Ctrl, 200); Ok(r.Fired == 1, "ctrl twice");
        r = new Rig(Ctrl, 0, 2);
        for (int i = 0; i < 2; i++) { r.Down(Ctrl, i * 200); r.Tap(0x43, i * 200 + 50); r.Up(Ctrl, i * 200 + 100); }
        Ok(r.Fired == 0 && !r.Passed.Contains("E8"), "ctrl+c twice is not ctrl twice");
        r = new Rig(Ctrl, 0, 2) { Mouse = true }; r.Tap(Ctrl, 0); r.Tap(Ctrl, 200); Ok(r.Fired == 0, "ctrl+click twice");
        r = new Rig(Ctrl, 0, 2); r.Tap(Ctrl, 0); r.Tap(Ctrl, 900); Ok(r.Fired == 0, "too slow");
        // Win x2: Start must not open, but a lone Win still opens it
        r = new Rig(Win, 0, 2); r.Tap(Win, 0); r.Tap(Win, 200); Ok(r.Fired == 1 && r.Sent == "E8+E8-5B-E8+E8-5B-", "win twice is masked");
        r = new Rig(Win, 0, 2); r.Tap(Win, 0); r.Clear(); r.T.Expire(); Ok(r.Sent == "5B+5B-", "lone win replayed");
        r = new Rig(Win, 0, 2); r.Down(Win, 0); r.Up(Win, 80); r.Down(Win, 400); r.Up(Win, 540); Ok(r.Fired == 1, "slow second press still counts");
        r = new Rig(Ctrl, 0, 2); r.Down(Ctrl, 0); r.Tap(A, 60); r.Tap(Ctrl, 5000); r.Tap(Ctrl, 5200); Ok(r.Fired == 1, "recovers from a missed release");
        r = new Rig(0x47, 8, 1) { Mods = 8 }; r.Tap(0x47, 0); Ok(r.Fired == 1 && r.Sent == "E8+E8-", "win+g does not open Start");
        // Ctrl+Shift+A x1, x2
        r = new Rig(A, 3, 1) { Mods = 3 }; r.Tap(A, 0); Ok(r.Fired == 1 && r.Passed == "", "combination");
        r.Mods = 1; r.Tap(A, 900); Ok(r.Fired == 1, "wrong modifiers");
        r = new Rig(A, 3, 2) { Mods = 3 }; r.Tap(A, 0); r.Up(Ctrl, 50); r.Down(Ctrl, 100); r.Tap(A, 200); Ok(r.Fired == 1, "combination twice, modifiers released between");
    }

    class Rig
    {
        public Taps T; public int Fired, Mods; public string Sent = "", Passed = ""; public bool Own, Mouse; long now, due = long.MaxValue;
        static string S(KeyEv e) { return e.Vk.ToString("X2") + (e.Up ? "-" : "+"); }
        public Rig(int vk, int mods, int presses)
        {
            T = new Taps { Key = new Hotkey { Vk = vk, Mods = mods, Presses = presses }, Fire = () => Fired++, Timer = b => due = b ? now + Taps.Gap : long.MaxValue, ModsHeld = () => Mods, MouseUsed = () => Mouse };
            T.Inject = l => { foreach (var e in l) Sent += S(e); };
        }
        void Ev(int vk, long t, bool up) { now = t; if (now >= due) T.Expire(); var e = new KeyEv(vk, 0, false, up); if (!T.On(e, t + 10000, Own)) Passed += S(e); }
        public void Down(int vk, long t) { Ev(vk, t, false); }
        public void Up(int vk, long t) { Ev(vk, t, true); }
        public void Tap(int vk, long t) { Down(vk, t); Up(vk, t + 40); }
        public void Clear() { Sent = Passed = ""; }
    }
}
