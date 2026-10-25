# N2 植生の最小接続

N1の256m heightfieldを保ち、共有prototype Mesh、seed付き配置、根元固定の風、binary cutoutの色／影を接続する。theHunterを目標にした自然環境制作の基礎であり、完成森林の品質受理とは区別する。

`VegetationPlacement.Scatter` は作者指定の整数seed、格子、jitter、範囲と勾配、除外callbackから新しいimmutable record配列を返す。採用IDは候補格子のordinalに固定し、除外後に詰めない。根元高さはTerrainHeightfield.HeightMmと同じ三角形を使う。外部乱数状態や外部assetへの依存はない。

`WindTransform(plant,tick,strength)` は64Hzの整数tickから同一のaffine shearを作り、根元を固定する。色・Shadowは同じinstance matrixを使う。既存の逆転置法線変換を使用。これは全体のshearであり、枝階層の変形・草の接触応答ではない。現在のpresetはMotion consumer／Temporal AAを宣言せず、前変形Motionは後続とする。

`VegetationMeshBuilder.Cards` は共有の交差card、`Trunk` は簡易幹を作る。作者側のpine／grass SurfaceがUVから有限coverageを作り、cutoff .5を使う。cull noneで両側を描き、弱い色付きEmissionで暗部を補う。物理的な薄膜透過／subsurface scatteringは未実装。

Masked casterは `MaskedShadowEntryPoint` で明示選択し、Surfaceの同じ評価とdiscardを投影する。新しいNative Material packageは省略可能な `maskedShadowVersion:1` とshadow fragmentを持つ。旧packageのsource／hashとvertex-only casterは維持し、旧masked casterは引き続き拒否する。初回はTexture2DとUV／sampled／worldPosition／worldNormal入力に限定し、View依存coverage、field、独立lighting resourceを拒否する。WebはG-bufferのSurface guard／cutoutを再利用したfloat depth fragmentをCookし、元のMaterial IR／layout hashへ結ぶ。初回Webはnamed MaterialのG-buffer、共通identity vertex、prior-world streamなしに限定する。masked casterとcoverage crossfadeの組合せは明示拒否し、離散LODを使う。

WebSceneは既存の最大4096 instance契約に合わせる。sorted alphaの32制限、1MiBの単一ABI文字列、4MiBのpaged Scene、64MiBの数値buffer、Webの256MiB transaction上限は保持する。初期packetには全候補採用個体を含め、通常frameの距離選択で増えても初期capacity内に収める。

Presetは8×8・24m格子の樹木と16×16・4m格子の草。道から3.6mを除外し、600permille以下の支持面だけに置く。pineは100mで5→2平面、grassは28mで3→1平面。58m外はID rankの1/4を85mまで残す。castと色は同じ選択を使う。固定2048²の太陽影をworld全体へ投影する。

初回の残務はLOD／密度crossfade、impostor、個体／cellの最適化、植生Motionと時間安定化、枝ごとの風、一般biome／override編集、実assetと逆光の品質。N3の天候／水、N4のstreamingは別工程。

2048² ShadowのNative診断には `ReadDeferredShadow(x,y,width,height,cascadeIndex)` を使用する。1回4MiB上限を保持し、1024²以下の明示矩形を読み、呼出側で比較する。旧full-map診断は2048²を引き続き予算拒否する。通常frameの画像転送は増やさない。
