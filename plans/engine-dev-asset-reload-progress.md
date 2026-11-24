# game-skeleton の素材差し替え

基点は G3 統合後の `5a2f38fb` と公開 SDK `20261124-034556-5a2f38f`。作業指示は共通 checkout の `plans/engine-dev-asset-reload-workorder.md`。

- `assets/` は製品へ相対パスを保って同梱する。開発中はゲーム側、製品は製品側のスナップショットを `GameAssetCollection` から読む。画像は内容ハッシュと色空間、glTF はシーン選択と依存ハッシュ、HDR は内容ハッシュと Cook 設定で再利用する。
- 素材だけの保存は asset tier で処理する。同じウィンドウとプロセスで候補の描画を検査し、Present が成功してから旧 renderer を退役する。採用時に GPU History をリセットする。素材と C# などの同時変更は従来の候補プロセスへ送る。
- SceneDraw で glTF と環境光・背景をフレームごとに宣言する。骨格付きはゲーム所有の絶対時刻で新しいモデルをサンプルする。既存の Module ペアは HDR Forward を選び、Module がない場合は `skeleton-render-profile.txt` で起動時に選ぶ。通常の既定 Forward は従来どおり。
- 名前付き MaterialModule で `CompileLitMaterial` と `GlslMaterialWithSceneEnvironment` を接続した。製品も同じ Cook 済み program を読み、各フレームの環境入力を与える。

実測・画像・既存互換と SDK 公開の記録は共通 root の [専用報告](../../../dev-asset-reload/report.md) を参照。
