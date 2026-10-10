# 制作側が選ぶTemporal guide

公開APIの探索入口。契約・最小例・時間更新・既定保持は[細波Temporal guideの仕様](fine-wave-temporal-guide-v1.md)を参照する。

`TemporalSurfaceHistoryAuthoring.BuildWithGuideNormal`は既存Pack／Resolveの両方で作者のunit WorldNormalを使う。旧`Build`は幾何法線のまま保持する。選択した法線は既存packed Surfaceへ保存する。Depth／exact ID／Motionを置き換えず、追加の全画面Resource／Historyを作らない。

同nearest donorの`PreviousGuide`と同frameの`CurrentIdentity`をappearance callbackから参照できる。`TemporalAppearanceAuthoring.NormalConfidence`は法線変化の下限からHistoryWeightを下げる。このAPIは選択する法線policy自体が従来の幾何法線より厳しくなると保証しない。実Scene結果は[進捗10.77](../plans/ocean-quality-stability-progress.md)へ記録する。
