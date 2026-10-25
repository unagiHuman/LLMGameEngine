# 泡筋の立体的な崩れ・輪郭の制作

2026-10-11、最終`stage-v3 / candidate-v3`。[ゲーム側C#契約](../spec/ocean-foam-strand-geometry-v1.md)。厚い先端を保持し、岸側に残る泡筋へ閉じた節・細る首・裂けた残片を追加した。輪郭を前端Meshと水面格子の両方で細分化した。参照画質全体や、輸送された孔縁すべての立体化の完成ではない。

## 実装

ゲーム入力は`Scene.cs`、`CoastalRecipe.cs`、`Module.cs`の変更。先端128閉lobeを12side×5ringへ増やし、10根元／30閉strandを同じ1Mesh・Material・ObjectIdへ併合した。根元はphase5.0～5.2のpacketへ固定し、主筋を沿岸方向へ約1.1～1.8m、海側へ約0.1～0.22m広げる。節が成長し、首が細って地面へ沈み、残片が分かれた後phase7.45までに消える。UVは固定、全頂点は同じ三角地表をsampleする。

先端上端は約23cm、筋は最大約14cm。1Meshの13,096頂点／76,680indices、論理payload725,792bytesは旧180,224bytesから545,568bytes増える。新しいShader／Pass／Historyは追加しない。既存exact泡identityのTemporal拒否を保つ。変形頂点のMotion完成とはしない。

Continuousの14cmの水面rimをfresh Wash Leadingに限定し、後方の薄いFilmまで高くする旧unionをこの構成では外した。既存の輸送tail reliefは保持する。水面格子を97×193から169×193へ増やし、中央横間隔を37.5cmから約21.43cmへ細かくした。縦10.15625cm・6分割rest knotを維持する。32,617頂点／193,536indicesは旧上限内で、上限自体は変えない。

## 実検査・表示

[最終CPU](../artifacts/ocean-foam-strands/cpu-v6.json)は実C#の70確認／14clock、閉edge正逆接続・有限Mesh・法線・Bounds・同clock hash・固定UV・周期退避・短い時間差をpassed。後方のみの可視頂点peak2,950／可視側枝18も確認した。全frame画像品質の認証ではない。CPU生成中央値7.3997msは選択clockの短いInspect計測で、通常ゲーム全体CPU時間やbaseline差ではない。

補助検査の初期失敗も原本を保持する。v1は検査Moduleを加えて16Source上限を超え、v2は補助ModuleのVulkan namespace不足、v3は補助Sceneへ非hash identityを渡した。検査接続を修正したv4からCPUはpassed。その後、形状と格子の変更に対応するv5／最終v6だけを確認し、成功済み旧全suiteは繰り返していない。

最終[completion](../artifacts/ocean-foam-strands/completion.json)はverified。16GPU入力と現在Sourceのbyte一致、限定Cook IR、実製品・記録を保存した。runtimeは[FreeCamera runtime-v4](../artifacts/showcase-free-camera/build-v1/runtime-v4)を全再利用し、今回Engine Buildは0。前工程のEngine Build件数を合算しない。

書出された既存4Cook entryのうち、water Geometryは3,597nodes／Native30／resources4、GridSplat mappingは1,229／28／4、WaterSignalは1,722／29／8、deformation Motionは32／10／3。node4096／Native32／resource8を保持する。再利用disk IR全件の再検査や全Targetの認証ではない。

Windows CoreCLR／GPU1、Reference・Continuous・CoastalParametric・Virtual・Spectral・Material・Gradient、CoastSun Moving、CoastalDay、Clumps Auto。1080p producer／共有1440×810の600GPU frame／600Present、Camera599変更、通常画像readback／CPU image transfer0。24作者Pass／4Historyを維持し、終了時はGPU／共有handle／retired contextを回収した。

初期candidate-v1/v2はGPUとしては正常終了したが、海側へ長く伸ばした筋が後から進む主波に覆われ、実画面の改善が弱かったため最終品質として受理しない。最終v3は岸棚の沿岸方向へ展開し、360／420の実画像で盛上がった節と分かれた残片を確認した。広い白膜の孔縁はまだ平坦な箇所がある。

[実GIF](../artifacts/ocean-foam-strands/recording/foam-strands.gif)／[全体](../artifacts/ocean-foam-strands/recording/preview.gif)は216～456の21実Capture、200ms間隔、4.2秒。画像のframe補間はなく、animation clockの記録でwall-clock FPSとは別。生成画像による演出ではない。

## 費用と次

[短期Profile](../artifacts/ocean-foam-strands/performance.json)は共通runtime、warmup30とCaptureを除外した522件。旧baselineはCapture60、新版はCapture12でCapture近傍の影響が残るため、厳密な速度差の認証としない。

| 計測 | 旧baseline | 最終v3 |
|---|---:|---:|
| producer GPU stage中央値 | 24.4894ms | 24.8917ms |
| GPU p95 | 25.5321ms | 25.5074ms |
| Draw wall中央値 | 29.7467ms | 31.0316ms |
| Draw wall p95 | 34.5980ms | 39.4348ms |
| native tracked allocation | 862,468,416bytes | 866,013,792bytes |

追加形状・格子には費用がある。GPU stageは共有copy／Presentを含まない。安定60FPS・ばらつき改善とはしない。

次の制作は**輸送される孔縁と実Geometryの一致**。既存のrelief readerを4空間tap／meta＋momentの同clock readerへ置換し、coverage・mean age・物質座標・商微分を共有する。既存B/2.6mとR/.70mの孔・筋を、実water面から6～10cm隆起する太いGeometryへ接続する案を優先する。corrupt／cold／Clear外／現在clock検査と全積微分を省略せず、追加resource1／Native最大2・計32以内で設計する。2cell未満の細孔はMaterialに残す。提案readerはまだ実装済みではない。

CPU Mesh常駐化・hash／upload削減、正しい変形Motionと部分水没も残る。今回の棚支持は作者形状であり、GPU実接触・輸送mean age／孔位置に一致する流体ではない。参照品質・完全owned8MiB・SDK／NativeAOT／他Target／全root Buildは別工程。
