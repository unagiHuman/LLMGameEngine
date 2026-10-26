# Batched Jointの既準備対角値共有

2026-10-15、親`2aff1d3`。[契約](../../spec/physics-batched-joint-diagonal-v1.md)。MakeRowが成功して返したsoftness前の対角値を、Ball3／Hinge5項のblock準備で再利用する。既存Inverse領域を行準備～反転だけのscratchとし、追加配列／field／ScalarRowサイズ増加を避ける。

**通常採用を見送った。** [結果](../../plans/physics-batched-joint-diagonal-progress.md)／[集計](results.json)／[試作patch](reuse.patch)。平均はragdoll1 +1.15%、ragdoll4 +10.01%、chain43 −2.29%。全体の安定利益がなく、通常Physicsは親と同じ。数値・保存・再開・拒否保持は合格した。

off-diagonalの両方向metric、softness検査と加算、対称化、反転、fallback、limit行、API／保存／dt／反復／品質は維持する。既存block配列の確保はconstructorへ前倒しされ、coldの構築費が消えたという変更ではない。

## 再現

`verify.py`は前工程の[共通比較器](../physics-batched-octagon-reuse/verify.py)を使い、親commit／数値2file／CLI prefix／保存先を差し替える。baseは通常source、reuseだけにprivate source内でpatchを適用する。auditは通常sourceがbaseであることを確認する。新しい絶対directoryを指定する。Buildとengineは直列。

```bash
export JOINT_DIAGONAL_ROOT=/absolute/new-private-directory
export JOINT_DIAGONAL_RAW=/absolute/new-raw-directory
export JOINT_DIAGONAL_SDK=/absolute/dotnet-10.0.401/dotnet
export NUGET_PACKAGES=/absolute/cached-nuget/packages
python3 prototypes/physics-batched-joint-diagonal/verify.py freeze
python3 prototypes/physics-batched-joint-diagonal/verify.py build base
python3 prototypes/physics-batched-joint-diagonal/verify.py build reuse
python3 prototypes/physics-batched-joint-diagonal/verify.py run base verify base-verify
python3 prototypes/physics-batched-joint-diagonal/verify.py run reuse verify reuse-verify
python3 prototypes/physics-batched-joint-diagonal/verify.py run base cost cost-a1
python3 prototypes/physics-batched-joint-diagonal/verify.py run reuse cost cost-b1
python3 prototypes/physics-batched-joint-diagonal/verify.py run reuse cost cost-b2
python3 prototypes/physics-batched-joint-diagonal/verify.py run base cost cost-a2
python3 prototypes/physics-batched-joint-diagonal/verify.py audit
```

225入力、通常Physicsの2fileだけを変える。common consumer／Coreをpinし、実行製品はPhysics DLL／PDBだけ異なる。各cost reportは3条件、各warm16＋measure16、全Step準備を含む。計時列にはBody getter／Save／oracle／JSONを挟まず、LastStatisticsを時計外でcopyする。全Tickの完全Save SHA256／24統計／品質は別の完全再現列から出力する。同版のLoad／Fork suffixと計時最終対Replayは全bytes比較、旧新各Tickはhash比較。

cloudにPowerShellがないため、通常PowerShell verifierのBatchedProbeへPythonから直接接続する。private Linux cached restore、Release／AOT解析有効、CoreCLRだけを実行する。Windows用lock／SDK／cache／DLL／測定原本をGitへ含めない。Windows／GPU／NativeAOT／SDK配布／他CPU／長期性能の確認ではない。

初稿Scalar検証gateの失敗原本を残し、条件を正規の実行行へ修正して全10条件を再確認した。通常Physicsは変更せず、共通Probeの再build後も両Physics DLLが不変と確認してからABBAを開始した。最終結果を探す反復測定は行っていない。
