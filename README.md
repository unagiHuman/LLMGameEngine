# LLMGameEngine

人と LLM（AI）が、同じコードと同じ道具でゲームを作るための C# 製 3D ゲームエンジンです。

ゲームは、ブラウザーと同じ書き方の **three.js（JavaScript）**か、**C#** で書きます。
three.js のゲームも、ブラウザーを使わずに Vulkan で描画し、Windows のアプリとして動かせます。

> [!NOTE]
> 開発中のエンジンです。公開の API は変わることがあり、性能や画質が目標に届いていない機能もあります。
> すぐに使えるビルド済みの SDK は、まだ配布していません。今は[ソースからのビルド](#始め方)が必要です。

## 特徴

- **three.js がそのまま動く**：three.js r174 を改造せずに実行し、WebGL2 の命令をエンジンの Vulkan 描画につなぎます。[違いの一覧](eng/binary-sdk/docs/threejs-differences.md)
- **保存するとすぐ反映**：開発中は、ファイルを保存すると窓を開いたままページを読み直します。書き間違えたときは前の画面を保ち、ファイル名と行番号を表示します。
- **LLM が自分で確かめられる**：画面の撮影、自己検査、原因の診断をコマンドで行えます。
- **描画を C# から組み立てられる**：材質、光、シェーダー、描画の順番を、エンジンの中を書き換えずに作れます。
- **再現できる物理演算**：固定小数点の計算で、同じ入力から同じ結果を出し、途中の状態を保存して再開できます。
- **配布できる形に書き出せる**：NativeAOT でコンパイルし、.NET を入れていない PC でも動く製品を作れます。

## 対応している環境

| 環境 | 状態 |
| --- | --- |
| Windows x64 | 開発の中心。描画、開発用の道具、製品の書き出しに対応 |
| macOS（Apple Silicon） | three.js のゲームを窓で実行できる。配布用の道具は未整備 |
| ブラウザー（WebGPU／WebAssembly） | 一部の雛形だけ対応。実験段階 |
| iPhone | 開発中。実機（iPhone 16 Pro Max）で three.js のゲームが動くことを確認。コードは `engine` ブランチの `eng/ios/` など |

## 始め方

### 必要な物

- Windows x64 と、Vulkan に対応した GPU
- [PowerShell 7](https://learn.microsoft.com/powershell/) 以降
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
> JavaScript の実行に使う `libnode` は、リポジトリに入っていません。
> `ENGINE_LIBNODE_FEED` と出て止まったら、[libnode の作り方](eng/libnode/README.md)に沿って先に用意してください。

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
- [目的から探す作例集](eng/binary-sdk/docs/examples-by-purpose.md)
- [製品の配布](eng/binary-sdk/docs/distribution.md)
- [ビルド操作の詳細](spec/build-workflow-v1.md)

**エンジンを開発する人へ**

- [開発のルール（AGENTS.md）](AGENTS.md)と[ブランチの運用](spec/git-branch-workflow-v1.md)
- [計画の索引](plans/README.md)と[長期計画](plans/CSharp_LLM_First_Engine_LongTerm_Plan_2026-09-30.md)
- [描画の公開 API](spec/render-composition-v1.md)
- [以前の README（2026-12-22 までの作業記録）](plans/history/readme-until-2026-12-22.md)

変更したら、エンジン全体の検査を実行します。

```powershell
pwsh -File eng/verify.ps1 -Gpu
```

## ライセンス

エンジンのコードは [MIT License](LICENSE) です。
同梱している外部のソフトウェア、モデル、フォントには、それぞれのライセンスが適用されます。
各フォルダーのライセンス文書と [`third_party/`](third_party) を確認してください。
