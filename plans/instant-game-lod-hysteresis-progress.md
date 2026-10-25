# G7 距離LODのhysteresis／選択履歴の保存復元

2026-10-22。[公開契約](../spec/scene-lod-hysteresis-v1.md)。成果物は`artifacts/instant-game-lod-hysteresis-20261022`。

## 実装

公開`RenderSceneLodGroup`へworld距離の保持幅とpreviousLevel overloadを追加し、caller所有の`RenderSceneLodState.Apply`で選択履歴を保持する。初回は距離だけで選び、その後は外向き`boundary + width`以上、内向き`boundary - width`未満で切り替える。標準SDKの`browser-surface`は境界15／25、幅1。小さなカメラ移動で境界を往復しても形状を維持し、幅を越える移動・teleportでは必要な段階へ移る。

旧constructorのバイナリsignature、旧SelectLevel／static Applyは維持する。状態は4096group以内で、Object ID／SourceEntityId／MotionIdentityと定義を照合する。再利用と定義変更は初回選択へ戻し、削除groupはpruneする。不正scene／参照・復元は受理済み履歴を保持する。

`Save`はordinal順・version／checksum付きのlittle-endian形式。`Restore`は現在sceneと完全なgroup集合を検査し、新incarnationへ明示的にbindする。1groupの検証保存は94byte。Webへ公開C ABIを接続し、同じ位置へ異なる方向から近づく比較と、LOD履歴だけの保存／復元ボタンを追加した。Hostの40byte保存は別に維持する。

全meshを既存ownerで保持し、選択したmesh index／IDだけを変える。通常描画へ画像転送・毎frame Cook・GPU資源生成を追加しない。標準opaque照明も、前回実装した幾何法線付きreceiver-plane影補正を利用する。

## 確認中に修正した問題

初回の独立Windows起動で`DEFERRED_MEMORY_BUDGET`を検出した。標準opaque Sceneは、照明producerのmapとMaterial libraryが所有する独立directional producerを持ち、後者をCook時の1080p容量へ含めていなかった。`SurfaceGameCook`で全cascadeの`size² × 4 + 208`byteを明示的に加えた。今回の単一1024² mapでは4,194,512byte。借用する材質でも安全な上限になる。Webの256MiB transaction上限は維持する。

Chrome事前確認では、追加した画像ラベルがpreview serverの限定リストにないためHTTP 400になった。新しい5ラベルを列挙して修正した。GPU識別のprobeも初回navigation完了を待つようにした。失敗ログと画像は原本を保持する。

## 検証結果

- 最終SDKは`EngineSdk-v2`、33profile／995payload・参照2309file。manifest SHA256は`8c91dca1e75ef0f74987ca4f2f91d7bc7e6f13040509be089dd3872d8726022b`。全payloadのhash／size、変更した4engine sourceのsnapshot、現行browser-surfaceの15template file、他templateの288file同byteを確認した。
- Sourceなしconsumerは`consumer-v2/consumer-runtime-ws7-e067885e`。Sにsrc／sourcesなし、9game C#・7engine DLL・ProjectReference0。個別の3空NuGet／CLI cacheと空EM_CACHE、SDKのlocal feedからCoreCLR／NativeAOT／実LLVM WASMを生成・Build・実行した。各Host31＋Scene56＝87条件。Host40byte／8192byte PCMを含むJSONとLOD94byteは3形式全byte一致、Scene数値差0。旧statelessと幅0の一致、境界40往復、teleport、再利用、atomic失敗、保存band復元、不正長さ／level／checksum拒否を含む。
- 両Windows各180Present、cameraはCore52／Native45・移動各16frame。近中遠、右mouseのInputActionMap入力とW移動、同位置の異なる接近履歴、履歴復元と不正候補保持を確認。通常画像転送0、renderer239/239・presenter23/23・handle9/9を各形式で回収した。境界付近40frameのtopology切替0。
- PNG19組中18組は同byte。従来名`gpu-rejected`の画像は、このrunでは復路カメラの補間途中を表す。両形式ともsphere-lowで、1650pixel・最大10階調差、camera uniform差最大約5e-6を保持した。LOD比較・復元・拒否画像は両形式間でも同byte。各形式内では同位置の近景／中景履歴が異なる実画素を持ち、近景／中景どちらの復元後も対応画像へ完全一致した。`windows-v2/pixel-comparison.json`に差分原本の集計がある。
- 実Chrome headlessは30条件＋Scene56条件。Intel gen-12lp／fallback false、実1207×579で近遠／3段階、DOM PointerEventの右mouse回転とKeyboardEventのWASD、Web Audioの非zero PCM、invalid GPU light保持、shadow切替、LOD保存復元を確認した。境界40往復で切替0。GPU資源0／AudioContext closedを確認して終了した。物理deviceによるマウスの追加操作確認は行っていない。
- 短い代表計測を`performance.json`へ保存。Windowsは1080p、warmup10後の混合視点170標本で、記録したGeometry／Lighting／Post GPU時間中央値Core3.694304／Native1.968ms、p95は15.749248／2.810976ms。CPU Draw wall中央値4.6107／2.2346ms、GPU allocation各227,302,880byte。独立directional producerの時間は個別spanがなく、全GPU frameの時間ではない。Chromeはwarmup4＋12標本、記録stage合計中央値4.980736／p95 5.439488ms、logical GPU93,784,312byteと測定用65,536byte。scopeとadapterが異なるためRuntimeの性能順位には使わない。
- 不採用SDK、初回consumerのSDK／製品、2つのexport中間物、Cook work、試験profile、Tempを整理し、計8,952,435,913byte論理（workspace2,120,121,649＋Temp6,832,314,264）を削除した。最終SDKとSource-free S/G/B、失敗したCook製品／source／manifest、ログ／binlog、PNG／JSONは保持する。

## 範囲

保持幅を越える瞬間の輪郭の段差は残る。crossfade／dither／geomorph、自動簡略化、streaming、全game checkpointは別項目。今回の標準Sceneは3灯／3段階sphereとopaque影で確認する。G7全体・49カテゴリ、写実品質／全frame60FPSの受入を意味しない。

起動は`eng/play-lod-hysteresis.ps1`。Webの「境界へ・近景から／遠景から」で同位置の保持形状を比較できる。右ドラッグ＋WASD／QEで自由に視点移動する。
