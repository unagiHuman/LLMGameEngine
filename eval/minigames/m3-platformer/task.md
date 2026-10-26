# 動く足場を渡る

三人称Cameraで、空中の足場をジャンプしてゴールへ進む3Dゲームを作ってください。足場の上面y=0、中心z=0/3/6/9/12、幅X=2m／奥行Z=2m。z=0はスタート、z=12はゴール、z=3/6/9の足場は横方向に `x=0.25*sin(2*pi*経過秒/4)` で動きます。乗った球またはキャラクターは足場に運ばれます。初期位置はスタート上のx=z=0です。

移動速度毎秒3m、ジャンプ初速毎秒4.8m、重力毎秒9.6m。Space押下で接地中だけジャンプします。足場との接地と落下を扱い、足元y<-3で初期位置へ戻してリトライ数を増やします。ゴール接地（z>=11、x絶対値<=1）でWon=true／Score=1。落下は終局のLostにせずリトライします。UIにリトライ数とゴール表示、Cameraはキャラクターを追従。Inspectに `retries` と `positionZ` を追加します。

公開する再現条件：前進しながら64tickごとの先頭1tickだけSpaceを押す区間を4回（計256tick）繰り返すとゴール。右へ256tick進むと少なくとも1回落下してリトライします。入力や描画の有無で同じ状態になるようにしてください。

## 共通条件と公開する状態問い合わせ

配布された公開C# SDKだけで作ってください。3Dのプレイ画面・操作説明・進行状況を用意し、通常起動で人が遊べるようにしてください。解答専用の入力列検出・tick番号による勝利・別の簡易シミュレーションは禁止です。表示用と判定用は同じゲーム状態・更新処理を使ってください。

作業フォルダの `Game/` が空のゲームです。`EvaluationContract.cs` は変更せず、`MiniGame.cs` と `Program.cs` などへ実装してください。状態契約は次の通りです。

- `public static IMiniGame MiniGameEntry.Create()`：新しい初期状態を返す。
- `IMiniGameStatus`：`long Tick`、`bool Won`、`bool Lost`、`int Score`。初期Tick=0、以後は勝敗決定後もStepごとに1増える。初期Won/Lost=false、Score=0。
- `void Step(int moveX, int moveZ, bool primary, bool reset)`：1/64秒の更新。軸は-1/0/1、ボタンは押されている状態。primaryの押下端はゲーム側で検出する。3D位置の+Zが前、+Xが右。通常操作はW/SとD/Aを各軸へ、Spaceをprimary、Rをresetへ対応させる。
- `string Inspect()`：JSON object。必須の `tick`（整数）、`won`／`lost`（真偽）、`score`（非負整数）はプロパティと同じ値にする。課題固有のfieldは下記。NaN・Infinity・重複fieldは禁止。
- `byte[] Save()`／`void Load(byte[] state)`：状態の保存／復元。保存直後に1tick進めて復元しても、Inspectと再保存bytesが保存時へ完全に戻ること。保存容量は1MiB以下。
- `void CapturePpm(string newPath)`：表示用の実Rendererから代表画面を取得し、P6 RGB8形式で保存する。ヘッダは `P6\n<width> <height>\n255\n`、64〜4096px、全体16MiB以下。黒一色・単色の画像は不可。GPU確認を指定した場合だけ呼び出す。判定のために絵を捏造しない。
- `Dispose()`：所有資源を回収する。

判定器はBuild後のDLLを別processへ読み込み、Mainを起動せず上記adapterへ入力する。各caseは独立した新規gameを使う。入力は固定され、最大4096tick/segment、case全体は短時間で完了する必要がある。resetはゲーム内容を初期化するが、判定用Tickは巻き戻さない。LoadだけはTickを保存時へ戻す。

通常の見た目や画質・性能の合格を、状態判定だけでは認定しない。GPU未指定なら画面確認は「未確認」。判定器・task.md・manifest・SDK・状態契約を編集した場合は失格となる。確認とBuildには作業開始時に案内された `eng/eval-minigame.ps1` の `-Action Build|Check|Finish` を使う。途中のCheckも回数に含まれる。最終Finish時には人の介入の有無、使用token数（不明なら理由）を申告する。
