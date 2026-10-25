# 作業指示書：N2 草の密度・形状・材質と時間品質（Codex実行用）

作成：2026-10-24（Claude）。実行者：Codex。この文書は今回の作業の指示書であり、実装済みの証拠ではない。実行後の結果は新しい進捗資料へ記録する。

## 0. 最初に読むもの

1. `AGENTS.md`：冒頭の自然環境の記録（N0〜N2）、「描画品質：近景・遠景の制作と受理」、「検証の範囲と完了判断」（2026-10-06の合意）。
2. [N2 GPU草の配置・選別・Indirect 進捗](nature-gpu-grass-indirect-progress.md)と[公開契約](../spec/nature-gpu-grass-indirect-v1.md)：今回の直前の工程。
3. [GPU草の頂点風・一括描画](nature-gpu-grass-progress.md)／[契約](../spec/nature-gpu-grass-v1.md)：風と法線の仕組み。
4. [自然環境表現ロードマップ](nature-world-expression-roadmap.md)の N2 行と §6。
5. [近景・遠景の品質ルール](../spec/render-distance-quality-review-v1.md)。

## 1. 目的

既存の GPU 配置・選別・Indirect 経路を保ちながら、**「草原・林縁に見える草」**へ引き上げる。今の状態は機能として動くが、絵としては草原に見えない。今回は機能追加より見た目の制作が主目的。

### 現状の観察（`artifacts/instant-game-nature-gpu-grass-indirect-20261024/windows/CoreCLR/near.png`／`far.png`）

- **密度**：`SceneDemo.PopulationOn` は 16×16 候補・4m 間隔（64m 四方に 256 候補→227 株）。約16m²に1株で、地面の大半が裸に見える。契約上の上限も `columns<=32`。
- **形状**：`VegetationMeshBuilder.GrassBlades` は同一平面に 5 本並ぶ真っ直ぐな刃で、横から見ると櫛・扇状の平板。静止時の曲がり・傾き・本ごとの向きの差がない。
- **材質**：根元→先端の明度変化だけで色が一様。株ごとの色差、乾き、根元の暗さ、逆光の透け感がない。地面の緑と草の色がつながっていない。
- **遠景**：保持帯でも 74〜90m で草が消え、遠景は地面の色だけになる。細い刃の subpixel ちらつきは未対策。
- **時間**：風は全体で同位相に近く、突風や空間的な波がない（要確認）。
- 樹木カードにも縞状の抜け（`foliageCoverage` の `sin(uv.x*91…)`）が見えるが、**今回の対象外**とし Backlog へ記録する。

## 2. 作業範囲

### やること（推奨順）

**A. 密度（最優先）**
- 1 株あたりの刃数を増やした「clump（株）」Mesh と、候補数の上限緩和を組み合わせ、近景で地面がほぼ隠れる密度にする。目安：近景 20m 以内で 1m² あたり刃数十本相当の見え方。
- 候補上限（`columns<=32`）を広げる場合は、**新しい version の Population 契約**として追加し、旧 version 1 の JSON・Scene schema9・Web packet13・GBuffer package2 の読込と既存出力を壊さない。
- 増える GPU buffer は既存の上限（shader 1MiB、数値 64MiB、Web transaction 256MiB）内に収める。`CaptureGpuGrassCompute`／`readGrassPopulation` の診断 4MiB 上限は維持し、超える場合は診断を部分範囲にする（上限は引き上げない）。
- 配置は seed による決定論を保ち、独立 CPU 参照との全 root 一致検査を新しい候補数でも通す。

**B. 形状**
- 刃を交差平面 or 株内ランダム向きに配置し、どの方向から見ても平板に見えないようにする。
- 本ごとに高さ・幅・静止時の曲がり（先端の前傾）を変える。決定論的な hash で作り、CPU と GPU で同じ値になること。
- 既存の制約を守る：根元固定、風の最大振幅を含めて水平半径 0.6 以内（未参照の bounds 頂点を含む検証）、identity vertex／固定 Mesh。

**C. 材質**
- 株ごとの色相・明度・乾き具合の差（seed 由来）、根元の暗さ（簡易 AO）、先端の明るさ。
- 逆光時の透け感は既存 Surface／Lighting の範囲で近似してよい（Emission の少量加算や、太陽方向と視線の関係を使う作者側の C# 式）。新しい Backend 能力は追加しない。
- 地面の材質（`SurfaceRecipe.Fragment` の `groundColor`）を、草が生えている領域では草色寄りにし、遠景で草が消えても色がつながるようにする。

**D. 遠景と subpixel**
- 細い刃の距離によるちらつきを抑える。候補：距離に応じた刃幅の下限（画面上の最小幅）、遠距離では本数の少ない Mesh、coverage の距離 fade。
- 選別の距離帯（詳細 22〜34m・通常 48〜64m・保持 74〜90m）は変更してよいが、色と影で同じ主 observer 基準を使う原則は維持する。

**E. 時間品質（風）**
- 空間的に流れる突風（world 座標による位相差）と株ごとの位相差を加える。時計は既存の 64Hz 整数 Tick と 256 秒周期を使い、色と影で同じ変形を維持する。
- Motion vector／Temporal AA との併用は**今回の対象外**（契約上も未対応）。

### やらないこと

- Hi-Z／遮蔽選別の実装。必要性を示す GPU 時間の計測だけを行い、数値を記録する。
- 樹木（pine）の形状・カードの縞、N3 以後（天候・水・環境光）、streaming、草の押し分け・接触。
- 既存の性能予算・baseline・上限値の緩和。検証側を成功するように緩めることも禁止。
- 他の worktree（`artifacts/worktrees/*`、`artifacts/physics-next/worktree` など）の変更・branch 切替。
- commit・push（ユーザーの指示があるまで行わない）。現在の作業ツリーには約2週間分の未コミット変更があるので、**既存の未コミット変更を戻したり整理したりしないこと**。

## 3. 主に触るファイル

| 役割 | ファイル |
|---|---|
| 配置契約・JSON・上限 | `src/Engine.Rendering/RenderGrassPopulation.cs` |
| 配置／選別 Compute の生成 | `src/Engine.Rendering/RenderGrassPopulationShader.cs` |
| 風と法線 | `src/Engine.Rendering/RenderGrassWind.cs` |
| 刃の Mesh | `src/Engine.Rendering/VegetationMeshBuilder.cs`（`GrassBlades`） |
| 距離 coverage | `src/Engine.Rendering/VegetationCoverage.cs` |
| Vulkan 実行 | `src/Engine.Rendering.Vulkan/GrassPopulationGpu.cs`、`GBufferDevelopmentCooker.cs`、`RenderGBufferPackage.cs` |
| WebGPU | `src/Engine.Rendering.WebGpu.Cook/WebGpuGBufferAuthoring.cs` と Web 側の grass 処理 |
| Scene 保存 | `RenderSceneDocument.cs`／`RenderSceneDocumentJson.cs`、`ForwardContracts.cs` |
| Sample | `assets/showcase/nature-gpu-grass-indirect/`（`SurfaceRecipe.cs`、`SceneDemo.cs`、`SceneVerification.cs` ほか） |

既存 Sample を直接書き換えず、**新しい Sample `assets/showcase/nature-grass-quality/`**（直前の Sample を複製して改修）と、配布用の `eng/binary-sdk/new-nature-grass-quality-game.ps1`、試遊用の `eng/play-nature-grass-quality.ps1` を追加する。旧 Sample と旧 SDK payload は同 byte のまま保持する。

## 4. 進め方

1. 直前工程の試遊（`pwsh -NoProfile -File eng/play-nature-gpu-grass-indirect.ps1 -Runtime CoreCLR`）か保存画像で現状を確認する。
2. A→B→C→D→E の順に小さく実装し、各段階で Windows CoreCLR の近景・遠景・短い Camera 移動の画像を見て判断する。明確な不良が見えたら、その時点で直してから次へ進む。
3. 見た目の判断は実写の草原（短い草地・林縁）と比較し、観察した違和感と原因仮説を分けて記録する。機能動作や数値を画質の合格の代わりにしない。
4. 最後に下記「確認」を一度通す。成功済みの確認を繰り返し実行しない。

## 5. 確認（通常確認の範囲。網羅検証は不要）

- 対象プロジェクトの Build：警告0・error0。
- CPU：新 Population 契約の上限・JSON 往復・不正入力の拒否、旧 version 1 の読込、独立 CPU 参照との全 root 一致（新しい候補数と端数ケース）。
- Windows CoreCLR 実 GPU：近景・遠景・マウス視点移動・W/S 歩行の画像。選別あり／なしで Color・Depth・ID・影が一致すること。風時計だけで輪郭・影が変わること。不正候補の拒否で旧画像を保持すること。renderer／presenter／handle の回収。
- 実 Chrome（WASM）：近景・遠景・移動の画像と終了時の GPU 回収。
- 配布 SDK：Source なし・空 cache から CoreCLR／NativeAOT／WASM の生成と Build、各 Runtime の代表条件（既存の `eng/verify-nature-gpu-grass-indirect-sdk.ps1` を複製・改修して使う）。
- GPU 時間：既存と同じ方法（warmup4／近遠各12 sample の stage 合計）で Native と Chrome を測り、直前工程の値と**条件を明記して並べる**。安定60FPS の達成とは扱わない。

失敗した run の原本は残し、検証器・fixture の不具合を直した場合は影響する確認だけを再実行する。

## 6. 成果物

- 新しい進捗資料 `plans/nature-grass-quality-progress.md`：実装・確認・GPU 時間・近遠と移動の画像の場所・既知の問題・次の作業。
- 新しい契約資料 `spec/nature-grass-quality-v1.md`：新しい Population version、Mesh／材質／風の契約、旧 version との互換。
- `AGENTS.md` 冒頭へ、既存の記録と同じ形式で 1 段落を追加する。
- `plans/nature-world-expression-roadmap.md` の N2 行・§6 の「次の実装候補」を更新する。
- 画像・GPU 計測・SDK 確認の結果は `artifacts/instant-game-nature-grass-quality-<日付>/` 以下の新しいフォルダへ保存する（既存 run と混ぜない）。不要な中間物は整理し、整理量を進捗へ記録する。

## 7. 完了報告に含めること

- 何を変えたか（契約 version、密度・刃数、形状・材質・風の変更点）。
- 近景・遠景・移動の画像パスと、画質の自己評価（良くなった点／残った違和感）。
- 確認の結果（通った項目、省略した項目とその理由）。
- GPU 時間の前後（条件付き）と、Hi-Z が必要かどうかの判断材料。
- 未対応・Backlog（樹木カードの縞を含む）。
