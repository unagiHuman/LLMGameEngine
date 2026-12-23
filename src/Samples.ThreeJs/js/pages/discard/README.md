# 描画先の使い回しの照合ページ

`src/` は、`gl.invalidateFramebuffer` で中身を捨てた描画先が同じメモリを順に使っても、読む値が変わらない事を毎フレーム検算するページ。同じ並びの繰り返し、2 枚を交互に使う履歴、7 フレームに 1 回抜けるパス、次のフレームまで残す描画先、描いた直後の texture の削除の 5 場面を通る。最後の場面は、描画の途中でメモリを次の描画先に渡さない事の確認だが、NVIDIA では渡してしまっても正しい色が出るので、そこでは誤りを見つけられない。`chrome.txt` は Chrome（Windows）で同じページを動かした行。

`Samples.ThreeJs.exe j9b-example js/pages/discard/src/index.html "" out.png out.json --preload <globalThis.__discardDone で __shot.state を done にする module>` で動かし、`out.json` の `console` が `chrome.txt` と同じで、`glNotes` がなければ合格。`Engine.WebGL2.WholePasses` を true にした runtimeconfig でも同じになる。`discardedTargets` の `bytes`（使った量）は、50 フレーム目で `ownBytes`（別々に取る量）26.5 MB に対し 10.5 MB。
