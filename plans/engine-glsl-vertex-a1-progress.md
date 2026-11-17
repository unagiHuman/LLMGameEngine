# GLSL 頂点・段 a1（2026-11-18）

`codex/glsl-vertex` の `7d36518e` から、GLSL 頂点の local 位置・法線、指定の位置式と拒否、material の共有 uniform、Forward と directional shadow の同一変位を接続した。未使用入力を遅延し、既存 preset の生成物を維持する。

Windows x64 CoreCLR で CPU 99条件、RTX 4070 Laptop GPU で GLSL 式の CPU／Compute 48値・2記法の一致、8拒否と旧状態保持を確認。描画済み頂点 material への不正候補でも画像と影の旧版を保持した。256×192 の可視 mesh と影は等価な instance 移動と画像・128×128 shadow map が一致し、GPU live／allocation は0。旧 DLL と identity／stretch、既存 GLSL 2材質、既存草 material 等の IR・Slang・Shader manifest／wrapper 24ファイルが一致。検査条件・失敗原本・画像は共通 root の `artifacts/engine-glsl-vertex/report.md`「段 a1」を参照。

段 a2 の varying、vertex 数値検査、保存形式の印と旧 reader 検査、残る組合せの拒否は未着手。段 b 以降、全回帰・NativeAOT・SDK 作例・統合・push・公開・ゲーム作成は未実施。上限・既定・許容値・基準画像は変更していない。
