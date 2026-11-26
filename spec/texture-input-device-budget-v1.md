# DeviceBudget で大きい画像と文字を使う

`ImageAssetCooker.CookFile(path, decoder: null, deviceBudget: policy)` は WIC で PNG・JPEG の寸法を読み、RGBA8 の入力量を確かめてからデコードする。`ImageAsset.ToTexture` は同じ予算で mip を含む容量を検査する。旧呼び出しは最大 1,024、明示時は最大 4,096 ピクセル毎辺とする。GPU では DeviceBudget の Scene とパイプラインが必要になり、デバイス寸法と確保予算も適用される。

`WindowsTextRasterizer.Cook` は `TextCookOptions.DeviceBudget` から同じ範囲のラスタ寸法と RGBA8 の入力量を検査する。1,024 以下の文字は既存の `TEXTA001` を書く。いずれかの辺が 1,024 を超える場合は `TEXTA002` とし、`TextAsset.FromBytes(bytes, policy)` または `TextAsset.Load(path, policy)` で読む。

SDK の既定のスケルトンでも、Scene とパイプラインの両方で DeviceBudget を宣言して使う。 [DeviceBudget の例](../eng/binary-sdk/examples/device-budget/README.md)
