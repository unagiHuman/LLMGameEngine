# glTF Skeleton／Skin／Clip v1

2026-10-20。G5の最初の範囲として、既存glTF reader・SceneGraph・Forward Mesh更新・Tween時計へ、Joint／Inverse Bind MatrixとTRS Animationを接続する。Windowsで独立DLLゲームから取込・再生・保存復元・実描画を確認する。静的取込の既存defaultと保存形式は維持し、`GltfImportOptions.IncludeSkinsAndAnimations`で明示的に有効にする。

取込は最大32skin・skin当たり1〜32joint、4influence／vertex、64clip・128channel／clip・4096key／channel・全65536key。既存64MiB cooked上限を維持する。JOINTS_0はunsigned byte／short、WEIGHTS_0はfloat／normalized byte／short、IBMはfloat MAT4。省略IBMはidentity。skinに応じたjoint index、共通rootと選択Scene所属、非負weight／正の合計を検査する。weight合計の1からの差が0.001以内なら正規化し、それより大きい差は拒否する。複数influence set・morph・圧縮extensionは明示拒否する。

ClipはTranslation／Rotation／Scale、STEP・LINEAR・CUBICSPLINEを保持する。時間は有限・非負・厳密昇順、channel重複・matrix nodeへのTRS animation・不正Quaternionを拒否する。sample範囲外は端へclamp、rotation LINEARはshortest-path Slerp、Cubicは時間で接線をscaleしたHermiteの後にQuaternionを正規化する。animatedでないTRS成分は元の値を保ち、選択Scene外のchannelは描画poseへ適用しない。

SkinningはpresentationのCPUで行い、Simulation／ECSへfloat結果を戻さない。row-vector表現の`inverseBind * jointWorld`をweight合成してvertexとNormalを変形する。skinned mesh nodeのworldは二重適用せず、instance配置は共通rootへ適用する。新span overloadは1jointを扱い、既存CpuSkinningの旧overloadの契約は維持する。Normalは合成matrixのinverse transposeを使う。特異／非有限matrixを拒否し、destinationは全vertex成功後に交換する。

動くinstanceはgeometryを専有し、同じassetを複数体再生してもposeを共有しない。全mesh／transform更新を既存RenderSceneBuilderのcandidateへstageし、失敗時には前poseとrendererを保持する。静的GltfRenderBindingへskin付きassetを渡すと、bind poseで黙って表示せず明示拒否する。公開Instanceはsingle writer、Disposeでinstance→geometry／materialを回収する。

再生は既存Tween時計のPause／Play／Restart／Cancel／Seek／Loop／PingPong／逆再生を使う。速度0〜1e6、時計の既存上限を維持する。`SKELP001`は200byte、asset／clip／設定と時計をhashで結び、復元失敗時は全player状態を維持する。playerとrenderへのApplyは別の明示操作で、全gameのatomic checkpointではない。

代表成功と重大失敗保持、独立oracleの2joint変形、1joint・integer weight・欠落IBM・非uniform scale・Cubic／QuaternionをCPU検査する。公式CesiumManの19joint／57channelを独立DLLゲームで再生し、Pause／速度／Seek・保存復元・マウスCamera・近遠／短い移動と資源回収を確認する。NativeAOTでも同じ取込・再生と手書きbinary保存を確認する。

Crossfade／Animation Event・State Machine・Root Motion／物理Controller結合、Web と新 SDK template は別工程。GPU 時間、自然な接地・写実品質は個別に測定する。

## Windows Vulkan の GPU skinning

`GltfAnimatedInstance.RegisterGpuSkinned(asset, scene, "actor")` は bind pose と影響を登録し、`ApplyClip`／`ApplyAnimations`／`ApplyAnimationLayers` で更新する。既定の `Register` は CPU のまま。GPU 側も既定 32 関節・4 影響、`SkinDeviceBudget` を選ぶと 256 関節・8 影響。1 関節あたり 64 byte のパレットを使う。Vulkan 所有者は頂点、影響、パレット、変形出力を実際の確保予算に計上する。`InspectGpuSkinning()` でパレット転送量・前姿勢数・compute 時間を確認できる。

色・影・GBuffer が同じ変形出力を使う。motion には deferred の `StandardHalfWithSurfaceUvAndDeformation` と `CpuDeformationMotionAuthoring.Merge` の前回ワールド位置を使う。1 skin は opaque の単一 identity-world draw とし、配置は関節パレットに含める。直前に描画が完了した同じ binding・object・頂点プログラムのパレットを再利用し、履歴リセット・対応の切れ目では前姿勢を無効にする。

特異・非有限な変形は raster 前に `GPU_SKIN_POSE_INVALID` で拒否する。完了済みの Vulkan 所有者で実行する。独自の材質頂点プログラム、他の GPU 変形との合成、WebGPU、Scene Document への書き出しは未対応。保存する場合は glTF とアニメーション状態から binding を再作成する。

準拠する座標／Skinと補間の意味は [Khronos glTF 2.0仕様](https://registry.khronos.org/glTF/specs/2.0/glTF-2.0.html#skins) と [Animation補間](https://registry.khronos.org/glTF/specs/2.0/glTF-2.0.html#interpolation)を参照。
## 明示予算と複数の通常 action

`GltfImportOptions.SkinDeviceBudget` を指定すると、CPU で 1 skin あたり最大 256 joint と `JOINTS_1`／`WEIGHTS_1` を扱う。256 は最大 16 KiB の変換パレットに収めるための上限。32 joint を超えるパレットはヒープに置く。入力予算には読み込んだ逆 bind、姿勢と変換の行列、頂点の影響と候補の頂点・接線を計上する。既定は 32 joint・4 influence。2 セットは合計で重みを正規化し、有効重みで重複した joint を拒否する。

`GltfAnimatedInstance.ApplyAnimations` に最大 8 個の `GltfAnimationAction` を渡せる。各 action の時刻と重みは呼出元が所有する。各 TRS チャンネルの重みを集計し、合計が 1 未満なら rest 値を混ぜる。既存の mixer、crossfade と保存形式は従来の API で扱える。

`ApplyAnimationLayers` と `GltfSceneAsset.BlendAnimationLayers` は同じ 8 action の枠で、レイヤーごとに関節 ID の集合と加算の参照時刻を指定できる。集合を指定すると、その関節自身の TRS チャンネルだけに作用する。子孫への作用は通常の階層変換に従う。通常の混合に続けて、宣言順に移動・拡縮の差分と参照回転からの相対回転を加える。Three.js r187 の `makeClipAdditive` に相当する差分を評価時に計算する。存在しない関節は `GLTF_ANIMATION_JOINT_MASK`、非有限の参照時刻は `GLTF_ANIMATION_ADDITIVE_REFERENCE` で拒否する。
