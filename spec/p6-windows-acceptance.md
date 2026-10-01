# P6 W65〜W76 Windows先行の試験前受入

2026-10-01、ユーザーのP6着手依頼。基点は保存Source `4f2dfd48b48f8b8e2f70e3f1d8cce894197bf438`、引継ぎCommit `5fa7db5`。原計画・旧golden・凍結したW1〜W28証拠を変更しない。Windows x64 CoreCLR/NativeAOTで描画・制作基盤と新規ゲームを実装する。W29〜64の汎用Physics/G5、Metal/Mobile/XR/G6は未実装・未認証。今回の限定物理やWindowsの成功で、これらの前段ゲートや全TargetのG7を完了扱いしない。P7のMLは範囲外。

## 公開境界と描画

CPU契約のEngine.Rendering、Vulkan backend、新しいEngine.GameplayとWindows adapter、engine内部patchなしの別game projectを追加する。GameplayはRendering・GPU・壁時計へ依存せず、既存Fix64 Q32.32でauthoritative Stateを所有する。ゲーム側adapterだけがreadonly raw StateをfloatのRenderWorldへ変換する。GPU/animation/UI/audioのfloatをSimulationへ戻さない。新規moduleはNativeAOTでreflectionによる登録に依存しない。旧renderer/course/reloadの受入は維持する。

W65: Graphはstable pass/resource ID、format、producer、read/write、lifetime、sourceSymbol/shader hashを宣言する。未定義resource、read-before-write、release後使用、duplicate writer、cycle、不正accessを拒否する。compiled barrier planを実commandへ適用し、Shadow depth write→Forward sample、Color/Depth/ObjectId attachment write→Copy→host readを記録する。単一graphics queue・一frame同期を初期契約とし、alias/async computeの実装を称さない。Fence完了前に資源をfreeしない。wait/device失敗はpoison/restart-required。対象mutable/native資源の作成/破棄/liveとDisposeを測り、driver全memoryの保証と区別する。

W66: opaque glTF2 metallic-roughness subsetを明示し、linear baseColorFactor、sRGB base-color texture、linear metallic/roughnessを扱う。GGX distribution、Schlick Fresnel、Smith-Schlick geometry、directional light、ambient、Reinhard tonemap、明示linear→sRGBを使う。固定normal/light/cameraの参照patchを独立CPU式と比較し、RGBA各channel許容8/255以内、NaN/Infなし。material→shader/source/asset/bindingを追える。Shader layoutは固定compilerのreflection/生成契約とC# offsetsを照合する。unsupported glTF extension/material/skinを成功扱いしない。

W67: Desktopのshadow512/PCF3×3、MobilePreviewのshadow128/単tapをWindows上で実描画する。同じsceneのshadow ON/OFF、profile、予算を比較し、影が実depth texture由来と確認する。MobilePreviewはMobile実機ではない。固定fixtureで遮蔽領域の平均luminance差0.03以上、非遮蔽対照の差0.03以内を目標にし、未達を保存する。

W68: 2joint以上のskin、clip補間、blend、inverse bindとweightsをCPU主経路で処理し、skin後の頂点を実GPU drawへ渡す。bind pose、単joint変換、blend0/1/0.5、weight/index/NaN不正を独立式で検査する。skin変更でColor/Depth/ObjectIdの対象geometryが変わり、同じauthoritative Stateは不変。root motion等の物理入力は今回は未実装、無記録のfloat逆流を許さない。

W70: prepared RenderWorld extraction、frustum culling、stable material/mesh/ObjectId sort、実instance drawを保存する。単体draw対instance drawのColor/Depth/ObjectIdを同一GPUで許容比較し、visible/culled countsを確認する。warmup32回後256回のprepared CPU extractionでallocation0 bytesを目標にする。GPU readback・capture・診断のallocationは別集計。Desktop GPU frame p95 16.67msを先行性能目標として記録し、未達でもcorrectnessを改変せず残す。

W74/75: 固定camera/exposure/seedと同じState/Build/assetで実Color RGBA8、Depth D32/D16、ObjectId R32_UINTを取得する。PNGはGPU readback由来。depth範囲・前後遮蔽・object provenanceを独立確認する。RenderGraph/pass profiler、resource last-writer、field provenance、source location/code jump、scene selectionを実画面/packetへ接続する。GPU timestamp unavailableはnull理由を返す。visual compareとbaseline adoptionを別commandとし、新baselineをユーザー承認なしで既存承認baselineへ昇格しない。今回の初回captureはcandidate baselineと明示し、正負fixtureと独立式による受入から分ける。異GPUのbit一致は要求しない。

## Asset・ゲーム・SDK

W69: source SHA、importer版、settings、dependency hash、render/collision cook版を分けたcache keyとmanifestを保存する。独立初回cookのbytes一致、cache hit、dependency一つ変更→対象だけrecook、settings/importer変更→miss、欠損/破損/経路escape拒否を試験する。bounded load/unloadとresource lifetimeを持つ最小streamingを実装する。image/material/mesh/skinへの一般glTF対応を推測せずsupported subsetを列挙する。

W71: 共通action handlerからtitle/play/pause/options/goal/save/resumeを操作できるC#ゲームUIを実装する。実Win32 control routing/paintとGPU GameViewを検証し、人間の可視操作と自動操作を区別する。keyboard/controller/touchのremapping・deadzone・整数量子化・sequenceとlossless記録を検査する。物理controller/touchが無ければunverified理由、pollingの成功と機器操作を分ける。自己生成PCM、game volume/mute、音の種類を実audio adapterへ書き込み、完了/停止を検査する。OS master volumeは変更しない。device不可なら実音未検証を明記。native bufferは完了またはresetによる返却確認後にfreeする。

W72: stable scene/prefab IDs、typed overrides、共通handler、scene transition、save schema/version/hash/互換条件/移行を実装する。全position/velocity/contact-rest/gate/phase/Tick/input cursor/held input/binding/scene/asset情報を保存する。restoreは候補全検証後に交換し、破損・別scene/binding/numeric/versionは旧State/ファイル保持とstructured error。snapshot再開で同入力suffixの全正規Stateが一致。save v1→v2の明示default移行と非対応版拒否を試験する。

W73/76: 新Gravity Gate projectがengine公開APIだけでbuild/publish/配布でき、templateから別directoryへ生成したprojectをCoreCLR/NativeAOTで実buildする。必要content/Shader/設定/依存版/登録表をmanifestで列挙する。実別processでstart→play→clear→save→終了→resume→同Stateを確認する。ゲームにtitle/pause/options/clearがあり、描画サンプルだけを小型ゲーム完了とは称さない。許可した限度のdynamic physicsを使うが、汎用Physics/G5/G6や全Platform G7は未達のまま。

## 限定Gravity Gate物理と凍結oracle

1 dynamic sphere（mass1/radius1/4）とfloor/static AABBだけ。RNG、sphere-sphere、回転剛体、joint、general world/jobはない。sphere-AABBはclosest pointと必要なUInt128 integer square rootを使い、expanded AABBを球接触と偽装しない。sqrtはQ32.32 rawの整数演算・nearest ties-to-evenを明示し、距離/非貫通/対称対照を試験する。範囲・速度・penetrationの不正をcandidateで拒否する。

dt=1/64 raw67108864、gravity=-8、start(-3,3,0)、radius.25、floor y0、gate center(0,1,0)/half(.25,1,1)、restitution0/friction0。順序はrecorded input events→held axis/gate変更→vx+=8*axis*dt（±4 clamp）/vy+=gravity*dt→semi-implicit p+=v*dt→floor/UUID順static contacts→goal。goalはx>=3,y∈[.25,.5],|z|<=.5。freefall: y_n=3-n(n+1)/1024、最初のfloor contact Tick53、y=.25/vy=0。DriveRight: x32=-1.96875、clamp後delta1/16、closed gateは最初Tick56でx=-.5/vx=0、clear不能。gate open event Tick48ならx100=2.28125、最初clear Tick112/x=3.03125。入力を直接改変して不利なcaseを成功にしない。closed/open/reset、100tick比較、160tick観測、save Tick64からsuffix、両Runtimeの全raw Stateを独立oracleで検査する。

## 検証と保存

fixture `tests/p6/fixtures-v1.json`と本書を実装前に凍結する。既存`eng/verify.ps1`へ専用P6受入を追加し、通常locked restore、GPUはroot排他`-Gpu`。毎run新しい保存先、失敗も保持。正式Source commitのfresh cloneと同Source hosted CPU CIを別確認し、CIのGPU/UI/audioは未検証を明記する。Source/Build/全State/Graph/画像/保存物を独立照合し、ZIP全entryを保存する。旧W20 G2未測定/log≤5%未達、他Target未認証を引き継ぐ。

一次資料: [glTF2](https://registry.khronos.org/glTF/specs/2.0/glTF-2.0.html)、[Vulkan同期例](https://docs.vulkan.org/guide/latest/synchronization_examples.html)、[audio buffer返却](https://learn.microsoft.com/en-us/windows/win32/multimedia/managing-data-blocks-by-polling)。
