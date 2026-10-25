# N2 植生の連続密度・入れ子LOD

通常確認の範囲は、N1の地形・歩行とN2のseed配置を保持した代表Scene、色と影の連続coverage、保存復元、対象SDKと資源回収とする。写実品質や全frame60FPSの正式受入ではない。

`VegetationMeshBuilder.CardSubset`で元の交差cardを重複しない保持部分と詳細部分へ分ける。保持cardを常に同じ形状で描き、追加cardのみ22〜34m（草）、84〜108m（樹木）で薄くする。完全な別topology同士のcrossfadeではない。既存のscreen pixel型LOD crossfadeとmasked casterの組合せ禁止は維持する。

`VegetationCoverage.Mask`は葉のUVを64分割し、8×8の整数二進rankを繰り返す。coverageは距離帯の1−smoothstepと作者指定amountの積。amountは0〜1。rankの中点を使い、0は全拒否、1は全受理となる。UVに固定した模様なので風や視点移動で模様自体を再抽選しない。画素より細かい葉や模様のaliasing、coverage mip／時間AAは後続とする。

明示masked casterのSurface入力`surfaceObserver`（Float3／WorldPosition）は主描画Camera.Eyeを返す。Vulkan・Webとも影生成時にも主描画eyeを保ち、light eyeへ置換しない。色・shadow fragmentは同じSurfaceとUniformを評価する。一般のview-dependent入力をcasterへ許可するものではない。既存材質のsource・ABI・instance160byteと既存masked packageは変更しない。

草の通常群は48〜64m、安定IDの4分の1は74〜90mで薄くなる。描画instanceのCPU除去は完全fade終了＋高さ×0.6mの保守的水平半径より外側だけ。XZ距離を使い、入れ子部分・色・影の全てへ同じ根元固定風matrixを渡す。Camera戻しは履歴不要で同じcoverageに戻る。地形16patchの接地用fine帯は従来通り。

Sourceなし・3個の空NuGet/CLI cacheと空EM_CACHEからCoreCLR／NativeAOT／LLVM WASMを生成・Buildする。代表GPU確認では近遠・右drag・W/S歩行、固定raster cameraと固定light projectionでobserver距離を60→84→96→108→130→96mへ変え、色のObject IDと影coverageが単調に減少し最後0、戻しで同一になることを確認する。短いGPU queryはwarmup4・近遠各12sample、GPU／extent／計測範囲と終了解放を記録する。通常のreadback0・shader1MiB／数値64MiB／Web transaction256MiB／診断1回4MiBを維持する。

生成は配布SDKの`new-nature-vegetation-transition-game.ps1`、試遊は`eng/play-nature-vegetation-transition.ps1`。
