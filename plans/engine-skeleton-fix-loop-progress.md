# 骨組みの修正と撮影 W3

Windows の標準ホストは、開発セッションの更新と製品起動の両方で、1 回の呼び出しから複数の視点と tick を撮影できる。作者は `SceneDraw.CaptureView` で視点を選ぶ。描画と History を引き継ぎ、撮影したファイルは `captures.tsv` に記録する。開発セッションの tick は撮影開始時からの相対値で、正の offset は空入力でセッションを進める。既存の単発撮影も使える。

CoreCLR の標準 Cook で生成される C# の識別情報は、内容が同じ場合に限り増分ビルドへ渡す。毎回 SDK と入力の照合、locked restore、Cook、製品検査、通常起動の初回 CPU フレーム検査を実行する。

QUICKSTART とテンプレート README は開発セッションから始める。SDK の手順は `find-api.ps1 -Code scene-capture` で見つかる。固定メッシュの `AddRetainedMesh` は作者が選ぶ。

渓流の修正ループ計測、互換性、統合・公開は共通 root の `artifacts/skeleton-scene-loop/w3/report.md` を参照。
