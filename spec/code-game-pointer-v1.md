# 共通ポインター入力とRiver Spear

`CodeGameSession`の既存のWindows共有GPUホスト／NativeAOT-LLVM Webホストへ、ポインター入力を追加する。ゲーム専用Window・WASM ABI・float配列パッカーは増やさない。通常移動の`Controls(right, up, dash)`はゲームの座標（+X右、+Z前）へ渡す。Cameraに応じた移動補正は行わず、明示用途の`ScreenPlaneInput`は維持する。

## 入力契約

- `PointerSample`は実描画領域の左上原点、X/Yとも0..65535。WindowsはDPI awareなConsumerの画像childのclient矩形、WebはCanvasのCSS矩形を使う。外側では押下を作らない。Canvasは16:9の画像全体を表示し、ページの余白を入力へ含めない。
- `PointerInput.Ray`はY-down／depth 0..1の実Camera行列を逆変換する。`OnPlane`は正の交点をworld mmへ量子化する補助API。ゲームが`Aim`をoverrideして照準面を決める。地面移動の`ScreenPlaneInput`とは別契約。
- 押下時に`PrimaryAction(sequence, target)`を確定する。後のpointermoveはそのtargetを書き換えない。次の64Hz Tickで一度だけ消費する。保持状態を押下イベントへ読み替えず、押しっぱなしで再発火しない。
- pause／preview／load／Camera変更／focus喪失／終了で予約した押下を捨てる。focus復帰は明示再開が必要。SaveにあるlastSequenceより新しい番号で次の押下を作り、同番号の再送は再発火しない。
- JSONのWASM入口は`trail_pointer_tick`へ`{aim:{x,y,z}, primary:null|{sequence,aim:{x,y,z}}}`を渡す。C#は`PointerTick(QuantizedAim, PrimaryAction?)`。`dash`に別の意味を持たせない。
- 通常試遊の入力記録はTick・量子化したaim・primary・Camera版を含む。直近8192Tickを保持し、欠落数を明示する。Windowsの`pointer-tape.json`はticksと押下時の座標診断を分ける。Webは状態確認のJSONにinputTapeを含める。完全な固定テープは`CodeGameScenarios.Actions`から同じAPIへ再生する。

## 作品と見た目

`RiverSpearSession`と`SpearWorld`はゲーム側の通常C#。6匹の整数mmの遊泳、固定透視Camera、6.2mの最大射程、13Tickの突き、26Tickの引き戻しを持つ。クリックは魚を選択しない。前後Tickのモリ先端と魚の相対移動を、胴体の楕円体へsweepし、石と川底を含む最初の接触を採る。1回の突きで最大1匹、引き戻し後に獲得数を増やす。4匹で終了する。

`AppearanceNames`／`AppearanceTint`と`Plan`を作品が定義する。共通ホストは2つの宣言済み見た目を選ぶ。Windowsの既存TrailLook形式は後方互換の選択アダプターであり、非Trail作品へ未宣言の任意TrailLookを送ると明示拒否する。

初版の川は水色の川底・弱い流れのglint。見た目2は水色を外す診断表示。共通Rendering層とWeb profileで可能な簡略表現を作者が選び、Vulkan assembly内の`WaterSurfaceAuthoring.BuildAuthored`を共通ゲームDLLへ混ぜない。水面の反射・屈折・流体・多層透過のTarget対応は今回認証しない。クリック座標と魚の見え位置を屈折でずらさない。

## 確認の境界

CPUは静止／移動先読み／早い・遅い空振り／遮蔽／二重獲得／途中保存／文化設定／30・60・144Hz表示頻度を確認する。実GPUは共通Windowsホストのmouse messageとWebブラウザで確認し、通常画像転送と明示Captureを分ける。近景・全景・24段階Camera診断を保持する。丸い単純な魚・直線的な川岸・弱い水表現は試作の制約で、写実的画質や安定60FPSの受理を意味しない。
