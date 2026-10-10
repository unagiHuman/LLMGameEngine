# 共通海面と描画頂点の集光参照 — B1初回

この後の帯域整理は[10.80の進捗](ocean-wave-bands-progress.md)／[C#制作契約](../spec/ocean-wave-bands-v1.md)へ続く。以下の10.79は当該凍結Source／Productと結果の履歴として維持する。

2026-10-09、10.79。海ブラッシュアップの[B1](ocean-brushup-roadmap.md)初回制作・限定GPU確認済み。[公開契約](../spec/ocean-surface-consistency-v1.md)。この工程は主波面の共通factoryと、Coarse／Near集光が実際に描く頂点を参照する入口を追加する。B1の全帯域・時間微分、B2〜B6の完成とは分ける。

## 実装

- 公開`OceanSurfaceRecipe`と水平blend／高さ置換・加算／Normal／水平Jacobian。owner、semantic、Computeの検査と既存IRの保存・復元を使用する。
- 公開`OceanGeometrySurfaceSampling.SampleRenderedSurface`。同frameの既存Retained頂点stream、同三角形／重みからPositionと補間頂点Normalを取得する。既定は生成座標、identity Worldは作者が明示する。5共通Native・6texel load、追加Pass／Buffer／Historyなし。
- Tidal Coveの沿岸Geometryを同factoryへ整理。集光はchoppy／岸／runup／film／eventを反映した現在頂点へ接続。細波は変形後world点で、既存cell filterとclockを使う仮想微細面として一回加える。新経路の位置・Normal合成は型付きC#演算で組み立てる。
- `run.ps1 -CausticSurface Rendered`が既定。`Legacy`で旧独立FFT patchを比較できる。`--inspect-source`に出所、座標、cell幅、mass近似を追加。Catalog v84／32,664 UTF8 bytes、旧schemaと上限を維持。

新Coarse mappingは28Native／865nodes／4resources、Nearは30／913／4。Geometry31、Coast32の元の構成を維持する。生成頂点を借りるため、沿岸処理を集光Shaderへ再展開しない。

## 確認済み

原本は`artifacts/ocean-surface-consistency/`。Windows CoreCLR／GPU1の限定結果。固定Shaderは`artifacts/ocean-quality-q1/fixed-shaders/a`、ゲームSourceは`source-v2`、Live製品は`build/product-live-v2`。PDB照合は`built-source-live.json`／`built-source-probe.json`で記録する。現在rootの描画overlayの製品で、純mainや全SDKの証拠ではない。

- Recipe API14、Catalog77、sampler／modifierの代表31確認（CPU20を含む）passed。3×3非平面Geometryを9×7のreaderで読み、端点・両三角形・clock0/.37を独立CPU補間と比較。Position／Normal最大差約1.37e-7。可変taper→world高さ置換→細波加算の独立double chain rule比較はPosition約1.69e-7／Normal約1.28e-7／Jacobian約1.30e-7。通常転送0、4owner合計391／391回収、live0／allocation0。
- 同Source／Product、Clearwater Camera、Time6、Sharp、各120frame。旧新Geometryの301,088bytes／75,272 float wordが全bit一致。mappingは変更され、実描画頂点の波形を変えずに集光の参照を切替えた。Coarseのactive7,018、最大残差はX .1244m／Z .7153mで、既存1m/axis guard内。
- 初回短期GPU中央値20.0992→19.5718ms、p95 21.3534→21.3858ms。mapping中央値 .111616→.110592ms、density .72192→.73728ms。native観測858,060,848bytesは同量。改善率を一般化しない。
- 初回host Draw中央値23.32→30.9903msは悪化。差の約80%がFence wait、GPU query区間内の増加ではない。Probe BuildはCook準備と重複したがwarm Drawの約23秒前に終了し、warm悪化の理由にはしない。共有blit／Released semaphore・queue待ち／CPU復帰は未分離。初回を削除せず、独立した再計測を記録する。
- Near8frameの1920×1080 producer／1440×810共有Present、通常画像転送0、完全回収。Runup24frameはCamera23変更、4Historyとも世代1／成功frame25、失敗・回収残りなし。
- Offshore24frameもCamera23変更、4Historyの世代1／成功frame25、通常転送0・完全回収。Near最大残差 .7207m、Runup／Offshore .8367mで、各axisの1m guard内。Nearの両tileは代替解像度であり、active／fluxを単純加算して物理量としない。
- Build等を重ねない独立したRendered再計測120frameでは、GPU中央値20.0378ms／p95 21.1199ms、host Draw中央値23.3453ms／p95 26.3859ms。旧との中央値差はGPU-.0614ms／host+.0253ms、native同量、Geometry全bit一致。初回悪化が再現しなかったことを記録し、Fence経路を修正したとはしない。安定60未達。最終6runと旧新照合は`comparison-final.json`／`completion.json`。

数値tensorの取得は終了後の明示診断で、通常表示の転送と分離する。映像・FPS・長期品質を小GPU数値一致から認証しない。最初の候補はNative式の括弧数64に当たり、Normalのblendと検査を分割して修正した。初回失敗原本も保持する。

## 次へ引き継ぐ範囲

現在のsamplerはPositionと補間Normalを取得する。contact／coverage／flowの一般result、world逆写像の共通化、中間帯域、消失power、時間微分はB1の続き。三角面と連続波面・未解像細波を区別し、フィルタなしの細波heightを約67×58cmのGeometryへ入れない。

mass1はparameter cellあたりの相対fluxで、実面積×入射cosineの保存輸送ではない。連続triangle／quad、RGB光路、一般first-hit、動的fallbackはQ4／B3の残務。4History／24作者Pass等、owned expanded8MiB／compressed512KiBを無条件に引き上げない。完全海構成の保存容量・安定60、Native全GPU／SDK／GPU2／他Target、一般動画品質、LLM制作評価は未認証。

次はこの出所を維持し、B1の中間波長とconsumer別power／filterを整える。その後B2の年齢・物質座標・strain、B3の光学profile／照明へ進む。LOD・水面横断・浮力とsprayは計画の順に続ける。

## 再現入口

```powershell
./assets/showcase/tidal-cove/run.ps1 -View Shallows -ReferenceView Clearwater `
  -CausticQuality Sharp -CausticSurface Rendered -CameraMotion Static -FixedTime 6 `
  -Frames 120 -ProductDirectory artifacts/ocean-surface-consistency/build/product-live-v2 `
  -ShaderDirectory artifacts/ocean-quality-q1/fixed-shaders/a `
  -SourceDirectory artifacts/ocean-surface-consistency/source-v2
```

前回のoutputへ上書きせず、新しい`-OutputDirectory`を指定できる。`-CausticSurface Legacy`で旧経路、`-CausticQuality Near`で近景tile。性能測定は`-Profile`、tensorは明示診断として最大2資源を選ぶ。必要な確認を一つのrunへまとめ、成功した全旧suiteを繰り返さない。
