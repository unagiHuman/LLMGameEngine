# ネイティブプラグインの案（配布 SDK のゲームに C# / C を足す）

2027-01-02。**Mac と iPhone 用は作った（下の「作った物」）。Windows は未着手。** 利用者の質問「Unity のネイティブプラグインのような仕組みにできないか」への答え。

## 答え

できる（iPhone の実機で確認した）。今の鍵付きのゲーム本体（`Program.cs` と csproj）は変えず、C# を**別の部品（動的ライブラリ）**として作り、ページから呼ぶ。iPhone では MoltenVK と同じように `.app` の `Frameworks/` に入れて署名する。

## 遊ぶ側（AI）から見た形

```
plugins/boids/
  plugin.json     関数の名前と引数の形
  boids.cs        C# の計算（または boids.c）
src/boids.ts      同じ計算の TypeScript 版。元であり、部品が無い所ではこれが動く
```

```ts
import {plugin} from 'engine/plugins';
import {step as slow} from './boids.ts';
const step = plugin('boids', 'step', slow);   // Mac・iPhone・Windows は C#、ブラウザは TypeScript
step(positions, velocities, dt);              // 型付き配列はコピーせずに渡す
```

- `engine build` / `dev` / `release` が部品も作る。`engine check` は同じ入力で両方を動かし、結果を比べる。
- 渡せるのは数と型付き配列だけ。three.js の物や画面には触れない。「C# は重い計算 1 つだけ」という決まりを仕組みで守れる。

## Unity との違い

| | Unity | この案 |
|---|---|---|
| 普段の言葉 | C# | TypeScript |
| プラグイン | C / C++ / Swift など | C# または C |
| iPhone | 静的に組み込む | `.app` の中の動的ライブラリ（同じ部品の形を Mac・Windows でも使える） |
| 部品が無い時 | 動かない | TypeScript 版が動く |

## 確かめた事（2027-01-02、Mac）

- C# の小さな部品を、iPhone 用と Mac 用の動的ライブラリにできた。各約 3.4 秒、約 0.9 MB。通常の .NET 10.0.403 と Xcode だけで、2.7 GB の iPhone 用 .NET は使っていない。
- iPhone 用に SDK へ足す物は、実行部品 1 つ（圧縮して約 25 MB）。コンパイラー（約 12 MB）は Mac 製品用の追加機能で既に使っている。
- C# の部品 2 つと C の部品 1 つを、1 つのプロセスで同時に動かせた。1 回の呼び出しは約 0.01 マイクロ秒。

## まだ確かめていない事

- 実際のゲームでの効果、長い時間の動作、発熱。TestFlight・App Store の審査での扱い。
- C# の部品は部品ごとに自分のメモリー管理（GC）を持つ。計算の中で `new` をしない決まりにする。
- Windows の部品の作成（既にある `engine dev offload` との役割分け）。

## 試作（2027-01-02）

- `src/Engine.Js.Game/JsPlugins.cs`：部品を開き、型付き配列をコピーせずに渡す。ページには `globalThis.__enginePlugins`（`has`、`bind`）だけを出した。`engine/plugins` と `engine build` はまだ無い。
- 同じ計算（1,000 匹が互いに全部を見る）を TypeScript・C#・C で書き、60 コマ分の結果が全ビット一致（Mac、C は `-ffp-contract=off`）。
- Mac の中央値：TypeScript 5.6 ms、C# 5.2 ms、C 3.9 ms（1 回の測定）。Mac では JavaScript も速いので、C# に移す理由は小さい。ページからの呼び出しは 1 回 約 1.5 マイクロ秒。最初の読み込みは 215 ms（作った直後の 1 回だけの測定）。
- **iPhone 16 Pro Max（実機、同日）：読み込めた。** エンジン本体（NativeAOT）の中で、C# の部品と C の部品が動いた。同じ計算の中央値、3 回の起動：

  | 回 | TypeScript | C# | C |
  |---|---|---|---|
  | 1 | 65.3 ms | 2.9 ms | 2.2 ms |
  | 2 | 63.4 ms | 2.7 ms | 2.2 ms |
  | 3 | 75.2 ms | 3.2 ms | 2.5 ms |

  C# は約 23 倍速い。結果は全ビット一致。読み込みは 0.9〜5.8 ms、メモリーは約 0.4 MB 増、呼び出しは 1 回 0.7〜0.8 マイクロ秒。C# だけで動かすと 60 fps（間隔の中央値 16.67 ms、20 ms 超えは 8 秒で 0〜1 回）。この時の C# は 5.5〜6.3 ms。負荷が軽いと CPU の速度が下がるためと見ているが、確かめていない。

## 作った物（2027-01-02）

- ゲームの `plugins/<名前>/` に `plugin.json` と C#（または C）を置く。作るのは `eng/mac/core/plugins.ps1`、呼ぶのは `engine/plugins`（`src/Engine.Js.Game/js/plugins.js` と `JsPlugins.cs`）。見本は `eng/mac/core/plugin-example`。
- 開発中の C# は普通の DLL（追加の道具は不要、変わらなければ作り直さない）。製品では NativeAOT の動的ライブラリ。Mac は `Contents/Frameworks/*.dylib`、iPhone は `Frameworks/<名前>.framework`。
- 比較：`engine check`、Mac の `release`（署名した .app の中）、iPhone の `release` の再生検査で、同じ入力を TypeScript 版にも渡し、最初の違いで止める。最初の 120 コマで呼ばれない関数は `JS_PLUGIN_NOT_COMPARED` と出す。iPhone の機械語そのものの比較は、実機の試作で 1 度行っただけ。
- C# の例外は、落ちずに `JS_PLUGIN_FAILED` としてページへ返る。C の誤りは落ちる。
- iPhone 用の追加機能の ZIP は 28.5 → 67.2 MB（コンパイラーと実行部品）。
- C# の部品の中の .NET は `statfs` を使うので、部品ごとにプライバシーの申告が要る。本体と同じ物を入れる。C の部品は、要る時に自分の `PrivacyInfo.xcprivacy` を置く。

## 進め方

1. （済み）小さな部品を iPhone の確認用アプリに入れ、読み込みと速さを測る。
2. Mac の `build` / `dev`、結果の比較、ブラウザでの切り替え。
3. iPhone の `release`、追加機能の ZIP。
4. Windows、説明と見本、ゲームに入る決まりの更新。
