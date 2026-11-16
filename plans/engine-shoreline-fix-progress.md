# 水際作例の泡・濡れ・縞

2026-11-16。`examples/coastal-shoreline` の既存の丸い泡が、公開 `FoamDetailTexture.Create` の細胞中心を塗る R と周期 patch に由来することを、テクスチャと CPU 平面画像で確認した。視点 9 の縞は法線・膜・反射・砂 texture を個別に外しても残り、泡の patch を外すと消えた。濡れ 0／1 固定では砂の画素が変化し、0〜20 秒の最大濡れは当初の視点では陸側の画面外まで到達していた。

作例側の公開 texture API で曲がった網を作り、２方向・異なる周期、coverage の減衰、隣接 depth からの footprint／mip を組み合わせた。砂の勾配、濡れ albedo・roughness と乾燥 History を明示。既存泡パターンと既定値は変更していない。４回の調整後も視点 9 に太く長い線、硬い網、水際のぼけと弱い乾湿差が残り、画質は未受理。

`CoastalGeometryComposition.SampleContact` は同じ波・地形・runup／film 設定を使い、呼出側が対応する source UV と world position を渡す。手書きの既存公開 API と視点 2／9 の画像・場の履歴は byte 一致。作例は明示 DeviceBudget から 586,406 byte の DPV7 を保存・復元し開発画像が一致した。0〜60 秒の毎秒で非有限 0、20 秒の泡 0〜0.6687415、濡れ 0〜0.9927066、各 owner は回収。単回の水 Signal 1.048576 ms、場 0.052224 ms、History store 0.009248 ms。長期性能や全視点の認証ではない。

診断、画像、比較条件、各調整、失敗原本と統合・公開の結果は共通 root の `artifacts/engine-shoreline-fix/report.md` を参照。`scene-window` の `dev-game.ps1` は未対応のまま。その他の Target、時間品質、全 frame 60 FPS は未確認。
