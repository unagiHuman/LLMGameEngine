# River Spear：魚の生活と水面の改善（2026-10-18）

対象はPR #8の9e3ee92から分岐した`codex/river-fish-life`。PR #7／#8は自動マージしない。元checkoutの未コミット変更を触らず、専用worktreeで制作した。[契約](../spec/river-fish-life-v1.md)。

## 実装

`At(tick)`の周期往復を廃止。`RiverHabitat`の流れ・餌・実刺激と、`RiverFishState`の空腹／疲労／警戒から定位・採餌・帰還・警戒・逃走を決める。連続旋回・相対遊泳の尾・向き付きカプセルとschema2の完全状態Saveを追加した。AIはクリックを参照しない。初期Sceneは一匹に絞り、個体差つき複数匹も同じSessionで確認した。

水色の床とglintだけの表現を、背景色とDepthを使う共通の光学合成へ変更した。Fresnel反射、色別の光路吸収、弱い水面屈折、実入水からの波紋、Mip付き砂利を実装した。魚の位置を透明度で無作為に消さない。作品固有のAI・水面・配置はSample側にあり、ホストに魚専用の操作や意味を追加していない。共通基盤の追加は宣言済みPassへのフレーム数値更新である。

## 検証済みの範囲

証拠はこのworktreeの`artifacts/fish-life-20261018/`。

- `cpu-final.json`：32条件passed。餌なし／空腹／疲労の反事実、反応遅延・局所性・岩の遮蔽、実空振り後の行動変化、回復、ポインター非依存、向き付き相対Sweep、完全Save、30/60/144Hz表示回数での同結果。
- `gpu-final/spear-gpu-report.json`：RTX 4070 Laptop GPUで8条件passed。実Win32 mouse message、短いクリック、停止中破棄、押しっぱなし抑制、記録入力の獲得、近遠・水面あり／なし、無効フレーム値拒否後の画素保持。通常290Presentの画像読み戻し／Consumer画像転送0、全所有資源回収。
- `gpu-final/life/`：1920×1080、tick0～1040を8Tickごとに131 PNG。64/136で採餌後の帰還・定位、400の実空振り後に432でFlee、1040までに警戒0・新しい場所へ復帰。5Tick条件の水面あり／なし×近景／全景20画像、通常近遠Capture、24PresentのCamera移動。`receipt.json`に実DLL／package hash、GPU、時間・History条件と状態を記録。通常Captureの`look`は共通ホストの選択トークンで、Riverの実照明は`scene.json`のCameraが正本。`river-life.gif`はこの実PNGから作った8fpsの縮小観察用であり、実時間FPSや自然な時間品質の認証ではない。
- `web-release/nativeaot-wasm.json`：実NativeAOT-LLVM WASMとCoreCLRの43Tick獲得テープが状態・Save一致。さらに1040Tickの採餌→空振り→逃走→復帰の7地点でも完全状態・Save一致。初期89instance／3page、既存32instance/page・最大4pageを維持。
- 実Chrome／WebGPU：`browser-report.json`で14条件passed。WGSL・GPU error0、通常画像読み戻し0、クリア・同状態Save、見た目切り替えのロジック不変、自己検証後の通常Save保持を確認。
- Node：`verify-code-game-host.mjs` 13条件、`verify-color-frame.mjs` 12条件passed。
- `windows-player/publish-receipt.json`：CoreCLR self-contained、205file、通常プレイにSource／compiler不要。`player-data/verification/.../player-report.json`：配布フォルダから8条件passed、Cook0・通常45frame画像転送0・全回収。別PC／別GPUでの試遊を認証したものではない。

## 画質の判断と残務

**水の実写相当の画質は制作中・未受理。** 実画像の確認でglint・水中の色差・屈折と、魚を部分的に見失う切れ目は確認した。一方、反射のまとまりと波の方向性がまだ強く、岸・石は単純なGeometryで、自然な川の接触・材質には不足がある。環境反射は手続き的な空／樹冠で、実Sceneの鏡像ではない。完全屈折、流体・多層水面・濁り・体積泡は実装していない。

[実際の浅い川の写真](https://www.destinationwest.org/home-page/mccully-forks-campground-wallowa-whitman-national-forest)を画素で参照した。石の細かな輪郭、明暗の入り混じり、水面の不規則な細部が現状より豊かである。写真のCamera／照明／水深は不明で、同条件の数値比較とはしない。描画方式の参照は[NVIDIAの反射・屈折解説](https://developer.nvidia.com/gpugems/gpugems2/part-ii-shading-lighting-and-shadows/chapter-19-generic-refraction-simulation)。

不採用の試作はartifactsに保持した。v1の不透明disk、v2の複数premultipliedによる既存契約拒否、v3の半透明帯、v4のsubstrate coat／格子模様、v7の規則的な白い網、v8のnoise格子は品質の完成例にしない。最終は共通Color合成と連続した複数波の法線である。

初見の人と原則を知る人の比較試遊は未実施。「理由を持つ行動の実装」と「人が学んで獲れる遊び」は分ける。GPU速度・安定60FPSも今回認証しない。

## レビュー用の固定証拠

[実近景](../docs/evidence/river-fish-life-20261018/near.png)／[実全景](../docs/evidence/river-fish-life-20261018/overview.png)／[条件と検証結果](../docs/evidence/river-fish-life-20261018/evidence.json)を同梱した。

本人限定の既存試遊Siteは https://llm-game-lab-lantern-clockwork.red-kiwi-9143.chatgpt.site/river-spear/index.html 。Site source `95015461e390703f2e38275fabf72640bf256587` を公開成功、ゲームのWeb source hashは `46d4f0837439499bf7209b646c00356a09619a31f5c542e4a1f3cba4da07785f`。他の2作品と公開範囲は維持した。

PRは[ #9（draft）](https://github.com/unagiHuman/LLMGameEngine/pull/9)。公開HTTPSページでもRiver Spear・新しい操作説明・近景描画を確認した。Webの明示終了後はownedResources0／logicalGpuBytes0／errors0。元checkoutのHEAD／index hash／全611状態行は開始前と一致した。
