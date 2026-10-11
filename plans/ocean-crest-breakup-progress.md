# 沿岸波頭の不規則な崩れと着水泡

2026-10-11。[制作仕様](../spec/ocean-crest-breakup-v1.md)に従い、前構成の白い壁状の面を、同packetの局所低下と遅れて生まれる泡へ接続する。

Continuousだけ四つの非重複C2 patchを異なるphaseで崩し、packet高さ・gradient・固定world rateと実lip／fresh foamを同collapseで下げる。前方impact泡は薄いwet/shallow支持で既存Coast material Historyへ注入し、その支持を同岸向きflowにも含める。絶対foam clock、age／material座標、旧Off／Curved／Breaking、受理済みEngine／Live19製品、24Pass／4History・全予算を維持する。

最終は[stage-v3](../artifacts/ocean-crest-breakup/stage-v3/freeze.json)／`coastsun-v2`。[8秒の実録画](../artifacts/ocean-crest-breakup/recording-v2/preview.gif)／[completion](../artifacts/ocean-crest-breakup/completion.json)／[費用・回収](../artifacts/ocean-crest-breakup/performance-v2.json)に原本を保存した。24game入力／16C#、旧rollから4入力変更、受理済みEngine／Live19製品を再利用し、Engine Buildは行っていない。SDK／Native／他Target／全rootの検査ではない。

| 最終の観測 | 結果 |
| --- | --- |
| C# Inspect／Live Compile | 1.419秒／1.649秒、警告0／error0（Hiddenの不要using5件は残る） |
| 実Cook／compiler／disk hit | 3／3／28。seed50entry／404fileは別の在庫値 |
| 今回書かれた3 IR | 2550／2905／1381nodes、Native30／29／32、resources5／4／7。cached全製品のIR再認証ではない |
| 実表示 | producer1920×1080／Swapchain1440×810 scaled、480Present／Camera479変更 |
| Pass／History | 24作者Pass／4History、全世代1、既存上限を維持 |
| 通常画像転送 | readback0／CPU転送0。診断Captureは別経路 |
| GPU stage中央値／p95 | 22.411872／24.023744ms |
| host Draw中央値／p95 | 26.1953／29.8735ms |
| native peak | 861,410,720bytes、旧rollと同量 |
| 初回Present | 76.839秒。C# Compileと別の待ちで、停止箇所の原因は未確定 |
| 回収 | producer802作成／802破棄・live0、serial525完了。consumer／共有handleも全回収 |

GPUは同Moving480のwarm30とCapture6倍数を除いた375件。GPU native stage spanは共有publication／copy／Presentを含まず、Capture近傍は含む。Profile・PNG診断と小CPU Buildの併走条件があり、安定60FPSや長期速度の認証ではない。GIFは実80 PNGのclock間隔10fps／8秒で、実Present FPSの録画ではない。

新4群の[CPU結果と個別継承](../artifacts/ocean-crest-breakup/cpu-probe/README.md)は、非重複支持／seam、packetの独立double積式と実typed Shader、代表FD／Fold積微分、実抽出thin-wet出生／TailFlowを確認した。Height差2.81e-7m・Gradient7.29e-7・Rate7.41e-7、packet FD6.34e-5。薄wet.012mでもImpact出生が正で、深部ではImpactだけが消える。旧4／7群やmap／Gridを再実行・合算せず、同一部分のhashだけ継承した。全時刻非退化／実接触・輸送品質のproofではない。

初回stage-v1のInspectは診断文字列を数値dictionaryへ入れたCS0029でfailed。文字列dictionaryへ移しstage-v2で通った。初回CPU fixture BuildのEntry誤記も修正し、原本を保持している。productionの数式や許容差を失敗後に緩めていない。

stage-v2／coastsun-v1は機能・回収を通ったがGPU26.043264ms／Signal8.981504msへ増えたため、費用面で最終にしなかった。fresh表示でfull新packetを構築すると、使わない数値nodeにもComputeの有限検査が生成される。最終は同式のValueだけを構築し、Foldも不要Rate／Impactを外した。SignalのIR1900→1381、実中央値8.981504→5.159936ms、全GPU26.043264→22.411872ms。[最小構成CPU delta](../artifacts/ocean-crest-breakup/cpu-probe/fast-v1.json)は代表Value／必要Gradientとfresh式がfloat完全一致、旧4群の再runなし。[同clockの実4画面](../artifacts/ocean-crest-breakup/image-equivalence-v1.json)も全RGBA一致。旧rollのGPU20.005600msより費用は残り、初回版の軽量化を旧roll比の高速化へ読み替えない。

実frame216／306／360では、連続した壁の上端が場所ごとに低くなり、波頭後半に低い白い形が残る。一方で白い面・縦筋と砂浜の細い境界、塊状の輪郭は残り、岸へ大きく広がる着水泡や自然な細かな破断の画質は未受理。新出生条件の数学的確認を、この画面品質の合格へ読み替えない。水面のShadow casterはfalseのままで内部自己遮蔽はなく、3Yの泡照明も粗い。空／雲と反射の既存の差を維持する。

次は**白波面の細部と内部陰影→着水泡が岸へ広がる形・消散**を同一本の波で仕上げる。surface metric／folded basisに沿うGeometry細波、自然な破断／spray・水面裏側、一般LOD／B4〜B6、参考品質・完全owned8MiB・長期60と初回候補待ちは残務。今回のcollapse／Impactは作者の有限波形・出生政策で、衝突を解いた砕波や独立泡体積ではない。

再現は凍結Source／同19製品・同cacheを選択する。新しい出力名で次を実行する（実GPUを起動するため並行実行しない）。

```powershell
& artifacts/ocean-crest-breakup/run-candidate.ps1 -Stage stage-v3 -Name coastsun-replay -Frames 480 -CaptureEvery 6 -CameraMotion Moving -Profile
```

成功済みCPU／GPUを証拠更新だけのために反復せず、次の実装差分と必要な実画面に確認を絞る。
