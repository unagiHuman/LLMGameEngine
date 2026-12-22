# uniform block と compute の照合ページ

js-three の製品の `src/` をこの `src/` に置き換え、`--capture out.png --frames 5` で起動する。
`sizes` から `clearBufferfv` までの行が `chrome.txt`（Windows の Chrome で同じページを動かした行）と同じで、`compute` 以降の行がすべて `ok` なら合格。`compute` の行は engine だけに出る。
