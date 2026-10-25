# LLMGameEngine：ポン出しに必要な未実装・未整備機能

2026年10月18日時点の [LLMGameEngine](https://github.com/unagiHuman/LLMGameEngine?utm_source=chatgpt.com) の `main`、仕様書、ソースコード、未マージPRを確認しました。

既に存在するECS、物理ソルバー、Shader、Deferred Rendering、Save／Replay、CLI、Captureなどは除外しました。

不足しているのは主に、ゲームを簡単に組み立てるための高水準APIです。

以下では、完全にないものだけでなく、専用サンプルにはあるが一般のゲームから再利用できないものも対象にしています。

判定：未実装＝汎用実装を確認できない／限定実装＝一部機能・特定ゲーム・特定Targetのみ／未統合＝既存の基盤はあるが共通APIとしてつながっていない

## P0：ポン出し基盤として優先する機能

| 機能                          | 現状   | 必要な追加実装                                     |
| --------------------------- | ---- | ------------------------------------------- |
| 1. 汎用GLB／glTF Loader        | 限定実装 | Node階層、Mesh、Material、Textureを一括Import       |
| 2. Scene Graph              | 未実装  | 親子Transform、Attach／Detach、階層更新              |
| 3. 汎用Prefab                 | 限定実装 | 任意Component・子Objectを含むPrefabとInstantiate    |
| 4. 汎用Asset Import           | 限定実装 | PNG、JPEG、Font、Audio、3D素材の共通Cook             |
| 5. Asset Binding            | 未統合  | Render／Physics／Gameplayへの自動関連付け             |
| 6. Primitive Factory        | 限定実装 | Box、Sphere、Capsule、Plane等の簡易生成API           |
| 7. 汎用Input Action           | 限定実装 | 任意Action名、Key／Mouse／Gamepad／Touchの統一        |
| 8. Pointer Picking          | 限定実装 | 画面座標→Object選択→Click／Dragイベント                |
| 9. 標準Camera Controller      | 未実装  | Follow、FPS、TPS、Orbit、Top-down               |
| 10. UI Text／Font            | 未実装  | 日本語、Unicode、文字サイズ、改行、フォント描画                 |
| 11. UI Widget／Layout        | 限定実装 | Button、Panel、HUD、Anchor、Focus               |
| 12. Audio Asset Player      | 限定実装 | WAV等の読み込み、効果音、BGM、同時再生                      |
| 13. Gameplay Event／Trigger  | 未統合  | 衝突・接触・入力とゲームイベントの共通接続                       |
| 14. Gameplay Components Kit | 未整備  | HP、Damage、Score、Timer、Pickup、Door、Goal      |
| 15. Game／Scene Flow         | 未統合  | Title、Play、Pause、GameOver、Retry、Scene切替     |
| 16. Tween／Animation Curve   | 限定実装 | Transformや数値の時間変化・補間・Easing                 |
| 17. Sprite／2D Renderer      | 未実装  | Sprite、Atlas、表示順、Flip、2Dカメラ連携               |
| 18. 2D Physics Kit          | 未実装  | 2D Collider、Trigger、2D Character Controller |
| 19. 汎用Windows／Web Game Host | 未統合  | 任意の独立C#ゲームを同じ仕組みで起動・描画・入力                   |
| 20. 汎用WebGPUゲーム公開           | 限定実装 | 任意ゲームのWASM／Render／Input／Audio統合             |

重要：上記の「未実装」はエンジン全体に関連コードが一切ないという意味ではなく、ポン出しで使える汎用機能として成立していないという評価です。

特に根拠が明確な箇所は次の通りです。

- [GltfImporter.cs](https://github.com/unagiHuman/LLMGameEngine/blob/main/src/Engine.Diagnostics/GltfImporter.cs?utm_source=chatgpt.com)：Node、Texture、Skinningなどを対象外と明記。
- [GameInput.cs](https://github.com/unagiHuman/LLMGameEngine/blob/main/src/Engine.Gameplay/GameInput.cs?utm_source=chatgpt.com)：InputRouterのActionが `drive`／`gate` に制限される。
- [RenderSceneBuilder.cs](https://github.com/unagiHuman/LLMGameEngine/blob/main/src/Engine.Rendering/RenderSceneBuilder.cs?utm_source=chatgpt.com)：World Transform中心のScene API、矩形UI、限定的なLight。
- [WindowsAudio.cs](https://github.com/unagiHuman/LLMGameEngine/blob/main/src/Engine.Gameplay.Windows/WindowsAudio.cs?utm_source=chatgpt.com)：基本的なPCM波形出力が中心。

## P1：幅広いジャンルをポン出しするための機能

| 機能                              | 現状   | 必要な追加実装                                   |
| ------------------------------- | ---- | ----------------------------------------- |
| 21. Skeleton／Rig Import         | 未実装  | GLBのJoint、Inverse Bind Matrix、Skeleton    |
| 22. Skinned Mesh                | 未実装  | CPU／GPU Skinning                          |
| 23. AnimationClip Player        | 未実装  | Clip再生、Loop、速度変更                          |
| 24. Animation Mixer             | 未実装  | Blend、Crossfade、Animation Event           |
| 25. Animation State Machine     | 未実装  | Idle／Walk／Attack等の状態遷移                    |
| 26. Sprite Animation            | 未実装  | Flipbook、Atlas Frame、再生制御                 |
| 27. Tilemap                     | 未実装  | タイル配置、Layer、タイル衝突                         |
| 28. Grid／Waypoint Navigation    | 未整備  | A\*、巡回ルート、移動指示                            |
| 29. 共通NPC Behaviour             | 未整備  | Patrol、Chase、Flee、Attack、Target Selection |
| 30. NPC Perception              | 限定実装 | 視野、距離、遮蔽、音刺激の汎用化                          |
| 31. Character Controller Kit    | 限定実装 | 移動・Jump・Slope・Stepの共通操作API                |
| 32. Projectile／Combat Kit       | 未整備  | 発射、Hitbox、Damage、Cooldown、Knockback       |
| 33. Spawn／Wave Manager          | 未実装  | 時間・条件・範囲によるEntity生成                       |
| 34. Inventory／Item System       | 未実装  | Item Definition、所持、使用、装備                  |
| 35. Dialogue／Choice UI          | 未実装  | 会話、選択肢、分岐、表示                              |
| 36. Audio Mixer／Spatial Audio   | 未実装  | 音量Bus、Fade、3D位置音                          |
| 37. 汎用Light Preset              | 限定実装 | Point／Spot等を共通Scene APIから容易に利用            |
| 38. Transparent／Sprite Material | 限定実装 | Alpha Blend、Additive、透明Sortの共通化           |
| 39. 汎用Mesh LOD                  | 限定実装 | 距離別Mesh切替と最適化                             |
| 40. Asset Hot Reload／再Import    | 未統合  | アセット変更の依存追跡と自動更新                          |

NPCの感覚や魚の行動などは、[River Spear PR #12](https://github.com/unagiHuman/LLMGameEngine/pull/12?utm_source=chatgpt.com) に個別の実装があります。これを共通Behaviourとして利用できる状態とは区別しています。

また、物理Controller・VFX・高度な描画は既存の部品を再利用する方針です。新規の物理ソルバーやRendererを作り直す必要はありません。

## P2：特定ジャンル向けの追加候補

| 機能                              | 優先するジャンル           |
| ------------------------------- | ------------------ |
| NavMesh／Dynamic Navigation      | TPS、RPG、複雑なNPC     |
| 高度IK／Retargeting                | アクション、キャラクター中心のゲーム |
| Vehicle Controller              | レース、乗り物            |
| Gameplay Timeline／Cutscene      | ADV、演出中心のゲーム       |
| Resource／Economy Simulation Kit | 経営、建設、RTS          |
| World Streaming／HLOD            | 広域3Dゲーム            |
| Networking／Replication          | マルチプレイヤー           |
| XR Input／Stereo Host            | VR／AR              |
| WebGL2 Fallback                 | WebGPU非対応環境への配布    |

これらはポン出し能力を拡張しますが、最初の汎用プロトタイプ基盤には必須ではありません。

## 既存機能があるのに、まだ利用できない部分

ここは新機能を開発するより、統合した方が効果的です。

| 既存機能                          | 未完成の接続                       |
| ----------------------------- | ---------------------------- |
| ECS＋Physics＋Render            | Entityと表示・Colliderの汎用Binding |
| LogicRule＋InputRouter         | ゲーム固有ActionからRuleまでの自動配線     |
| Shader／VFX Sample             | SDK同梱とゲーム側からの選択・インスタンス化      |
| Capture＋Inspect＋Replay        | LLMによる自動試遊・修正ループ             |
| Windows Game Host＋WebGPU Host | 任意ゲームの共通公開フロー                |
| Asset Cache＋GLB関連実装           | 汎用アセットImport／Scene登録         |
| Prefab＋Scene Builder          | 任意Componentを持つObject階層の保存・復元 |

[PR #7](https://github.com/unagiHuman/LLMGameEngine/pull/7?utm_source=chatgpt.com)〜[PR #11](https://github.com/unagiHuman/LLMGameEngine/pull/11?utm_source=chatgpt.com) に、一部の共通Host、Pointer、Asset、試遊に関する実装がありますが、確認時点では未マージです。

## 推奨する開発順

01

Scene Graph＋Prefab＋GLB Loader

任意の3Dオブジェクトを取り込み、配置・複製できる状態にする

02

UI Text＋Audio＋Input Action

文字・操作・音声というゲームの基本要素を揃える

03

Gameplay Components＋Event

HP、Score、Trigger、Win／Loseを組み合わせられるようにする

04

Camera＋Tween＋2D基盤

アクション・パズル・2Dゲームへの対応を広げる

05

Skeleton＋AnimationClip

Blender等で制作した人物・生物のアニメーションを利用する

06

NPC Behaviour＋Navigation

敵やNPCを独自経路探索の実装なしで配置できるようにする

07

汎用Windows／Web統合

これらを独立したゲームから共通SDKで実行・配布できるようにする

### 結論

今回の確認では、汎用化・統合の不足を含め、P0が20項目、P1が20項目、P2が9項目 あります。これは機能カテゴリ数であり、独立した49件の新規実装を要するという意味ではありません。

とくに最初の実装対象として重要なのは、汎用GLB Loader、Scene Graph、Prefab、UI Text、Audio、Input Action、Gameplay Components です。

なお、自然言語からGameSpecを作る機能やLLMによる自動修正エージェントは、今回はエンジンRuntimeの不足件数に含めていません。別途、制作エージェント側に必要な機能です。

既存の [LLM Game Generation Roadmap](https://github.com/unagiHuman/LLMGameEngine/blob/main/plans/llm-game-generation-roadmap.md?utm_source=chatgpt.com) のLG1〜LG5と対応付ければ、この一覧をそのまま実装バックログの基礎にできます。