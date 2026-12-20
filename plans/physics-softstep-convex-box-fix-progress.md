# SoftStep：凸多面体が箱をすり抜ける不具合の修正（2026-12-20）

ブランチ `codex/softstep-convex-fallthrough`（engine `f476b449` から）。仕様は [world の spec 15 節](../spec/physics-softstep-world-v1.md)。

## 症状と原因

- J24c の `SoftConvexShape`（cannon-es の `ConvexPolyhedron` も同じ判定）が静的な箱をすり抜け、箱が静的な凸多面体をすり抜け、箱の sensor が通過を見落とす。立方体の凸多面体では起きず、自己試験に箱の上へ他の形を落とす場面が無かった。
- 原因は箱の辺の表の作り間違い（抜け 2 本、重なり 2 本、隣の面の違い）。最初に疑った丸め誤差ではなかった。表だけを直した版は約 119 万姿勢（3 seed）で総当たりの分離軸と全て一致した。

## 確認（macOS arm64、CoreCLR）

| 項目 | 修正前 | 修正後 |
|---|---|---|
| 落下 1,152 回（4 形と箱 × 下の形 × 32 向き × id の順） | 293 回すり抜け | 0 回 |
| sensor と総当たりの比較、5,969 姿勢 | 308 件違う | 0 件 |
| 自己試験 | 上の 2 つが失敗 | 全て合格（numericFingerprint は同じ） |
| 16 場面 × 600 tick の Save の hash（凸多面体なし） | — | 全 tick で修正前と一致 |

速さ（1,000 個、1 worker、tick 51〜250 の中央値、新旧交互に各 3 回）：石だけ 9.98〜10.51 → 10.03〜10.30 ms（hash も同じ）、箱と石を半分ずつ 9.20〜9.35 → 8.71〜8.79 ms、箱の床 9.35〜10.12 → 8.98〜9.04 ms。修正後は worker 1 個と 6 個で hash が一致。

統合前の追加の確認（macOS arm64）：

- NativeAOT：自己試験は全て合格（numericFingerprint は CoreCLR と同じ）。16 場面 × 600 tick の hash は CoreCLR と全 tick で一致。
- JS（cannon-es の入口）：台形の石・箱・球・円柱を 50 個ずつ、trigger を通して静的な箱の上へ落とす。床の下へ抜けた体は 0、trigger は 200/200、worker 1 個と 6 個で hash `55821e01` が一致。

## 未確認

Windows（x64）、JS の物理の検査一式（75 項目、repository の外にあり Mac では未実行）、凸多面体を使うゲームの frame 時間、Windows 用 SDK の公開。

## 互換

凸多面体のある保存（PHYSOFT3）だけ契約 ID が変わる。前の build の PHYSOFT3 は既定で止まり、`SoftLoadOptions.ContinueOlderContract` で読める。他の world の結果と保存は変わらない。

## 見つけた別の問題（直していない）

台形の石（凸多面体）200 個を平面に積んだ山は、3,000 tick（約 47 秒）たっても 154 個が眠らない。修正前の build（engine `f476b449`）でも同じ 154 個で、この修正とは別。同じ配置の箱 200 個は 600 tick までに全て眠る。原因は未調査。

## Mac 用 SDK

`artifacts/mac/engine-sdk/20261220-3cff244-osx-arm64`（commit `3cff2443`、repository の外、公式の公開 SDK ではない）。SDK を参照する小さなゲームで、落下・sensor 200/200・cannon-es の台形の石が箱の上で止まる事・`JS_GAME_SELF_TEST PASS` を確認。
