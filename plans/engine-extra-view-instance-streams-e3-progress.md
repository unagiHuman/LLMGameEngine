# 追加ビューのインスタンス属性 e3

基点は `origin/engine` の `2f6c549cd527359f1f09d56fe118caa2c8a6330c`。基準 SDK は `20261203-182640-2f6c549`。B-4 の `ClearStreamRelease` を独立した `views-b4` と `views-b4-planar` に写した。画面空間反射版は SDK の参照のみを更新した。

視点 1・4・9 は 1920×1080、撮影時刻 5 秒、GPU1 で比較する。基準の stills と連続フレームは `artifacts/stream-comparison/captures/views-b4-baseline`、Immediate の 30 秒計測は `views-b4-baseline-timing` にある。視点 1・4・9 のフレーム間隔の平均は順に 19.680、18.945、16.409 ms。Producer の GPU タイムスタンプも採取した。

平面反射版では B-4 transcript の傾斜面、半解像度、投影 uniform と層の分離を復元した。水の屈折は既存の opaque スナップショットを読む。視点 1 の初回描画は基準 SDK の `TARGET_RENDER_VIEW_INSTANCE_STREAMS` で終了した。記録は `artifacts/stream-comparison/captures/views-b4-planar-baseline-rejection` にある。
