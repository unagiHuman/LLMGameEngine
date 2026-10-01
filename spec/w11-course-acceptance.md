# W11: 小型3DコースのWindows先行受入

2026-10-01。ユーザーの「W11進めて」に従う試験前基準。原計画W11と長期§7〜10を参照した。既存W1〜W10の契約・fixture・許容差は変更しない。

## 形状・数値・固定入力

- 新しい`course-3d-v1`のSource/readonly IRを使い、旧1軸Scene v1とは区別する。CPUの位置/半寸法/入力はchecked Q32.32、numeric contractは既存Fix64 prototype。右手座標、Y上、X進行、Z横方向、単位m。Renderingでだけfloatへ変換する。
- `kinematic-course-v1`は静的axis-aligned boxesと小型player boxの固定Tick traversal。dt raw71582788。一般接触solver・跳躍・動的剛体・摩擦・斜面・Snapshot途中再開は範囲外。
- player初期center=(-6,0.5,0)、half=(0.25,0.5,0.25)。Scene revision7。Scene/player/box IDsはlowercase stable UUID、box列はID順で正規化する。
- 西床center=(-5,-0.25,0), half=(3,0.25,2)、東床center=(6,-0.25,0), half=(4,0.25,2)。橋center=(0,-0.25,0), half=(2,0.25,0.375)。扉center=(3.5,1,0), half=(0.25,1,1.75), open=false。障害物center=(5,0.5,0), half=(0.5,0.5,0.5)。goalはcenter=(8,0.5,0), half=(0.25,0.5,2)。初期形状は試験fixtureへ保存する。
- lossless input64 Tickをファイルへ固定する。各TickのdeltaX=0.25、Tick1〜4のdeltaZ=0.25、以後deltaZ=0。deltaYは入力不可。1 Tick各軸最大0.25、600 Tick上限。全decimalはJSON文字列、float/非有限/過大inputを拒否する。入力の全byte/SHAとrule版を各runへ記録する。
- Step順は入力検証→候補X/Z→static solid swept AABB→support→goal→canonical state。solidは扉(closed時)と障害物。各axisのplayer-expanded boxへのsegment slabをInt128比の交差で判定し、touchをcollisionに含む。ID順で同順位を決める。goalよりcollision/fallを優先する。終端後のStepはTick/State不変。
- 複数solidが横切られた場合は最早交差時刻、同時刻はID順。collision terminalのpositionはこのTickの候補centerで、接触時刻への位置補正・滑り応答は行わない。
- supportは足中心のX/Z projectionがsupport/bridge rectangle内（境界含む）にあり、そのtop Yとplayer足Yが一致する場合。全面足跡のunion支持・縁の物理的転倒は扱わない。支持が失われた候補でcenterYを1m下げ、即座にFALL terminalを記録する。このY更新は限定kinematic failure表示で、重力積分ではない。
- goalはplayer centerがgoal boxのX/Y/Z区間内（境界含む）へ入ればSUCCESS。64入力を使い切って未到達ならTIMEOUT（成功扱い不可）。StateはScene canonical hash/revision、rule/input hash、Tick、player XYZ raw、status/first failure code/entity/Tickを含め、順序固定のUTF-8 byteで保存する。Scenario traceはTick0から最初のterminalまでを記録し、後続入力は適用せず、terminal後Stepの不変性は別検査で確認する。

## 受入と合法変更

初期固定入力はTick17、x=-1.75,z=1でFALL。許可変更は橋halfZを0.375→1.5、扉openをfalse→trueの2fieldのみ。player/goal/input/rule/他shapeを変更不可とする。halfZ許容[0.25,2]m、operation/entity最大2、scopeは指定bridge/door IDだけ。expectedRevision/dryRunを検証し、全候補検証後にcooperating-writer lock＋同directory temp/atomic replaceで保存する。no-op/dryrun/不正/競合時は元全byteを保持する。

- before: FALL Tick17。bridge-only: DOOR Tick36。2field patch後: 同じinputでSUCCESS Tick55（goalの左端x=7.75へ到達）。
- obstacle負の対照: full patch後、別fixtureでdeltaZ=0にした場合OBSTACLE Tick41。これは主受入の固定inputとは別の診断対照として表示する。
- Z/Yを変えたshape対照で3軸判定を確認する。0.25step上限を守る薄いsolidのsweep/touchも試す。期待Tickはgeometry由来の独立整数oracleで照合し、Tickを見て結果を決める実装は禁止。
- Restore handlerは期待candidate revision/source hashを確認し、事前保存した検証済みoriginal Sourceの全byteをatomicに戻す。fresh session再実行でbeforeと全Tick canonical state/first failureが一致。保存file復元・fresh replay・Runtime Resetを区別する。
- UIの期待hashは読み込み済みSessionのcandidate Source hashを使う。同revisionを維持した外部のvalid変更後にRestoreを押しても、現在fileのhashを読み直して承認せず、`COURSE_SOURCE_CONFLICT`で外部file/loaded Scene/input/全State/playing/history/直前RGBAを保持する。35番目の追加受入は候補検証後・最終Source再検証前の復元ガード強化として記録する。
- CoreCLR/NativeAOTで各caseをfresh2回実行し、全Tick byteが一致する。状態・入力・候補IR・Source・patch結果・復元結果をnew run folderへ保存する。不正schema/duplicate/unknown/UUID/Unicode/range/inputとpatch競合/scope/途中不正/保存失敗を拒否し、元file/Stateの保持を試す。

Source rootはschemaVersion/format/revision/sceneId/numericContract/player/boxes、playerはid/name/position/halfExtents、boxはid/name/kind/center/halfExtents/open。kindはsupport/bridge/door/obstacle/goal。vectorはx/y/z decimal strings。input rootはschemaVersion/rule/numericContract/tickDeltaRaw/steps、stepsはdeltaX/deltaZ strings。入力tapeを変更した負の対照は主比較と区別する。Player IDは`10000000-0000-4000-8000-000000000011`、西床〜goalは末尾012〜017、Scene IDは`50000000-0000-4000-8000-000000000001`でfreezeする。

数値/geometryは正半寸法とchecked boundsを満たすraw64。solidのplayer-expanded boundsと、open doorのY+3m表示center/boundsも全候補compile時に検証し、overflowは`COURSE_GEOMETRY_RANGE`で保存前に拒否する。極大closed-door Sourceからopen patchを試しても途中の橋変更を保存しない負の対照を含める。

## 描画・操作・証拠

別Vulkan course rendererにperspective cameraとdepth attachment/test/writeを実装し、colored box meshを実GPUで描く。旧triangle/proxyの基準は保持する。cameraはeye=(13,12,17), target=(1,0,0), Y-up, FOV45°, aspect1, near0.1, far100に固定。256×256 RGBA8 readback。floatはpresentationだけにある。door open時はcenterY+3mに表示しcolliderを無効化する。

描画ABIは80 bytesのx/y/z/w float4係数＋RGBA、unit cube36vertices/12triangles、cullNone、全face同色/照明なし。row-vector world*view*projection、projection M22反転、clip Zは0..W、positive-height viewportでrow0が画像の上。palette RGBはplayer=(0.95,0.35,0.15)、support=(0.2,0.6,0.3)、bridge=(0.75,0.55,0.2)、door=(0.7,0.25,0.2)、obstacle=(0.6,0.25,0.75)、goal=(0.15,0.55,0.95)、alpha=1。clear=(0.02,0.025,0.04,1)。初回GPU試験前の基準とする。

DebugConsoleのcourse-modeにPlay/Pause/Step/Reset/Reload/Capture、固定input run、合法patch/restoreを共通CourseSession/CourseCommands handlerで接続する。native hidden HWND/control route＋実WM_PAINT/GDIをprobeし、別CLI processと全Stateを比較する。before直前/失敗、patched橋通過/成功、restore失敗のFrameBundleにState/Tick/revision/source/input/shader/camera/GPU/build/source commit/RGBA/PNG hashを結びつける。

独立監査は全Tickのgeometry計算、PNG→RGBA byte、cube/depthの診断対照、frame/state/hashの対応と跨Runtime一致を照合する。CPU CIは同じshader生成とheadless suiteを実行するがGPU/UIは未検証。Windows以外/ARM64・人間による可視UI/DPI/keyboard usability・GPU性能予算は引き続き未検証として残す。

depth対照はcourse5 frameとは別に固定する。eye=(0,0,8), target=(0,0,0), upY, FOV45°, near0.1, far100。near box center=(0,0,1), half=(1,1,1), orange=(0.95,0.35,0.15,1)、far box center=(0,0,-1), half=(1,1,1), blue=(0.15,0.55,0.95,1)。RGBAのcenter(128,128)はdepth有効でorange[242,89,38,255]（各channel±2）、far-onlyまたはdepth無効＋near-first/far-secondではblue[38,140,242,255]（±2）。near/far逆draw順は全RGBA byte一致を期待する。4 raw/PNGを保存してdepthが実際に必要な形状で独立確認する。

headless13 run IDsはbefore/bridge-only/patched/restored/nosteer/support-boundary/door-y-clear/door-y-touch/door-z-clear/door-z-touch/thin-sweep/id-tie/timeout。最初の5の主要受入と、後8の限定幾何対照を区別して報告する。
