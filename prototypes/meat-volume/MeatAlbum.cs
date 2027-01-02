namespace MeatVolumePrototype;

/// <summary>
/// Where a photograph goes. In the browser the page keeps the album and offers to save or share the picture (web/album.js);
/// on the Mac it is a file in the folder of pictures, opened in the viewer, which can share it. The iPhone app has neither yet.
/// </summary>
internal static class MeatAlbum
{
#if IOS && !WEB
    internal static bool Here => false;
#else
    internal static bool Here => true;
#endif
    /// <summary>For the checks: the photographs go here and no viewer opens.</summary>
    internal static string? Aside;
    internal static string Last { get; private set; } = "";

    /// <summary>The picture that was just shown, with the words to send along. Returns what to tell the player, if anything.</summary>
    internal static unsafe string? Keep(Func<byte[]> picture, string text)
    {
#if WEB
        throw new NotSupportedException("the page takes the picture, see Aim");
#elif IOS
        return null;
#else
        string folder = Aside ?? Folder, file = Path.Combine(folder, $"wild-cooking-{DateTime.Now:yyyyMMdd-HHmmss-fff}.png");
        try
        {
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(file, MeatBook.Encode(picture(), 1920, 1080));
            Last = file;
            if (Aside is null) Show(file);
            return "写真を「ピクチャ」の「ワイルドクッキング」に保存した";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return "写真を保存できなかった"; }
#endif
    }

#if WEB
    /// <summary>The page looks about from here with a camera of its own, until the player is content with the view (web/studio.ts).</summary>
    internal static unsafe void Aim(string text, float yaw, float pitch, float distance, Vector3 to)
    {
        fixed (char* t = text) Engine.Rendering.Page.Photo(t, text.Length, yaw, pitch, distance, to.X, to.Y, to.Z);
    }
#endif
    internal static void Open()
    {
#if WEB
        Engine.Rendering.Page.Album();
#elif !IOS
        if (Aside is not null) return;
        try { Directory.CreateDirectory(Folder); Show(Folder); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
#endif
    }

#if !IOS
    private static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "ワイルドクッキング");
    private static void Show(string path) { if (OperatingSystem.IsMacOS()) using (System.Diagnostics.Process.Start("/usr/bin/open", [path])) { } }
#endif
}
