# Sprite Flipbook Clipと再生制御

2026-10-19。P1-26の公開API。`Engine.Assets.SpriteFlipbookClip`と`Engine.Gameplay.Scene.SpriteFlipbookPlayer`を追加し、既存Atlas／SpriteScene／Tween時計を再利用する。[実装・検証](../plans/instant-game-flipbook-progress.md)。

## Clip Asset

`SpriteFlipbookClip(id, keys)`は順序付き`SpriteFlipbookKey(SpriteAsset, Duration)`を最大4096個コピーして所有する。Durationは各frameの表示秒で、有限の1µs以上、clip合計は10億秒以内。任意の可変表示時間と同一Spriteの繰返しを扱う。Spriteのpixel／Pivot／PPU／Samplerは元Atlasに従い、frameごとの再Cookや画像コピーを行わない。

`Uniform(id, atlas, names, framesPerSecond)`は指定順のframe名から等間隔Clipを生成する。FPSは正の有限値、上限100万。`Frames`、`StartTime(index)`／`EndTime(index)`で作者が時刻を確認できる。`FrameIndexAt(seconds, reverseTraversal)`は有限時刻をclip両端へclampし、二分探索でframeを選ぶ。

- 前進は[start,end)で、内部境界の瞬間には次frame。
- 逆方向は(start,end]で、内部境界の瞬間には前frame。
- clipの端では最初／最後のframeを保つ。

`ToJson`／`FromJson(json, atlases)`はformat=`sprite-flipbook`／schema1。id、順序付きAtlas content hash＋frame名＋double表示時間を保存する。descriptorは最大1MiB、Atlas registryは最大32entry。未知／重複field、version差、不足Asset、不正Durationを拒否する。ContentSha256はcanonical descriptorのSHA256。TextureとAtlasは別の不変Asset。

```csharp
var clip = new SpriteFlipbookClip("walk", [
    new(atlas.Get("walk0"), .125), new(atlas.Get("walk1"), .25),
    new(atlas.Get("walk2"), .125), new(atlas.Get("walk3"), .5)
]);
var player = new SpriteFlipbookPlayer(clip, new() {
    Iterations = 0, Loop = TweenLoopMode.PingPong, Speed = 1.5
});
var frame = player.Advance(dt);
player.Apply(scene, currentSpriteHandle);
```

## 再生と境界

SpriteFlipbookSettingsは初期Speed、Delay、Iterations、Restart／PingPong、Reverse、AutoPlayを指定する。既存TweenPlayerをLinearで所有し、新しい時計／thread／timerを作らない。Clip秒はelapsedとcycleから直接求め、float easing値をframe選択へ使わない。時間はpresentationのdoubleであり、任意Target／任意dtでのSimulation bit決定性を保証しない。

Speedは0〜100万の有限値。`SetSpeed`は現在のclip時刻を変えず、後続Advanceのdt倍率を変える。0はPlayingのまま時間を凍結する。負のSpeedは拒否し、初期方向はReverseで指定する。Delayも同じscaled clockに含まれる。非有限／負のdt、倍率後の時間上限超過では旧stateを保つ。

|操作|動作|
|---|---|
|Play|Pausedから再開。Completed／Cancelledからは先頭timelineへ戻って再生|
|Pause|現在のframeとclockを保持|
|Restart|0秒から再生。現在Speedは保持|
|Cancel|現在のframeを保ってCancelled|
|Seek|Delayを含む絶対timeline秒へscrub。現在Speedを掛けない|
|SampleAt|同じtimelineを純粋にsampleし、playerを変更しない|

Iterations=0は時間上限内の無限Loop、正数はtraversal数。PingPongの往復は2traversal。既存Tweenの時間を折り返す方式なので、端のSpriteは両方向の区間で表示される。端frameを除外した並びが必要なら、そのframe列・Durationを作者が明示する。

`SpriteFlipbookFrame`はFrameIndex／SpriteAsset／ClipSeconds／現在Speed／元TweenFrameを持つ。FrameChangedは直前の表示indexから変わったかを示す。同じAssetを参照する別indexも変化として扱う。大きなdtでは現在frameへ直接進み、通過した全frameのcallbackを再生しない。cycle数と一度のcompletion通知は元TweenFrameから読む。Seek／Restore／SampleAtでは過去の通知を発火しない。Animation Event／marker queue・Crossfade／多track blendは後続範囲。

## Spriteと寿命

`Apply(scene, handle)`は現在frameを既存SpriteScene.SetFrameへ渡す。Transform／tint／sort／Flip等は保持する。AdvanceとApplyは明示的な別操作で、clockと対象を跨ぐatomic commitは提供しない。Applyはclockを進めず、古いhandle／別owner／削除後の同名再生成を拒否する。Scene復元後は`Resolve(id)`で現在handleを取り直す。自動bindingやEntity／Physicsの更新を暗黙には行わない。

複数Playerを独立して使える。Clip差替えは新しいPlayerを作って現在Spriteへ適用する。frameごとの寸法／Pivotが異なる場合の輪郭と位置変化は作者定義に従う。Sprite／HUDの既存512quad／32Texture予算、unlit alpha layer・Cameraと資源寿命を変更しない。

## 保存と診断

`FLIPB001`は固定200byte。magic8＋Clip SHA32＋clock設定SHA32＋現在Speed double8＋内側長さint4＋既存TWEEN001の84byte＋payload SHA32。Clip列／Duration／参照Atlasの差、clock設定差、長さ・version・hash、不正Speed・内側clockを全検査してから交換する。失敗時は受理済みclock／Speed／Frameを保持し、成功Restoreは通知を含まないFrameを再構成する。

初期Speedだけが異なる同じclock設定へも、保存した現在Speedを復元できる。Delay／Iterations／Loop／Reverse／AutoPlayは設定契約に含む。Clip／Atlas、SpriteScene、Camera、入力・UI・音声・Physics等は別ownerで、ゲーム全体checkpointではない。

変更・保存・復元・Applyは生成した単一writer thread。Frameは不変観測、ClipとSampleAtは純粋な参照として使える。主な診断は`FLIPBOOK_FRAME_*`／`FLIPBOOK_DURATION`／`FLIPBOOK_DESCRIPTOR_*`／`FLIPBOOK_ATLAS_*`／`FLIPBOOK_SETTINGS`／`FLIPBOOK_SPEED`／`FLIPBOOK_DELTA_TIME`／`FLIPBOOK_TIME_BOUNDS`／`FLIPBOOK_THREAD`／`FLIPBOOK_SNAPSHOT_*`。内側時計の拒否には`TWEEN_SNAPSHOT_*`も保持する。

[独立例](../examples/SpriteFlipbookStarter/README.md)、`eng/verify-flipbook.ps1`／`eng/verify-flipbook-window.ps1`を利用する。配布SDK template・Web、2D Physics／Tilemapは後続。
