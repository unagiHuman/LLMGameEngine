# Deferred 出力へ重ねる公開 Premultiplied Layer

2026-10-15。水際の薄い泡を二値 cutout から連続した透過へ移すための汎用契約。Scene 固有の ID や水専用分岐を backend に置かない。Windows Vulkan の単一 Deferred View に対する、明示した一つの late raster を扱う。

```csharp
// Material は標準 C# の型付き Shader で制作する。
var shader = materialBuilder.BuildPremultipliedSurface("foam", surfaceWithContinuousAlpha);
// Scene の材質は Blend=Premultiplied。複数 instance の順番を作者が管理する場合だけ
// AuthorOrderedPremultiplied=true を明示する。CastShadow=false、World=Identity。
composer.Material("foam", shader);
var result = composer.PremultipliedLayer("foam-over-water", waterHdr, view.Depth,
    RenderSceneSelection.Include(foamObjectIds));
```

Target Profile の `requiredFeatures` へ `RenderPremultipliedLayerDefinition.Capability` を追加する。`implementations` の固定 Pass 列へ混ぜない。宣言は Schema32 で選択 ID を保存・復元する。通常の単一 Premultiplied instance の契約は既定で維持し、複数の順序指定は named な非 Temporal Shader に限る。

選択した instance は primary／追加背景 G-buffer から明示的に外し、透過の背後にある本来の水・地形を描く。Layer は同じ View の opaque Depth を借りて深度検査し、Depth／ObjectId を変更しない。別 owner の Color／Depth、Exclude／空選択、二つ目の Layer、未選択の Premultiplied instance、Shadow、Temporal／opaque-depth 参照付き材質は具体的な診断で拒否する。

HDR buffer を RGBA32F scratch image へ GPU copy し、LOAD と通常の premultiplied blend で描画後、独立した出力 buffer へ GPU copy する。画像の CPU 転送は追加しない。1080p の scratch＋出力は合計 63.28125MiB、GPU copy は合計約63.28MiB/frame。既存 Storage 予算へ明示加算し、予算上限は増やさない。終了時に framebuffer／render pass／scratch を回収する。

透明な面の重なりは Scene instance と mesh index の作者指定順。自動 depth sort、OIT、体積屈折や光路積分ではない。閉じた泡の裏側の二重寄与は、現在の材質で facing alpha を滑らかに抑える近似を使う。水面下の泡を再屈折する機能は別工程。

Tidal の現在の接続は、水の Temporal → この Layer → 共通の大気 → Lens。泡には対応する Previous World がまだ無いため、水の Motion を流用して History に蓄積しない。近景・遠景の画質、泡の成長／破断、GPU 速度の受理は実行契約とは別に判定する。
