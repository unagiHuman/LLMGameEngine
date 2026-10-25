# Textの再利用と共通AssetCache — v1

2026-10-19。[Text Cook／TEXTA001](text-ui-v1.md)の再利用API。実結果とSDK接続は[工程進捗](../plans/instant-game-text-sdk-progress.md)。

`Engine.Assets.TextAssetCache`は同じ文字列と値が等しい`TextCookOptions`を、1つの固定cooker／Font環境内で再利用する。既定cookerはWindowsTextRasterizer。`GetOrCook()`は同一のimmutable TextAssetを返し、hit時にはnative Font APIを呼ばない。Fontの内容やcookerの意味が変わった場合は`Clear()`または別cacheを使用する。System fontの版を自動検出する永続Cook cacheではない。

既定は128paragraph／RGBA texture payload16MiB。entry数1〜4096、texture予算1byte〜256MiBを指定できる。使用順のLRUで退役させ、単体で予算を超える有効Assetはcacheに保持せず返す。callerやGPUが保持するAssetは退役後も有効であり、この予算はそれらのメモリやCLR overheadを含まない。文字数／各texture extentはText Cookの上限を継承する。

並行取得は同期lockで直列化し、同一候補を重複Cookしない。成功した一致候補を得る前に旧entryを捨てない。custom cookerが異なるText／Options、nullを返す場合は拒否する。cookerからcacheの取得・Clearへ再入すると`TEXT_CACHE_REENTRANT`。`Observation()`はEntries／RetainedTextureBytes、Hits／Misses／CookCalls／Evictions／Bypassedを返す。CookCallsは失敗した試行も含む。Clearはentryを除去し、累積観測は残す。

```csharp
var paragraphs = new TextAssetCache(capacity: 128, maximumTextureBytes: 16 * 1024 * 1024);
var text = paragraphs.GetOrCook("Score 10", new(FontSize: 32, Width: 512, Height: 128));
var same = paragraphs.GetOrCook("Score 10", new(FontSize: 32, Width: 512, Height: 128));
// ReferenceEquals(text, same) == true
text.Save("assets/hud.texta");
var files = new AssetCache("assets", "cache",
    new AssetCacheLimits(TextAsset.MaximumPayloadBytes, TextAsset.MaximumPayloadBytes));
var imported = TextAssetCache.ImportCooked(files, "hud.texta");
```

`ImportCooked()`は既存のatomic・content-addressed AssetCacheを使い、TEXTA001を検証してcanonical bytesを保存し、typed TextAssetを返す。結果はHit／Key／ManifestPath／Asset。domainはrender、importerはtexta-001、targetはportable-texta-v1。Source bytesがFont・coverage・metricsを既に所有するため、import／hitではsystem Fontを再検索しない。raw文字列からの永続Cookやprivate TTF fileの依存追跡とは区別する。

`Engine.Gameplay.AssetCacheLimits(MaximumSourceBytes, MaximumCookedBytes)`で共通cacheのfile／cook上限を明示できる。各1byte〜64MiB。従来の2引数constructor、既定の各1MiB、manifest schema1とkey計算は維持する。manifest／dependency各1MiB、dependency数32は変更しない。limitは受理上限で、cook結果の意味ではないためkeyに加えない。fileは長さを検査してから領域を確保する。TEXTA001自体の上限は2MiBのままで、cache limitを増やしても型の検証を緩めない。

Windows CoreCLR／NativeAOTの39条件でLRU・予算・失敗保持・並行取得・再入拒否、最大extentのTEXTA001、旧DLLのmanifest hitとnative全回収を確認した。Native参照は各70/70。UIの状態保存・glyph単位atlas、Font自動更新、全Asset種別の統一Import／Hot Reload、Web cookerは後続。
