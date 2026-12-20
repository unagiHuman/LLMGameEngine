# モルモットの大移動（guinea-herd）

3万匹から始まるモルモットの大群を操り、草や羊や牛を平らげて増やし、橋になって大河を渡り、球になって峡谷を飛び越えるアクションゲーム。設計は `GAME.md`、カメラの決まりは `CAMERA.md`。群れの計算は C#（`*.cs`、64 Hz、スレッド数によらず同じ結果）、絵は TypeScript と three.js（`src/`）。

## Windows で動かす

公開済みのエンジン SDK と PowerShell 7 を使う。このリポジトリの中ではなく、別のフォルダにプロジェクトを作る。

```powershell
pwsh games/guinea-herd/setup-windows.ps1 -OutputDirectory C:\games\guinea-herd
```

最後に、ビルドと起動のコマンドが表示される。SDK の場所が違うときは `-Sdk <フォルダ>` を付ける。
必要な SDK は engine の `e059ae72`（2026-12-20、SoftStep の sensor と kinematic）以降。

| 起動の引数 | 内容 |
|---|---|
| `--scene run` | **ゲーム本編**。WASD 移動、E 長押し 橋、Space 長押し 球、右ドラッグ 回転、ホイール 距離、Esc 停止、M 音楽、N 全音、R 最初から |
| `--scene run --auto play` | 本編を題名から結果まで自動で通す |
| `--scene run --record a.bin`／`--replay a.bin` | 遊んだ入力を記録／再生 |
| （なし） | 操作できる原っぱ（最初の試作） |
| `--scene valley` | 草の谷に塊が押し寄せる 10 秒 |
| `--scene wall` | 塊が石垣を突き破る 10 秒 |
| `--demo` | 原っぱの自動再生 |
| `--size 1280x720` | 窓の大きさ |
| `--capture a.png --frames 440` | 指定した刻みの絵を保存して終わる |
| `--stats a.json --seconds 22` | 速度を測って終わる |
| `--herd-test a.json --resume` | 窓を出さずに計算を検査する（`--scene` と併用可） |

`src/*.ts` は変換せずそのまま動く。

## Mac で動かす

`mac/` の中身をこのフォルダの直下に写し、`artifacts/mac/games/guinea-herd/` に置いて `./build.sh`、`./run.sh`。`Directory.Build.targets` がローカルの SDK を指す。

## 状態（2026-12-20）

- Mac（Apple Silicon）、SDK `3cff244`（engine の `f476b449` ＋ 凸多面体の修正）で確認済み。このゲームの石は箱の当たり判定だけなので、その修正には頼らない。
- 1920×1080 の p95（Mac）：本編の通し 17.5 ms、10 万匹 17.0〜17.5 ms。`valley` 約 17.1 ms、`wall` 約 17.0 ms（前の測定）。
- 音はコードで合成し、外部の素材は使わない。キーとマウスの実操作は Mac でも未確認（自動の台本と記録の再生で確認）。
- **Windows では未確認。** engine の `f476b449`（SoftStep S6）より前の SDK では、`wall` の石の崩れ方が Mac の記録と変わる。
