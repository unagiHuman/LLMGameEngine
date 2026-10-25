# 制作基盤G1 — Scene APIの配布SDK接続

2026-10-19。[49カテゴリの目標](instant-game-capability-roadmap.md)に対し、Source内の使用例から配布SDKへ接続する。公開契約は[Scene SDK profile](../spec/scene-game-sdk-v1.md)。

## 実装

Scene familyとscene-game templateを追加。Scene Graph／Prefab、画像／glTF、Primitive、同じUUIDによる物理／ECS／描画Bindingの10 assembly閉包をCoreCLR／NativeAOT用に含める。Shader compiler不要で使うversion2 default MaterialもSDK内へ同梱する。既存8 profileの参照／package制限を保ち、Sceneの追加moduleは新しい固定profileだけで許可する。

通常コマンドの`eng/engine.ps1 sdk build --output`で、array expressionが一引数として渡される不具合を修正し、変数へのsplatへ変更した。生成toolの依存を拡張し、実際に使うNative restore profileのlockへ合わせた。

## 実製品と検証

通常SDKコマンドから[EngineSdk-v4](../artifacts/instant-game-sdk-20261019/EngineSdk-v4/binary-sdk.json)を出力。9 profile、418 payload file／518,532,903byte、参照Source 2,086file。全payloadの長さ／SHAと閉包を既存validatorで確認した。Source版のScene templateは9条件・tick256で動作した。

最終は[completion receipt](../artifacts/instant-game-sdk-20261019/sdk-completion.json)。[consumer-v1](../artifacts/instant-game-sdk-20261019/consumer-v1/report.json)で、非Source payloadだけをcheckout外の一時directoryへコピーし、空のconsumer NuGet cache・SDK内feedから検証した。engine Source／SDK参照Sourceは存在せず、生成ゲームのCompileは4 file・engine ProjectReferenceは0。

CoreCLRとNativeAOTの両方でゲームを生成／Build／実行。各9条件のSelfCheck、tick256保存→64tick継続と、最初から320tickの全状態byteが一致し、runtime間の状態hashも`18b9aa31…9c18e33d`で一致した。

両runtimeで既定MaterialをSDKからLoadし、Primitive＋外部BoxTexturedを近遠＋移動12枚の実GPUで確認。各14枚・近27,024／遠4,942pixel、native109/109回収・終了allocation0。14枚全てのPNG byteはCoreCLR／NativeAOTで完全一致した。[CoreCLR近景](../artifacts/instant-game-sdk-20261019/consumer-v1/coreclr-gpu/near.png)／[NativeAOT近景](../artifacts/instant-game-sdk-20261019/consumer-v1/nativeaot-gpu/near.png)／[遠景](../artifacts/instant-game-sdk-20261019/consumer-v1/nativeaot-gpu/far.png)。

観察では4つのPrimitiveと追加モデルの表示、距離による縮小を確認した。輪郭のalias・粗い細分やShadowなしの接触は校正例の制限として残す。自然物の参考品質・操作Window・1080p／60FPSを受理した証拠ではない。Modelは静的な装飾表示でColliderを持たない。

既存defaultのgravity-gate-developmentも、同じSourceなしSDKから生成してCoreCLR Build・警告0error0を確認した（実行は今回の対象外）。固定Scene graphへの別直接参照と3本目の参照追加は[2候補を拒否](../artifacts/instant-game-sdk-20261019/profile-rejections-v2.json)。既存8 templateの全runtime／全挙動を再認証したものではない。

## 途中の障害と制限

最初のSDKコマンドは引数転送で終了した。次のsandbox内Restoreは詳細なしのexit1で終了し、通常環境ではengine6 profileを通過した。キャッシュのJunctionという初期説明は誤りで、通常directoryであることを確認した。sandbox内失敗の原因は未確定。

その後の生成tool Restoreは、ILCompiler／RIDとordinary lockの不整合をNU1004で拒否。SDK toolの実profileへlockを合わせて再生成した。途中SDKとログは保持する。

拒否fixtureの初回は空XML要素の取得を誤り、参照が追加されず不正だった。初回receiptをinvalid-fixtureへ訂正し、実参照数を検査するv2を最終証拠とした。SDK Snapshot後の進捗文書・help文言の更新はDLL Build入力の変更ではない。

独立Scene templateの操作Window／InputとWeb host、一般材質map、物理Prefabの統合などは未完。G1全体・49カテゴリを完了扱いにしない。
