# CPU Compose／Cookの計測と検査済み製品の再利用

2026-10-12。標準C#で作るShader／Passの契約を保ち、同じShader製品を次の制作候補でも使うときのCPU再構築を減らす。[対象製品・実測・残務](../plans/live-cpu-authoring-progress.md)。

## 再利用するもの

`ShaderDevelopmentCooker`のpost／material／gbuffer／gbuffer-lightingの4 familyが対象。通常の`LoadFiles`でowned byte、IR、Source、reflection、SPIR-Vの検査を通過したportable packageだけを、privateな検査済みreceiptへ保持する。保持できる型はsealedなengine製Packageの4種類に限定し、作者Module、delegate、collectible Type、GPU handleを持たない。

次の要求でも依存keyを解決し、Shader kind、IR、生成Source／wrapper、ABI、layout等の従来のrequest照合を行う。完全一致なら検査済みの不変Packageを共有し、byteコピー、IR再parse、再emit、reflection再構築、SPIR-V再decodeを省く。候補の型検査、作者のC#行・部品port・resourceのinspectionは現在の宣言から毎回作る。IR hashだけでinspectionやCompose結果全体を使い回さない。2026-10-12の次工程では、成功したSource hash／key／ABIだけを[依存生成契約](live-cook-dependency-reuse-v1.md)の条件で再利用し、通常の依存生成も削減した。

新Cookの初回は従来の実PackagePathを返す。memory／Session hitは従来のportable PackagePathを返す。current working directoryが違ってportable pathが一致しない場合、通常のbyte検査へ戻る。diskから初めて読む外部製品の検査も省かない。

## 所有と容量

current jobと`ShaderCookCacheSnapshot`はそれぞれ、従来の32 entry／64MiBのfile payload上限を持つ。snapshotは実際に使った製品だけをコピーし、検査済みreceiptの不変dictionaryも保持する。別ownerへ渡したsnapshot上でlazy validationや辞書の変更を行わない。

各job／snapshotのreceiptは独立した32 entry／64MiBの論理payload上限を持つ。計上対象はPackageのowned file、decoded SPIR-V word、保持するcanonical IR／reflection／layoutのUTF-16本文である。node、CLR object、dictionary等のoverheadを含む実managed heap上限ではない。receipt予算を超えた製品は通常のbyte検査へ戻し、file cacheの既存容量拒否条件を緩めない。

fileとreceiptのpayloadを別に表示する。current＋snapshotのfile上限は128MiB、receipt上限も128MiBであり、これらの合計の論理上限は256MiBになる。次工程の依存descriptorはさらに各32件／4MiBまでを別計上し、3層のcurrent＋snapshot論理上限は264MiB。不変receiptは共有されるため同一instanceの重複計上があり得る。実常駐メモリの上限ではない。`BeginJob`／明示`ReleaseCookCache`はcurrent fileとreceipt／descriptor、restore sourceを解放する。呼出し側が明示保持したsnapshotの寿命はその呼出し側が管理する。

## 計測の入口

`RenderAuthoringBuildResult.CpuTiming`はCompose、Target compile／shadow検査、Material library作成、inspection、inspectionコピー、Build全体の経過時間を返す。inspectionはCompose内に含まれるため、全項目を足して総時間を作らない。回復可能な失敗でも完了した区間の時間と現在の診断を返す。

`ShaderDevelopmentCooker.InspectCpuWork()`はowner上で累積値のコピーを取得する。`BeginJob`で計測値をresetしない。前後の差を使う。

- `dependency`：key作成に必要な生成Source／wrapper等。
- `memory-load`／`restored-load`：byteからの通常再検査。
- `memory-reuse`／`restored-reuse`：検査済みPackageのrequest照合。
- `product-export`：製品のfile export。`Bytes`は論理コピー量。
- `cold-cook`：新製品のCook。外部compiler実行を含む。
- `snapshot-export`／`snapshot-restore`／`begin-job`：制作jobの境界。

Compiler start／version検査、disk hit／miss／拒否・読込時間は別欄に残す。stage値は入れ子区間と失敗処理を含む経過時間で、threadの純CPU使用時間ではない。receipt数、payload bytes、予算fallback数も公開する。

LiveのReload記録には`authoringCpuTiming`、`cookCpuBegin`、`cookCpuAfterBuild`、`cookCpuReady`を保存する。構造変更の完全候補、互換値の差分、同Device Color Shader交換は従来の分類・失敗旧版保持の契約に従う。

## 固定CPU比較

Liveの`authoring-cpu-benchmark`は明示診断用CLIで、固定C／D／E制作課題を同じcookerで反復する。初回prime、最初の変更、warm変更を分ける。宣言したCPU fixture能力だけを用い、Device／GPUを作らない。

```powershell
.tools/dotnet/dotnet.exe <products>/Engine.GraphicsShowcase.Live.dll authoring-cpu-benchmark `
  --engine-root C:/Users/tiger/UnityProj/LLMGameEngine `
  --output <fresh-output> --variants <C-D-E-source-root> `
  --cook-cache <independent-cache> --rounds 4
```

同clockのPlan／Scene hash、現在のinspection、Source、job／snapshot容量、Compiler回数、current threadの累積割当と退役ALCを記録する。割当量は常駐heap量ではない。CompileとModule生成はCompose／Cookから分け、Snapshot export／cleanup込みのReady時間も別に計測する。

外部Slangの初回Compile、Source／wrapperの依存生成、環境光Bake、Module生成、Main切替、GPU候補のscratch／検査、Session永続復元はこの再利用だけでは解決しない。実制作時間全体や海の60FPSの達成をCPU fixtureから認定しない。
