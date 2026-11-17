# 型付きShader制作 v1 — 今回の実装・受入範囲

2026-10-03。「設計書を参考に対応できるところまで実装」の依頼で着手する。基準は[長期設計](llm-rendering-development-architecture.md)と[能力対応表](ue-rendering-capability-roadmap.md)のD1/D10、R03/A03〜05/A15。既存Forward/Consoleの契約と保存点は保持する。

## 実装する範囲

- C#の型付き式構築 → bounded IR → 型・Stage・意味の診断 → Slang生成、Source Map、正規hash。Computeの色変換を最初の実GPU接続にする。任意C#のGPU変換や汎用Material Closureは含めない。
- 再利用関数と明示したNative関数入口。Computeの固定Input/Uniformを使う。Shader IRとRenderGraphは別のデータとする。
- CLIのCapability/Inspect/Build、生成Source・IR・診断のArtifact。固定Compiler 2026.19 / SPIR-V 1.3でCookしたPackageを生成し、hash・Reflection・Compute ABIを実行前に検査する。
- 保存済みFrame reportをPass単位でInspectし、Resource/Producer/Barrier/実測時間/Shader hashへ辿る。指定PackageのBinary hashがFrameと違う場合は拒否し、必要なIR Nodeだけを取得する。新たなGPU実行や画像転送は行わない。
- 新Pipelineのtone-color-passを、Cook済みShaderで差し替えるopt-in API/CLI。基本Toneとの同値と、別の色表現を確認する。通常Uniform更新はShaderのSource/IR hashを変えない。
- 単一ownerの開発Sessionで、期待Revisionを検査し、候補Rendererの実Capture成功後に設定/Shaderを交換する。失敗時に旧版とゲーム入力のBindingを保持する。新Pipelineの独立入口であり、旧Consoleの全Snapshot形式へ接続済みとはしない。
- CoreCLR/NativeAOTで使えるデータ処理とJSON。新たなNuGet依存や動的コード生成を必須にしない。

## 型付き graph 関数（段 a）

`ShaderGraphBuilder.BuildFunction` は独立した builder の Input を順序付きの `in` 引数とし、型・意味付きの戻り値とローカル node 列を持つ `ShaderGraphFunction` を作る。呼び出し側で依存関数を先に `RegisterGraphFunction` し、`CallGraph<T>` と `ShaderValue.From` で呼ぶ。uniform や資源を関数本体から直接読むことはできない。Native 式を使う場合は呼び出し側にも同じ Native 宣言が必要で、CPU 参照で Native 式を実行しない既存契約は変わらない。再帰と不正な引数型は拒否する。

node 数は各関数の本体を 1 回、各 call を 1 node として上限・診断に算入する。既存の上限値と DeviceBudget の入力予算は変えない。関数を含む正規 IR は schema 39 の印を持ち、関数なしの IR は従来形式のまま。PerNode は関数本体の数値 node を実行ごとに検査し、FinalOutput は本体に検査を挿入しない。関数内 source 位置は新形式に保存する。

GLSL の自作関数は、数値・bool の in 引数と戻り値を持ち、束縛入力や資源を読まず graph で表現できる場合、共有 graph 関数に変換する。17 個以上の引数、資源の読み出し、未対応の署名や文脈は従来の展開を保ち、`SHADER_GLSL_COST` に関数名と理由を出す。`out`／`inout` は従来どおり拒否する。関数内の `if` は従来どおり両側を評価し、再帰は拒否する。

## 測定前の主要条件

1. 型/意味/Stage不一致、別Builderの値、不正Input/Module、非有限定数、上限超過、破損Package・Compiler/ABI/Reflection不一致をGPU実行前に拒否。公開返却の変更が内部正本へ影響しない。
2. 同じ構築からIR/Source/hashが同一。独立CPUの既存Tone参照に対し、GPU中間float絶対誤差 **0.003以下**、最終Color各channel差 **2以下**。従来の許容差を緩めない。
3. Windows x64両RuntimeでCPU/JSON/Cook済みPackageを確認し、対象実GPUで非正方形extent・効果組合せ・Shader候補交換・拒否後の旧表示・正常Dispose live0/allocation0を確認する。GPU操作は排他。
4. Shader source、IR、Compiler/Build、Frame/設定、Package hash、実GPU時間とCPU wall timeを区別して保存。既存の品質/性能予算を変更しない。正式なClone/全旧回帰/CI/他Targetの受入を今回の主要経路確認に含めない。

結果・起動と未達は[今回の進捗](../plans/shader-authoring-progress.md)へ記録する。一般GI/Reflection/Fog、Closure、Texture/History/複数Queue、他Backendの実装済み判定は各機能で分ける。
