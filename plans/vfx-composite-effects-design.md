# 複数Emitterの共有EffectSystem設計

現在のSourceと限定検証は[Campfireの公開契約](../spec/vfx-campfire-v1.md)／[進捗](vfx-campfire-progress.md)を参照する。共有Effect67、統合116確認・3atlas owned／2cold・最新19Pass／4Historyの実720frameを確認した。[実GIF](../artifacts/vfx-campfire/vfx-campfire-final.gif)。以下の未実装表記とAPI案は設計時点の履歴として保つ。

2026-10-09。**本資料は次工程の設計案であり、未実装・未検証。** 単体の炎の初回検証を終えた後、fire＋smoke＋sparksをゲーム側の公開C#で一つのEffectとして制作する。新しいAPI名、packet配置、予算は実装前の提案で、成功件数や性能結果を示さない。

基礎は[全体VFX計画](vfx-gpu-particles-plan.md)、[寿命曲線・HDR炎・形状](../spec/vfx-fire-appearance-v1.md)、[透明Temporal](../spec/vfx-temporal-appearance-v1.md)、[直接Image入力の契約](../spec/vfx-transparent-layer-direct-v1.md)と[確定結果](vfx-transparent-layer-direct-progress.md)。R30／A12の追加工程として、[公開C#の長期設計](../spec/llm-rendering-development-architecture.md)、[UE対応表](../spec/ue-rendering-capability-roadmap.md)、[長期計画](CSharp_LLM_First_Engine_LongTerm_Plan_2026-09-30.md)のSimulation／Presentation境界を維持する。[104週計画](CSharp_LLM_First_Engine_Weekly_Plan_104w.md)のW65／66／70／73／74／75は依存領域であり、この工程の実装済み証拠ではない。

## 1. 制作順と初回範囲

制作順は **単体の炎 → 共有Composite Effect → 魔法弾とribbon**。単体の炎で寿命色／opacity／HDR放射／size／rotation／sway、RGBA atlas、soft intersection、Bloomを検証する。続いて本工程で炎・煙・火花の共通clock／global sort／所有を成立させる。魔法弾のcore＋ribbon＋impact＋aftermathはその次とし、ribbon rendererの接続generation・履歴・Boundsは別に設計する。

|初回の契約案|範囲|
|---|---|
|Emitter集合|1〜3個。安定IDと順序を持つimmutableな定義|
|有限入力|各Emitter最大8section。rate、burst、stop、killの行を含む。旧単一Emitterの最大16sectionは保持|
|固定slot|総capacityは2の累乗、最大128。例：fire64＋smoke32＋sparks32。各partitionは旧Emitterのcapacity検査も満たす|
|GPU所有|一つのowner、共通packetとpacked state、単一Mesh、単一identity WorldのPremultiplied Instance|
|clock|共通Effect clock。Emitterごとの有限命令列とepoch、Effect全体のepoch|
|描画|一つのPremultiplied appearance family。Emitterごとにatlas／寿命曲線／HDR量／soft距離／形状設定を選ぶ|
|Target|Windows CoreCLR／HDR Forward／GPU受付容量1（GPU1）、Extended Profile。既存24Pass／4Historyを維持|

煙と火花の異なる見た目は、同じShader familyの設定と素材で作る。任意の別ShaderProgramを自動結合するAPIや、一つのInstance内でAdditiveとPremultipliedを混ぜる契約は初回に含めない。発光する火花はPremultiplied emissive＋Bloomで制作する。初回の上限を将来のEffectSystem全体の設計上限にはしない。

## 2. 公開API案と変更の境界

以下はsignatureの方向を示す案で、現在呼び出せるAPIではない。

```csharp
GpuParticleEffectEmitter(Id, GeometryOptions, AppearanceOptions, Atlas)
GpuParticleEffectOptions(Emitters, TotalCapacity)
GpuParticleEffectFrame(Time, Epoch, EmitterFrames)
GpuParticleEffectAuthoring.CreateMesh(...)
GpuParticleEffectAuthoring.Build(...)
GpuParticleEffectAuthoring.Material(...)
GpuParticleEffectComposition.WithFrame(frame)
```

OptionsはEmitter列・partition・曲線・素材参照を検査してコピーし、外部の可変配列を保持しない。Frameは定義と同じID集合／順序、有限時刻、全Emitter共通のTime、各epoch／section／counterを一括検査する。`WithFrame`は一つの共有input ShaderDefinitionの値を更新し、部分的なEmitter更新をGPUへ採用しない。

Effect controllerは共通Pause／Resume／Step／Seekと、Emitter ID指定のStart／Stop／Move／Burst／Killを提供する。命令は候補controller群へ適用し、8section制限まで検査した後に一括採用する。既存の16section controllerへ直接命令をcommitしてからEffect側で拒否するとCPU状態が進んでしまうため、snapshot／cloneによる候補交換か独立したtransactionを実装する。

clock／有限命令は値更新。Emitter数、ID順序、partition、capacity、rate・life・velocity・gravity・seed等の構造定数、Material recipe、atlas、曲線の変更は初回では完全候補Cook／交換とする。rate等を将来値更新へ広げる場合、過去sectionの意味と出生velocityを変えない別契約が必要。ゲームのTickと記録済み命令からclockを派生し、GPU結果を権威あるSimulationへ戻さない。

## 3. 共有input packetとparameter予算

RGBA32Fの8×16＝128texel、2,048bytesを一つのpacketとする。32texelずつ4stripeに分ける。

|stripe|内容案|
|---|---|
|0|共通header：clock、Effect epoch、Emitter数、layout識別。残りは予約・0|
|1〜3|Emitter header、rate／kill metadata、8sectionのschedule＋origin。各stripeの使用は2＋8×2＝18texel、未使用領域は0|

scheduleのrate端数、burst ID、kill行、originの意味は既存finite Emitterの契約を再利用する。packet extentとstripe baseだけをEffect用に変える。通常Uniform配列を新設せず、既存の公開scalar／Float4 Uniformを使う。

|共有inputの宣言|最大数|
|---|---:|
|HistoryClockUniform|1|
|NumericHistoryInputのEffect epoch|1|
|Emitter control|3|
|schedule＋origin|3×8×2＝48|
|Uniform合計|53|
|UV inputを含むShader parameter|54／64|

旧16sectionを3Emitterへそのまま複製すると、共通clock・Effect epoch・3control・96section値だけで101Uniformとなり現行64parameterを超える。各8sectionへの限定はこの予算による。全値は一つのinput passへ入り、Appearance hashから除外するNumericHistoryInput roleとclock roleを保持する。

同clockでは、通常の新burst／Move等を前回packet stripeのまま保持し、次のadvanceで受け付ける。Emitter epoch変更は該当stripeを同clockでも直ちに受け付け、他stripeを保持する。Effect epoch変更は全stripeを直ちに受け付ける。受理するheaderと各recordのclock／epochが混在しないaccept式を作る。

## 4. 二つの共有粒子History

Emitterごとの2Historyを足す構成は採用しない。全slotを共有するpacket History1＋packed birth／velocity History1を作り、既存のView Surface／HDR History2を合わせて **合計4History** にする。

固定prefix partitionからglobal original slotをEmitter indexとlocal slotへ変換する。State ComputePairは該当Emitterのstripe／設定を選び、その8sectionだけからlocal ordinalとReplaceOldestを評価する。Birthは出生origin.xyz／time、Velocityはinitial velocity.xyz／global identityを保持する。current Births／Velocitiesは各Ntexel、interleaved PackedStateは2Ntexel。stateのNumericHistory extentとdomainは全Emitterで共通。

状態保持には該当Emitterのepoch、Effect epoch、birth時刻、出生属性、identityを照合する。Cameraだけのcut／projection切替はView Historyだけをcoldにし、粒子stateを保持する。Emitter epochではそのpartitionの旧対応を拒否し、他Emitterの状態を保持する。Effect epoch／新owner／完全候補交換は全coldを優先する。

rewind／長いgap／cold時は、保存された有限timelineからその時刻の出生を解析的に再構成する。Kill行の履歴を単一の最新metadataで置き換えない。位置はbirth＋initialVelocity×ageSeconds＋0.5×gravity×ageSeconds²、shape／swayは同じageから評価する。旧単一Emitterのclock／reset政策は変更しない。

総capacityをpartition合計以上の次の2の累乗にする場合、余白slotはdead／identity0へ固定する。dead頂点のfallbackはunion Bounds内の明示点を使い、world原点がBounds外でもGeometry guardを通せるようにする。

## 5. global identityとTemporal対応

Emitterをまたいで同じlocal ordinalが発生するため、local generationをそのまま透明Temporalのidentityに使わない。Emitter数M、index e＝0..M−1、local generation g＝ordinal＋1に対し、次を使う。

```text
globalId = (g - 1) * M + e + 1
dead = 0
1 <= globalId <= 16,777,215
```

Float32で正確な整数として扱う。各Emitterのtotal birth countは `floor(16,777,215 / M)` 以下に制限する。M＝3では5,592,405、最大globalIdは16,777,215。burst／rateが上限を超える候補は、float／int変換やGPU送信の前に拒否する。capacity128だからcounterが小さいとは扱わない。

globalIdをVelocity.w、Keys、SortedSlots、Correspondence.y、MaterialのTemporal identityへ一貫して渡す。ring recycling／section計算はlocal ordinalを使い、state保持の比較では保存globalIdと候補local generationを混同しない。ID順序／M変更は構造変更でcoldとする。

shapeの乱数はlocal generation＋各seedを使う方針とし、旧単一Emitterと同じ出生patternを保てるようにする。Effect専用helperでglobalIdからlocal generationを正確に復号し、現在shapeと前回shapeの両方へ同じ値を渡す。Materialへ渡すidentity自体はglobalIdを保持する。epochが変われば同じglobalIdでも前回対応は無効。

## 6. combined Geometry、global sort、Material

Centers／Keys、PreviousShape／Correspondence、Rank／SortedSlots、Verticesを全slot共通で一度ずつ生成する。aliveを先にし、同Viewのdepthでback-to-front、同depthではglobal original slotをtie-breakにする。Emitterごとのsort結果を後から連結せず、一つの全体permutationを作る。

最大N＝128の既存O(N²) rank／inverseは、それぞれ最大16,384比較。これは費用の計測対象であり、大量粒子sortやindirectの完成ではない。combined quad meshはN×4頂点／N×6index、最大512頂点／768index／256三角形。32byteのPosition3／Normal3／UV2を維持し、opt-in UVは `x＝2×rank＋corner.x`、`y＝corner.y`。

MaterialはSortedSlots.xのglobal original slotからEmitter partitionを選ぶ。Centers／SortedSlots／PreviousShape／Correspondenceの **4 field** を共有し、Emitter index用の5本目のfieldを追加しない。atlasは最大3本、合計sampled resourceは4 field＋3 atlas＝7／8、Material Texture3／4。実Viewのopaque DepthとCamera入力は既存ABIで扱い、追加Shadow／任意Textureを無条件に許可しない。

一つのShader family内でatlas layout、RGBA2frame補間、half-texel inset、life color／opacity／HDR radiance、metre soft fade、size／rotation／swayを選ぶ。CoverageをPremultiplied ABIで一度だけ掛ける。PreviousShapeとCorrespondenceは原slot domainで読み、旧age・該当Emitter設定・最後に成功したCamera basisから旧点を復元する。reactiveにはatlas進行とlife opacity／HDR差を含める。複数粒子の重なりを保守的に拒否する既存Temporal政策を維持し、一般multi-layer再構築の完成とはしない。

## 7. 初回Sceneの数値予算案

以下はSource契約に基づく見積もり。完成した宣言のInspect／Cookと実allocationで確定し、上限を緩めて収めない。

|粒子Compute|Pass数|
|---|---:|
|共有input packet|1|
|共有Birth／Velocity ComputePair|1|
|packed state|1|
|Centers／Keys ComputePair|1|
|PreviousShape／Correspondence ComputePair|1|
|global Rank|1|
|inverse SortedSlots|1|
|quad Vertices|1|
|粒子Compute計|8|

**宣言Pass合計は粒子Compute8＋直接TransparentTemporal3＋Bloom1＋Tone1＝13。** TransparentTemporal3の内訳はpacked Surface **Compute1**＋resolve Color1＋compose Color1。従って **全Computeは9**、Color Passは4。Forwardのnative Raster／attachment／guard／History store等の実GPU段階を、この公開Pass数へ加算・混同しない。Targetが自動接続するTone／Bloomとsample側の手動Passを二重に作らない。

|予算|案・現行上限|
|---|---|
|公開Pass／Buffer|13／24。粒子Buffer11＋Temporal packed Surface1＝12／24|
|History|Shared2＋View2＝4／4|
|input Shader parameter|54／64|
|Material field／Texture／sampled resource|4／4、3／4、7／8|
|Shader node／Native function|4,096／32の現行上限。Nativeは同じ署名を再利用し、Emitterごとに登録名を複製しない。Materialは約20〜24種に収める実装見込みで、Cook前には未確定|
|Native単体|引数最大16、式4,096文字・開き括弧64以内の現行制約。長い式へ3Emitter処理を連結しない|
|Graph weighted count|13Pass＋4Image＋4History＋Geometry登録1×3＝24／32となる構成案。Imageの実数は実装後の宣言で照合|
|Graph resource estimate|保守的に71／96の見積もり：18＋13Pass＋3ComputePair＋4Image×2＋13Shader＋4History×2＋3Texture＋Geometry1×3＋surface／motion各1。実際のShader／Texture計上とImage数はCookで確定|

N＝128、packet8×16の粒子数値state・生成頂点・guarded頂点の論理見積もりは `480×N＋6,144＝67,584bytes`。内訳はcurrent Birth／Velocity32N、current PackedState32N、packed History read／write64N、6つのslot field96N、生成Vertex128N、guarded Vertex128N、current packet2,048＋packet History read／write4,096。旧同N・packet8×8との差は3,072bytes。static Mesh／index、atlas、descriptor／Uniform、native ImageやView Historyは別に数える。

例えば3本の128×128 RGBA8 Data atlas、mipなしなら素材pixelは196,608bytes。これはShader product／Mesh／metadataを含むowned保存総量ではない。全画面Image／View Historyの追加は計画しないが、最大6回のatlas sampleや3種類の曲線評価が発生し得るため、実ShaderとGPU時間で評価する。

## 8. 実装箇所と旧経路の保持

主な追加はEffect options／Frame／controller／strict snapshot JSON、共有input／state authoring、combined billboard／Material recipe、公開sample、Catalog／Inspect、focused Probe。既存Emitter／Shape／Appearance helperからpureな組み立て関数を再利用する場合は、Effect用overloadか内部関数を追加し、旧呼び出しの評価順を保つ。

旧単一Emitter、Shape=null、InterpolatedAppearance=false／TemporalAppearance=false、旧SpriteMaterial、旧4Pass `Build`のAPI／IR／生成Source hashを保持する。新Effect経路は明示opt-inとし、既存入口へ新しい分岐や入力を無条件に追加しない。保存版・Capability・Catalogの必要な差分は使用時だけ明示する。BackendのHistory上限拡張やRHIの新しいatomic／indirectをこの初回の必須依存にしない。

完全owned保存にはID／partition／設定／曲線／atlas／Cook productと、共通clock／全有限section／各epoch／最後の命令時刻を含める。GPU checkpointは保存しない。別ownerの復元はfinite inputからcold再構成し、未知field／不足入力／不正ID／容量超過をstrictに拒否する。大きな素材を既存保存上限へ収めた証拠は実装・保存確認後に記録する。

## 9. 受入順と独立oracle

1. **単体炎を確定する。** 現在の炎のBuild／focused GPU／保存／短い実画面をrootで確認する。本計画のComposite結果へ合算しない。
2. **CPU／Cookで共有宣言を固定する。** immutable ownership、ID／8section／54parameter／globalId境界、transaction失敗保持、strict JSON／owned resolver roundtrip、13Pass／9Compute／12Buffer／4History、旧IR／Source exact保持を確認する。新GPU検査に進む前にpacket／partition／identityの契約を確定する。
3. **小GPUでschedule／stateを検査する。** 小さな3partitionの独立CPU oracleでrate端数、burst、異なるlife／velocity、local recycling、padding、birth origin／time、globalIdを比較する。同local ordinalが3Emitterで異なるglobalIdとなること、float上限直前と超過拒否を直接確認する。oracleは本体helperを正解として呼ばず、記録済みsectionから別に計算する。
4. **制御とresetを検査する。** smoke Stop後も既存煙が生存し、fire／sparksは継続する。duplicate burstの冪等／conflict、同clock新eventのholdとnext advance、selective Emitter epoch、Effect全epoch、複数Killを含むSeek／gap／cold、Camera cut粒子保持を確認する。拒否候補では全Emitterの旧CPU入力・accepted GPU owner・表示が保持されることを確認する。
5. **小GPUで全体描画を検査する。** Emitter間で交互のdepth、同depth tie、異なるalive／deadを置き、global permutation／原slot対応を独立sort oracleで照合する。3つの識別可能なatlas色・life曲線・HDR量を用い、rankが入れ替わっても素材とidentityが入れ替わらないことを確認する。roll／yaw／perspective／ortho、異なるshape／lifeの前回点、overlapの保守的Temporal拒否、metre intersection、atlas端を検査する。
6. **所有と復元を閉じる。** 4Historyと2つのShared state保持、同frame Geometry／Material前依存、Image／Buffer barrier、通常画像転送0、owned fresh owner cold、候補失敗、成功Fence後のHistory確定、producer／consumer／handle／資源回収を確認する。GPU1契約内でscheduledとcompletedを混同せず、既存2frame所有基盤を壊さない。
7. **実Compositeを制作・計測する。** fire64＋smoke32＋sparks32の1080p Labで独立開始／停止／burst／Kill、移動Camera／roll、遮蔽／交差を再生する。最終同Productの条件を揃え、warm Profileでupdate／sort／Raster／Temporal／全GPU・host・native peakを測り、Captureあり動画とNoProfileを分ける。実動画の見た目、人間受入、数値oracle、費用を別に記録する。

初回の完了条件は、公開C#のみで3Emitterを一つのEffectとして制作し、上記の共有入力／state／sort／保存／失敗保持／回収を既存予算内で検証できること。性能目標はbaseline取得後に固定し、短い平均やhost enqueue throughputをscanout FPS／安定60の認証にしない。LLM制作pilotは同じAPIの作成・変更・故障修正・保存を少数課題で測り、未測定を改善済みにしない。

## 10. 後続と証拠の境界

Compositeの次に魔法弾を制作し、ribbon／trailの連結identityとRenderer、impact event、aftermathを必要順に追加する。大量粒子／scan／atomic／indirect、一般force Update／curl／collision、任意Material合成、複数blend／Instance、一般multi-layer Temporal、GPU2、巨大素材bundle、NativeAOT／SDK／他Targetは独立した残務として保持する。

実装や検証原本はこの工程のSource／Product／入力／Target／条件に紐付けて記録する。旧VFX worktree、単体炎、DirectLayer、並行する描画10.74以降の成功数・速度・回収件数をCompositeへ合算しない。R30／A12／Niagara相当全体、魔法表現全体、配布SDK、一般制作品質の完成を本資料だけで宣言しない。
