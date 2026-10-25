# 作業指示書：砕波の立体的な白波（roller）と飛沫の方式設計（設計と実現性の測定のみ）

2026-10-25 作成（Claude）。実行は Codex（reasoning effort high）。前工程は [砕波の進捗](breaker-whitewater-texture-progress.md)（v3 まで）。ユーザー依頼：「波頭に立体的な白波の塊（roller）と飛沫を作る方式を設計して提案して。資源の上限内でできるかも含めて。」

**今回は設計と実現性の測定だけを行う。本番の実装、画質の撮影比較、commit はしない。**

## 背景

- 砕波 v3 では、水面の Material 上で白波を lip と前縁に限定し、3D Worley の模様と泡専用の照明を使った。しかし波の形はガラスのように滑らかな筒のままで、「透き通った筒に白を塗った」ように見える。崩れる泡の塊の厚みと、飛沫がない。
- 合成 Graph の資源数は上限 128 に近い（v1 で泡テクスチャを 1 枚足しただけで 129 になり拒否された）。Pass は 57／64。上限は変えない方針（ユーザー指示）。
- 既存の部品で使えそうなもの（実際の状態は要確認）：
  - 洗い波の泡の premultiplied layer（`ShoreFoamIntegration*`。所有泡テクスチャ・泡専用照明・半透明の縁を持つ Material Program）
  - 旧来の砕波の泡 Mesh（`BreakerFoamGeometry` など。閉じた shell、Motion、着水。統合時は無効）
  - Continuous crest の packet（lip の位置・位相を解析的に持つ）
  - `CoastalSpray.cs`（Air 内の小型 spray）
  - 公開の VFX 部品（GPU 粒子、billboard、Line Renderer、CPU Mesh の更新）。ただし VFX の Sample は Pass・Buffer を多く使うので、そのままでは上限に入らない可能性が高い。

## 調べること

1. **資源の勘定**：現在の統合シーン（砕波 v3 込み）の合成 Graph で、資源 128 と Pass 64 のうち何を使っているかの内訳。次のそれぞれを足したとき、資源と Pass がいくつ増えるかを、Source とエンジンの規則から調べる。必要なら Compile だけ（GPU 撮影なし）の試作で実測する。
   - Scene の Mesh instance を 1 つ足す（CPU で毎 frame 更新する Mesh、および静的 Mesh）。
   - 既存の Material Program と binding を共有する instance を足す。
   - Compute Geometry（Retained の頂点 Buffer）を 1 つ足す。
   - 粒子（GPU 粒子 1 Emitter、または CPU で作る billboard の Mesh）を足す。
2. **既存部品の再利用性**：洗い波の泡の Material Program（所有テクスチャ込み）を、別の Mesh（roller）にも資源を増やさずに使えるか。旧来の砕波の泡 Mesh を、統合時に（洗い波と重ならない条件で）roller として再利用できるか。
3. **lip の位置**：Continuous crest の packet から、毎 frame の lip の曲線（位置、接線、前傾、崩れの位相）を CPU で解析的に得られるか。GPU の水面との位置ずれの大きさの見込み。

## 設計すること

調査結果をもとに、方式案を 2〜3 個作り比較する。例：

- **案 A：CPU 生成の roller Mesh ＋ 洗い波の泡 Material**：lip の曲線に沿って、断面が不規則な管・塊の列を毎 frame CPU で作り、洗い波の泡と同じ Material Program（テクスチャ・照明）で premultiplied に描く。崩れの位相で太さ・密度・前方への落下を変える。着水後は前縁の泡帯へ引き継ぐ。
- **案 B：旧来の砕波の泡 Mesh の再利用**：統合時に、洗い波の範囲と重ならない沖側だけで有効にし、Material を新しい泡の見た目へ揃える。
- **案 C：飛沫**：lip から前方・上方へ飛ぶ少数の粒子（CPU で作る camera 向きの quad、または既存の spray）。資源を増やさない方法を優先する。

各案について次を書く：資源・Pass の増分（実測または根拠のある見積もり）、上限に入るか、CPU／GPU の費用の見込み、見た目で期待できること・できないこと、実装の手間（変更する file と規模）、リスク（水面との位置ずれ、Temporal・Motion、着水の継ぎ目、遠景）。推奨案と、その最初の実装工程（小さく、Breaker と Scene の固定 Camera で比較できる範囲）を提案する。

## しないこと

- 本番の実装、GPU での画質撮影（実現性の確認のための Compile、または資源数を見るための短い起動は可。撮影はしない）。
- エンジンの上限変更、エンジン本体・26 製品の変更、git commit／branch 操作。
- 現在の作業ツリーの `Pipeline.cs`（砕波 v3）と洗い波の泡を壊すこと。試作は artifacts の候補コピーで行う。

## 成果物

- `plans/breaker-roller-design.md`：資源の内訳表、各追加要素の増分の表（実測／見積もりを区別）、方式案の比較表、推奨案と最初の実装工程、未確認事項。日本語で書く。
- AGENTS.md には追記しない（設計だけのため）。
- 最終報告（last-message）：資源の余裕、推奨案と理由、最初の実装工程、未確認事項。
