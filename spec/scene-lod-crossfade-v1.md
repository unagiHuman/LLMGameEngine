# Scene LOD crossfade v1

2026-10-22。opaque・固定topologyのGBuffer描画を対象に、旧Meshと新Meshを補完的な8×8 ordered coverageで入れ替える。

```csharp
var state = new RenderSceneLodCrossfadeState(durationMicroseconds: 250000);
ForwardScene selected = state.Apply(scene, groups, timestampMicroseconds);
byte[] checkpoint = state.Save();
state.Restore(checkpoint, currentScene, groups, newTimestampMicroseconds);
```

groupsは既存RenderSceneLodGroupの距離境界／hysteresisを使う。初回とinstance再利用／定義変更では距離で直接選択する。以降は閾値を越えた時に旧Mesh→新Meshを開始し、単調な非負integer時刻の差で進める。同じ時刻で何回描いても進まない。期間は1〜10,000,000μs。全候補を検査後に履歴を交換し、失敗時はclock／選択／経過時間を保持する。

途中で元の段階へ戻るとfrom／targetと経過時間を反転する。マスクの向きは粗い段階を基準に固定し、同じ各Meshの画素集合を保つ。第三の段階への要求は現在のpairが完了してから最新の要求へ遷移する。最大2Meshで、完了／始点では1Meshだけを描く。Clearはclockも破棄し、削除groupは履歴とtransient pairを取り除く。

表示Weightは粗い段階の経過整数から1/64単位へ量子化する。保存するelapsedは元のμs精度を保つ。長い非2冪durationでも、反転時の`1-float`丸めが画素rankをまたがないようにする。

ForwardScene.LodCrossfadeEnabledを所有capabilityとして宣言する。controllerのApplyもこれを設定する。ForwardInstance.LodCrossfadeはPreviousMeshIndex、target Weight、TargetUsesLowerMaskを持つimmutable値。semantic instanceは1つ、Object IDも1つで、private raster workだけ2つに展開する。Native／Webの既存160byte instanceを保ち、normal-rowの未使用W（float index19／23）へ半開coverage区間を渡す。元のsemantic packetではこの2成分は0のまま。Surface値／半精度格納の有限検査後にdiscardし、maskで数値不正を隠さない。Depth／IDは各生存画素で通常のopaque値を書き、重なる内側に二重被覆や穴を作らない。

期間中も全meshを初期ownerで保持し、Cook・GPU資源の生成・画像readbackを通常frameへ追加しない。入力2048semantic instance以内、展開後4096draw instance以内。Webは初期packet10でpair分のinstance capacityを宣言し、再利用する。所有Scene JSONはschema7。legacy scene／packet2〜9はそのまま扱い、opt-inなしの遷移値を拒否する。Forward-only、透明材質、Motion／CPU変形、generated geometry、別GBuffer layerとの組合せは明示拒否する。

影は支配的なMeshを1つだけcasterにする。50%の同値は粗い段階へ固定し、反転時のtie breakも一致する。影自体の連続coverage遷移は今回の範囲に含まない。細かいdither模様は遷移中に見え得る。geomorph／自動簡略化／streaming／全frame60FPSの保証を意味しない。

Saveは`LODXFD01`、duration・clock・ordinal順のsemantic ID／Object ID・定義SHA256・from／target・elapsedと全体SHA256を保存する。little endian、strict UTF-8、最大68MiB。Restoreは完全なgroup集合と設定を検査し、現在のincarnationと明示時刻にrebaseする。1groupの試験保存は122byte。source／GPU画像は含まない。hysteresisの`LODSTA01`保存は独立して維持する。

標準browser-surfaceは250msを使い、右drag＋WASD／QEの移動で自然な遷移を試せる。「LOD遷移をゆっくり確認」は同じcameraで0／25／50／75／100%を表示する。LOD保存／復元は途中の経過時間も対象とし、Host40byteの保存とは独立する。
