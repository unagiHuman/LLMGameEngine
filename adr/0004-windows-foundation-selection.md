# ADR 0004: Windowsで使う初期数値・GPU契約とG0の未検証

日付: 2026-10-01。状態: Windows x64の初期実装に採用。全PlatformのG0は保留。

ユーザーはWindowsを基点とし、実機詳細・ARM64比較を後回しにしたうえでW4以降の実装を許可した。原計画のMobile Host依存を達成したとは扱わず、Windowsで独立して進められるScene/ECS/CLIを実装する。

## 初期使用を決める範囲

- 数値はW2のchecked Q32.32、Int128中間、nearest ties-to-even、ASCII十進からの厳密変換を使う。契約ID `fix64-q32.32-rne-checked-v1-prototype` と既存fixtureを維持する。Windows両Runtime3155検査の証拠があり、W5以降の限定1軸Scene/ECSへ使用する。3D solver・座標/質量/速度予算・ARM64性能/bit一致の正式契約はまだ決めない。
- GPUはVulkan 1.1 / SPIR-V 1.3、Silk.NET 2.23.0、Slang 2026.19を初期Windows Backendとする。RTX 4070 Laptop GPUで描画・交換・Computeを実行し、CoreCLR/AOTで固定canaryを確認する。他GPU、最低OS、validation layer、swapchainの受入とは分ける。
- GPU/NN float値をSimulationへ戻さない。Computeは1000個のlinear式、24guard、input bit保持の経路確認。モデル・NN op・training・性能予算の受入ではない。
- CoreCLRのmethod更新はW3の限定開発probe。NativeAOTのコード更新は再build/再起動を必要とする。

## リスクの現在値

|項目|判定|根拠と次の確認|
|---|---|---|
|Windows起動/数値/最小GPU|限定範囲で成功|W1〜W4実行証拠。製品の配布/広範なGPU性能は未検証|
|ARM64数値/性能|未検証|同一fixtureのraw比較を実行する。結果なしを失敗や赤としない|
|Android/Quest C# Host|未検証、提供元のexperimental条件あり|固定.NET 10ではAndroid CoreCLRはexperimental。本番採用判断は実機canary後|
|Android NativeAOT|experimental依存、未検証|公式はexperimental/no built-in Java interop。JNI/Host/packagingの成立は別試験|
|Quest OpenXR|未検証|端末/loader/session入力を実機で確認する。Windows ComputeをXR成功へ一般化しない|
|iOS NativeAOT/Metal|未検証|Mac/署名環境の所有は確認済み。Xcode/TFM/packaging/署名と最小起動を確認する|
|既存Shader移行|未検証|資産未提供。新規canaryを移行完了と扱わない|

現在、試したWindows経路の赤リスクはない。未検証Targetを赤と決めない。実失敗/unsupportedが判明した時点で代案・依存工程・人間作業を含む工数を再見積もりする。Mobileの後回しによりG0全体の通過日は未確定で、原計画の104週全体を短縮したと主張しない。

2026-10-01に再確認した提供元資料: [NativeAOT targets/制約](https://learn.microsoft.com/en-us/dotnet/core/deploying/native-aot/)、[.NET 10 mobile runtimes](https://learn.microsoft.com/en-us/dotnet/maui/deployment/runtimes-compilation?view=net-maui-10.0)、[iOS-like NativeAOT](https://learn.microsoft.com/en-us/dotnet/core/deploying/native-aot/ios-like-platforms/)。公式の対応説明は、このプロジェクトのbuild/boot証拠ではない。ページ中の.NET 11情報を固定.NET 10の条件へ混ぜない。
