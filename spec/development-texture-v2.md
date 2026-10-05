# 開発Consoleへの2D Texture v2統合

作成日: 2026-10-03。測定前の主要経路範囲。旧1texel v1は維持する。

既存Gravity GateとSDK v2生成ゲームのVisualに、`ForwardTexturePayload`のFTX2 RGBA8 Texture2Dを保存・復元する。Renderingと同じ所有コピー、extent、sRGB、nearest/repeat/clamp/mip設定を維持する。旧Consoleの固定Shaderは手動sRGB decodeなので、linear filteringは明示的に拒否し旧ゲームを保持する。MaterialShaderPackage統合とは別の経路。

公開Visual/Assetのversion2許可はtextureに限定する。1asset payload≤1MiB、Console要求／完全Snapshot／返信の既存4MiB境界を維持する。大きいTextureの一般streamingや新保存形式を今回の都合で追加しない。

CPUは新候補のPrepare／正規Visual／完全Snapshot／拒否の所有境界を確認する。GPUは既存Sample両RuntimeとSDK v2 CoreCLRを順番に実行し、nearest 3×5 Texture交換→binary Preview→Pauseと完全Capture→別processの完全Snapshot/画像復元→同じTick入力によるPreview同値、旧Snapshotの隔離を確認する。壊れたpayload／stale epoch／非対応linear候補は旧State・Color・Runner保持。Renderer終了後のlive0/allocation0を実観測で確認する。

通常入口は `eng/verify-development-textures.ps1 -OutputDirectory <new> -Gpu -SdkV2`。GPUは排他。Native UIの人間操作・表示FPS・全旧回帰・正式保存点・CI・他Targetの認証は含めない。
