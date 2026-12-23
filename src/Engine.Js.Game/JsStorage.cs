using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.JavaScript.NodeApi;

namespace Engine.Js.Game;

/// <summary>J28: the values behind a page's localStorage (with a folder) or sessionStorage (without one); js/engine/storage.js
/// is the page's half. The values live here, not in the page: a development reload runs two pages for a moment, and both see
/// the same ones. A change is in memory at once and in the file within a second (a thread of its own writes it); Flush waits.
/// The file is replaced whole: a temporary file, flushed to the disk, takes its place and the previous one stays as .bak.
/// Nothing is opened or made before the page first uses localStorage. Problems are named once on stderr (JS_STORAGE_*)
/// and never stop the game.</summary>
internal sealed class JsStorage : IDisposable
{
    /// <summary>Chrome's limit: keys and values together, in UTF-16 units.</summary>
    public const int Limit = 5 * 1024 * 1024;
    private const string FileName = "local-storage.bin";
    private const int Version = 1, HashBytes = 32;
    private static ReadOnlySpan<byte> Magic => "ENGSTOR\0"u8;
    private static readonly TimeSpan Gather = TimeSpan.FromMilliseconds(400);

    private readonly string folder, file, backup;
    private readonly object gate = new(), writing = new();
    private readonly AutoResetEvent changed = new(false);
    private OrderedDictionary<string, string> values = new(StringComparer.Ordinal);
    private long units;
    private bool opened, saves, dirty, failed;
    private volatile bool stopping;
    private FileStream owner;
    private Thread writer;
    private EventHandler exit;

    /// <param name="folder">Where the file goes, or null: memory only.</param>
    public JsStorage(string folder)
    {
        this.folder = folder;
        if (folder != null) { file = Path.Combine(folder, FileName); backup = file + ".bak"; }
    }

    /// <summary>The folder of a game's saved data for this Windows user.</summary>
    public static string DefaultFolder(string id, bool development)
    {
        string f = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify), "LLMGameEngine", "Games", id);
        return development ? Path.Combine(f, "dev") : f;
    }

    /// <summary>The id, which is one folder name on every system, or JS_STORAGE_ID_INVALID.</summary>
    public static string CheckId(string id)
    {
        bool ok = !string.IsNullOrWhiteSpace(id) && id.Length <= 100 && id[0] != ' ' && id[^1] is not (' ' or '.');
        if (ok) foreach (char c in id) ok &= c >= ' ' && !"<>:\"/\\|?*".Contains(c);
        if (ok)
        {
            string stem = id.Split('.')[0].TrimEnd().ToUpperInvariant();
            ok = stem is not ("CON" or "PRN" or "AUX" or "NUL") && !(stem.Length == 4 && (stem.StartsWith("COM", StringComparison.Ordinal) || stem.StartsWith("LPT", StringComparison.Ordinal)) && char.IsDigit(stem[3]));
        }
        return ok ? id : throw new JsGameException("JS_STORAGE_ID_INVALID: \"" + id + "\" (JsGameOptions.StorageId is one folder name: 1 to 100 characters, none of <>:\"/\\|?*, no space or dot at the end)");
    }

    // ---- the page's calls (the page thread; two pages during a reload are on the same thread) ----

    public JSValue Bind()
    {
        var o = JSValue.CreateObject();
        o["length"] = JSValue.CreateFunction("length", _ => { lock (gate) { Open(); return values.Count; } });
        o["key"] = JSValue.CreateFunction("key", a => { int i = a[0].GetValueInt32(); lock (gate) { Open(); return i >= 0 && i < values.Count ? JSValue.CreateStringUtf16(values.GetAt(i).Key) : JSValue.Null; } });
        o["get"] = JSValue.CreateFunction("get", a => Get(a[0].GetValueStringUtf16()) is { } v ? JSValue.CreateStringUtf16(v) : JSValue.Null);
        o["set"] = JSValue.CreateFunction("set", a => Set(a[0].GetValueStringUtf16(), a[1].GetValueStringUtf16()));
        o["remove"] = JSValue.CreateFunction("remove", a => { Remove(a[0].GetValueStringUtf16()); return JSValue.Undefined; });
        o["clear"] = JSValue.CreateFunction("clear", _ => { Clear(); return JSValue.Undefined; });
        return o;
    }

    public string Get(string key) { lock (gate) { Open(); return values.TryGetValue(key, out var v) ? v : null; } }

    /// <returns>false: over <see cref="Limit"/>; nothing changed.</returns>
    public bool Set(string key, string value)
    {
        lock (gate)
        {
            Open();
            bool had = values.TryGetValue(key, out var old);
            if (had && old == value) return true;
            long next = units + value.Length - (had ? old.Length : -key.Length);
            // As in Chrome: a change that makes the whole smaller is taken even from above the limit.
            if (next > Limit && next > units) return false;
            values[key] = value; units = next;
            Changed();
            return true;
        }
    }

    public void Remove(string key)
    {
        lock (gate) { Open(); if (values.Remove(key, out var old)) { units -= key.Length + old.Length; Changed(); } }
    }

    public void Clear()
    {
        lock (gate) { Open(); if (values.Count > 0) { values.Clear(); units = 0; Changed(); } }
    }

    // ---- the file ----

    private void Changed() { if (saves) { dirty = true; changed.Set(); } }

    // In gate, at the first use.
    private void Open()
    {
        if (opened) return;
        opened = true;
        if (folder == null) return;
        try
        {
            Directory.CreateDirectory(folder);
            try { owner = new FileStream(Path.Combine(folder, "local-storage.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
            catch (IOException e) when (e is not (DirectoryNotFoundException or PathTooLongException))
            { Say("JS_STORAGE_IN_USE", "another running copy of the game saves to " + folder + "; this one reads the saved values and does not save"); }
            saves = Read() && owner != null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        { Say("JS_STORAGE_READ_FAILED", folder + ": " + e.Message + " (localStorage works, but is not saved)"); }
        if (!saves) return;
        exit = (_, _) => Flush();
        AppDomain.CurrentDomain.ProcessExit += exit;
        writer = new Thread(Write) { IsBackground = true, Name = "localStorage" };
        writer.Start();
    }

    // Loads the values. false: the file must not be replaced.
    private bool Read()
    {
        var main = Load(file, out var found);
        if (main == State.Good) { Take(found); return true; }
        if (main == State.Newer) { Say("JS_STORAGE_VERSION", file + " is from a newer engine; it is left as it is and localStorage is not saved"); return false; }
        var second = Load(backup, out found);
        if (second == State.Newer) { Say("JS_STORAGE_VERSION", backup + " is from a newer engine; localStorage is not saved"); return false; }
        if (second == State.Good) Take(found);
        if (main == State.Missing && second != State.Bad) return true;
        string outcome = second == State.Good ? "the previous version (.bak) is used" : "localStorage starts empty";
        if (owner == null) { Say("JS_STORAGE_CORRUPT", file + ": " + outcome); return false; }
        string stamp = ".corrupt-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff", System.Globalization.CultureInfo.InvariantCulture);
        if (main == State.Bad) File.Move(file, file + stamp);
        if (second == State.Bad) File.Move(backup, backup + stamp);
        Say("JS_STORAGE_CORRUPT", file + ": " + outcome + "; the damaged file is kept as *" + stamp);
        return true;
    }

    private void Take(OrderedDictionary<string, string> found)
    {
        values = found; units = 0;
        foreach (var (k, v) in found) units += k.Length + v.Length;
    }

    private enum State { Missing, Good, Bad, Newer }

    private static State Load(string path, out OrderedDictionary<string, string> found)
    {
        found = null;
        byte[] data;
        try
        {
            using var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (s.Length > 4L * Limit) return State.Bad; // 2 bytes a unit and 8 an entry stay below this
            data = new byte[s.Length];
            s.ReadExactly(data);
        }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return State.Missing; }
        catch (EndOfStreamException) { return State.Bad; }
        return Parse(data, out found);
    }

    // magic, version, count, then per entry: key length, key, value length, value (UTF-16, so a lone surrogate stays), SHA-256.
    private static State Parse(ReadOnlySpan<byte> data, out OrderedDictionary<string, string> found)
    {
        found = null;
        if (data.Length < Magic.Length + 4 || !data.StartsWith(Magic)) return State.Bad;
        if (BinaryPrimitives.ReadInt32LittleEndian(data[Magic.Length..]) > Version) return State.Newer;
        if (data.Length < Magic.Length + 8 + HashBytes) return State.Bad;
        var body = data[..^HashBytes];
        if (!SHA256.HashData(body).AsSpan().SequenceEqual(data[^HashBytes..])) return State.Bad;
        int at = Magic.Length + 4, count = BinaryPrimitives.ReadInt32LittleEndian(body[at..]);
        at += 4;
        var result = new OrderedDictionary<string, string>(StringComparer.Ordinal);
        for (int i = 0; i < count; i++)
            if (!Text(body, ref at, out var k) || !Text(body, ref at, out var v) || !result.TryAdd(k, v)) return State.Bad;
        if (at != body.Length) return State.Bad;
        found = result;
        return State.Good;
    }

    private static bool Text(ReadOnlySpan<byte> body, ref int at, out string text)
    {
        text = null;
        if (body.Length - at < 4) return false;
        int n = BinaryPrimitives.ReadInt32LittleEndian(body[at..]); at += 4;
        if (n < 0 || n > (body.Length - at) / 2) return false;
        text = new string(MemoryMarshal.Cast<byte, char>(body.Slice(at, n * 2))); at += n * 2;
        return true;
    }

    private static byte[] Format(KeyValuePair<string, string>[] entries)
    {
        int size = Magic.Length + 8 + HashBytes;
        foreach (var (k, v) in entries) size += 8 + 2 * (k.Length + v.Length);
        var data = new byte[size];
        Magic.CopyTo(data);
        int at = Magic.Length;
        void Int(int v) { BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(at), v); at += 4; }
        void Str(string s) { Int(s.Length); MemoryMarshal.AsBytes(s.AsSpan()).CopyTo(data.AsSpan(at)); at += s.Length * 2; }
        Int(Version); Int(entries.Length);
        foreach (var (k, v) in entries) { Str(k); Str(v); }
        SHA256.HashData(data.AsSpan(0, at), data.AsSpan(at));
        return data;
    }

    private void Write()
    {
        while (!stopping)
        {
            changed.WaitOne();
            if (stopping) return;
            Thread.Sleep(Gather); // the changes that follow go into the same file
            Save();
        }
    }

    /// <summary>Any thread: returns when the values of now are in the file (or could not be written).</summary>
    public void Flush() { if (Volatile.Read(ref saves)) Save(); }

    private void Save()
    {
        lock (writing)
        {
            KeyValuePair<string, string>[] entries;
            lock (gate) { if (!dirty || owner == null) return; dirty = false; entries = [.. values]; }
            try
            {
                string next = file + ".new";
                using (var s = new FileStream(next, FileMode.Create, FileAccess.Write, FileShare.None)) { s.Write(Format(entries)); s.Flush(true); }
                for (int attempt = 0; ; attempt++)
                    try { if (File.Exists(file)) File.Replace(next, file, backup, true); else File.Move(next, file); break; }
                    // A scanner or an indexer may hold the file for a moment.
                    catch (Exception e) when (attempt < 5 && (e is IOException or UnauthorizedAccessException)) { Thread.Sleep(40); }
                failed = false;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                lock (gate) dirty = true; // the next change, or the end of the game, tries again
                if (!failed) Say("JS_STORAGE_WRITE_FAILED", file + ": " + e.Message + " (the values stay in memory; the next change tries again)");
                failed = true;
            }
        }
    }

    private static void Say(string code, string text) => Console.Error.WriteLine("warn: " + code + " " + text);

    public void Dispose()
    {
        if (stopping) return;
        Flush();
        stopping = true; changed.Set();
        if (exit != null) AppDomain.CurrentDomain.ProcessExit -= exit;
        writer?.Join();
        lock (writing) lock (gate) { owner?.Dispose(); owner = null; saves = false; }
        changed.Dispose();
    }
}
