# 少channel数値BufferとDeferred Guide直読 v1

2026-10-05。公開Pass／Resourceの容量と帯域を作者が選ぶ拡張。実測・実行結果は進捗へ分離する。

- `StorageBuffer(..., format: RenderBufferFormat.R32Float / Rg32Float / Rgba32Float)`は1／2／4個のfloat32をpixelごとに密に保持する。既定RGBA32と旧owned製品のsource／ABI／canonicalを保持する。作者Computeは型付きfloat4の意図を返し、全4成分の有限性を検査してから先頭N成分を保存する。捨てる成分のNaNも候補拒否する。
- packed BufferのSamplingは残る成分を0としてfloat4へ展開する。Imageのalpha-oneとは異なる数値契約である。新しいABI／Cook identityで従来float4の読者から区別し、format／extent／owner／Copyの一致を検査する。初回のHistoryはfloat4のままで、packed sourceを明示拒否する。既存Image packingもfloat4 sourceを要求する。
- `RenderShaderBuilder.NormalBuffer`／`RoughnessBuffer`と対応Graph／Binding APIは、同じDeferred producerが生成した`deferred-guide-buffer`を直接読む。World Normal.xyz／作者Roughness.wを、既存Image版と同じnearest／clamp／UV／finite契約で取得する。ForwardやGuideなしproducerへ黙って接続しない。Image版とBuffer版の混在は可能で、Image版がある場合だけGuide copyとsampled Imageを残す。
- `ScreenSpaceEffectsOptions.GuideStorage`は既定Image。作者がBufferを明示した場合だけrecipeの読者を新APIへ置く。AO／SSRのsamples／march数／数式、保持Tensor／4 Historyの全成分は維持し、既存AOやHi-Zの有効性を含む4成分をscalarへ黙って削らない。
- 新Resource kindはShader IR schema16、新宣言はColorPlan12へ保存する。旧schemaは読込・再保存を維持し、公開PlanのTarget再Compileも保存したformat／Guide選択を維持する。owned製品はCompilerや元ディレクトリなしでcold復元する。owned Deferred製品全体のTarget変換は既存の明示拒否を維持し、Planの再Compileと区別する。GPU pixelsは保存しない。予算は実宣言したchannel数に基づく論理byte数を用い、既存上限を緩めない。
- 必要時ReadTensorは宣言したN成分を独立配列へ返す。Inspect／Catalog／実Graphからformat、同frame producer、Buffer直読かImage copyかを追える。通常画像readback／CPU転送を追加せず、全有限性検査、失敗候補の旧warm保持、normal teardownを維持する。

主要確認はR32／RG32のGPU全bits・ゼロ展開・Copy・取得／拒否・所有保存／cold復元、旧RGBA32、Image版とBuffer版のDeferred cold／warm／移動の共通全保持値／Color／Depth／ID一致、実1080p residentとGPU時間、正常資源回収。短時間測定と長期安定60FPS、他Target、Console新Resourceの受入は分ける。
