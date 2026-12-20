# モルモットの大移動（guinea-herd）

10万匹のモルモットが押し寄せるゲームの試作。群れの計算は C#（`*.cs`、64 Hz、スレッド数によらず同じ結果）、絵は TypeScript と three.js（`src/`）。

## Windows で動かす

公開済みのエンジン SDK と PowerShell 7 を使う。このリポジトリの中ではなく、別のフォルダにプロジェクトを作る。

```powershell
pwsh games/guinea-herd/setup-windows.ps1 -OutputDirectory C:\games\guinea-herd
```

最後に、ビルドと起動のコマンドが表示される。SDK の場所が違うときは `-Sdk <フォルダ>` を付ける。
必要な SDK は engine の `e059ae72`（2026-12-20、SoftStep の sensor と kinematic）以降。

| 起動の引数 | 内容 |
|---|---|
| （なし） | 操作できる原っぱ。WASD 移動、Space 集まる／解散、右ドラッグ 回転 |
| `--scene valley` | 草の谷に塊が押し寄せる 10 秒 |
| `--scene wall` | 塊が石垣を突き破る 10 秒（制作中） |
| `--demo` | 原っぱの自動再生 |
| `--size 1280x720` | 窓の大きさ |
| `--capture a.png --frames 440` | 指定した刻みの絵を保存して終わる |
| `--stats a.json --seconds 22` | 速度を測って終わる |
| `--herd-test a.json --resume` | 窓を出さずに計算を検査する（`--scene` と併用可） |

`src/*.ts` は変換せずそのまま動く。

## Mac で動かす

`mac/` の中身をこのフォルダの直下に写し、`artifacts/mac/games/guinea-herd/` に置いて `./build.sh`、`./run.sh`。`Directory.Build.targets` がローカルの SDK を指す。

## 状態（2026-12-20）

- Mac（Apple Silicon）、SDK `e059ae7` で確認済み。`valley` は 1920×1080 で p95 約 17.1〜17.7 ms。
- **Windows では未確認。**
- `wall` は見た目と速度の作り直し中（石がレンガに見える、p95 が 17〜31 ms でばらつく）。
- engine の `f476b449`（SoftStep S6）以降は物理の計算順が変わったため、`wall` の石の崩れ方と hash は Mac の記録と変わる。
