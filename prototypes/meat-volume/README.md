# 柔らかい肉の塊を切って焼く試作（検証1：切り口、検証2：弾力、検証3：焼き）

結果は [進捗](../../plans/wild-cooking-meat-volume-progress.md)。

## 起動

```bash
. .tools/mac-env.sh && cd prototypes/meat-volume && dotnet build -c Release && dotnet bin/Release/net10.0/osx-arm64/MeatVolume.dll play
```

右ドラッグ＝切る、Q／E＝刃を浅く／深く（5・10・20・40 mm、奥まで。左下の図が今の深さ）、肉を左ドラッグ＝つまんで持ち上げる、空きを左ドラッグ＝視点、ホイール＝拡大、F＝カーソルの下の肉を裏返す、M＝音を消す／戻す、R＝新しい肉、Esc＝終了。右の黒い板が 210 度の鉄板で、肉を載せると焼ける。調理の時間は実際の 10 倍で進む（`--speed 1` で実時間）。`--mute` で音を消して始める。`--skin` で上面に膜をかぶせる（Q でいちばん浅くすると膜だけを切り、縁や切り口を左ドラッグではがす）。`--hide` で毛皮をかぶせる（切り口を左ドラッグでつまんだまま、Q をもう 1 回押して刃を寝かせ、皮の下を右ドラッグでなでるとはがれる）。

- `check [報告.txt]`：切り口の数値の検査
- `soft [報告.txt] [--quick]`：弾力の数値の検査。`--quick` は時間の計測を省く
- `heat [報告.txt]`：熱と焼け方の数値の検査
- `shot <新フォルダ>`：撮影
- `grill <新フォルダ>`：切って、鉄板へ運び、両面を焼き、切って中を見せる連続撮影
- `sizzle <新フォルダ>`：同じ流れを遊ぶ時の速さで撮る。毎秒 30 枚の画像と `sound.wav`
- `sound <新しい.wav>`：音の数値の検査（スピーカーは使わない）
- `frybench <新フォルダ>`：3 枚を焼いている間の時間の計測
- `look <新フォルダ>`：写真と見比べるための 4 枚（近い切り口、近い外側、中間、遠い）
- `film <新フォルダ>`：4 回切るところを毎秒 20 枚で連続撮影
- `drive <新フォルダ>`：決まった動きを操作の処理へ流す検査
- `knife <新フォルダ>`：斜め・曲線・横から・途中で止める・深さを決める切り方を、操作の処理へ流す検査
- `peel <新フォルダ> [--movie]`：膜を切り、つまみ、はがす検査。`--movie` は連続撮影
- `skinning <新フォルダ> [--movie] [--beside] [--clock] [--overlap] [--hash]`：毛皮を切り、めくり、寝かせた刃ではがす検査。`--beside` は遊ぶ時のように計算を描画と並べて間隔を測る。`--overlap` は遊ぶ時と同じ重ねる表示、`--hash` は画像の照合用。`cost <新フォルダ> --hide` は毛皮の描画の費用
- `bench <新フォルダ> [--hidden] [--serial] [--old]`：時間の計測。`--serial` は弾力の計算を描画と並べない。`--old` は隠れた面も塗り、片を眠らせない
- `cost <新フォルダ>`：描画の費用の内訳
- `--grain 3`：粒を 3 mm にする（`play` と `bench`）

`MeatVolume` が粒と切り口、`MeatSoft` が弾力と接触、`MeatHeat` が熱と焼け具合、`MeatSmoke` が煙と湯気、`MeatSound` が焼ける音、`MeatJuice` が肉汁、`MeatSkin` がはがせる膜、`MeatScene` が描画を受け持つ。

シェーダーは `artifacts/mac/meat-volume/shaders` に `eng/ios/compile-shaders.sh` で用意する。エンジンは公開 SDK の DLL を参照する。
