# glTF Animation Mixer v1

2026-10-20。G5のBlend／Crossfade／Animation Event。既存の[Skin／Clip](gltf-skeletal-animation-v1.md)に追加し、Simulationへfloat姿勢やイベントを自動で書き戻さない。

`GltfSceneAsset.BlendAnimations(a, ta, b, tb, weight)` はローカルTranslation／Scaleをlinear、Rotationを正規化shortest-path Slerpで補間する。片方にないchannelは素材のrest成分を使う。非animatedのmatrix nodeと階層はそのまま保持し、world matrixを分解しない。weight 0／1は元のClip姿勢を返す。

`GltfAnimationMixer` は最大2voice。同じ素材のClipを独立した既存Player時計で進め、`Crossfade(index, seconds, startSeconds)` で切り替える。fadeは再生中のhost dtで進み、Clip速度とは独立。Pauseはfadeと両voiceを止める。速度0はClipだけ停止する。fade完了後はincomingがprimaryになる。切替中の新たな非zero fade／Seekは `ANIMATION_FADE_BUSY` で全状態を保持する。duration 0のcutは切替中も可能。任意数の重ね合わせ、additive／mask、割込み元の凍結pose、State Machineは範囲外。

`GltfAnimationMarker(clip, seconds, name, value)` はゲームが宣言するpresentation marker。glTF coreからイベントを推測しない。最大1024定義、name UTF-8 128byte、時刻0〜Clip.Duration。Advanceのtravel区間 `(previous, current]` を通知し、delta 0／Pause／Seek／Crossfade開始／Restoreは通知しない。最初の位置のmarkerは発火しない。Restart loopでは終点と次cycle始点の別markerを同時に通知でき、PingPongのturnaroundは到着側で一度だけ通知する。reverse／有限回数／複数cycleを同じ規則で処理する。

fade中は両voiceのmarkerを通知し、発火時の補間weightを添える。weight 0は除外、outgoingはfade終了時まで進め、incomingはdt全体を進める。通知順はhost区間内の時刻→primary／incoming→cycle→定義順。同じvoiceの前cycle終点は次cycle始点より先に通知する。`Frame.Events` はその操作だけのimmutable列であり、次の成功操作で消える。ゲームは明示的に読み取り、音声や既存Gameplay Event等へ接続する。上限は既定256／最大4096。走査cycleの安全上限または件数超過は `ANIMATION_EVENT_OVERFLOW` として時計・fade・前回event列をまとめて保持し、黙って落とさない。

Saveは `SKELM001`、素材hash／設定とmarker定義hash、両200byte Player、fade時計／Pause、SHA256を含む。単一voice 329byte／fade中529byte。前回event列は保存せず、Restoreは通知を再生しない。素材・定義・設定不一致、破損、不正な長さ／fade状態は候補を拒否して旧状態を保持する。200byte `SKELP001` は変更しない。同一threadから操作する。`CreatePose`／`Apply` は明示操作で、描画側の候補失敗は従来のowned instanceが保持する。時計進行とGPU適用全体のtransactionではない。

Windowsの独立DLL例と直接関係するCPU検査を両runtimeで確認する。新SDK／Web、GPU Skinning、Root Motion／足接地、State Machine、全game checkpointは別工程。

2026-10-20追補：[State Machine](animation-state-machine-v1.md)の工程で`CrossfadeWithPlayback`を追加した。voiceごとの速度／Loop／有限回数／Reverseを扱い、発火区間も各voiceの設定を使う。共有設定の従来形式を維持し、異なる時計設定は`SKELM002`347／565byteに保存する。旧compiled Mixer49条件と旧保存2組のbyte互換を確認した。
