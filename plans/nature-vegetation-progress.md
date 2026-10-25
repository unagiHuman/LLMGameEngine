# N2 植生・風・cutout影の初回接続

2026-10-24。**限定実装と主要経路の確認済み。N2全体・写実的な森林品質の完了とは区別する。**

N1の地形と接地歩行へ、再現可能な配置、共有prototype、根元固定の風、葉の穴を反映する影を接続した。制作契約は[植生v1](../spec/nature-vegetation-v1.md)、全体は[自然環境ロードマップ](nature-world-expression-roadmap.md)。

## 実装

- 公開`VegetationPlacement.Scatter`：整数seed／格子jitter、勾配、支持高さ、作者の除外callback。IDは除外前の格子ordinalを維持する。
- `VegetationMeshBuilder.Cards/Trunk`：共有Meshの試作針葉樹と草。今回の固定Sceneは樹木63本＋幹63個、草227株、地形16patch、37Mesh／369instance。Web公開側を既存4096上限へ揃え、初期capacityは512。
- `WindTransform`：64Hzの共通Host tickで全体のaffine shearを計算。根元は同じheightfieldへ固定し、色・法線・casterへ同一のinstance matrixを渡す。枝階層の風や変形Motion consumerは今回含めない。
- UVのbinary coverageを使うpine／grass Surface。両面rasterと弱い色付きEmissionによる試作材質。物理的な薄葉透過ではない。
- `MaskedShadowEntryPoint`による明示caster。Nativeの追加fragmentと保存閉包、Webの共通G-buffer Surface評価／discardを接続。旧masked材質のCookは変更せず、旧caster拒否を保持する。
- pineは100mで5→2平面、grassは28mで3→1平面。草は58m外で固定ID rankの1/4を85mまで残す。離散切替でありcrossfadeではない。色と影は同じ選択を使う。
- 中央の植生域へ固定2048²のSun Shadowを投影。Native診断は新しい矩形読出しで1024²ずつ取得し、**1回4MiB上限を維持**する。

道から3.6mの除外、600permille以下の勾配、整数根元高さ、風の根元不変、Sceneの実matrix変化を共通C#で確認した。植生の新しい障害物Controllerは作っていない。

## SDKと3形式

通常の`eng/engine.ps1 sdk build`で33profile／1145payload／参照2361fileを生成。`new-nature-vegetation-game.ps1`を同梱した。SDK pinは`a612946bc709f5ae95e70a3ad364990a2a3d3ff347fdb9b8e2b8817270b30482`。

[Source-free記録](../artifacts/instant-game-nature-vegetation-20261024/consumer-v2/report.json)の実行用pathは同dirの`runtime-report.json`で束縛する。`S`にSource／srcなし、gameのengineRoot空、ProjectReference 0、game C# 9、engine DLL参照7。Runtime別の3つの空package／CLI cacheと、空EM_CACHEから生成・Buildした。

CoreCLR／NativeAOT／実LLVM WASMは各Host31＋Scene45＝76条件passed。Host保存・PCMを含む結果は3形式同byte。WASMのCPU集計最大絶対差0。旧template・SSGI・N1 presetの436payloadは同byteを保持した。

両Windows各180Present。近遠、右look、Wでの地形patch越え、支持高さ変化、失敗候補後のColor／Depth／ID保持を確認。renderer各366/366、presenter各23/23、NT handle各9/9。通常画像転送0。[8組のPNG](../artifacts/instant-game-nature-vegetation-20261024/native-png-comparison.json)もCoreCLR／NativeAOTで同byte。

影の独立比較は同じ1個のpineをcutout／不透明で描いたもの。両Windowsとも抜け2043texel、残る葉838texel、tick変更による影深度差1029texel。65×33の矩形が4tile結合と完全一致し、full-map予算拒否／不正ROI拒否も確認した。

実Chromeは[16＋Scene45条件](../artifacts/instant-game-nature-vegetation-20261024/accepted-browser-final/driver/report.json)。実WASMの近遠、風による色・影変化、cutout／不透明の影比較、失敗保持、終了GPU0／audio closedを確認。動くHost時刻での影比較は抜け1957／葉810／変化890texel。Nativeの固定tick比較とは条件を混同しない。

[追加のtrusted入力12条件](../artifacts/instant-game-nature-vegetation-20261024/trusted-input/report.json)で、近遠、右drag、W/Sのpatch往復、自由視点の上下、接地時の上下抑制、保存復元、Pause、音声開始と終了を確認。Chrome CDP Inputのbrowser生成`isTrusted`経路であり、OS物理device試験とは区別する。

## 短いGPU計測

固定の近／遠frame、warmup4＋12sample。GPU clockや既存の背景appは変更していない。

| Runtime | GPU／描画extent | 近景中央値 | 遠景中央値 |
|---|---|---:|---:|
| CoreCLR | RTX 4070 Laptop／1920×1080 | 3.878 ms | 3.208 ms |
| NativeAOT | 同上 | 3.301 ms | 2.862 ms |
| Chrome WASM | Intel gen-12lp／1088×520、fallback false | 15.598 ms | 9.110 ms |

GPU producer stage／Web timestamp区間の集計。CPU更新、queue待機、compositor等を含む全frame時間や60FPS認証ではない。GPUとextentが異なる値をRuntimeの速度差として比較しない。[集計原本](../artifacts/instant-game-nature-vegetation-20261024/completion.json)にp95、CPU wall、資源量を保存した。

Webは256MiB transaction上限内で1207×579から1088×520へ調整し、記録上のpeak logical GPU bytesは151469768。Shaderは各Runtime36 SPV、最大34016byteで既存1MiB以内。64MiB数値buffer枠、4MiBのpaged Sceneと1MiB単一ABI文字列の上限も保持した。

## 修正・保存・整理

Nativeの追加shadow fragmentをowned packageへ読み戻す閉包、WebのMaterial完了後のShadow初期化、Native診断の対象mapと読出し予算を修正した。草のcoverageは小さな針葉樹に見える形から細い葉へ変更。trusted LOD fixtureは地形IDだけを数えるようにした。

SDK生成中の入力更新による拒否、途中CookとNative／Web診断の失敗原本は専用artifactに保持。必要な元fixtureは`failed-fixtures/`へ保存した。SDK生成時点の参照Sourceは`accepted-source-audit/`に保持し、完了後の進捗文書更新とは区別する。専用中間物3142012509byte、leased Temp3452174600byte、計6594187109byte（論理サイズ）を整理。対象と集計は`cleanup.json`／`cleanup-total.json`に記録した。

## 起動と残務

`pwsh -NoProfile -File eng/play-nature-vegetation.ps1`でWASMを8845へ配信する。`-Runtime CoreCLR`／`NativeAOT`も指定可能。画面click後、右dragでlook、WASDで接地歩行。遠景の自由移動はQ/Eも使用。一時停止で風も停止する。

次は**N2の形状・材質と時間品質**。実用的な樹木／草asset、coverageのMip／ちらつき対策、密度／LOD crossfadeとimpostor、風のMotion／Temporal consumer、枝ごとの風、batch最適化と一般biome／override編集を継続する。現状の交差card・草の直線的な形、規則性、LOD／密度の跳ね、地形外周の見え方は品質課題。N3環境光・天候・水、N4広域化以後、49カテゴリと写実品質／全frame60FPSは未完了。
