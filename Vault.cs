using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

public class Entry
{
    public string Title { get; set; }
    public string User { get; set; }
    public string Password { get; set; } // a card keeps its number here
    public string Kind { get; set; }     // "Card", "Wifi" or "Note"; anything else, and every entry from before 2026.12.27.04, is a login
    public string Folder { get; set; }
    public bool Favorite { get; set; }
    public string Expiry { get; set; }
    public string Code { get; set; }
    public string Note { get; set; }
    public Entry Copy() { return (Entry)MemberwiseClone(); }

    /// The quiet text at the end of a row.
    [ScriptIgnore] public string Detail
    {
        get
        {
            if (Kind == "Note") return "Note";
            if (Kind == "Wifi") return "Wi-Fi";
            if (Kind != "Card") return User;
            string n = Digits;
            return n.Length < 12 ? "Card" : "Card " + n.Substring(n.Length - 4);
        }
    }
    /// The card number without the spaces people write in it; many payment pages have no room for them.
    [ScriptIgnore] public string Digits { get { return (Password ?? "").Replace(" ", "").Replace("-", ""); } }
    [ScriptIgnore] public string Sub { get { return (string.IsNullOrEmpty(Detail) ? "No username" : Detail) + (Favorite ? ", favorite" : ""); } }
}

// File: "GHOST1" | iterations (4) | salt (32) | iv (16) | AES-256-CBC ciphertext | HMAC-SHA256 of everything before it (32)
// Key: PBKDF2-HMAC-SHA512(username \0 password) -> 64 bytes: first half encrypts, second half authenticates.
public class Vault
{
    const int Iterations = 300000, SaltLen = 32, IvLen = 16, MacLen = 32;
    static readonly byte[] Magic = Encoding.ASCII.GetBytes("GHOST1");
    static readonly int Head = Magic.Length + 4 + SaltLen + IvLen;

    readonly string path;
    byte[] key, salt, stamp; // stamp: the tail of the file as we last saw it
    int iterations;
    public List<Entry> Entries { get; private set; }

    Vault(string path) { this.path = path; Entries = new List<Entry>(); }

    public static Vault Create(string path, string user, string password)
    {
        if (File.Exists(path) || File.Exists(path + ".bak")) throw new IOException("A vault already exists here.");
        var v = new Vault(path);
        v.SetKey(user, password);
        v.Save(v.Entries);
        return v;
    }

    /// Returns null when the username or password is wrong (or the file was altered).
    public static Vault Open(string path, string user, string password)
    {
        byte[] f = File.ReadAllBytes(path);
        if (f.Length < Head + 16 + MacLen || !f.Take(Magic.Length).SequenceEqual(Magic))
            throw new InvalidDataException("The vault file is damaged.");
        int iter = BitConverter.ToInt32(f, Magic.Length);
        if (iter < 100000 || iter > 10000000) throw new InvalidDataException("The vault file is damaged.");

        var v = new Vault(path) { iterations = iter, salt = f.Skip(Magic.Length + 4).Take(SaltLen).ToArray() };
        v.key = Derive(user, password, v.salt, iter);
        int macAt = f.Length - MacLen;
        if (!Same(v.Mac(f, macAt), f.Skip(macAt).ToArray())) { v.Lock(); return null; }
        v.stamp = Tail(f);

        byte[] plain;
        using (var aes = v.Cipher(f.Skip(Head - IvLen).Take(IvLen).ToArray()))
        using (var d = aes.CreateDecryptor())
            plain = d.TransformFinalBlock(f, Head, macAt - Head);
        try { v.Entries = Json().Deserialize<List<Entry>>(Encoding.UTF8.GetString(plain)); }
        finally { Array.Clear(plain, 0, plain.Length); }
        return v;
    }

    /// Writes the list to disk first; memory only changes if that worked.
    public void Save(List<Entry> entries)
    {
        // shortcut: check-then-replace leaves a tiny race, use a lock file if two copies ever need to write at once
        if (File.Exists(path) && (stamp == null || !Same(stamp, Tail(File.ReadAllBytes(path)))))
            throw new IOException("The vault was changed by another copy of GhostKey. Lock, unlock and try again.");

        byte[] plain = Encoding.UTF8.GetBytes(Json().Serialize(entries)), iv = Random(IvLen), body;
        using (var aes = Cipher(iv))
        using (var e = aes.CreateEncryptor())
            body = e.TransformFinalBlock(plain, 0, plain.Length);
        Array.Clear(plain, 0, plain.Length);

        byte[] f = Magic.Concat(BitConverter.GetBytes(iterations)).Concat(salt).Concat(iv).Concat(body).ToArray();
        f = f.Concat(Mac(f, f.Length)).ToArray();

        WriteSafe(path, f);
        Entries = entries;
        stamp = Tail(f);
    }

    /// Never leaves a half-written file: writes beside it, then swaps, keeping the previous version as .bak.
    public static void WriteSafe(string path, byte[] f)
    {
        string tmp = path + ".tmp";
        using (var s = new FileStream(tmp, FileMode.Create, FileAccess.Write)) { s.Write(f, 0, f.Length); s.Flush(true); }
        if (File.Exists(path)) File.Replace(tmp, path, path + ".bak");
        else File.Move(tmp, path);
    }

    /// Keeps one copy per day in another folder, and the newest `keep` of them. `f` is the encrypted file as it is on disk.
    /// The name ends with a piece of the file's salt, so a new vault or a second one never replaces another vault's copies.
    public static void Backup(byte[] f, string folder, DateTime day, int keep)
    {
        string start = "GhostKey " + Environment.MachineName + " ";
        string end = " " + BitConverter.ToString(f, Magic.Length + 4, 3).Replace("-", "") + ".ghost";
        string path = Path.Combine(folder, start + day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) + end);
        var ours = Directory.GetFiles(folder, start + "*" + end).Where(p => System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(p).Substring(start.Length), @"^\d{4}-\d\d-\d\d" + end.Replace(".", @"\.") + "$"))
            .OrderBy(p => p, StringComparer.OrdinalIgnoreCase).ToList();
        if (ours.Count > 0 && File.ReadAllBytes(ours.Last()).SequenceEqual(f)) return;
        using (var s = new FileStream(path + ".tmp", FileMode.Create, FileAccess.Write)) { s.Write(f, 0, f.Length); s.Flush(true); }
        File.Delete(path);
        File.Move(path + ".tmp", path);
        ours.RemoveAll(p => p.Equals(path, StringComparison.OrdinalIgnoreCase));
        foreach (var p in ours.Take(ours.Count + 1 - keep)) File.Delete(p);
    }

    /// A random password with at least one of each kind of character. Look-alikes (l I 1 O 0) are left out, for the ones that get read aloud.
    public static string Make(int length, bool symbols)
    {
        var sets = new[] { "abcdefghijkmnopqrstuvwxyz", "ABCDEFGHJKLMNPQRSTUVWXYZ", "23456789", "!@#$%^&*-_=+?" }.Take(symbols ? 4 : 3).ToArray();
        string all = string.Concat(sets);
        int fair = 256 - 256 % all.Length; // bytes above this would favour the first characters
        while (true)
        {
            string p = "";
            while (p.Length < length) p += string.Concat(Random(64).Where(b => b < fair).Select(b => all[b % all.Length]).Take(length - p.Length));
            if (sets.All(s => p.Any(s.Contains))) return p;
        }
    }

    /// Reads the file that browsers and other password managers export. Leaves out what `have` already holds, and counts those and the rows with nothing to keep.
    public static List<Entry> Import(string csv, List<Entry> have, out int same, out int empty)
    {
        // Bookkeeping of other programs. Any other column GhostKey has no box for goes into the note, because the user may delete the file afterwards.
        const string dull = "|type|reprompt|archived|guid|httprealm|formactionorigin|timecreated|timelastused|timepasswordchanged|icon|last modified|created|createtime|modifytime|vault|";
        var rows = Csv(csv, csv.StartsWith("\"Account\",\"Login Name\""));
        var head = rows.Count == 0 ? new string[0] : rows[0].Select(h => h.Trim().ToLowerInvariant()).ToArray();
        if (!head.Contains("password") && !head.Contains("login_password")) throw new FormatException("That file has no password column, so it isn't a password export.");
        Func<Entry, string> id = e => string.Join("\0", e.Kind ?? "", e.Title, e.User, e.Password, e.Note);
        var known = new HashSet<string>(have.Select(id));
        var found = new List<Entry>(); same = empty = 0;
        foreach (var r in rows.Skip(1).Where(r => r.Any(c => c.Trim() != "")))
        {
            var used = new HashSet<int>();
            Func<string, string> get = names =>
            {
                foreach (int i in names.Split('|').Select(n => Array.IndexOf(head, n)).Where(i => i >= 0 && i < r.Length && r[i].Trim() != "")) { used.Add(i); return r[i]; }
                return "";
            };
            string url = get("url|login_uri|web site|website").Trim(), host = url, card = get("cardnumber").Trim();
            Uri u; if (Uri.TryCreate(url, UriKind.Absolute, out u) && u.Host != "") host = u.Host;
            if (host.StartsWith("www.")) host = host.Substring(4);
            var e = new Entry { Title = get("name|title|account").Trim(), Kind = "", Password = get("password|login_password"), Folder = get("folder|grouping|group").Trim(), Favorite = new[] { "1", "true" }.Contains(get("favorite|fav").Trim().ToLowerInvariant()) };
            if (e.Password == "" && card != "") { e.Kind = "Card"; e.Password = card; e.User = get("cardholdername").Trim(); e.Expiry = get("expirydate").Trim(); e.Code = get("cvc").Trim(); }
            else e.User = get("username|login_username|login name|login|email|user").Trim();
            var notes = new List<string> { get("note|notes|extra|comments").Trim() };
            for (int i = 0; i < r.Length; i++) if (r[i].Trim() != "" && !used.Contains(i) && (i >= head.Length || !dull.Contains("|" + head[i] + "|"))) notes.Add((i < head.Length ? head[i] : "more") + ": " + r[i].Trim());
            if (e.Password == "")
            {
                if (notes.All(n => n == "")) { empty++; continue; }
                e.Kind = "Note"; e.Password = null; notes.Insert(0, e.User); e.User = null;
            }
            if (e.Title != "" && e.Title.IndexOf(host, StringComparison.OrdinalIgnoreCase) < 0) notes.Add(url);
            if (e.Title == "") e.Title = host == "" ? "Imported" : host;
            e.Note = string.Join("\r\n", notes.Where(n => n != "")); if (e.Note == "") e.Note = null;
            if (known.Add(id(e))) found.Add(e); else same++;
        }
        return found;
    }

    /// The rows of a CSV file. Quoted fields may hold commas, line breaks, and quotes written twice, or, from KeePass 1.x, after a backslash.
    static List<string[]> Csv(string t, bool backslash)
    {
        var rows = new List<string[]>(); var row = new List<string>(); var f = new StringBuilder(); bool quoted = false;
        for (int i = 0; i < t.Length; i++)
        {
            char c = t[i], next = i + 1 < t.Length ? t[i + 1] : '\0';
            if (quoted && backslash && c == '\\') { f.Append(next); i++; }
            else if (quoted) { if (c != '"') f.Append(c); else if (next == '"') { f.Append(c); i++; } else quoted = false; }
            else if (c == '"' && f.Length == 0) quoted = true;
            else if (c == ',' || c == '\n') { row.Add(f.ToString()); f.Clear(); if (c == '\n') { rows.Add(row.ToArray()); row.Clear(); } }
            else if (c != '\r' || next != '\n') f.Append(c);
        }
        if (quoted) throw new FormatException("The file is cut off or damaged. Export it again.");
        if (f.Length > 0 || row.Count > 0) { row.Add(f.ToString()); rows.Add(row.ToArray()); }
        return rows;
    }

    static byte[] Tail(byte[] f) { return f.Skip(f.Length - MacLen).ToArray(); }

    public bool Check(string user, string password)
    {
        byte[] k = Derive(user, password, salt, iterations);
        bool ok = Same(k, key);
        Array.Clear(k, 0, k.Length);
        return ok;
    }

    /// Returns false when the login changed but the .bak copy still opens with the old one.
    public bool ChangeMaster(string user, string password)
    {
        byte[] oldKey = key, oldSalt = salt; int oldIter = iterations;
        try { SetKey(user, password); Save(Entries); }
        catch { key = oldKey; salt = oldSalt; iterations = oldIter; throw; }
        Array.Clear(oldKey, 0, oldKey.Length);
        // Save again so the .bak copy no longer opens with the old password. Antivirus or a sync program may hold it briefly.
        for (int i = 0; i < 5; i++)
        {
            try { Save(Entries); return true; }
            catch (Exception) { System.Threading.Thread.Sleep(200); }
        }
        return false;
    }

    public void Lock()
    {
        if (key != null) Array.Clear(key, 0, key.Length);
        Entries = new List<Entry>();
    }

    void SetKey(string user, string password)
    {
        iterations = Iterations;
        salt = Random(SaltLen);
        key = Derive(user, password, salt, iterations);
    }

    static JavaScriptSerializer Json() { return new JavaScriptSerializer { MaxJsonLength = int.MaxValue }; }

    static byte[] Random(int n)
    {
        var b = new byte[n];
        using (var r = RandomNumberGenerator.Create()) r.GetBytes(b);
        return b;
    }

    Aes Cipher(byte[] iv)
    {
        var a = Aes.Create();
        a.Mode = CipherMode.CBC; a.Padding = PaddingMode.PKCS7;
        a.Key = key.Take(32).ToArray(); a.IV = iv;
        return a;
    }

    byte[] Mac(byte[] data, int count)
    {
        using (var h = new HMACSHA256(key.Skip(32).ToArray())) return h.ComputeHash(data, 0, count);
    }

    static bool Same(byte[] a, byte[] b)
    {
        if (a.Length != b.Length) return false;
        int d = 0;
        for (int i = 0; i < a.Length; i++) d |= a[i] ^ b[i];
        return d == 0;
    }

    static byte[] Derive(string user, string password, byte[] salt, int iterations)
    {
        byte[] pw = Encoding.UTF8.GetBytes(user.Trim().ToLowerInvariant().Normalize() + "\0" + password.Normalize());
        var output = new byte[64];
        IntPtr alg;
        // Windows' own PBKDF2: many times faster than the .NET Framework one, so the iteration count can be high.
        int rc = BCryptOpenAlgorithmProvider(out alg, "SHA512", null, 8 /* HMAC */);
        if (rc != 0) throw new CryptographicException(rc);
        try { rc = BCryptDeriveKeyPBKDF2(alg, pw, pw.Length, salt, salt.Length, (ulong)iterations, output, output.Length, 0); }
        finally { BCryptCloseAlgorithmProvider(alg, 0); Array.Clear(pw, 0, pw.Length); }
        if (rc != 0) throw new CryptographicException(rc);
        return output;
    }

    [DllImport("bcrypt.dll", CharSet = CharSet.Unicode)] static extern int BCryptOpenAlgorithmProvider(out IntPtr alg, string id, string impl, uint flags);
    [DllImport("bcrypt.dll")] static extern int BCryptDeriveKeyPBKDF2(IntPtr prf, byte[] pw, int pwLen, byte[] salt, int saltLen, ulong iterations, byte[] key, int keyLen, uint flags);
    [DllImport("bcrypt.dll")] static extern int BCryptCloseAlgorithmProvider(IntPtr alg, uint flags);
}
