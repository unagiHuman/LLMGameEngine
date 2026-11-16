# Color 出力契約（2026-11-16）

`ColorOutputEncoding` で SceneLinear（既定）と DisplaySrgb を選択できる。DisplaySrgb は最終画素として clamp し、tone と再 sRGB 符号化を省く。後段の線形 consumer・History・Material などは具体的な診断で拒否する。既定の出力と package の byte を保つ。`ToneMapOperator.None` は既存 enum 値と既定を維持して追加し、clamp の後に sRGB 化する。公開 API、GLSL、保存形式、表示、UI、発見用 Three.js 対応表と例を接続した。GLSL Post 末尾の未宣言 `LinearToSrgb` は警告する。

専用 worktree と GPU 排他で、DisplaySrgb `(1.5,0.5,-0.5)` は `(255,128,0)`、SceneLinear + None `(1,0.18,0)` は `(255,118,0)`。旧 SDK と新実装の既定画像は全 byte 一致し、実測は `(188,109,0)`。作業指示にある白 `187` の厳密検査は失敗として保持し、旧出力を変更していない。UI 4 条件の同一背景で全画素一致、線形 consumer／Material の拒否時に旧 revision・画像を保持、native 資源を回収した。既存 GLSL 5 例と shader-expression の byte、および skeleton 既定画像 hash は従来と一致した。候補 SDK の Three.js 対応表 34 例と 3 GPU 例、CoreCLR skeleton の既定と物理も成功。

tidal-cove の同条件 16 frame 後の画像も指定 hash `d66bb2fad2d688008248d3f673b8d79d7db9184abb561bd257377b4a26dec053` と一致し、cleanup failure はなかった。Render Target の GPU 検証 48 条件と Shader authoring の CoreCLR／NativeAOT 各 108 条件も成功。DisplaySrgb の生成ゲームは両 runtime で白 255・灰 128 と同一画像 hash を確認した。NativeAOT の最初の linker 探索失敗は、標準の C++ 子環境を使って再実行し、原本を保持した。別トラックと共有する GPU lock を使用する。継続する確認、失敗原本、driver と出力先は共通 root の `artifacts/engine-color-output-contract/report.md` に記録する。実測と未確認は受入結果と区別する。
