# Platform目標と現在の証拠

更新日: 2026-10-01（日本時間）。長期計画書§12・22と週次計画W1・W4・W49〜64を基準にする。
目標列は計画、現在列は観測結果。未試験を`unsupported`や成功として扱わない。

## v1目標

|Target|CPU / RID候補|開発/配布Runtimeの目標|検証時期|現在の証拠・不足|
|---|---|---|---|---|
|Windows|x64 / `win-x64`|CoreCLR開発、CoreCLR/NativeAOT実行|W1起動、W3描画、W101〜102再構築/最終試験|W1〜W11のWindows核に加え、W12〜W20のRepository検索と限定診断Alphaを実装。保存Source・fresh clone・CIの実行成否は[W20進捗](../plans/w12-w20-progress.md)で区別する。製品機能/配布品質は未検証。|
|macOS|ARM64 / `osx-arm64`|CoreCLR開発、CoreCLR/NativeAOT＋Metal|W4 canary、W59〜60、W102|2026-12-22：M3、macOS 15.6で、C#の場面をCoreCLRとNativeAOTの窓に表示し自己検査に合格（MoltenVK）。Metal版、別のMac、配布は未検証。[進捗](../plans/engine-ios-port-progress.md)。|
|Linux|x64 / `linux-x64`|CoreCLR開発、CoreCLR/NativeAOT＋Vulkan|月次canary、W63〜64、W102|実機/指定distro/GPU/native build toolsは未確認。|
|Android|ARM64 / `android-arm64`|検証した.NET for Android Runtimeを選定。固定.NET 10のCoreCLR/NativeAOTはexperimentalの別canary|W4、月次canary、W49〜52、W102|Android端末所有はユーザー確認済み。ADB/SDK/JDK/NDKのインストール版を棚卸し。現在ADB接続0台。機種/OS/API level/CPU、.NET Host、署名、起動は未検証。|
|Meta Quest 3|ARM64 / `android-arm64`|C# Android Host＋OpenXR、実機検証したRuntime。AOTは別canary|W4、月次canary、W53〜58、W102|Quest 3所有はユーザー確認済み。OS/接続/開発者設定/loader/SDK/署名/起動は未検証。Stereo/入力/性能試験なし。|
|iOS|ARM64 / `ios-arm64`|Desktop共有logic開発、実機NativeAOT＋Metal|W4 canary、W61〜62、W102|2026-12-22：iPhone 16 Pro Max 1台で、C#のゲーム1本をNativeAOT＋MoltenVKで実行。1912×880で10分間60 fps（35,020コマ中12コマ遅れ）。Metal版、他の機種、TestFlightとApp Storeは未検証。[進捗](../plans/engine-ios-port-progress.md)。|

macOS と iOS の Metal は最終目標。2026-12-20 のユーザー決定により、まず MoltenVK で動かし、描画の共通の層を作ってから、必要なら Metal 版を足す。順番と判断の目安は[専用の計画](../plans/engine-metal-migration-plan.md)を参照。

OSの最低版、指定GPU、Android API level、Runtime版、端末型番はまだ固定していない。RIDは目標識別子であり、その文字列だけでHostやSDKの成立を示さない。Mobileの実際のTFM/packaging方式は選定SDKとcanaryで確定する。

Android NativeAOTの正式対応は外部依存として分離する。計画書に記載されたSDK提供元のサポート状況も、採用時に公式資料を再確認する。iOSでDesktopと同じJIT/Code Reloadを前提にしない。

W4の[ADR 0004](../adr/0004-windows-foundation-selection.md)で2026-10-01の公式資料を再確認した。固定.NET 10のAndroid CoreCLRはexperimental、本番用途の前提にしない。Android NativeAOTもexperimentalでbuilt-in Java interopがない。提供元の対応表をこのrepoの端末起動成功と扱わない。

## Day1とW1の追加作業で観測した開発ホスト

|項目|観測/状態|
|---|---|
|OS / process architecture / RID|Windows build `26200.9550` / display version `25H2` / x64 / `win-x64`。最低対応版は未固定。CPUモデル名は未取得。|
|既存.NET SDK|`8.0.205` x64。今回の採用SDKは別途公式サポートを確認して固定する。|
|既存.NET runtime|`8.0.5`。インストール済みという観測であり、Engine動作試験ではない。|
|Native toolchain|Visual Studio 2022 Community `17.9.7`、MSVC `14.39.33519`。不足していたWindows SDKリンク用libをMicrosoft公式NuGet `10.0.26100.9169`で取得し、NativeAOT publish/起動成功。フルSDKのsystem installではない。|
|採用SDK|`.NET 10` LTS、SDK `10.0.403` / runtime `10.0.14`。公式SHA512確認後workspace内portable導入、`global.json`で固定。両Runtimeの確認は[今回の進捗](../plans/engine-dotnet-10.0.14-progress.md)を参照。システムのSDK8は変更しない。|
|GPU/Vulkan列挙|RTX 4070 Laptop GPU（Vulkan API 1.4.341 / driver 610.78）とIntel UHD Graphics（API 1.3.240 / driver 101.4255）を`vulkaninfo --summary`で列挙。exit 0。loaderは1.4.341。layer manifest registry警告あり、validation layerは列挙されず。描画/Compute性能は未検証。[log](../artifacts/w1/gpu/vulkan-summary.log)|
|AndroidローカルSDK|ADB/platform-tools `35.0.2`、platform android-29/32/33、build-tools 29/30/32/33/36系。NDK/JDKはこのSDKルートでは未確認。|
|Unity同梱Android tools|Editor 6000.6.0f1のSDK platform android-34/36/37.0、build-tools 36.0.0、cmdline-tools 16.0、NDK 27.2.12479018（r27c）、Temurin OpenJDK 17.0.18+8。既存工具の棚卸しであり、UnityをHostにする選定ではない。|
|.NET mobile workloads|固定したlocal SDKにインストール済みworkloadなし。Mobileの正式なSDK/JDK/NDK組合せはHost canaryに合わせて選定・lockする。|
|追加実機 / 署名|ユーザー申告によりQuest 3、iPhone、Android、Mac、Apple署名環境あり。機種/OS/CPU/起動は未検証。現在ADB接続0台。[観測JSON](../artifacts/w1/inventory/adb-devices.json)|

## 実行状態の記録

|対象構成|現在の段階|実行証拠|
|---|---|---|
|Windows x64 / CoreCLR|boots（空Core）|[Day1 report](../plans/day1-report.md): Release build警告0/エラー0、起動exit 0、動的コード=true。|
|Windows x64 / NativeAOT|boots（空Core）|[Day1 report](../plans/day1-report.md): publish、実exe起動exit 0、動的コード=false。|
|Windows x64 / 新規clone再現|同一PC上で確認済み（空Core）|[W1 report](../plans/w1-progress.md): source `2df6116`、新SDK展開、全NuGet cache隔離、両Runtime起動。別PC/hosted CIではない。|
|Windows x64 / GitHub hosted CI|boots（空Core）、hosted環境で確認済み|[CI run 36795773609](https://github.com/unagiHuman/LLMGameEngine/actions/runs/36795773609): source `25d9ccf`、Windows Server 2025、SDK 10.0.401/runtime 10.0.12、両Runtime起動と負の入力確認。source 16件・生成物9件のhash一致。|
|Windows x64 / W2数値候補|Q32.32試作をCoreCLR/AOTで検証|[W2 report](../plans/w2-progress.md) / [CI run 36799122436](https://github.com/unagiHuman/LLMGameEngine/actions/runs/36799122436): source `0826bab`、各3155検査、全観測/全Tick rawがRuntime間とローカル/hosted間で一致。source23件・生成物16件のhash一致。接触SolverやクロスCPU決定性の認証ではない。|
|Windows x64 / W3 GPU・Reload|最小成立性の固定suiteを検証|[W3 report](../plans/w3-progress.md): Commit `4131fa4`のclean source、RTX 4070 Laptop GPU、CoreCLR/AOT各17描画/交換検査、Shader再現compile、CoreCLR method更新/拒否診断。source72件/生成物160件の独立hash監査。window/swapchain/他GPU未検証。|
|Windows x64 / W3 hosted CI|CPU経路の再現成功、GPU未検証|[CI run 36802347851](https://github.com/unagiHuman/LLMGameEngine/actions/runs/36802347851): `4131fa4`、Shader再現/実method更新と非対応診断/描画CoreCLR・AOT build成功。GPU requested=false/status=unverified。|
|Windows x64 / W4〜W10|Windows限定suiteを保存Sourceから検証|[Windows核の進捗](../plans/windows-foundation-progress.md): `3e2f836`のfresh clone、空NuGet cache/新SDK・Slang展開、両Runtime。Compute、正規Scene/ECS/CLI、Win32操作/実GPUの1軸GameView、Component生成、Runtime編集/Reset成功。3D/manual UI/他GPU未検証。|
|Windows x64 / W4〜W10 hosted CI|CPU/生成/buildの再現成功、GPU/GUI操作未検証|[CI run 36811598262](https://github.com/unagiHuman/LLMGameEngine/actions/runs/36811598262): `095ad25`は`3e2f836`からartifact保存設定1行だけ変更。両Runtimeの数値/Scene/ECS/CLI/Component/Runtime編集、Shader/Component再生成、GameView build。source205/生成物638のhash実照合、欠落0、共有204 sourceとCPU State/生成物全文一致。|
|Windows x64 / W11|保存Sourceの同一PC fresh cloneで先行受入|[W11進捗](../plans/w11-progress.md): `e1b2230`、CoreCLR/NativeAOT各116headless・35GPU/UI検査、13 replay・5 course frames・4 depth対照。人間による可視操作、一般接触物理は未検証。|
|Windows x64 / W11 hosted CI|CPU/生成/build再現成功、GPU/UI未検証|[CI run 36822419084](https://github.com/unagiHuman/LLMGameEngine/actions/runs/36822419084): `e1b2230`、欠落/余剰0と全file hashを独立照合。両Runtimeとローカルの1988 course Stateが一致。|
|Windows x64 / W13〜W16|限定Repository APIを実装、受入成否は進捗で管理|固定SDK CoreCLR Roslyn cooker、版と全file hash、UTF-16位置、全文/trigram・stale拒否、型付き限定Graph、budget/cursor付きContext、共通APIのMCP。CoreCLR/NativeAOT queryの全文比較と100k LOC p95を[W20進捗](../plans/w12-w20-progress.md)に保存。|
|Windows x64 / W17〜W20 CPU|限定診断の実装、受入成否は進捗で管理|loss counter付きTelemetry、限定glTF Mesh/Material cook、lossless Replay、prefix再構築Checkpoint、最初のmetadata差Tick0/Gameplay差Tick36、実compiled Build/Source/test/Contextを結ぶ診断Artifact。各Runtimeのlog負荷を機能成否と分ける。|
|Windows x64 / W19〜W20 GPU/UI|別Runnerの実装、受入成否は進捗で管理|Runner processがSimulation/GPUを所有し、versioned IPC/readbackをConsoleへ返す。実Kill後のhidden HWND応答/paint・最終State/Frame/log保持と同Build/Shader/Device bindingを検証する。fresh cloneとhosted CPU CIは[W20進捗](../plans/w12-w20-progress.md)で別証拠とする。|
|その他の目標構成|未検証|実機・SDK・署名棚卸しとcanary待ち。|

記録は以下の意味で区別する。

- `未検証`: 必要な試験を行っていない、または証拠が不足している。
- `unsupported`: 選定構成に非対応である根拠を確認した。
- `builds`: 対象向けbuildが完了した。起動はまだ示さない。
- `boots`: 生成物を対象上で起動した。空Coreの受入はこの段階。
- `functional`: 対象機能を実際に使用できた。
- `validated`: 固定したsuiteと対象構成で受入を通した。
- `production-supported`: 検証証拠に加え、SDK提供元の正式対応と配布条件を確認した。

各実行証拠には日付、source revision、SDK/runtime、OS/CPU/RID、コマンド、対象機/Build、終了結果、Reportへのリンクを付ける。CoreCLRとNativeAOT、AndroidとQuestを一つの成功ラベルでまとめない。

2026-10-01のユーザー指示によりWindowsを先行し、実機詳細と他CPU実行は後回し。共有C#設計・fixture・raw比較経路を維持し、未実行Targetは未検証と記録する。

W12〜W20は[Windows先行の凍結受入](w12-w20-windows-acceptance.md)を用いる。G2の実モデル/token/介入時間/初回原因特定時間/失敗率、未公開30課題、Context全dumpとの比較は未測定。検索p95≤1s/log負荷≤5%の測定目標を機能成功で置き換えない。Roslynの一般MSBuild/全Source Generator binding、Prefab一般Graph、glTF描画、任意ECS/RNGの直接Snapshot、可視human UI/DPI/keyboard、他GPU、ARM64/Mobile、一般接触物理はこのAlphaの受入範囲に含めない。
