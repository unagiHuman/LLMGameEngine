# Three.js G5 の GLSL 対応範囲

## 区切り 1

GLSL の6入口に、32ビットの `int`・`uint`、整数ベクトル、ビット演算、数値型変換、ビット再解釈を追加した。型付き数値ノードを使うプログラムはシェーダー IR schema 53 に保存する。既存の数値ノードと保存形式を維持する。Stage ごとの入口、追加組み込み、WebGPU の診断は公開契約に記載した。 [GLSL の公開契約](../spec/shader-glsl-subset-v1.md)

局所 `const`、書き換え可能な大域変数、通常関数の `out`・`inout`、式中の `++`・`--`、条件付きプリプロセッサと関数形式マクロに対応した。マクロ展開は128段まで。Windows Vulkan の整数ハッシュは Three.js r187 と CPU 参照の921,600画素に一致した。検査結果、コーパス、比較画像、統合と SDK 公開の記録は共通ルートの専用報告を参照。 [G5 報告](../artifacts/threejs-glsl-range/report.md)

## 区切り 2・途中記録（2026-11-26）

変数境界の `for`、`while`、`do` とループ内分岐を型付きグラフへ下ろし、IR schema 54 に識別して保存する。上限は既定256回、設定上限2048回、全実行合計8192回、入れ子16段。上限で打ち切った場合は `engineLoopLimitReached` を読む。既存の展開 `for` の経路と保存版は維持する。

Windows CoreCLR の CPU 検査と Vulkan の `CompilePass` 代表で、結果・拒否時の旧版保持・DPV復元・資源回収を確認した。これだけでは全入口、既存代表の差分、NativeAOT、Three.js の絵と速度を受理していない。確認の詳細と残項目は専用報告の「再開 3」を参照。統合・push・公開は区切り2〜4とA5の完了後にまとめる。

## 区切り 3・途中記録（2026-11-26）

固定長配列、名前付き構造体、正方行列を既存のグラフ値に分解する。定数添字の範囲外は診断、実行時添字は上下限に丸める。`BindArray`・`BindMatrix` は同じグラフが所有する uniform 等を要素・列順に結び、既存の IR 形式と binding ABI を維持する。CoreCLR CPU で構造体の受け渡し、配列の動的読み書き、正方行列の演算と uniform の接続を確認。GPU、Three.js 比較と SDK 確認は未受理。

## 区切り 4・A5・途中記録（2026-11-26）

`CompilePassOutputs` で2〜4出力を1回の Vulkan dispatch に接続。各出力の依存と予算、旧2出力ABIを維持する。`Texture2DArrayAsset` と `Texture3DAsset` は所有データとして明示 mip を保存する。`ComputeGlslSteps` の上限は8回、単一・2出力の4回を確認。不透明材質では `gl_FragDepth` の代入部分だけ遮蔽が変わり、未代入分岐は raster 深度を保持する。SPIR-V／GPU、拒否時の保持、DPV復元と資源回収の代表を確認。1080pの速度、Three.js比較と候補SDK全体の確認、統合・push・公開は未実施。[専用報告](../artifacts/threejs-glsl-range/report.md#再開-3)
