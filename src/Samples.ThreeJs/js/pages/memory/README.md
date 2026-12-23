# メモリ削減の照合ページ

`src/` は、WebGL2 の層のメモリ削減（小さい buffer の相乗り、描画先の 1 段だけの確保、送り終えた `<img>` の画素の解放）が、ページから見える結果を変えない事を 1 行ずつ `console.log` するページ。`chrome.txt` は Chrome（Windows）で同じページを動かした行。

`Samples.ThreeJs.exe j9b-example js/pages/memory/src/index.html "" out.png out.json --preload <30 frame 後に __shot.state を done にする module>` で動かし、`out.json` の `console` が `chrome.txt` と同じなら合格。`Engine.WebGL2.WholePasses` を true にした runtimeconfig でも同じになる。
