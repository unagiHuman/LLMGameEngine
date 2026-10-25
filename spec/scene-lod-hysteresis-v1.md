# Scene distance LOD hysteresis v1

2026-10-22。`Engine.Rendering`のCPU選択。Windows／WASMで同じC#を実行する。

```csharp
var groups = new[] { new RenderSceneLodGroup("sphere",
    ["sphere", "sphere-medium", "sphere-low"], [15, 25], hysteresis: 1f) };
var history = new RenderSceneLodState();
ForwardScene selected = history.Apply(scene, groups);
byte[] checkpoint = history.Save();
history.Restore(checkpoint, currentScene, groups);
```

距離はLocalCenterをWorld変換した点とCamera.Eyeのworld単位。初回は従来通り、境界と等しい距離を遠い段階にする。以後は現在の段階から、遠ざかる時は`boundary + hysteresis`以上、近づく時は`boundary - hysteresis`未満で切り替える。±1なら15の境界で外向き16以上、内向き14未満。段階を複数飛ばす移動も1回のApplyで解決する。中間計算はdoubleの距離二乗を使う。

幅は有限・非負かつ最初の境界未満。1段階だけなら0。旧4引数constructor、2引数SelectLevel、static RenderSceneLod.Applyのシグネチャと距離だけによる選択は保持する。幅0のstateful選択は全previousLevelで旧選択と一致する。previousLevelを直接渡すSelectLevel overloadも公開する。

履歴はcaller所有・単一thread。最大4096group、各group1〜8mesh。Applyはscene全体と全group参照を事前検査し、完成したcandidateを検査後に履歴を交換する。失敗時は入力sceneと受理済み履歴を保持する。ObjectId／SourceEntityId／MotionIdentity／mesh列・境界・中心・幅を照合し、instanceの再利用と定義変更で初回選択へ戻る。MotionIdentityを持たない手書きinstanceは、再利用時のObjectId更新をcallerが管理する。指定から消えたgroupは削除する。Clearで全履歴を破棄する。

Saveはordinal順のID、ObjectId、選択level、定義SHA256を含む`LODSTA01`形式。全体SHA256付き、little endian、厳密UTF-8、最大68MiB。source／mesh／GPU画像は含まない。Restoreは完全なgroup集合・定義・ObjectId・level・length・checksumを検査し、現在sceneのincarnationへ明示的に結び直す。新builder／別processにも復元できる。異なるinstanceや異なるLOD設定へ黙って適用しない。不正候補の復元はatomic。

標準`browser-surface`は幅1の3段階選択を利用する。境界への近景側／遠景側からの接近、LOD履歴の保存／復元ボタンを備える。従来のHost checkpointは40byteのまま、LOD履歴を別に保存する。全game／全Scene checkpointへの自動統合は含まない。GPUには既存mesh IDの変更だけを渡し、通常の画像readback／毎frame Cook／GPU資源生成を加えない。標準のopaque照明も既存の幾何法線付きreceiver-plane補正を明示的に利用する。

crossfade、dither、geomorph、自動簡略化、streamingは別項目。切替回数を抑える実装であり、閾値を越えた瞬間の輪郭の段差は残る。
