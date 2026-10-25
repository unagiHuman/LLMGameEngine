# Text cacheと日本語UIのSDK接続

2026-10-19。[49カテゴリの実装目標](instant-game-capability-roadmap.md)のG2を継続。[Text cache契約](../spec/text-cache-v1.md)／[scene-ui SDK契約](../spec/scene-ui-sdk-v1.md)。

現時点でparagraph LRUと共通AssetCacheへのTEXTA001 importを実装し、CoreCLR／NativeAOT各39条件・native70/70を確認した。旧DLLで生成したmanifest key `8baa752327227fa9a4f5c02364bed8acdf96d362a270385e8fa0909e788dff7c`を新しい既定cacheで再Cookせず読み取った。

Gameplay3.49秒／Assets4.60秒の限定Build、他13DLLを前工程から再利用。最終直接DLLは`artifacts/instant-game-text-sdk-20261019/runtime-v1`。SDKへ入れる実template3sourceの直接CoreCLR実行は`direct-ui-v2`で40Present、Score3／UI3／world1／cancel1、renderer206/206＋presenter24/24・handle9/9・Font70/70、文字cache hit1／Cook10／保持1,075,680byte、共通import1とhitを確認。最初の直接fixtureはProgramのCompileをNative専用ItemGroupへ誤配置してCS5001となり、修正後に再実行した。

## SDK製品とSource不要の検証

通常の`eng/engine.ps1 sdk build --output artifacts/instant-game-text-sdk-20261019/EngineSdk-v1`で新SDKを生成した。[SDK](../artifacts/instant-game-text-sdk-20261019/EngineSdk-v1/README.md)は11profile／489payload、547,209,011byte、参照Source2,128file。既存10profileを維持し、scene-ui-v1／schema12はscene-window familyの11 engine DLLと3 game sourceを再利用する。新しいAPI・templateを旧SDKへ手作業で足さず、新製品として保存した。

実export reportは`artifacts/binary-sdk-export/2464957823e9465bb4529ce039c4fe0a/report.json`。Gravity／Physics／Scene／Scene Windowとgeneratorの実Compileは警告0error0。Scene／WindowのNative ILは対応CoreCLR ILを再利用した。その他profileのBuild成功は、そのgameの実GPU認証を意味しない。

|検査|保存先|実結果|
|---|---|---|
|SDK consumer|`consumer-v1`|checkout外`C:/Users/tiger/AppData/Local/Temp/lgu-4841e3eb`へ非Source payloadだけをコピー。参照Source・Engine Sourceなし、空NuGet cache・SDK内feedから生成。両runtimeのCompile3／ProjectReference0|
|CoreCLR／NativeAOT|同上`*-window`|各40Present、Button3／world Click1／cancel1／Score3、resize／AnchorとCamera。CoreCLR Build3.26秒・警告0error0、Nativeは実ILC／exe|
|文字cache|同上`widgets.json`|各hit1／Cook10／10entry／RGBA payload1,075,680byte、共通import1＋hit。Font70/70を回収|
|配布DLLのcache検査|`sdk-cache-coreclr-v1`／`sdk-cache-native-v1`|各39条件・native70/70。最大extentのTEXTA001と旧DLL cache keyも確認|
|旧compiled CPU|`sdk-legacy-cpu-v1`|Picking53、Input／Camera36、入力／Logic71、UI60、Text33をSDK DLLでpassed。fixture再Compile0|
|従来CLI|`cli-regression-v1`|Sourceなし・別の空cacheからCoreCLR、4Compile。256＋64tick再開と連続320tickが同byte、従来SHA `18b9aa31bffb90498f885ec660baa05cb54a6a7b4657b9b6c01e97559c18e33d`を維持。CLI GPUは今回は再実行しない|
|従来Window|`window-regression-v1`|別の空cache・SourceなしでCoreCLR生成、3Compile。記録28＋再生28Present、Session／Logic／input／Graph＋5PNGの9fileが同byte。既存のScore2／health99／入力記録を保持|

UIの両runはrenderer206/206、presenter24/24、consumer handle9/9、native text70/70、live／allocation0。通常readback／CPU画像転送0、7診断Captureを明示した。両runtimeのSession6,542byte、Logic864byte、UI event trace453byte、header.texta23,610byteは全byte直接比較で一致した（[data](../artifacts/instant-game-text-sdk-20261019/data-comparison-v1.json)）。Session／Logic／eventのSHAは前工程と同じ、header SHAは`5ec175f68111ecc279ae19dcdc53fbd7e8aaa44e913ecd6b4f5b5e9abfc22c55`。

## Shader・画像・再現範囲

固定P6 shaderへ画像UIのvertex／fragmentとreflectionを追加。固定Slang／SPIR-V1.3で7shader×独立a/b＝14product、15commandを検証し、warm cache hitも確認した。従来のforward／shadow／opaque UIの5SPIR-Vは前SDKと全byte一致（[shader proof](../artifacts/instant-game-text-sdk-20261019/shader-proof-v1.json)）。旧Shader／profileを捨てて新UIだけを成立させた製品にはしていない。

同じtemplate／SDK runtime／Scene・照明・時刻・解像度で、両runtimeのnative1920×1080の近遠と短いCamera移動を実閲覧した。固定dtとCapture frameは[UI前工程](instant-game-ui-widgets-progress.md)を継承する。日本語header、Button状態、Focus、ScoreとAnchorの維持を確認。3Dは影なしのPrimitive校正sceneで、写実・海の参考画質／60FPSは受理していない。

runtime間の画素差はhover／pressed／近／Focus／resize／移動が各2pixel・最大1階調、遠景1pixel・最大26階調、background boundary差0（[pixel比較](../artifacts/instant-game-text-sdk-20261019/image-comparison-v1.json)）。float評価／rasterizationは原因候補で、特定済みではない。

集約は`eng/record-text-sdk-completion.ps1`／[completion.json](../artifacts/instant-game-text-sdk-20261019/completion.json)。SDKの全489payload hash、16個のAPI sourceとraw UI template、両CPU／GPU、旧CLI／Windowとbyte比較を再照合する。参照Sourceはexport時のsnapshotであり、この進捗の最終結果と後続集約scriptはworkspace側の証拠として追記した。資料の現在値とexport時資料の一致を主張しない。

## 途中失敗と継続

前述の直接fixtureのCS5001に加え、最後の旧compiled Text検査は出力先引数を渡さず起動して拒否された。正しい新規出力先を渡した`TextAssets.Tests-sdk-v2.log`で33条件を完了した。失敗logは保持し、engine機能の失敗や承認レビューの拒否と混同しない。SDK exportとSource不要consumerは初回製品で完了した。

再実行は`eng/verify-text-cache.ps1`、`eng/verify-ui-sdk.ps1`。通常のSDKから`new-game.ps1 -Template scene-ui -Name MyUi`で利用できる。次はG2のAudio Assetへ進む。Font自動更新／private font file、rich text／IME、Web／実Touch／Gamepad、高度UI・完全game checkpoint、他Asset種別の共通cache統合と残る全49カテゴリは継続する。
