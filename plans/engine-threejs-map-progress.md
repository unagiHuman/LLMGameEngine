# Three.js の知識からの API 探索：区切り 1

2026-11-15：公開 SDK の既存型・member を参照する対応表を JSON から生成し、検索 `find-api.ps1 -ThreeJs` と空検索の案内、SDK 入口の文書、全例の CoreCLR Build・代表 3 件の GPU 検査器を追加。完全な同等物のない項目は差異を記す。GLSL 原本 5 件と調整版の固定 Slang 2026.19 試験・方式候補は共通 root の `artifacts/engine-threejs-map-1/glsl-probe/report.md`。GLSL の製品入口は作らない。

34 行（完全な同等物なし 17 行）の全例を公開 SDK で Build・CPU 実行し、隔離 SDK の検査器で API 索引・生成文書と材質／光と影／後処理の実 GPU 画像を確認。指定 10 検索、空検索ヒント、既定／Physics skeleton、配布入口、文書診断コードも成功。公開 SDK から作成した `tm-default` の CoreCLR 画像は指定 SHA-256 と一致。GLSL の原本 5 件は 2 成功・3 失敗、構文調整版 3 件は成功。LLM 試行は 0。

再開時に、永続 PATH と親 shell の PATH は変更せず、標準工具の子 process 内の PATH は許可すると確定。`tm-default` の標準 NativeAOT Release、完全検証・ZIP・実 GPU の指定画像 hash が成功。初回の `vswhere.exe` 不検出と修正後の結果を保持。統合・SDK 公開を含む結果、条件、失敗原本と画像は共通 root の `artifacts/engine-threejs-map-1/report.md` を参照する。
