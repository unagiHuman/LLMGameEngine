# LLMGameEngine

人と LLM（AI）が、同じコードと同じ道具でゲームを作るための C# 製 3D ゲームエンジンです。

ゲームは、ブラウザーと同じ書き方の **three.js（JavaScript）**か、**C#** で書きます。
three.js のゲームは、ブラウザーなしで動く Windows と Mac のアプリになります。同じゲームをブラウザー向けに書き出したり、iPhone のアプリにまとめたりもできます。

> [!NOTE]
> 開発中のエンジンです。公開の API は変わることがあり、性能や画質が目標に届いていない機能もあります。
> [Releases](https://github.com/unagiHuman/LLMGameEngine/releases) に自分の環境の「Engine SDK」があれば、ZIP から始められます（[Windows](#windows-の配布-zip-から始める場合)、[Mac と iPhone](#mac-の配布-zip-から始める場合)）。Windows 用がまだなければ、[ソースから作る手順](#ソースから作る場合)を使ってください。

## 特徴

- **three.js がそのまま動く**：three.js r174 を改造せずに実行し、WebGL2 の命令をエンジンの Vulkan 描画につなぎます。HTML と CSS の画面、音、npm の部品も使えます。[違いの一覧](eng/binary-sdk/docs/threejs-differences.md)
- **ゲームの部品がそろっている**：敵の道探し、布、壊れる物、セーブ、通信などを、`import` するだけで使えます。[部品の一覧](#ゲームの部品)
- **保存するとすぐ反映**：開発中は、ファイルを保存すると窓を開いたままページを読み直します。書き間違えたときは前の画面を保ち、ファイル名と行番号を表示します。
- **LLM が自分で確かめられる**：画面の撮影、自己検査、原因の診断をコマンドで行えます。
- **描画を C# から組み立てられる**：材質、光、シェーダー、描画の順番を、エンジンの中を書き換えずに作れます。
- **再現できる物理演算**：同じ入力から同じ結果を出し、途中の状態を保存して再開できます。
- **配布できる形に書き出せる**：NativeAOT でコンパイルし、.NET を入れていない PC でも動く製品を作れます。

## 対応している環境

| 環境 | できること | まだの物 |
| --- | --- | --- |
| Windows x64 | 開発の中心。描画、開発用の道具、製品の書き出し | |
| ブラウザー | three.js のゲームを、静的なファイルとして書き出す | C# の処理と `cannon-es` 互換の物理は動かない |
| macOS 15（Apple Silicon） | 配布 ZIP だけで three.js のゲームを作り、窓で動かし、手元用の `.app` と自分の iPhone 用のアプリにする。M3 の Mac で確認 | Developer ID の署名と公証、npm の部品、C# のゲーム（ソースからは可）、HTML の文字入力、動画、ゲームパッド |
| iPhone | 配布 ZIP で three.js のゲームを自分の iPhone に入れる。ソースからは C# のゲームと TestFlight への送信もできる。iPhone 16 Pro Max で確認 | HTML の文字入力、動画、ゲームパッド。配布 ZIP では物理の追加部品と npm の部品。ほかの機種は未確認 |
| Quest 3、Android | 試験中。ソースに入っているが、実機で確かめた記録はまだない | |

C# の場面をブラウザーの WebGPU で動かす雛形もありますが、実験段階です。

## 始め方

### Windows の配布 ZIP から始める場合

Windows x64 では **`engine-sdk-<id>-windows-x64.zip` だけ**を先に取得し、フォルダーごと展開して `install.bat` を開きます。中の ZIP はそのままにします。描画には Vulkan 1.3 対応 GPU、初回の準備と JS ビルドにはインターネット接続が必要です。導入後は新しいターミナルで実行します。

```powershell
engine new js-three MyGame C:\games\MyGame
cd C:\games\MyGame
engine build
engine dev
```

JS の Web 出力もコアで使えます。追加機能は `addons`、C# は `csharp`、C# の Web 用ひな型はさらに `csharp-web`、Windows の NativeAOT 製品は `windows-native` を使います。`engine modules list` で不足分を確認し、同じ版の ZIP を展開せずに `install.bat` の横に置きます。例えば Windows 製品は Visual Studio C++ ツールも用意し、ゲームのフォルダーで `engine modules add windows-native`、`engine release` の順に実行します。[追加部品と導入手順](eng/binary-sdk/docs/distribution.md)

### Mac の配布 ZIP から始める場合

Apple Silicon の Mac では **`engine-sdk-<id>-macos-arm64.zip`** を取得して展開し、ターミナルでそのフォルダーに移動して実行します。管理者の権限は使いません。足りない .NET SDK 10.0.403（約 231 MB）、PowerShell（約 71 MB）、shaderc（約 21 MB）は自動で取得します。

```sh
/bin/sh ./install.sh
```

最後に表示される `export PATH=…` の行を実行してから、ゲームを作ります。窓を開いたまま `src/` のファイルを保存すると、画面に反映されます。

```sh
engine doctor
engine new js-three Lake
cd Lake
engine dev
```

追加の ZIP は同じ版をダウンロードし、展開せずに、導入に使ったフォルダーかその親に置きます。コマンドはゲームのフォルダーで実行します。

| 作りたい物 | 追加する ZIP | コマンド | ほかに要る物 |
| --- | --- | --- | --- |
| 海などの追加部品 | `addons-<id>-macos-arm64.zip` | `engine add ocean` | |
| 手元の Mac 用の `.app` | `macos-arm64-<id>.zip` | `engine add macos-arm64` → `engine release` | Xcode Command Line Tools |
| 自分の iPhone 用のアプリ | `ios-arm64-<id>.zip` | `engine add ios-arm64` → `engine release -Target ios-arm64 -Run` | Xcode、開発用の署名、iOS 16 以上の iPhone |

`-Run` を付けた時だけ iPhone に入ります。署名の用意と設定は、ゲームの中の `README.md` の「iPhone app」にあります（[同じ内容](eng/mac/core/README.md#iphone-app)）。

### ソースから作る場合

Windows での手順です。

- Windows x64 と、Vulkan に対応した GPU
- [PowerShell 7](https://learn.microsoft.com/powershell/) 以降
- SDK をソースから作るときは Node.js 22 以降（[所属と依存の検査](eng/modules/README.md)）
- Visual Studio の C++ x64 ツール（NativeAOT の製品を作る場合）
- インターネット接続（最初の準備で、.NET SDK 10.0.403 やシェーダーコンパイラーなどを取得します）

### 1. SDK を作る

```powershell
git clone https://github.com/unagiHuman/LLMGameEngine.git
cd LLMGameEngine
pwsh -File eng/engine.ps1 sdk setup    # 最初の1回だけ
pwsh -File eng/engine.ps1 sdk build    # 最後の行に SDK の場所が出ます
```

> [!IMPORTANT]
> JavaScript の実行に使う `libnode` は、リポジトリに入っていません。`sdk setup` が GitHub から自動で取ります。
> `ENGINE_LIBNODE_FEED` と出て止まったら、[libnode の用意](eng/libnode/README.md)を見てください。

### 2. ゲームを作って動かす

`<SDK>` は、上で表示された場所に置き換えてください。ゲームは `C:\games` のような短いパスに置きます。

```powershell
$sdk = "<SDK>"
$game = "C:\games\my-game"
& "$sdk/new-game.ps1" -Template js-three -Name MyGame -OutputDirectory $game
& "$sdk/dev-game.ps1" start -Project $game                       # 窓が開き、保存すると反映される
& "$sdk/dev-game.ps1" iterate -Capture shot.png -Project $game   # 画面を画像に保存する
& "$sdk/check-game.ps1" -Project $game -Gpu                      # 自己検査をする
& "$sdk/build-game.ps1" -Project $game -Runtime NativeAOT        # 製品を作る
```

ゲームの中身は `src/index.html` と `src/index.js` です。

```js
import * as THREE from 'three';
```

続きは [Quickstart（英語）](eng/binary-sdk/QUICKSTART.md)へ。

### 雛形の選び方

| 雛形 | 向いている用途 |
| --- | --- |
| `js-three` | three.js と JavaScript で作る。最初はこれがおすすめ |
| `js-ecs` | ゲームの状態を C# で管理し、three.js で描く |
| `js-ecs-fast` | 数万個の物を C# で動かし、three.js で描く |
| `game-three` | three.js に近い書き方を、C# で使う |

### ブラウザーや iPhone に出す

- **ブラウザー**：`publish-js-web.ps1` が、サーバーにそのまま置けるフォルダーを作ります。[使い方（英語）](eng/binary-sdk/docs/js-backend.md#browser-build)
- **iPhone**：Mac と Xcode が必要です。自分の iPhone で動かすだけなら、[Mac の配布 ZIP](#mac-の配布-zip-から始める場合) が簡単です。C# のゲームや TestFlight には、ソースからの[移植の手順](.agents/skills/llmgameengine-ios-port/SKILL.md)と [TestFlight へ送る手順](.agents/skills/llmgameengine-testflight/SKILL.md)があります。

```powershell
& "$sdk/publish-js-web.ps1" -Project $game -OutputDirectory C:\games\my-game-web
```

## ゲームの部品

`js-three` のゲームで使える、エンジン付属の部品です。分割版では必要な部品をゲームごとに選びます。例えば海は `addons` の ZIP を用意して `engine modules add ocean` を実行します。使い方は[three.js のゲームの作り方（英語）](eng/binary-sdk/docs/js-backend.md)にあります。

| 作りたい物 | 部品 |
| --- | --- |
| 広い世界、たくさんの物 | `World`（近くの区画だけ読み込む）、`InstancedLod`（遠くの物を軽く描く）、`Occlusion`（隠れた物を描かない） |
| 敵や群衆 | `NavMesh`・`Crowd`（道探し）、`Brains`（見て聞いて動く、集団行動） |
| 体や物の動き | `Ragdoll`（倒れる体）、`Cloth`・`Sway`・`Rope`（布、髪、綱）、`Breakable`（壊れる物） |
| 物理と乗り物 | `cannon-es` と同じ書き方の物理（ブラウザーでは動かない。iPhone 用の標準の手順には入っていない） |
| 効果と演出 | `Particles`、`Film`（炎、煙、爆発）、`Trail`・`Impacts`・`Shake`（軌跡、着弾、揺れ）、`Cutscene` |
| セーブ、言語、通信 | `Save`、`Language`、`Room`（みんなで遊ぶ部屋） |
| 重い計算と描画 | TypeScript から作る GPU 計算、小さく描いて拡大する FSR 1 と FSR 2（FSR 2 は Windows のみ） |

動く見本は [`eng/binary-sdk/examples/`](eng/binary-sdk/examples) にあります。キャラクターの移動は [`js-character`](eng/binary-sdk/examples/js-character)、通信は [`js-online`](eng/binary-sdk/examples/js-online) が入口です。

## フォルダーの案内

| フォルダー | 中身 |
| --- | --- |
| [`src/`](src) | エンジン本体と、動作確認用のゲーム |
| [`eng/`](eng) | ビルド、SDK の作成、検査に使うスクリプト |
| [`assets/`](assets) | ゲームの雛形、シェーダー、見本の素材 |
| [`examples/`](examples) | 機能ごとの小さな作例 |
| [`tests/`](tests) | 検査用のコードとデータ |
| [`tools/`](tools) | TypeScript を C# に変換する道具など |
| [`spec/`](spec) | 仕様と、守る約束 |
| [`adr/`](adr) | 技術を選んだ理由の記録 |
| [`plans/`](plans) | 計画と、日々の作業記録 |
| [`artifacts/`](artifacts) | 計測や検査の結果 |
| [`prototypes/`](prototypes)、[`experiments/`](experiments)、[`eval/`](eval) | 試作、実験、LLM によるゲーム制作の評価 |
| [`third_party/`](third_party) | 外部のソフトウェアと、そのライセンス |

## もっと詳しく

**ゲームを作る人へ**

- [three.js のゲームの作り方](eng/binary-sdk/docs/js-backend.md)
- [TypeScript のゲームを C# に変換する道具（ts2cs）](tools/ts2cs/README.md)
- [AI に長時間ゲームを作らせる道具（longrun、試験中）](tools/longrun/README.md)
- [目的から探す作例集](eng/binary-sdk/docs/examples-by-purpose.md)
- [製品の配布](eng/binary-sdk/docs/distribution.md)
- [ビルド操作の詳細](spec/build-workflow-v1.md)

**エンジンを開発する人へ**

- [開発のルール（AGENTS.md）](AGENTS.md)と[ブランチの運用](spec/git-branch-workflow-v1.md)
- [計画の索引](plans/README.md)と[長期計画](plans/CSharp_LLM_First_Engine_LongTerm_Plan_2026-09-30.md)
- [描画の公開 API](spec/render-composition-v1.md)
- [three.js 対応の計画と記録](plans/js-backend-roadmap.md)、[iPhone 対応の記録](plans/engine-ios-port-progress.md)、[Mac から iPhone 用に作る部品の記録](plans/engine-ios-module-progress.md)
- [以前の README（2026-12-22 までの作業記録）](plans/history/readme-until-2026-12-22.md)

変更したら、エンジン全体の検査を実行します。

```powershell
pwsh -File eng/verify.ps1 -Gpu
```

## ライセンス

エンジンのコードは [MIT License](LICENSE) です。
同梱している外部のソフトウェア、モデル、フォントには、それぞれのライセンスが適用されます。
各フォルダーのライセンス文書と [`third_party/`](third_party) を確認してください。
