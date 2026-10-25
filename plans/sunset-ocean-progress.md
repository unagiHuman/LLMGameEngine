# 外洋の夕景 Scene — 2026-10-18

## 追記：マウスによる自由視点の修復

ユーザーの実操作でマウス視点が動かないことが判明した。以前の自動軌道確認をマウス操作の確認とした記述は不十分だった。旧interactiveのキーボード変更980frameに対しmouse countsは0。

Live Windowの相対RawInput限定処理と、視点開始時にGetCursorPos／GetClipCursor／ClipCursor等の成功を必須にする前提を外した。WM_MOUSEMOVEのclient座標からドラッグ差分を取り、左／右ボタンを同じ視点操作へ接続。フォーカス喪失・解放で停止し、通常のドラッグのためデスクトップのカーソル固定を必要としない。また最初の短いドラッグを、自由カメラ切替のSession ACK待ちで捨てないようにした。

今回の製品は `artifacts/sunset-ocean-20261018/mouse-fix-v3/runtime`。Live hostだけを限定Build（9.09秒、警告0error0）。26製品のうちDLL/PDBの2fileだけ変更し、描画DLL・Live compiler・固定Shaderは再利用。起動scriptの入口も更新した。

既存カメラCPU28＋入力CPU/IPC13＋比較Session23の64条件passed。実ウィンドウをcomputer-useで操作し、clock5固定・Eye不変で、初回の短い左ドラッグによりmouse counts `[200,50]` とVP変更、逆ドラッグ後に累積 `[0,-50]` と再変更、ボタン解放後のVP保持、Fによる作者視点復元を確認した。右ドラッグは同じsource経路だが、今回の自動実操作は左ドラッグで確認した。

[実操作の前後](../artifacts/sunset-ocean-20261018/mouse-fix-v3/mouse-proof.jpg)／[検証集約](../artifacts/sunset-ocean-20261018/mouse-fix-v3/verification.json)／[実run](../artifacts/sunset-ocean-20261018/mouse-check-v3/live.json)。実16,067 Presentの通常終了、producer344/344・consumer25/25、live／allocation0、handle回収を確認。海の画質・性能の再認証は行っていない。

途中のmouse-check-v2は通常のcapture.request書込とhost側削除が競合してfailedとなったため、正常終了の根拠に使わない。最終確認は実UIのC／Escを使い、この競合を避けて実施した。以下の海制作記録にある旧runtimeは、その工程時点の製品である。

ユーザー依頼：参考動画のような外洋の夕景を LLMGameEngine で作り、動作と近景・遠景・カメラ移動を確認する。

`assets/showcase/sunset-ocean` に独立した公開C# Live Sceneを追加した。起動入口は [run.ps1](../assets/showcase/sunset-ocean/run.ps1)、制作と操作は [README](../assets/showcase/sunset-ocean/README.md)。素材索引にも登録した。既存の沿岸Sceneやエンジン本体のソースは変更していない。

## 実装と製品

- 192m周期の128² FFTから実メッシュ（16,641頂点／98,304 index）、23m周期の128²風波、4.7m周期の64²微細波。後二つは光学Normal。全てGPUで絶対clockから更新。
- 共通の物理大気／太陽、Sky Cube、共有薄雲、Fresnel／GGX太陽反射、深い水の散乱色近似、霞と有限Lens PSF。近景1.5m、全景2.6m、遠景10m、18秒の閉じた移動軌道。
- EngineBuild 0。既存の `artifacts/render-foundation-api-20261016/runtime-v3` 26製品と同工程の `fixed-shaders` を再利用。C# Live Compileは各最終runで警告0・error0。
- 最終Module SHA256 `0241f9421b425e087cfe096443f009bcfb133858b158a4c2f82ce31e42700f7d`。全入力、26製品SHA、実行条件と結果は [receipt.json](../artifacts/sunset-ocean-20261018/receipt.json)。作者3入力のsnapshotは `artifacts/sunset-ocean-20261018/final-source`。
- 24 Plan Pass、History 0、既存Extended予算内。カメラ移動はCPUのView更新、FFTと光学のclock更新は各FFTの既存uniformだけ。通常画像転送は0。

## 最終の実行と画像

同じSource／runtime／Scene／照明・露出・色処理、1920×1080実描画。共有Windowは1440×810。Historyなし。

| Run | 条件 | 結果 |
| --- | --- | --- |
| [close-v4](../artifacts/sunset-ocean-20261018/close-v4/live.json) | clock5、高さ1.5m／pitch−.28 | 3 Present、[1080p実近景](../artifacts/sunset-ocean-20261018/close-v4/consumer/aureole-3.png) |
| [far-v4](../artifacts/sunset-ocean-20261018/far-v4/live.json) | clock5、高さ10m／pitch−.12 | 3 Present、[1080p実遠景](../artifacts/sunset-ocean-20261018/far-v4/consumer/aureole-3.png) |
| [travel-v4](../artifacts/sunset-ocean-20261018/travel-v4/live.json) | 1/30秒clock、18秒の横移動・上昇・前進・復帰 | 540 Present、Camera変更539、実PNG181枚 |
| [performance-v4](../artifacts/sunset-ocean-20261018/performance-v4/live.json) | 実時間、移動Camera、Profileあり、周期Captureなし | 240 Present、Camera変更239 |

全4runはfailure／cleanupFailureなし。producer／consumer／discoveryのcreated=destroyed、live=0／allocation=0、共有handle全回収、退役ALC残留0。`collect-results.py` でSource一致・終端・転送と数値を集約した。

[実GIF](../assets/showcase/sunset-ocean/preview.gif) は実GPU PNGから960×540／約10fpsで作成した作者clockの共有版。実測FPSではない。[移動の確認一覧](../artifacts/sunset-ocean-20261018/media-v4/travel-review.jpg)、nativeの連番は上記travel runへ残した。

## 見た目の観察

近景では大きな波の起伏、斜面を跨いで途切れる金色の反射、青緑の水の濃淡を確認した。遠景では反射の道、細波の密度、空から水平線への色のつながりを確認した。18秒の上昇・移動の実連番では、波と反射が時間変化し、実水面と背景の間に大きな穴や明滅する境界は見られなかった。

**参考同等の画質は未受理。** 手前／斜め視点の一部には平行な細い反射筋が残り、遠方は実変位Geometryより平板。近距離で反射が広い滑らかな斑に見える部分、参考より均質な空・薄雲と簡略な白波も残る。Cameraの異なる画像だけでこれらを解消したとは扱わない。

原因仮説：細い筋は微細波の少数モードだけでは解消せず、深度からの位置再構築・斜面の補間と小さい光沢lobeの画素平均が関与する可能性がある。今回GPU中間値の特定まではしていない。遠方の平板さは、同FFTのNormalを読む平均水面背景という実装から確定する。遠方全域を実変位海面として描いた認証はしない。

[参考動画](https://x.com/Sanemavcil/status/2111739338060906886?s=20)はブラウザーで閲覧済み。低い太陽・金色反射・青緑の外洋を方向比較した。参考のSource／露出／Camera等は不明で、厳密な画素比較ではない。

## 短い性能計測

Windows/CoreCLR/Vulkan、1920×1080実描画、最終240frameの先頭30を除く210frame。Profile有効。

- GPU各Pass時間の合計中央値 **3.262304ms**、p95 **4.288256ms**。submission間のgapを含むGPU全spanではない。
- producer Draw壁時計中央値 **4.93815ms**。
- 完了Present ACKは **103.15回/秒**。共有WindowのACKで、物理scanoutではない。
- producer peak **346.556MiB**、consumer peakは専用live report参照。
- 長期安定60FPS、他GPU／NativeAOT／WebGPUは未認証。変更前の2FFT版の2.8272msは最終版へ付け替えない。

## 保持した途中結果

`preview-v1` は細波の規則的な斑点と空の帯が画質不採用。`preview-v2` は波が平滑すぎたため波長・RMSと水の濃淡を変更。`travel-final` はFixedTime0とAnimationStepを同時指定して時刻が固定され、Camera変更0だったため移動証拠から除外した。wrapperは今この併用を拒否する。`travel-v2` は実移動540frameだが櫛状の筋が残り、少数解析波を64² FFTへ変更した。最終版にも残る細筋を上に明記した。これらのraw runは上書きしていない。

次の画質工程は、近距離光沢の画素footprintと位置／Normalの対応、反射の平行筋の原因特定、遠方の形状と光沢の連続化。通常再生・操作可能なSceneの実装と、参考品質の受理は分ける。
