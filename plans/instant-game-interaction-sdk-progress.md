# 操作用SDKの画面選択・入力記録・Logic接続

2026-10-19。[49カテゴリの実装目標](instant-game-capability-roadmap.md)を継続し、[画面選択](instant-game-picking-progress.md)と[入力記録／Logic](instant-game-input-replay-progress.md)を既存scene-windowへ接続した。[公開契約](../spec/scene-window-sdk-v1.md)。Windows CoreCLR／NativeAOTのSource不要SDKで、実GPUの記録・再生まで確認した限定対応。

## 変更と最初の実行

scene-window-v1／schema11、3 game sourceと11 assemblyの閉包を保つ。Programを共通入力→Pointer選択→同Entity health→Session Step／Camera→Refresh→Logic→Presentへ接続し、SceneGameにgame-owned Score ruleを加えた。物理とhealthは既存Primitive Session、Scoreは独立LogicWorldが唯一のowner。終了時に各ownerの保存と入力を明示出力する。全ゲームcheckpointではない。

左Click／紫cube drag、右dragとWASD／QE／Shift、Space→Score、R→描画登録交換を操作できる。記録した同じAction／Pointer／dt／surfaceを再生し、ゲーム更新を分岐させない。testだけのCamera Resetを廃し、6段階のCamera移動も保存入力から作る。上限時は記録だけを止めてgameplayを続行する。

`direct-coreclr-v1`は最終9engine DLLと既存Platform／Vulkan DLLを参照した独立project。Compile3file／ProjectReference0、Build4.79秒・警告0error0。実GPUの記録28＋再生28Present、health99／Score2／Session429／Logic28、往復drag1／cancel2／overflow4,500、renderer133/133、presenter記録24/24・再生23/23、通常画像転送0を確認。Session／Logic／input／SceneGraphと5PNGの9fileはruntime内で同hash。

記録は実windowをresizeし、再生は記録したlogical surfaceで選択する。再生windowを同じ実寸へresizeしないため、presenterの生成数は一致を要求しない。最終回収と通常画像転送0を両方で確認する。

## SDKと最終検証

保存先は`artifacts/instant-game-interaction-sdk-20261019/`。最終SDKは[EngineSdk-v3](../artifacts/instant-game-interaction-sdk-20261019/EngineSdk-v3/README.md)、集約は[sdk-completion.json](../artifacts/instant-game-interaction-sdk-20261019/sdk-completion.json)。通常の`eng/engine.ps1 sdk build --output artifacts/instant-game-interaction-sdk-20261019/EngineSdk-v3`から作成した。10profile／478payload、546,582,023byte、参照Source2,113file。scene-windowは従来の3game source／11assembly、CLI scene-gameは4source／10assemblyを維持した。

出力の実reportは`artifacts/binary-sdk-export/1f41fc82f96d47f18a11e3c9cbd5ca6e/report.json`。engine各Compileとgeneratorは警告0error0、Scene／WindowのNative profileは対応ILを再利用した。SDKの参照snapshotはexport開始時点で、進捗のconsumer最終結果や検証scriptは後続workspaceの証拠として記録する。7つの新API sourceとraw templateが現在のsourceと同byteであることを集約scriptで検査する。templatesはbinary payloadで、eng／examples／testsは参照source snapshotの対象外。

|検査|保存先|実結果|
|---|---|---|
|Source不要consumer|`consumer-v1/report.json`|checkout外`C:/Users/tiger/AppData/Local/Temp/lgs-7164ca54`へ非Source payloadのみコピー。空cache・SDK内feedから生成し、Engine Source／ProjectReference0、game Compile3file|
|CoreCLR|`consumer-v1/coreclr-*`|Build4.62秒・警告0error0。実window記録28＋別process再生28Present、9SelfCheck、同じSession／Logic／input／SceneGraphと5PNGが全byte一致|
|NativeAOT|`consumer-v1/nativeaot-*`|固定C++工具で実ILC／exe、同じ記録28＋再生28Present。CoreCLRと同じ機能結果、runtime内の9file一致|
|相互再生|`cross-native`／`cross-coreclr`|CoreCLR記録をNativeで、Native記録をCoreCLRで再生。各28Present、diagnostic0、Session／Logic／inputが元の記録と全byte一致|
|配布DLLのCPU回帰|`sdk-cpu-v1`|旧compiled fixtureへSDKのDLLをoverlay。入力／Logic71、picking53、Input／Camera36を再Compileせずpassed|
|profile境界|`profile-v1`|Window11／CLI10の閉包、参照置換／追加／重複の3拒否をBuildなしで確認|
|従来CLI|`cli-regression-v1`|Sourceなし・別の空cacheからCoreCLR生成・4source Compile、9SelfCheck、256＋64tickの再開と連続320tickが同byte。SHA `18b9aa31bffb90498f885ec660baa05cb54a6a7b4657b9b6c01e97559c18e33d`。今回はCLI GPUを再実行しない|

最終Sessionは両runtime・記録／再生／相互再生で6,688byte一致、SHA `73c7569b5f5246142efd26d78d093367e44ebdf344e0408b3a642f79d99eda7f`。Logicは1,125byte、SHA `2d97b26337b79d9a98d2f2b217d37b3f0c0d0fbfd96297f668d6226f0a5fc4ca`。入力は32,768byte、SHA `1055bf1ac5a60195e4af915908c88893ee2159c269f0a495e9c1f80da4ecf543`。集約時はhashだけでなく全byteを直接比較した。

全runでhealth99／Score2／Session429tick／Logic28tick。記録／再生は各1Click／1DragStart／3Drag／1DragEnd／2Cancel、往復と最後のUp、scope付きEntity解決と登録交換、overflow4,500を含む。遠景への6段階移動は実際の保存Camera入力を使う。

SDKの記録／再生／相互再生6runは各28Present（計168）。通常の画像readback／CPU画像転送0。記録と自己再生は各5診断・実readback41,472,000byte、相互再生は診断0。各renderer133/133、presenterは記録24/24・自己再生23/23・診断なし相互再生21/21、consumer handle9/9を回収。live／allocationが0でproducerのexport／process handleも全回収するassertを実行した。

CoreCLRの配布前直接実行と新SDKの5PNGは同byte。CoreCLRとNativeAOT間は選択38pixel／最大55階調、drag38／55、近54／96、移動27／94、遠12／26の差を残した（[実比較](../artifacts/instant-game-interaction-sdk-20261019/image-comparison-v1.json)）。background boundary差は0。float SceneGraphの最終位置もruntime間では同byteでない。CPUのfloat評価／rasterizationの差は候補仮説で、原因特定済みとはしない。

両runtimeのnative1920×1080の近／遠と、途中camera移動画像を実閲覧した。選択marker・drag後cube・3物理形状が近遠を通じて表示され、明確な欠落や突然の切替は見られなかった。影なし・単純plasticの校正sceneであり、接触の自然な陰影や海の参考画質を受理した証拠にはしない。縮小GIFで近景を代用していない。

最初の`EngineSdk-v1`は制限環境の子Restoreがexit1、詳細診断なしで停止した。通常環境の`EngineSdk-v2`は全Compile後、絞ったPATHにGitがなく参照snapshot記録で停止した。必要なGit／PowerShell／System32を含めた`EngineSdk-v3`で通常exportを完了。拒否や失敗を削除せず、旧SDKも上書きしない。承認レビューによる拒否ではない。

再実行は通常SDK buildの後、`eng/verify-scene-sdk.ps1 -Window`。`--self-test --replay`を実行して前述9fileを比較する。集約は`eng/record-interaction-sdk-completion.ps1`。

## 継続範囲

Windowsのsourcefree SDK接続を確認してから、G2の文字／Font・UI・Audioへ進む。Web、実Gamepad／Touch、Camera群、任意素材のbinding、全ゲーム保存・Scene切替、GPU変形／coverageに対応する選択は残る。校正Primitive sceneの表示確認を海の自然な画質・60FPSの受理にはしない。
