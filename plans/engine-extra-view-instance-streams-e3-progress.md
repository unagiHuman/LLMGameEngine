# 追加ビューのインスタンス属性 e3

基点は `origin/engine` の `2f6c549cd527359f1f09d56fe118caa2c8a6330c`。基準 SDK は `20261203-182640-2f6c549`。B-4 の `ClearStreamRelease` を独立した `views-b4` と `views-b4-planar` に写した。画面空間反射版は SDK の参照のみを更新した。

視点 1・4・9 は 1920×1080、撮影時刻 5 秒、GPU1 で比較する。基準の stills と連続フレームは `artifacts/stream-comparison/captures/views-b4-baseline`、Immediate の 30 秒計測は `views-b4-baseline-timing` にある。視点 1・4・9 のフレーム間隔の平均は順に 19.680、18.233、16.409 ms。Producer の GPU タイムスタンプも採取した。

平面反射版では B-4 transcript の傾斜面、半解像度、投影 uniform と層の分離を復元した。水の屈折は既存の opaque スナップショットを読む。視点 1 の初回描画は基準 SDK の `TARGET_RENDER_VIEW_INSTANCE_STREAMS` で終了した。記録は `artifacts/stream-comparison/captures/views-b4-planar-baseline-rejection` にある。

## 描画と検査

名前付き属性は主ビューが使う vertex-stage storage buffer に入る。追加カメラは自分の frame uniform と同じ storage を束縛する。意味上の行番号は Object ID で照合するため、主カメラの視錐台や層で除外した物体も反射に映せる。色とオフセットは主ビューと同じ 160 バイトの行を使う。連続した選択は主バッファを直接参照し、非連続の選択は既存の詰め済み行をコピーして、入力と選択が同じ間は保持する。

保持型 Scene の属性は宣言順で配置する。カメラだけの変更で属性値を詰め直さず、連続した編集履歴で配置が同じ場合は変更行だけを検査して更新する。形状・宣言・材質の入力構成が変わって対応を証明できない場合は新しい配置を構築する。公開 API や保存形式を増やさず、既存のインスタンス・材質・層の意味を使う。主ビューだけの経路では従来の配置を使う。

追加ビューの判定では層、反射面自身、読み手除外と空の scissor を考慮する。カメラが動けば入る物体は宣言時の互換性検査に含める。材質そのものが要求する属性は主ビューの契約でもあるため、このビューから外しても主ビューで使う場合は供給が必要になる。

## 追加ビューの互換性

| 診断 | 理由 | Three.js で同じ効果を組む場合 | 対応の費用と e3 の扱い |
| --- | --- | --- | --- |
| `TARGET_RENDER_VIEW_INSTANCE_STREAMS` | 旧実装はビューのフレームに属性バッファがなかった。 | 別カメラで同じインスタンスメッシュと材質を描く。 | 各ビューに属性用 descriptor set を持たせ、主ビューと GPU ストレージを共有した。 |
| `TARGET_RENDER_VIEWS_FORWARD` | Surface Data、Deferred、生成形状や一部の時間処理には同じ追加パスを使えない。分割パス中はオフスクリーンの透明物を扱う色・深度スナップショットがない。 | 同じカメラ描画で通常の alpha blend は可能。独自の G-buffer や屈折の捕捉は composer や別描画で組む。 | それぞれのビューに attachment、屈折／合成パスと履歴が必要。B-4 の水を反射層から外せば屈折は主ビューで成立する。選択された透明物の診断を具体化した。 |
| `TARGET_RENDER_CUBE_TRANSPARENT` | 透過に必要なビュー専用パスを持たない状態で、選ばれた材質がそのパスを要求する。 | CubeCamera で六面を描く。透明の順序と屈折用の render target の費用は各面で発生する。 | 6 面分のパスとサンプリング契約が必要。B-4 の平面反射には不要。 |
| `TARGET_RENDER_VIEW_BASE_COLOR` | 標準色マップの短縮指定はレイアウトが限定される。 | 材質の map に target を指定できる。独自材質なら sampler を宣言する。 | 標準材質すべてへの拡張には各材質 variant の検査が必要。B-4 の名前付き sampler は既存の契約で動く。 |
| `TARGET_RENDER_VIEWPORT_MSAA`、`TARGET_RENDER_VIEWPORT_OUTPUT_EXTENT`、`TARGET_RENDER_VIEWPORT_POST_CAMERA` | 出力ビューポートは主色・深度を共有し、共通の後処理へ渡す。 | Viewport と scissor で独立描画できる。カメラごとの後処理には別の target と合成が要る。 | カメラ別の resolve、寸法変換または後処理が必要。B-4 は独立 2D 画像を読む。 |
| `TARGET_RENDER_VIEW_DEVICE_FORMAT`、`TARGET_RENDER_CUBE_DEVICE_SIZE` | 画像の描画・変換・サンプリングに使う形式や寸法を実デバイスが保証する必要がある。 | WebGL／WebGPU の形式・添付・寸法制限がある。別形式や小さい target は作者が選ぶ。 | 追加形式のレンダーパスと読み取りの互換性を検証する必要がある。B-4 は既存の半解像度 HDR 形式を使う。 |
| `MATERIAL_FIELD_EXTENT` | 名前付きビュー sampler の追加時に材質を組み直すと、既存 field の寸法予算が失われた。 | アプリが field の texture を渡し、ビューの texture を別 sampler に束縛する。 | B-4 の 64×896 の flow field の実行で再現した。既存の寸法予算と材質 ABI を両方保持するよう修正した。 |

## 検証記録

追加した `render-view-instance-streams` は、2D 画像と出力ビューの主ビュー画素との一致、cube への色と属性の反映、拒否の診断と旧画像の保持、sampler 追加時の field 予算を検査する。SDK の独立作例は `examples/skeleton-reflected-instances` にある。

B-4 の等倍画像、短い移動、計測、既定画像と保存・互換の照合、候補 SDK のレシートは共通ルートの `artifacts/extra-views/e3/report.md` と `verified-candidate.json` を参照する。
