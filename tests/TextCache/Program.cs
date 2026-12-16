using Engine.Assets;
using Engine.Gameplay;

#if LEGACY_CACHE
var legacy = LegacyCache.Import(args[0]); Console.WriteLine($"Legacy cache: hit={legacy.Hit}, key={legacy.Manifest.Key}");
#else
if (args.Length is < 1 or > 2) throw new ArgumentException("new-output [old-cache-directory]");
string output = Path.GetFullPath(args[0]); GameFormat.NewDirectory(output); int checks = 0;
void Check(bool ok, string name) { if (!ok) throw new Exception(name); checks++; Console.WriteLine("PASS " + name); }
void TextReject(string code, Action action) { try { action(); throw new Exception("ACCEPTED " + code); } catch (TextAssetException e) when (e.Code == code) { Check(true, code); } }
void CacheReject(string code, Action action) { try { action(); throw new Exception("ACCEPTED " + code); } catch (GameException e) when (e.Code == code) { Check(true, code); } }
var nativeBefore = WindowsTextRasterizer.NativeObservation();
var options = new TextCookOptions(FontSize: 18, Width: 128, Height: 64);
var compact = options with { Height = 24, FontSize = 36 };
var labels = new TextAssetCache();
var fitted = labels.GetOrCook("Menu", compact);
Check(fitted.Options == WindowsTextRasterizer.Fit("Menu", compact) && fitted.Options.FontSize < compact.FontSize &&
    ReferenceEquals(fitted, labels.GetOrCook("Menu", compact)), "overflow fits once and caches under the requested size");
TextReject("TEXT_LAYOUT_OVERFLOW", () => new TextAssetCache(cooker: WindowsTextRasterizer.Cook).GetOrCook("Menu", compact));
var cache = new TextAssetCache(2, 2 * 128 * 64 * 4);
var a = cache.GetOrCook("日本語 A", options); var b = cache.GetOrCook("日本語 B", options);
var beforeHit = WindowsTextRasterizer.NativeObservation(); var a2 = cache.GetOrCook("日本語 A", options with { });
Check(ReferenceEquals(a, a2), "value-equal options reuse the same immutable asset");
Check(WindowsTextRasterizer.NativeObservation() == beforeHit && cache.Observation().CookCalls == 2, "cache hit performs no native font cook");
cache.GetOrCook("日本語 C", options); Check(cache.Observation().Evictions == 1 && cache.Observation().Entries == 2, "least recently used paragraph evicted at entry bound");
Check(ReferenceEquals(a, cache.GetOrCook("日本語 A", options)), "recently touched paragraph survives eviction");
cache.GetOrCook("日本語 B", options); Check(cache.Observation().CookCalls == 4, "evicted paragraph cooks again");
Check(b.Texture.Rgba.Any(v => v != 0) && b.Text == "日本語 B", "caller-held immutable asset survives eviction");
var retained = cache.Observation();
TextReject("TEXT_FONT_FAMILY_NOT_FOUND", () => cache.GetOrCook("candidate", options with { FontFamily = "LLM-no-such-font-16f0" }));
Check(cache.Observation().Entries == retained.Entries && cache.Observation().Evictions == retained.Evictions, "failed cook does not retire accepted entries");
long calls = cache.Observation().CookCalls;
TextReject("TEXT_STRING", () => cache.GetOrCook("\ud800", options));
TextReject("TEXT_OPTIONS", () => cache.GetOrCook("x", options with { Width = 0 }));
Check(cache.Observation().CookCalls == calls, "invalid input is rejected before calling cooker");
var byteLimited = new TextAssetCache(10, 128 * 64 * 4);
byteLimited.GetOrCook("one", options); byteLimited.GetOrCook("two", options);
Check(byteLimited.Observation().Entries == 1 && byteLimited.Observation().RetainedTextureBytes == 32768, "RGBA texture budget is independent of entry count");
var bypass = new TextAssetCache(4, 1); var oversized = bypass.GetOrCook("valid", options); bypass.GetOrCook("valid", options);
Check(oversized.Text == "valid" && bypass.Observation().Bypassed == 2 && bypass.Observation().Entries == 0, "oversized valid paragraph is returned uncached");
cache.Clear(); Check(cache.Observation().Entries == 0 && cache.Observation().RetainedTextureBytes == 0 && cache.Observation().CookCalls == calls, "Clear releases retained entries and preserves observations");
var concurrent = new TextAssetCache(); var tasks = Enumerable.Range(0, 8).Select(_ => Task.Run(() => concurrent.GetOrCook("同時取得", options))).ToArray(); Task.WaitAll(tasks);
Check(tasks.All(t => ReferenceEquals(t.Result, tasks[0].Result)) && concurrent.Observation().CookCalls == 1 && concurrent.Observation().Hits == 7, "concurrent same-key callers publish one successful cook");
var keyed = new TextAssetCache(); keyed.GetOrCook("size", options); keyed.GetOrCook("size", options with { FontSize = 20 }); keyed.GetOrCook("size", options with { Alignment = TextAlignment.Center });
Check(keyed.Observation().Entries == 3, "font size and layout settings are part of key");
var wrong = new TextAssetCache(cooker: (_, _) => a); TextReject("TEXT_CACHE_COOK_RESULT", () => wrong.GetOrCook("different", options));
Check(wrong.Observation().Entries == 0, "mismatched custom cooker cannot populate cache");
var nullCook = new TextAssetCache(cooker: (_, _) => null!); TextReject("TEXT_CACHE_COOK_RESULT", () => nullCook.GetOrCook("x", options));
TextAssetCache? recursive = null; recursive = new(cooker: (text, settings) => { recursive!.Clear(); return a; });
TextReject("TEXT_CACHE_REENTRANT", () => recursive.GetOrCook("x", options)); Check(recursive.Observation().Entries == 0, "reentrant mutation cannot corrupt LRU state");
TextReject("TEXT_CACHE_LIMITS", () => new TextAssetCache(0)); TextReject("TEXT_CACHE_LIMITS", () => new TextAssetCache(maximumTextureBytes: -1));

string source = Path.Combine(output, "source"), disk = Path.Combine(output, "cache"); Directory.CreateDirectory(source);
var text = WindowsTextRasterizer.Cook("大きい保存済み文字", new(FontSize: 24, Width: 1024, Height: 1024)); text.Save(Path.Combine(source, "large.texta"));
Check(new FileInfo(Path.Combine(source, "large.texta")).Length > 1_048_576, "TEXTA001 coverage exercises legacy cache ceiling");
CacheReject("CACHE_BOUNDS", () => TextAssetCache.ImportCooked(new(source, disk), "large.texta"));
var shared = new AssetCache(source, disk, new(TextAsset.MaximumPayloadBytes, TextAsset.MaximumPayloadBytes)); var nativeAtLoad = WindowsTextRasterizer.NativeObservation();
var imported = TextAssetCache.ImportCooked(shared, "large.texta"); var hit = TextAssetCache.ImportCooked(shared, "large.texta");
Check(!imported.Hit && hit.Hit && shared.ImportCalls == 1 && imported.Key == hit.Key, "common AssetCache miss / hit stores full-sized cooked text");
Check(imported.Asset.ToBytes().SequenceEqual(text.ToBytes()) && hit.Asset.Texture.ContentSha256 == text.Texture.ContentSha256, "common cache preserves text coverage and canonical payload");
Check(WindowsTextRasterizer.NativeObservation() == nativeAtLoad, "common cached text load does not query system fonts");
var smallerCook = new AssetCache(source, Path.Combine(output, "small-cook"), new(TextAsset.MaximumPayloadBytes, 1_048_576));
CacheReject("CACHE_COOK_BOUNDS", () => TextAssetCache.ImportCooked(smallerCook, "large.texta"));
Check(smallerCook.ImportCalls == 0 && !Directory.GetDirectories(Path.Combine(output, "small-cook")).Any(), "oversized cook is rejected before publication");
var corrupt = text.ToBytes(); corrupt[^1] ^= 1; File.WriteAllBytes(Path.Combine(source, "corrupt.texta"), corrupt);
TextReject("TEXT_PAYLOAD_HASH", () => TextAssetCache.ImportCooked(shared, "corrupt.texta"));
Check(shared.ImportCalls == 1 && TextAssetCache.ImportCooked(shared, "large.texta").Hit, "failed typed import retains previous common cache entry");
CacheReject("CACHE_PATH_ESCAPE", () => TextAssetCache.ImportCooked(shared, "../large.texta"));
CacheReject("CACHE_LIMITS", () => new AssetCache(source, disk, new(0, 1)));
CacheReject("CACHE_LIMITS", () => new AssetCache(source, disk, new(1, 67_108_865)));
File.WriteAllBytes(Path.Combine(source, "dep.bin"), new byte[1_048_577]);
CacheReject("CACHE_BOUNDS", () => shared.GetOrImport(new("large.texta", "test", "{}", "render", "test", ["dep.bin"]), (s, _) => s));
Check(TextAssetCache.ImportCooked(new(source, disk, new(TextAsset.MaximumPayloadBytes, TextAsset.MaximumPayloadBytes)), "large.texta").Hit, "a new cache instance reuses published text");
var legacyResult = LegacyCache.Import(args.Length == 2 ? args[1] : Path.Combine(output, "legacy"));
Check(args.Length != 2 || legacyResult.Hit, "old-DLL manifest is accepted without recook by new default cache");
var nativeAfter = WindowsTextRasterizer.NativeObservation(); Check(nativeAfter.Live == nativeBefore.Live, "all native references recovered including failures and worker threads");
File.WriteAllText(Path.Combine(output, "legacy-key.txt"), legacyResult.Manifest.Key); File.WriteAllBytes(Path.Combine(output, "text.texta"), text.ToBytes());
Console.WriteLine($"Text cache: {checks} checks passed; native={nativeAfter.Acquired-nativeBefore.Acquired}/{nativeAfter.Released-nativeBefore.Released}; texture={text.Texture.ContentSha256}");
#endif
