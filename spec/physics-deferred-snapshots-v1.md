# ECS・共有ラグドールの保存データ遅延生成

2026-10-09。公開API・保存schema・数値結果を維持し、受理済み状態の保存用byte列とSHA256を必要時に生成する。[実装・確認・費用](../plans/physics-deferred-snapshots-progress.md)。

## 一般ECS

`EcsWorld`は成功した構造編集、FIFO変更、RNG変更、`Step`／`StepJobs`で、候補の意味検査と正確な保存長の検査を完了してから公開する。受理済みStorage identityと保存長を保持し、保存byte列は未生成にする。意味検査、Componentの8192bytes上限、Worldの4MiB上限をSaveまで延期しない。

保存長は旧`ECSWRL01` writerに合わせ、registry、slot/generation、free list、Entity・Component・Field、UTF-8の実byte数、全FIFO command、SHA256を含めて算定する。Componentの上限検査に使っていた一時serializationも、この長さ算定に置き換える。

最初の`Save()`で旧writerとSHA256を実行し、算定した保存長との一致を確認する。成功したbyte列をowner内で保持し、同じ状態の次のSaveでは再生成しない。公開Saveは毎回独立したcaller所有配列を返す。

`Fork()`は独立した可変Storageを作り、受理済み保存長と、生成済みなら変更不能な内部byte列を継承する。Fork自体で保存を生成しない。以後の編集・Stepはそのownerだけのreceiptを交換する。外部`Load`／`Restore`は従来の全hash・schema・canonical検査を維持する。

## 共有ラグドールSession

`RagdollEcsSession.Step`／`StepJobs`は、私有Bridgeで数値Step→全BodyのPose mirror→ECS Step→完全pairの意味・保存長検査→一括公開の順を維持する。公開時には完全pair byte列を生成せず、最初のSaveで旧`RAGECS01` writerから生成する。

Bridgeの数値保存長は、eagerに検査済みの変更不能prototypeと、成功StepのTick・Body／warm cache／Joint state／Trigger pair配列のidentityから算定する。Bridgeで許可しているprimitive discrete subsetだけを対象にし、構造部分の長さはprototypeを使う。変動部分はwarm cacheの旧形式120bytesまたはShape／Material／Test256の128bytesと、Trigger pairの8bytes。Joint position64 envelope、Bridgeのbone mapping・Animation／Recovery state、ECS、root binding、各digestの長さと既存上限を含める。

receiptが成立しない場合や対象外のprofileは従来のSaveで完全検査する。数値receiptは保存Stateではなく、成功Stepで更新し、fresh Fork／Loadには継承しない。成功Restoreでは旧配列参照を解放する。保存形式、反復数、丸め順、Job順序、数値authorityへ新たな状態を追加しない。

SessionのForkはdirtyな状態でもSaveを強制せず、可変Bridge／ECSを独立して所有する。Step後段のECS失敗・容量超過では、元の物理／ECS／FIFO／RNG／保存receiptを保持する。Jobは全完了してから失敗を返す。

## 使用範囲

利用側の呼び方は同じ。試遊ではStepを繰り返し、保存が必要な時点でSaveする。毎Tickの保存を求める通常テストも従来どおり使える。物理の固定64Hzと外側のfixed timestep loopは変更しない。

Sessionの作成、明示編集、Load／Restoreと、独立した`RagdollPoseBridge`の公開Stepは従来のeager経路を維持する。Gameのcommand末尾のSaveも維持するため、1TickずつGame commandを実行する場合の完全pair生成を延期する保証ではない。今回の性能値は共有SessionのStepだけの比較であり、Game／Consoleの応答時間ではない。保存要求時にはbyte生成・SHA・公開copyの費用を支払う。保存できる完全状態や容量予算を小さくする変更ではない。
