# 参照画像を目標とする焚き火Sample

2026-10-10。ユーザー指定の夜の森の焚き火を画質目標として、既存 `vfx.campfire-volume-flow` の公開C#制作を改修する。[制作進捗](../plans/vfx-campfire-reference-progress.md)。指定画像と同等の品質を認証する契約ではない。

## 公開入口と範囲

入口は `assets/showcase/vfx-fire-lab/fire.json` の `Samples.VfxFire.FireModule`。`CampfireLabScene`、`CampfireVolume`、`CampfireAppearance`、`CampfireFuel`、`CampfireEnvironment`、`CampfireTextureAssets` を通常のゲームC#として組み立てる。Engine API／Backend／ABI／保存schemaの変更は行わず、受理済み `artifacts/line-renderer/products/live-v2` のEngine／Live製品を再利用する。

Liveのruntime入力閉包は9 C#、`fire.json`、`textures/soil-v1.rgba.gz`、`textures/bark-v1.rgba.gz` の12ファイル。PNG原本、生成prompt、provenanceは制作素材の出所を残す補助資料で、描画時の入力ではない。`CampfireTextureAssets` は呼び出し元の `CallerFilePath` と同じSampleフォルダから `textures` を解決する。別フォルダへ複製する場合はC#／JSONと2 gzipを相対構造ごと複製し、その場所のC#を再コンパイルする。既にコンパイル済みのDLLだけを移動して新しい素材の場所を発見する契約ではない。

## 炎・煙・火の粉

体積炎は一般 `BoundedVolumeAuthoring` の有界ellipsoidを16 midpoint stepで積分する。6本の有限lane、時間に応答する曲がり、連続3D value noiseの2 octave、密度の侵食、暖色の外層と白熱した芯をゲーム側媒体式へ置く。中心y=.32m／半径y=.28m、幾何支持y=.04〜.60mで、密度はy≈.421mまでに減衰する。強い体積が薪の輪郭に沿った白い面へ見える候補を不受理とし、根元の厚みに限定した。上部の炎は長いsprite sheetsが担当する。noise cornerは同じscalar hashを使い、trilinear補間で接続する。媒体の支持外は密度／発光0とし、field densityと色温度の要素を混同しない。

旧import炎素材を公開Textureのmipから128×128へ取り出し、体積とともに細い炎のsprite層を描く。Rate32／寿命1.1秒／上昇速度.35m毎秒、縦長Aspect(.55,3)により根元から上部まで連続するよう調整する。128slotの共有Effectはflame64／embers32／smoke32、共通clockとglobal sort、同じ有限操作・Bounds・現在／前shapeを保持する。3 atlasは炎128×128／16frame、煙64×64／16frame、火の粉32×32のstraight RGBA Data／Linear／Clamp。旧256×256の炎素材原本は保持する。

煙は薪の上方から出生する薄いbillboard wisps、火の粉は細く上向きのbillboardである。既存CurlFlowとwindを共有shapeへ加える。これらは有限の解析演出であり、燃焼／流体simulation、粒子とSceneの一般衝突、熱源による実際の空気移流ではない。scheduleは炎／火の粉stop4秒、煙stop5.2秒、全体restart5.8秒、8秒に火の粉burstを持ち、単一有限clockから評価する。時刻0〜86,400秒とframeサイズは公開Sample入口で検査する。

## 薪・地面・石・森

公開 `ForwardMesh` で先細り・縦溝の立て薪5本、炭42個、不規則な周囲石14個と散石6個、根元が広がる奥の幹10本、暗い背景板、広い地面を組み立てる。Scene geometry／point transformはPipelineへ自動保存せずcallerが供給する。薪の樹皮UVは縦画像の方向へ合わせる。通常のopaque Materialから暖かいPointLight、弱い月光、炭と薪の発光を接続し、薄い背景の輝度をゲーム側で指定する。局所光の影は追加しない。

土・樹皮はbuilt-in image generationの1254×1254原本を保持する。ゲームC#の通常Texture importで線形sRGBにdecodeしてbilinear sampleし、512×512のSrgb／Linear／Repeatへencodeする。mipは基底を含む10段。runtime gzipはRGBA原本のhash／長さ／alphaを検査する。2つのscene albedoはcaller Scene所有で、Particle atlasを含むPipeline owned bytesと区別する。Pipeline owned容量だけから全Scene保存容量を推論しない。

## 合成・上限・保存

合成順序はForward→透明Temporal→体積2Pass→有界Heat→明示multiscale Bloom→Target Tone。21作者Pass／15Compute／20Buffer／4History、128slot、体積16stepを維持する。1080pは公開StorageBudget128MiBを明示し、既定64MiB／最大256MiB、24Pass／4History、owned512KiBの上限を引き上げない。

透明Temporalと粒子状態の計4Historyを維持し、体積自体へHistoryを追加しない。光・炭発光・Heatは有限flame controlsの残り寿命へ同期する。描画時 `SaveCurrent` が所有する3 Particle atlasとMaterial defaults、および同clockのbindingなしcold再生を確認対象とする。GPU Historyはcheckpointではなくcold時に再構成する。初期Live保存と描画後保存、caller Scene textures／geometryは別に記録する。

## 品質と未対応

実測Sourceは12入力の原本を保持する。現行の改行／末尾空行整理は正規化Source全byte一致と132 Cook artifact（IR／Source／SPIR-V／Reflection）一致を確認し、raw current一致とは区別する。確認対象はWindows CoreCLR／HDR Forward／GPU1。短期の実Capture・GPU query・資源回収は今回Sourceと再利用製品の組に限る。SDK／NativeAOT／GPU2／他Target、全root Build、長期安定60FPSは別工程。

体積と煙spriteは順番に合成し、joint optics、体積Motion／Temporal／jitter、局所影、自然な燃焼／流体、任意視点でのstep収束を完成扱いにしない。細い炎の時間連続性、発光芯と暗い空隙の釣合い、広い煙渦と自然な分裂、遠景の森と石の自然さは実映像で継続評価する。ユーザー参照の品質到達は検査件数やCook成功から認証しない。
