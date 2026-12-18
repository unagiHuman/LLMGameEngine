# J11 箱の接触と処理時間（2026-12-18）

基点 `origin/engine` の `57d344e1`。この枝だけで実装・主要経路を確認した。既定と保存形式を維持。統合、SDK 公開、長期 64 Hz の受理は行っていない。共通 root の `artifacts/physics-j11/report.md` に両 world の比較、失敗の原本と測定条件への案内を残した。

## 再現

Windows x64、Release、CoreCLR。`Engine.Physics.CostProbe` に `--boxes P1flat faces 600 <新規の絶対パス>` を渡す。場面は P0（J5 の格子と回転、40 個/tick）、P0small（4 個/tick）、P0clear／P0smallClear（高さを固定し、格子を広げて接触を除く）、P1／P2（初期回転・ばらつきあり）、P1flat／P2flat（初期回転・ばらつきなし）。P0 系の計測は 120 tick。実行方式は rigid（既定）、faces、resume（半分で Load）、batched。失敗時は exit 2 で接触対・直前状態を記録する。Batched は固定構成なので、追加・削除時に残存 body を引き継いで再構築する。時刻・履歴は連続しない。

## 接触

- 回転なし・水平な箱の四隅が対称に当たるとき、逐次解の一隅目だけで 16 rad/s を超えた。明示選択時には四点分の法線力積を同時に適用し、位置は高さの差で反復してから全接触を再検査する。検査値や既存の Step は変更していない。非対称な接触集合は既存の点解を使う。
- `new DynamicsSettings(new(0, -5L << 32, 0), 0, 0, WarmStart: false)` の離散 primitive（Joint、CCD、sleep、個別材質等なし）で、各 tick に `world.StepWithBoxFaces()` または `session.StepChangesWithBoxFaces()` を呼ぶ。選択は Save に含めない。再生・復元時も同じ tick に指定する。未対応の設定は `DYNAMICS_BOX_FACE_PROFILE`。最小例・拒否と旧状態保持は `Engine.Physics.WorldProbe --case box-faces --variant candidate --runtime CoreCLR --output <新規の絶対パス>`。
- 水平な 1,000 個と 64 個で各 600 tick、通常 2 回と 300 tick 後の復元で全 Save の SHA-256 が一致。初期回転ありは 60 tick 目に body 82 の一頂点が床 2 に当たり、独立計算でも 20.46 rad/s になる。上限の扱いは未決。Batched の再試行だけでも解消しない。

## 時間と互換性

大規模な単純形状でセッション内部の構造変更時に、検査済み候補と実 writer の長さ検査を使う。完全な保存往復は公開編集と、起動時に `ENGINE_PHYSICS_VERIFY_TOPOLOGY_ROUNDTRIP=1` を指定した診断で残す。広域判定の分割、検査結果の再利用、整列箱の接触と cache 照合を短縮した。接触なし 364／3,640 個の Step は交互 3 回の中央値で 23.78→11.22／235.54→104.09 ms。水平 1,000 個は 136.07→82.18 ms。次は構造変更の配列複製と、位置解・検査の接触再生成を減らす。

既存 7 probe の対象範囲で保存・軌道等 25 ファイルが一致。Batched の詳細付き拒否文と mutable-fork の不変 FIFO 共有は基点でも既存検査と合わない。判定は維持した。WorldProbe の 77 項目と新規 64 tick の保存列は CoreCLR と NativeAOT で一致。
