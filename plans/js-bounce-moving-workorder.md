# 動く物が照り返しの光をさえぎる（Astra への作業指示）

2026-12-30。作業場所は worktree `engine-e8`、枝 `codex/js-bounce-moving`（最新の `engine` 6a6b84d5 から）。

## 目指すもの
`engine/bounce` の `Bounce` は公開済み。止まった物の際は暗くなるが、**動く物は照り返しの光をまったくさえぎらない**。直接光の影が無い所（室内、日陰、曇り空の下）では、歩く人も運ばれる箱も床から浮いて見える。

作者が今と同じ `new Bounce(renderer, scene)` と `bounce.update(camera)` だけを書き、物や人を普通に動かすだけで、足元・床に近い所・壁ぎわが自然に暗くなり、物が床に立って見えること。実際の部屋で、灯りが柔らかい時に靴や椅子の下にできる、近いほど濃く離れると広がって消える影が目標。動き出し、動いている間、止まった後で、影が跳ねたり二重になったり、抜けたりしない。

## 対象（目立つ順）
1. 人と動物：`SkinnedMesh`。`engine` の `Human`・`Animal`・歩く人物に限らず、普通の glTF のモデルを `AnimationMixer` で動かした物も。足、開いた脚の間、体、伸ばした腕が別々に効く。
2. 普通の動く `Mesh` と `Group`：箱、球、戸、乗り物、物理で落ちて転がる物。止まって半秒たつと計算に入る今の仕組み（戸など）との受け渡しで、明るさが急に変わらない。
3. 大勢と多数：`engine` の大勢の人（500 体の作例）、動く `InstancedMesh`。全部を同じ質で扱えなくてよい。近い物・大きく見える物から効かせ、入れ替わる時に点滅しない。
4. 動く物どうし、動く物自身の下側（腹や顎の下）も効けばなお良い。できなければ報告する。

影の色は黒ではなく、さえぎられた分の間接光が減る。直接光と鏡のような反射を二重に暗くしない。`strength` などの既存の設定と釣り合う。

手段は任せる。物の形を単純な立体に置き換える、画面の奥行きを使う、面や格子の値を動かす、などのどれでもよい。先に候補を比べ、選んだ理由を短く報告に書く。

## 事実
- 方式・制限・測った値は `spec/js-bounce-v1.md`、前の仕上げの経緯は `artifacts/js-glow/report.md`。実装は `src/Engine.Js.Game/js/bounce.js`（場面の拾い方は `_known` の周辺と `see`、描画側は `ShaderChunk` への追加）・`bounce-solve.js`・`bounce-worker.js`。`SkinnedMesh` と動いている物は、今は計算から外れている。
- `JsBounceSolve.cs` は `node eng/make-bounce-cs.mjs` が `bounce-solve.js` から作る。手で直さない。直したら DLL のビルドが要る。同じ計算が exe・ブラウザー・iPhone の Web 版で同じ数値になる約束は保つ。
- 材質 1 つにつきテクスチャの口は 1 つしか使っていない。iPhone の口の数（16）を考え、増やさないのが望ましい。
- 変化の途中の費用は、落ち着いた絵では見えない。前回は、灯りが揺れ続ける部屋で `update()` の上位 1% が 6 ms になり、後で直した。毎コマ動く物がある状態を測る。
- 見本は `src/Samples.ThreeJs/js/pages/bounce/src/index.js`。`?view=room|lamp` には宙を動く球だけがある。床を歩く人、床に置かれ動かされる箱、日陰の屋外を足した表示（例 `?view=walk`）を加えてよい。今ある表示の絵と引数は変えない。人や動物の素材と使い方は `eng/binary-sdk/examples/js-character`、見本の `pages/animal`・`legs`、`artifacts/js-crowd`・`artifacts/js-animal` にある。新しい素材は取り寄せない。
- 道具は `artifacts/js-glow`（読むだけ。写して使う）：`v.sh`（撮影と計測）、`reel.sh`・`motion.js`（連続したコマ）、`flick*.js`（変化中の費用）、`export.mjs`・`ref.cpp`（別に計算した正しい絵）。**`runner` の中身は `engine` を取り込む前の物**で、`Engine.Js` の JS と DLL が古く、そのままでは起動に失敗する（`displayError` が無い）。DLL を作り直し、`src/Engine.Js/js` と `src/Engine.Js.Game/js` の両方を写す。
- 自分の物はすべて `artifacts/js-shade` に作る。`js-glow` ほかの既存の記録は書き換えない。

## 守ること
- 動く物が無い場面の絵は、直す前と 1 画素も変わらない（落ち着いた後）。`new Bounce` を作らないページは、絵も速さもまったく同じ。
- `Lens`・`VolumetricLight`・`EffectComposer`・灯りの束ね（`lamps.js`）・水・地形と一緒に使える。同じ場面を複数のカメラや小窓で描いても壊れない。
- 公開済みの名前・既定値・エラーコード、three.js のファイル、既存の検査の許容値は変えない。作者に新しい呼び出しを求めない。既定で効く。既にある `userData.bounce = false` は、この影にも効く。
- 物が消えた・外れた・破棄された時、画面の大きさやカメラが変わった時、描画の文脈が失われた時に、古い影や資源が残らない。

## 目安（RTX 4070 Laptop、1920 × 1080）
- 直す前と同じ条件で並べて測る。歩く人 1 人と動く箱数個で、描画の GPU +0.5 ms 以内、`update()` の平均 +0.3 ms 以内。500 体の場面では合わせて +1 ms 以内を目指す。動く物が無い時はほぼ 0。
- 超えた時は数字のまま報告する。測り直して良い値だけを残さない。

## 確認
- 直す前・後・別に計算した正しい絵を、同じ場所の等倍の切り出しで並べる。人の足元（近く）、部屋全体、10 m 以上離れた所。
- 連続したコマ：歩く、跳ぶ（離れると薄く広がる）、箱を押す、球が弾む、戸が開く、動いていた物が止まって半秒後、止まっていた物が動き出す時、カメラだけが動く時、画面の端で物が出入りする時。
- 直接の日なた：影が二重に濃くならない。
- exe とブラウザーの両方。`node eng/verify-js-bounce.mjs`（新しい場合を足す）・`verify-js-lens.mjs`・`verify-js-volumetric.mjs`・`verify-js-crowd.mjs`・`verify-js-errors.mjs`・`node eng/modules/check.cjs`・`verify-js-web.mjs`（`TYPESCRIPT_JS=third_party/typescript-5.7.3/typescript.js` が要る）。独立なので並べてよい。新しい JS のファイルを足す時は `eng/modules/js.json`・`eng/binary-sdk/publish-js-web.ps1`・`eng/verify-js-web.mjs` の一覧にも足す。
- GPU を使う前に札を取る（`GPU_OWNER=js-shade; . artifacts/gpu-lock/gpu-lock.sh`。読み込むと変数 `K` が上書きされる）。他人の札は消さない。待つ命令を `timeout` で包まない。
- 良く見えない所は、正直に「未受理」と書く。数字が良いことを、絵が良いことの代わりにしない。

## 残すもの
- 変更した source と生成した C#、検査、`spec/js-bounce-v1.md` の更新（方式・測った値・できない事。「動いている物」の行も今の事実に合わせる）、説明書 `eng/binary-sdk/docs/js-backend.md` の関係する所だけ。コミットは依頼側がする。
- `artifacts/js-shade/report.md`：選んだ方式と理由、前後と参照の絵の場所、短い動画か連番の場所、時間とメモリ、確かめた事と確かめていない事、未受理の所。
