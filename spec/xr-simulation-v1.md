# OpenXR の非同期ゲーム更新

Windows の Quest シミュレーターと Android の OpenXR ホストが読み込む native-input.mjs で提供する。既存の EngineXR.register だけのゲームは変更不要。

## ゲーム側の手順

1. EngineXR.createSimulation があれば、物理状態を所有する専用の module Worker を作り、EngineXR.createSimulation(worker, {hz:36, apply}) を呼ぶ。hz は要求の目安で、物理の積分刻みとは独立。timeoutMs の既定は 30000。
2. 起動時だけ await simulation.start(initial, transferList) で初期状態を受け取る。起動要求は id 0、time は未設定。転送したバッファは送信側で読み直さない。
3. Worker は {id,time,value} を受け取り、対応する {id,value} を一度返す。失敗時は {id,error} を返す。value の形式はゲームが決める。リソースの追加と解放を含む差分は順番を保つ。頭部姿勢、デバイス、GPU 資源は描画側に残す。
4. 各 update で両眼の描画前に一度だけ simulation.begin(time) を呼ぶ。time は update の予測表示時刻（ms）。完成済みの結果があれば apply(value,id,sampleTime,commitTime) を同期的に呼ぶ。以降は同じ状態で両眼を描く。メッセージ受信時には描画状態を変更しない。
5. begin の返す ready は受付可能、due は目安の周期に到達したことを表す。fresh は新規反映の有無、id は使用中の世代。ageMs は入力時刻からの経過、phase は反映から1周期で 0 から 1 に進む補間用の値。形状の対応が失われた場合は補間しない。
6. due のとき、またはボタン操作等を優先するときに simulation.submit(input, transferList) を呼ぶ。受理したときのみ true を返す。実行中は false を返し、入力の所有権は移らない。状態を先送りして溜め込まない。押下・解放と入力の順序の保持はゲームが担当する。
7. セッションを継続したまま終了する場合は simulation.stop()。ページの破棄でもホストが全 Worker を終了する。受信番号の不一致、転送失敗、タイムアウトは失敗として停止する。起動中なら Promise、実行中なら次の begin で報告する。

## フレーム開始時の受け取り

direct オプションを true にすると、初期要求に専用 MessagePort の port を付ける。起動の返答だけは通常の self.postMessage で返す。以降は受け取った port の onmessage と postMessage で通信する。描画後のイベント処理を待たずに begin がすでに届いたメッセージを1件だけ取り出す。メッセージがまだなければ直前の状態で描く。既定は通常の Worker メッセージ。

## 確認

node src/Engine.Quest.Simulator/test-simulation.mjs で、初期化、遅延、転送、両眼間の状態保持、旧世代の拒否、異常終了を検査する。表示速度のほか、受理した更新数、同じ状態を再使用した回数、入力から反映までの時間もアプリ側で計測する。

## ブラウザと共用する更新処理

[simulation.mjs](../src/Engine.Js/js/simulation.mjs) と [TypeScript 型定義](../src/Engine.Js/js/simulation.d.mts) は Engine.Js のコアに含める。Web ではこのモジュールから createSimulation を読み込み、Worker の起動とゲーム固有のデータ構造を呼び出し側が用意する。Node の依存は OpenXR の native-input.mjs に残す。従来の EngineXR.createSimulation と direct オプションはそのまま使える。Android の Quest パッケージにも同じ js/engine/simulation.mjs を配置する。

- 描画の先頭で begin を呼ぶ。初期化後はここでだけ更新結果を反映する。新しい結果がなくても、最後に受理した状態を再描画できる。入力は submit が受理するまで保持する。予定時刻より少し早い描画には toleranceMs を指定できる。既定は 0.01 ms。
- Worker は TransferArena に必要な型付き配列の範囲だけをコピーし、buffers をまとめて所有権移動する。WASM ヒープ全体は転送しない。bytes はコピーしたデータ量。reusable は次の要求で返送できるバッファを最大1本選ぶ。既定の上限は 2 MiB。前の状態を再描画する間は返送を待ち、GPU や表示側の参照が残っていないことを確認する。
- 更新の処理時間、受信した状態の古さ、実際の入力から描画提出までの時間は個別に測る。ageMs の起点は更新に使った表示時刻であり、ユーザーが操作した時刻とは異なる。長い更新中に同じ状態を描いた回数も報告する。

## 各プラットフォームで使う物理計算

ゲームの進行と入力の受付はゲーム側で決める。重い計算には、その時点で必要な値だけを渡す。同時に処理する要求は1件。次の入力を受け付けるのは、前の結果を描画側が受け取った後とする。

### TypeScript・JavaScript

`engine/simulation` または `engine/simulation.js` から `createPhysicsSimulation(step, options)` を読み込む。Web へ独自に組み込む場合は `simulation.mjs` から直接読み込んでもよい。戻り値の start、begin、submit、stop と options の指定は上の更新手順に従う。転送リストの指定は不要。入力を保持したまま次の描画を行える。

- step は引数に入力の Float32Array、世代番号、時刻（ms）、そのシミュレーションだけの状態オブジェクトを受け取る。初回は世代と時刻が0で、状態は空。毎回 Float32Array を同期的に返す。固定刻みが必要なら入力に含める。
- ゲームと一緒に配布した自己完結の関数式かアロー関数を使う。別の実行環境で関数を復元するため、外の変数、import した関数、DOM、非同期関数、bind した関数、メソッドの短縮構文には対応しない。動的に受け取ったコードを使わない。
- Windows・Mac の Node ホスト、Android・Quest とブラウザでは Blob から Worker を起動する。配信先が Blob Worker を禁止する場合は、既存の静的 Worker を createSimulation に渡す。OpenXR の direct ポートや WASM を使う場合もこの入口を使う。
- JavaScriptCore のホストでは別のコンテキストグループを作り、専用スレッドからだけ操作する。汎用 Worker や WASM への対応は含まない。配列の有効範囲だけをコピーし、ページと計算側の間で JS の参照を共有しない。起動中はタイマー、起動後は begin で完了を調べる。stop とページの破棄で接続を切り、実行中の関数が戻ったらコンテキストを破棄する。終了しない関数を強制中断する機能はない。

### C#・NativeAOT

[SimulationLane](../src/Engine.Gameplay/SimulationLane.cs) は1つの所有元と専用の計算スレッドを結ぶ。入力と結果の型はゲームが指定する。TrySubmit が成功したら、結果を受け取るまで入力を変更しない。描画の先頭で TryTake を呼び、未完了なら前の結果を使う。例外は所有元に引き渡す。

計算と描画で同じ状態を使うときは、物理側が変更する箇所を描画が読む前に Wait で合流する。描画準備中に例外が出ても、計算側が待つ合図は finally で送る。所有元は共有状態を解放する前に Dispose でスレッドの終了を待つ。Stop だけで切り離せるのは、入力と計算状態が完全に独立している場合に限る。
