# Three.js の視点指定

`new-game.ps1 -Template game-three -Name ThreeViews` で生成し、この `AuthorShaders/ThreeScene.cs` を生成先の同名ファイルにコピーします。指定なしと視点 1 は全景、視点 2 は青い箱の近景、視点 3 は赤い塔の俯瞰です。

CoreCLR の製品をビルドしたら、製品を `--view 3 --capture 1 --out <新しいPNG> --width 1280 --height 720` で起動します。開発セッションでは `dev-game.ps1 update -SessionDirectory <session> -Views '1..3' -Capture <新しいdir>` で 3 枚を一括撮影できます。

視点は animation callback の `new URLSearchParams(window.location.search).get("view")` で読みます。撮影中も同じ場面を使い、カメラの位置・注視点・画角を切り替えます。
