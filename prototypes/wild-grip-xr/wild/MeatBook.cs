using System.Buffers.Binary;
using System.IO.Compression;
using System.Text.Encodings.Web;
using System.Text.Json;
using Engine.Rendering;

namespace MeatVolumePrototype;

/// <summary>
/// The dishes of all evenings, kept on the disk with their photographs, and one thing worth trying next.
/// A file that cannot be read is set aside, never overwritten; if nothing can be written, the evening goes on.
/// </summary>
public sealed class MeatBook
{
    /// <param name="Thin">Cut thin across the grain; null where the cut did not count, away from the plate.</param>
    public sealed record Page(DateTime When, int Stars, string Dish, string[] Parts, string[] Doneness, float Core, float Grams, float Burnt, int Seconds, bool? Thin, string Salt, string Photo = "", string Goal = "", bool Met = false, string Guest = "", string Review = "");
    public const int Wide = 430, High = 287, Muscles = 6;
    private static readonly string[] Order = ["シキンボ", "シンタマ", "内モモ", "外モモ", "ランプ", "スネ"];
    private static readonly BookJson Style = new(new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
    private readonly string folder; private readonly List<Page> pages = []; private readonly Dictionary<string, Texture2DAsset?> photos = [];
    private readonly bool shut; /* an old book is there but could not be read: leave it alone */ private string Index => Path.Combine(folder, "book.json");
    public IReadOnlyList<Page> Pages => pages;
    /// <summary>Why the last page is not on the disk, or empty.</summary>
    public string Trouble { get; private set; } = "";
#if IOS
    public static string Home => Path.Combine(Engine.Platform.Ios.IosGameHost.SaveDirectory, "book");
#else
    public static string Home => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify), "CampNight", "book");
#endif

    public MeatBook(string folder)
    {
        this.folder = folder; if (!File.Exists(Index)) return;
        try { pages.AddRange(JsonSerializer.Deserialize(File.ReadAllText(Index), Style.PageArray) is { } read && read.All(p => p is { Dish: not null, Parts: not null, Doneness: not null, Salt: not null, Photo: not null, Goal: not null, Guest: not null, Review: not null }) ? read : throw new JsonException("a page is incomplete")); }
        catch (JsonException) { try { File.Move(Index, Path.Combine(folder, $"book-unreadable-{DateTime.Now:yyyyMMdd-HHmmss-fff}.json")); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Trouble = e.Message; shut = true; } }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Trouble = e.Message; shut = true; }
    }

    public string[] PartsEaten => [.. Order.Where(o => pages.Any(p => p.Parts.Contains(o)))];
    public static IReadOnlyList<string> AllParts => Order;

    /// <summary>One thing to try next, and how to tell that it was done. First what makes a dish good, between that the other muscles.</summary>
    public (string Text, Func<Page, bool> Met) Goal
    {
        get
        {
            var eaten = PartsEaten; int best = pages.Count == 0 ? 0 : pages.Max(p => p.Stars); (string, Func<Page, bool>) Part() { string next = Order.First(o => !eaten.Contains(o)); return ($"{next}を焼いて食べる", p => p.Parts.Contains(next)); }
            if (pages.Count == 0) return ("肉を焼いて、食べる", _ => true);
            if (best < 2) return ("★2つの皿を作る", p => p.Stars >= 2);
            if (eaten.Length < 2) return Part();
            if (!pages.Any(p => p.Thin == true)) return ("皿の上で薄く切って、やわらかく食べる", p => p.Thin == true);
            if (best < 3) return ("★3つの皿を作る。中は少し赤く", p => p.Stars >= 3);
            if (eaten.Length < 4) return Part();
            if (!pages.Any(p => p.Doneness.Length > 1)) return ("一晩で、2通りの焼き加減を食べる", p => p.Doneness.Length > 1);
            if (eaten.Length < Muscles) return Part();
            if (!pages.Any(p => p is { Stars: 3, Burnt: < 1 })) return ("少しも焦がさずに、★3つの皿を作る", p => p is { Stars: 3, Burnt: < 1 });
            int quick = pages.Where(p => p.Stars == 3).Min(p => p.Seconds); return ($"★3つの皿を、{quick / 60} 分 {quick % 60} 秒より早く作る", p => p.Stars == 3 && p.Seconds < quick);
        }
    }

    /// <summary>Writes the evening down: the photograph first, then the list, each put in place only when it is whole.</summary>
    public Page Add(Page page, Texture2DAsset? photo)
    {
        // A page that already says what was asked for keeps it: at the restaurant that is the guest's wish.
        if (page.Goal.Length == 0) { var goal = Goal; page = page with { Goal = pages.Count == 0 ? "" : goal.Text, Met = pages.Count > 0 && goal.Met(page) }; } Trouble = "";
        byte[]? print = null; if (photo is not null) { var small = Shrink(photo); page = page with { Photo = $"{page.When:yyyyMMdd-HHmmss-fff}.png" }; photos[page.Photo] = small; print = Encode(small); } pages.Add(page);
        if (shut) { Trouble = "the old book could not be opened"; return page; }
        try { Directory.CreateDirectory(folder); if (print is not null) Whole(Path.Combine(folder, page.Photo), print); Whole(Index, JsonSerializer.SerializeToUtf8Bytes([.. pages], Style.PageArray)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Trouble = e.Message; }
        return page;
        static void Whole(string path, byte[] bytes) { File.WriteAllBytes(path + ".new", bytes); File.Move(path + ".new", path, true); }
    }

    /// <summary>The photograph of a page, or null if there is none or it cannot be read.</summary>
    public Texture2DAsset? Photo(Page page)
    {
        if (page.Photo.Length == 0) return null; if (photos.TryGetValue(page.Photo, out var known)) return known; Texture2DAsset? read = null;
        try { if (Path.GetFileName(page.Photo) == page.Photo) read = Decode(File.ReadAllBytes(Path.Combine(folder, page.Photo))); } catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException) { }
        return photos[page.Photo] = read;
    }

    private static Texture2DAsset Shrink(Texture2DAsset from)
    {
        var all = from.Rgba; var to = new byte[Wide * High * 4];
        for (int y = 0; y < High; y++) for (int x = 0; x < Wide; x++) for (int k = 0; k < 4; k++)
        {
            int x0 = x * from.Width / Wide, x1 = Math.Max(x0 + 1, (x + 1) * from.Width / Wide), y0 = y * from.Height / High, y1 = Math.Max(y0 + 1, (y + 1) * from.Height / High), sum = 0;
            for (int b = y0; b < y1; b++) for (int a = x0; a < x1; a++) sum += all[(b * from.Width + a) * 4 + k]; to[(y * Wide + x) * 4 + k] = (byte)(sum / ((x1 - x0) * (y1 - y0)));
        }
        return new(Wide, High, to);
    }

    // PNG, eight bits RGBA with unfiltered rows: any viewer opens it, and what is written here can be read back here.
    private static readonly byte[] Sign = [137, 80, 78, 71, 13, 10, 26, 10];
    private static byte[] Encode(Texture2DAsset photo) => Encode(photo.Rgba, photo.Width, photo.Height);
    internal static byte[] Encode(byte[] rgba, int wide, int high)
    {
        using var file = new MemoryStream(); file.Write(Sign); var head = new byte[13]; BinaryPrimitives.WriteInt32BigEndian(head, wide); BinaryPrimitives.WriteInt32BigEndian(head.AsSpan(4), high); head[8] = 8; head[9] = 6; Part("IHDR"u8, head);
        using var data = new MemoryStream(); using (var zip = new ZLibStream(data, CompressionLevel.Optimal, true)) for (int y = 0; y < high; y++) { zip.WriteByte(0); zip.Write(rgba.AsSpan(y * wide * 4, wide * 4)); }
        Part("IDAT"u8, data.ToArray()); Part("IEND"u8, []); return file.ToArray();
        void Part(ReadOnlySpan<byte> name, byte[] bytes)
        {
            Span<byte> word = stackalloc byte[4]; BinaryPrimitives.WriteInt32BigEndian(word, bytes.Length); file.Write(word); file.Write(name); file.Write(bytes); uint crc = uint.MaxValue; foreach (byte b in name) crc = Turn(crc, b); foreach (byte b in bytes) crc = Turn(crc, b); BinaryPrimitives.WriteUInt32BigEndian(word, ~crc); file.Write(word);
        }
        static uint Turn(uint crc, byte b) { crc ^= b; for (int i = 0; i < 8; i++) crc = (crc >> 1) ^ ((crc & 1) != 0 ? 0xedb88320u : 0); return crc; }
    }
    private static Texture2DAsset Decode(byte[] file)
    {
        if (file.Length < 45 || !file.AsSpan(0, 8).SequenceEqual(Sign) || BinaryPrimitives.ReadInt32BigEndian(file.AsSpan(16)) != Wide || BinaryPrimitives.ReadInt32BigEndian(file.AsSpan(20)) != High || file[24] != 8 || file[25] != 6) throw new InvalidDataException("not a photograph of this book");
        int at = 33; while (at + 12 <= file.Length)
        {
            int length = BinaryPrimitives.ReadInt32BigEndian(file.AsSpan(at)); if (length < 0 || length > file.Length - at - 12) break;
            if (file.AsSpan(at + 4, 4).SequenceEqual("IDAT"u8))
            {
                using var zip = new ZLibStream(new MemoryStream(file, at + 8, length), CompressionMode.Decompress); var to = new byte[Wide * High * 4];
                for (int y = 0; y < High; y++) { if (zip.ReadByte() != 0) throw new InvalidDataException("a filtered or missing row"); zip.ReadExactly(to.AsSpan(y * Wide * 4, Wide * 4)); } return new(Wide, High, to);
            }
            at += 12 + length;
        }
        throw new InvalidDataException("no picture data");
    }
}

/// <summary>Reading and writing without reflection, which an iPhone app does not have.</summary>
[System.Text.Json.Serialization.JsonSerializable(typeof(MeatBook.Page[]))]
internal sealed partial class BookJson : System.Text.Json.Serialization.JsonSerializerContext;
