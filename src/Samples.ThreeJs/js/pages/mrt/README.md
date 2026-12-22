# MRT の照合ページ

`src/` は複数描画先（MRT）の画素を読み戻して 1 行ずつ `console.log` するページ。`chrome.txt` は Chrome 156（Windows）で同じページを動かした行。

js-three の製品の `src/` をこの `src/` に置き換え、`--capture out.png --frames 5` で起動する。`limits` から `raw change` までの行が `chrome.txt` と同じなら合格。
「missing output」の所で `WEBGL2_DRAW_BUFFER_WITHOUT_OUTPUT` が 1 行出るのは正しい（Chrome も INVALID_OPERATION で描かない）。
