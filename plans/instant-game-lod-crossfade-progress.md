# G7 LOD crossfade

2026-10-23（着手2026-10-22）。[公開契約](../spec/scene-lod-crossfade-v1.md)。成果物は`artifacts/instant-game-lod-crossfade-20261022`。

## 実装

`RenderSceneLodCrossfadeState`を追加し、既存の距離境界／hysteresisから旧Meshと新Meshの遷移を開始する。標準SDKのbrowser-surfaceは250ms。callerの整数μs時計を使い、同時刻の再描画では進めない。逆方向の移動では経過を反転し、第三の段階への要求は現在のpairを終えてから開始する。instance再利用・定義変更は初回選択へ戻し、消えたgroupはpruneする。不正入力は履歴を交換しない。

描画は補完的な8×8 ordered coverageを用いる。semantic instanceとObject IDを一つに保ち、private raster listだけ最大2Meshへ展開する。既存160byte instanceの未使用normal-row Wへmask区間を渡し、Materialの有限検査後にdiscardする。各生存画素のDepth／IDは通常のopaque値になる。全meshとGPU bufferを初期ownerで保持し、通常frameへCook／GPU資源生成・画像転送を追加しない。

途中状態もversion・checksum付き`LODXFD01`へ保存し、明示時刻でrebaseして復元する。1groupの試験保存は122byte。duration／group定義・Object IDを照合し、不正保存は受理済み状態を保持する。旧stateless LODと`RenderSceneLodState`／`LODSTA01`は維持した。標準Webへ途中状態の保存／復元と「LOD遷移をゆっくり確認」ボタンを追加した。

所有Scene schema7／Web packet10でcapabilityと2Mesh分のcapacityを宣言する。Vulkan GBuffer／Deferredと既存WebGPUで同じ描画規則を使う。opaque・固定topologyのGBuffer限定、semantic最大2048／private draw最大4096。Forward-only／透明材質／Motion・CPU変形／generated geometry／追加layerの組合せは明示拒否する。

## 確認中の修正

9,000,001μsの非2冪durationで、反転したfloatの丸めがBayer rankを越える反例を検出した。粗い段階の経過を整数で計算し、表示だけ1/64へ量子化した。保存するelapsedはμs精度を保ち、反転時の各Meshの画素集合を維持する。反例と回帰条件を保持した。

最初の実Chrome起動では、Slang WGSL targetが`TEXCOORD20`をlocation20へ割り当て、WebGPUのbaseline上限16を超えた。`TEXCOORD7`へ変更し、Nativeのvk::location8を維持した。Cookで実際の生成WGSLのlocationを検査する。続く先行検証では、完了時にtransient pairが消える仕様へテストのWeight判定を合わせた。最終SDKは修正を含めて新規出力し、空cacheから全3Runtimeを再生成・再Buildした。初回exportのsource更新拒否、Chromeの初回エラー・先行検証の失敗原本は保持する。

## 最終検証

- 最終SDKはEngineSdk-v3、33profile／997payload・参照2314file。manifest SHA256は`bc1c7b65a1c8e22f92a75b8bfbed6ab5a9466bfb11f4000c6618f9f5f6db0862`。全payloadのhash／size、変更した20engine sourceのsnapshot、現行browser-surfaceの15template、他template288file同byteを確認した。
- Sourceなしconsumerは`consumer-v3/consumer-runtime-ws7-7049fe33`。Sにsrc／sourcesなし、9game C#・7engine DLL・ProjectReference0。個別3空NuGet／CLI cacheと空EM_CACHE、SDK local feedからCoreCLR／NativeAOT／実LLVM WASMを生成・Build・実行した。各Host31＋Scene84＝115条件。Host40byte／8192byte PCMを含むJSONとcrossfade122byteは3形式全byte一致、Scene数値最大絶対差0。途中復元／再反転・第三段階待ち／再利用reset・同時刻再描画・後退clock拒否・definition／checksum不正・late失敗保持・9秒durationのfloat反例を含む。
- 両Windows各180Present、cameraはCore52／Native45・移動各16frame。近中遠、右mouseのInputActionMap入力とW移動、固定位置の0／25／50／75／100%、途中保存／復元・不正候補保持と反転を確認。通常画像転送0、renderer245/245・presenter23/23・handle9/9を各形式で回収した。共通内側11692pixelで実Depthのmask選択不一致0／Object IDの穴0。境界40往復のtopology切替0。
- PNG25組中24組が両形式間で同byte。従来名gpu-rejectedは復路cameraの補間途中で、1650pixel・最大10階調差を保持した。camera uniform差は最大4.99999999803435E-06、両方sphere-low。LODの5段階と保存／復元／拒否／反転の比較画像は両形式間で一致する。各形式内で5段階は全て異なる画像、50%の復元／拒否／反転画像は完全一致し、逆遷移完了は元の高詳細画像へ一致した。
- 実Chrome headlessは42条件＋Scene84条件。Intel gen-12lp／fallback false、実1207×579。近遠／3段階、DOM PointerEventの右mouse回転とKeyboardEventの後退36frameで実境界を越え、中間weightを経てsphere-mediumへ移った。固定cameraの5段階実画素、途中保存／復元・反転／不正値保持、owner／generation保持、4Object ID、Web Audio非zero PCMを確認した。GPU資源0／AudioContext closedで終了した。物理deviceの追加確認は、node_replが0x800705AA、cua_replがtrusted Node process終了で起動できず未実施。GUI toolの制約はgui-tool-status.jsonへ保存した。
- 短い代表計測をperformance.jsonへ保存。Windowsは1080p、warmup10後の混合視点で、記録したGeometry／Lighting／Post GPU時間中央値Core2.235808／Native1.758688ms。明示plane診断3回を含む。Chromeはwarmup4＋12標本、記録stage合計中央値9.371648ms・p95 12.058624ms。独立directional producerには個別spanがなく、全GPU frame時間ではない。scope／adapterが異なるため速度順位や全frame60FPSの認証には使わない。
- 不採用SDK、旧consumerのSDK／製品、3つのexport中間物、Cook work、試験profile、Tempの計10042525093byte論理（workspace3200363957＋Temp6842161136）を削除した。最終SDKとSource-free S/G/B、失敗WGSL／source／manifest、ログ／binlog、PNG／JSONは保持する。共有cacheと他taskの成果物は変更しない。

## 追加の入力確認

2026-10-23。GUI helperは今回も起動できなかったため、既存EngineSdk-v3のSource-free WASM製品に対し、Chrome DevToolsのInput経路からブラウザーが`isTrusted`として扱う入力を送って8条件を追加確認した。DOMの`dispatchEvent`は使わず、画面のボタン・右ドラッグ・W／Sキーを操作し、公開HUD／動作記録と実画面を観測した。エンジン・ゲーム・SDKの変更はなく、manifest SHA256も上記から不変。

Intel gen-12lp／fallback falseで、近景／遠景、右ドラッグによるyaw変更とW移動、後退によるLOD境界越えを確認した。実カメラのZが15から16.986393へ移った記録に、sphere-medium／Weight0.375の中間状態がある。「LOD遷移をゆっくり確認」ボタンも操作し、0／25／50／75／100%の5枚が異なる実画素を持つこと、その後通常描画へ復帰することを確認した。「終了・解放」でGPU資源0／AudioContext closed。これはブラウザーのtrusted入力確認であり、物理deviceによる確認ではない。

証拠は`trusted-input/report.json`と9PNG、実行条件は`trusted-input/run.json`。再実行は`eng/verify-lod-crossfade-input.ps1 -OutputDirectory <新しいartifacts内directory>`。試験専用Chrome／serverだけを終了し、profile 65,562,819byte論理を整理した。試遊用8807は継続する。現行の公開範囲では未完の実装・検証項目はない。

## 範囲と試遊

影は支配的なMesh一つだけをcasterにし、50%の同値は粗い段階に固定する。影の輪郭自体は半分の地点で切り替わり、影のcrossfadeは今回の対象外。遷移中の細かいdither模様と、新旧輪郭の違いは見え得る。geomorph、自動簡略化、streaming、全game checkpointは残務。G7全体・49カテゴリ、写実品質／全frame60FPSの受入を意味しない。

起動は`eng/play-lod-crossfade.ps1`。右ドラッグ＋WASD／QEで自由に視点を移動する。「LOD遷移をゆっくり確認」で固定cameraの0／25／50／75／100%を比較できる。`-Runtime CoreCLR`／`NativeAOT`でも実行できる。
