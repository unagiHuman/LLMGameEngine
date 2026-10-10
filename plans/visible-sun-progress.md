# 可視太陽円盤・海Sceneの構図

2026-10-08、10.64。公開契約は[visible-sun-v1](../spec/visible-sun-v1.md)。Windows CoreCLR／現在の描画checkout overlayでの作業で、純main・他Targetの認証とは区別する。

## 原因と変更

既存の可視Sky Passには太陽円盤があった。従来のSun高度24.8688°とCameraの構図では、中心のUVがBeach(.1168,-.1946)、Shore(.3631,-.04384)、Offshore(.2542,-.02395)、Runup(.3344,-.43337)となり、全Cameraで画面の上に外れていた。

Sunを約9.21°の高度へ下げ、Runupのpitchを-.32から-.23radへ調整する。Sky／直接Sun／IBL／Shadow／水面GGX／Cloudは同じSourceを使う。表示用角直径1.2°、limb darkening .6、pixel edge filteringを公開C#で選び、既存Sky Passへ組み込む。実世界程度の物理角直径約.536°はModelで維持する。

実画面の円盤は確認できたが、現行Bloomが半径2画素のため柔らかい周辺光が弱かった。公開の任意Flare（直径10°／falloff4／multiplier.8）を同じSky Passへ追加する。物理円盤のエネルギーと分けた演出で、既定は無効。現在のCloud／Depthで遮蔽し、光源・IBL・水面のBRDFへ追加エネルギーを入れない。

円盤のHDR強度・大気減衰・同ViewのDepth・雲のS/T合成を保持し、表示後に既存Bloom／Toneを適用する。新しい固定Pass列・Sample専用Backend・追加Historyを導入しない。

## 確認結果

Windows CoreCLRのAPI93／代表GPU14確認passed。最終Productは`artifacts/visible-sun/live-v4`／`probe-v4`、同じEngine.Rendering／Vulkan DLLのSHA256を照合。最終Sourceは`source-v4.json`（494file、差分0）、Sampleの`source-v2`（14file）は現在の制作Sourceと一致する。旧10.63の水際／Q4成功suiteを最初から繰り返さず、新しい太陽契約と実Sceneに絞った。

- 旧hard-edge円盤のcanonical IR一致、設定の範囲／非有限／欠けたfootprintの拒否、無効Flareの旧opt-in IR保持、Color／明示Data Compute生成を確認。Catalog v63／schema1／21契約／overview32,654bytesは既存32KiB内。
- 256個の独立投影annulusでlimbの最大相対誤差1.16776e-6、投影エネルギー1.00001088（入力1）。未解像円盤の角平面近似エネルギー.99993862、edgeの最大隣接step.00780687を確認。
- 8段階のsubpixel Camera変更でSunが移動し、Cook／Native再確保なし。実Depthの遮蔽では円盤＋任意Flareの最大値375.70355→1（alphaを含む）、中心Depth1→.9764311、遮蔽物の投影UV(.5,.50000006)を確認。テストの定義に限った品質確認で、全動画品質の保証とは区別する。
- 動的zero rayのGPU候補失敗で旧Revision／owned bytes／画面を保持。通常Drawのreadback0、3ownerのNative76／76・135／135・135／135、live0／allocation0を確認。所有保存53,134bytesは最小fixtureの数値で、高品質Tidal Cove全体の完全保存の認証ではない。
- 最終`beach-video-v3`は実1920×1080描画／1440×810縮小共有Presentを360回、Camera359変更、4Historyは世代1のまま各361frame。通常readback／CPU画像転送0、producer699／699、consumer23／23、export／NT9／9、process handle1／1、outstanding0／ALC0、正常終了・回収。producer native peak824,608,784bytes（786.4082MiB）はFlare前と同じで、追加資源なし。
- 最終Live／Probe Buildは警告0／error0。実画面は[PNG](../artifacts/visible-sun/beach-video-v3/consumer/aureole-360.png)、動きは[6秒GIF](../artifacts/visible-sun/beach-video-v3/preview.gif)。原本は[completion.json](../artifacts/visible-sun/completion.json)。録画は明示Captureを含みProbe Buildとも重なるため、FPS改善／安定60の証拠に使わない。

途中結果: `live-v3`／`source-v1`の360frame（6秒、Capture24frame間隔）で円盤の可視と移動表示を確認した。完成Productは後続Flareを含むものと区別する。この録画はProbe Buildと重なり、Captureもあるため通常性能の認証に使わない。`beach-video-v1`の式上限失敗、`api-v1/v2`のfixture入出力契約誤りは保持し、成功扱いしない。式を小さなNativeへ分解して旧上限を維持、fixtureは公開Color／Computeの意味を分けて修正した。

`gpu-v1`は独立数値／移動まで成功したが、遮蔽fixtureの.3m Quadが円盤filterの支持範囲を覆い切らず失敗。判定値を緩めず、local z=.25を補正してSun ray上3mに1.2mの板を配置し、同Depthの診断付き`gpu-v2`で遮蔽・候補失敗旧版保持・回収まで確認した。

## 残務

太陽表示は海全体の参照品質や安定60FPSの完成とは分ける。一般lens flare、複数天体、photometric exposure、任意条件のTemporal品質、Native全GPU／SDK／他Targetは別工程。
