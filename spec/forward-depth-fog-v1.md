# Windows Forward の奥行き霧

`ForwardDepthFog.Add` はシーン線形色に対し、現在の視点の有効な不透明面の view depth を使用する。Range は near と far の間を smoothstep で補間し、ExponentialSquared は `1 - exp(-(density * depth)²)` を使用する。背景と入力の alpha を保持する。設定を指定した時だけ既存の Color Pipeline に pass を追加する。

骨組みの `ISkeletonPostProcessing.PostSettings` で `new SkeletonPostSettings { DepthFog = new(new(.15f, .24f, .35f), Near: 8, Far: 40) }` を返す。色の変換は author post と tone mapping より前に行う。保存は既存の Cook 済み Color Pipeline を使用する。

半透明層は合成後の色に不透明面の深度で霧を掛ける。材質別参加、半透明の断片固有の深度、材質 GLSL の霧の共通処理は未対応。既存の VolumeFog は引き続き媒質の散乱と消散に使える。
