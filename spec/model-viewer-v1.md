# モデルビューワー v1

2027-01-01 ｜ 公開 SDK `20d684c3` 基準

**本編で使う部品を一つ選び、手で止めたその姿を、同じ指定でもう一度撮れるようにする。** Windows の js-three 向け。[実装と試験](../plans/model-viewer-v1-progress.md)。公開 SDK への統合は別作業。

## 1　窓を開く、止める、撮る

ゲーム直下で実行。通常は窓を開き、`-Out` 付きは撮影後に終了する。

```powershell
engine model view/items.js
engine model src/robot.glb
engine model view/ward.js -Name octopus -State warn -View game
engine model view/ward.js -Name octopus -State warn -Compare run46 `
  -Times 0.25,1 -Yaw 0,180 -Pitch 15 -Out arms.png
```

中央に対象と 1 m 方眼、下に対象一覧、右に状態・再生／停止・0.25 倍速・再生位置・照明を置く。つまみで停止し、ドラッグで回転、ホイールで拡縮。全体表示は初回とリセット時に外接球から決める。ゲームが提供する「本編視点」は距離・画角を固定し、ドラッグで自由視点に戻る。光の強さと向きは試すだけで、編集・書き戻しはしない。

**「撮影条件を保存」** で停止し、対象・版・状態・コマ・乱数の種・カメラ行列・注視点・一面の寸法・照明・トーンを専用ホストが JSON に保存。画面の `engine model view/ward.js -Shot .cache/models/shot.json -Out check.png` を LLM に渡すと同じ描画関数で操作盤を除いて撮れる。ソース変更時は版の違いを示す。

## 2　ゲームが渡すもの

[engine effect](js-effect-view-v1.md) と同じく通常の export を読む。`-Name` は export 名で、省略時は `default`。モデルごとに export すると下の一覧に並ぶ。次は本編に `makeBox`、`makeGuard` がある場合の `view/items.js`。

```js
import {makeBox, makeGuard} from '../src/actors.js'
export default () => makeBox()                 // 本編と同じ Object3D
export function guard() {
  const g = makeGuard()
  return {object: g.mesh, states: {idle: 4, warn: 1, strike: 0.5},
          pose: ({state, t}) => g.show(state, t)}
}
export const robot = {glb: 'src/robot.glb', clip: 'Walk'}
```

- 生成関数に `{scene, camera, renderer, overlay, seed, variant}` を渡し、非同期の素材を待つ。`scene` はモデルの親、`overlay` は予告の親。切替時は `dispose?.()` を呼び、表示用の資源を解放する。
- `states` は状態名と秒数。`-State` で選び（既定は先頭）、`pose` に状態内の絶対秒を渡す。窓も撮影も 1/60 秒刻みで最近傍に丸め、終端は最後の有効コマに留める。`{object, update(dt, camera)}` は巻き戻す時に同じ種で作り直し、先頭から進める。壁時計や本編のセーブは読まない。
- GLB は `GLTFLoader` で読み、クリップ名を状態にして `AnimationMixer` で時刻を合わせる。指定なしは静止姿勢。独自の材質や拡縮があれば本編の読み込み関数を渡す。

### MYXINE の病院編を移す例

`view/ward.js` の巨大ダコの例。独自ビルドの run51 から本編と同じ変換済み JS を SDK ゲームの `src/two/` に、制作専用の `viewerPose.js` と `viewerLegacy.js` は本編への import を直して `view/` に置く。

```js
import {Preview, entries, states} from './viewerPose.js'
import {wardOctopus} from '../src/two/wardOctopus.js'
import {WardLens} from '../src/two/wardRig.js'
import {WardSession} from '../src/two/wardSession.js'
import {wardWarning} from '../src/two/wardEnemies.js'
import {attackIndicator} from '../src/two/attackIndicator.js'
import {legacy} from './viewerLegacy.js'

export const renderer = 'nodes'
export function octopus({scene, overlay, variant}) {
  const p = new Preview(), lens = new WardLens()
  const ward = new WardSession(0, () => {}).state
  p.select(entries.find(e => e.kind === 'octopus'))
  const draw = variant === 'run46' ? legacy(scene) : wardOctopus(scene)
  const marks = attackIndicator(overlay), clip = {left: -5, right: 5, end: 0}
  const lengths = {}
  for (const key of Object.keys(states)) {
    if (p.supports(p.entry.kind, key)) { p.set(key); lengths[key] = p.duration }
  }
  return {name: p.entry.name, states: lengths, labels: states, variants: ['run46'],
    variantLabels: {run46: 'run46  /  現行の予告'},
    pose({state, t, view}) {
      p.set(state); p.seek(t / p.duration)
      const a = {...p.animal, d: view === 'game' ? 3.6 : 0}
      draw(a, p.t)
      if (view === 'game') wardWarning(a, (s, u) => marks.add(s, u, clip))
      marks.flush()
    },
    gameCamera(aspect) { lens.update(ward, 0, aspect, true); return lens.camera }
  }
}
```

5 体とも `Preview` が状態を本編の時計に変換する。`pose` の後、`game` の時だけ各面の縦横比で `gameCamera` を呼ぶ。小エビは `wardPrawns` の begin／show／flush で捕食可能のみ。クラゲとヤツメウナギは `wardJelly` と `wardLamprey` でタコ同様に全4状態。ウツボは `wardMoray` と `eelX` で横切りを再現し、捕食可能を除く。廊下や他の登場人物が必要な学校編は `schoolSamples` から本編の遭遇を開く。

## 3　同じ条件で比べる

- **左が旧、右が現行。** `-Compare run46` は旧側の `variant` に名前を渡す。両個体の状態・秒・種・照明・縦横比をそろえ、現行のカメラを共有する。run46 は「旧造形＋現行の予告」と表示。Git を切り替えず、当時の版そのものとは保存済みの同条件の画像で比べる。
- `-View orbit` が既定。`-Yaw` は +Z 側が 0°、+X 側が 90°、`-Pitch` は上が正。`game` と角度指定は併用不可。カンマ列を読み、行に `-Times`（秒）、列に水平角、枠に版名と実時刻。未知の指定・範囲外・素材欠落は `MODEL_*` と候補やパスを返して撮影を止める。
- `arms.png` と `arms.json` を出し、標準出力は `MODEL_PICTURE`、`MODEL_AT`、`MODEL_GPU`。JSON に撮影条件、SDK・描画方式、枠ごとの版・三角形数・幅／高さ／奥行き（m）を残す。床・予告・UI を除き、表示中の Mesh ごとに描画範囲内の索引数（なければ頂点数）÷3 × インスタンス数を合計。寸法はその姿のワールド外接箱。GPU だけの変形は概算と記す。
- 先頭の条件で各版を単独で描き、対象だけを隠した場合と比べる。effect 同様、1920×1080 で各 2 秒の `gpuPageMs` 中央値と差（ms）を記録。小さい差は参考値。`-NoGpu` または計時不可は理由付きの `null`。

## 4　導入先と初回の合格条件

**初回は Windows の js-three。** 本編の窓・保存反映・GPU 計測を共有する。標準は `WebGLRenderer`。予約 export `renderer = 'nodes'` は `three/webgpu` の `WebGPURenderer({forceWebGL:true})` を使う。Windows ホストには `navigator.gpu` がない。MYXINE の5体で本編視点を照合した。

- [所属](engine-modules-v1.md)は `authoring/model-viewer`（`view-model.ps1`、`tools/model-viewer/**`）。別配布も可能だが、初日から使えるよう [配布目録](../eng/modules/check.cjs)で共用の `js-tool-product.ps1` とともに初期 ZIP に含める。core の実行時依存や出力先別の部品は増やさない。
- `engine model` → `view-model.ps1 -Game . -File …`。effect と `-Name -Times -Tone -Size -Out -NoGpu`、固定 SDK の [専用ビルド](../eng/binary-sdk/js-tool-product.ps1)を共有。再ビルドが使用中の窓を消さないよう、隣の `.build/<フォルダー名>/` に `js-model-live` と `js-model-shot` を並べる。登録・旧版はゲームの `view/` に置き、製品に入る `src/**` と SDK の `js/engine/**` を避ける。
- 再撮影では DPI 換算後の窓の大きさと描画位置も復元し、操作盤を描かずに対象の範囲を切り出す。細い輪郭で画素が変わるのを防ぐため。出力 JSON の `shot` に保存条件を含め、その JSON も `-Shot` に使える。
- 窓は専用コピーを `--dev` に渡す。保存時に `src` の変更を同期し、`view` は窓の実行先の `src` と同階層に写す。コピーの `src/index.html` だけを専用ページに替え、更新番号で再読込。専用ストレージから選択・停止位置・視点を復元し、失敗時は旧画面とエラーを表示。C#・依存・SDK 変更は再構築。
- MYXINE のステージ選択から開く画面と復帰は作品に残す。複数作品で必要になれば閲覧専用の `addons/model-viewer` を作る。ブラウザー版、ピンチ、粗さ調整、全画面の後処理も後日。

**実装時の試験** ｜ 新規ゲームで3形式、回転・逆送り・保存とエラー復帰、窓と撮影の行列・画像一致、箱の既知寸法と12三角形、GLB の骨、計時なしを確認。run51 固定控えの5体で状態制限と新旧同期、タコの予兆終了直前と攻撃開始（1.58 秒）で腕・床の輪郭・カメラをブラウザー版と照合。通常の開発窓と同時に動かし、Windows 製品・Web 出力にページ・登録・旧版・撮影物が入らず、effect の出力も変わらないことを確認する。
