# 物理側の統合引継ぎ 2026-10-05

物理側の現作業は実装・検証・資料確定を完了した。新規実装と検証を区切り、Commit／branch変更は行っていない。共有checkoutは `codex/deterministic-physics-plan`。未コミットの描画変更は保持し、独断の全体Commit／resetはしていない。統合担当の標準lock修正・統合Build・main反映は以下の限定snapshot受入と別工程である。

## 最新の受入

- [Load性能と原本](physics-controller-load-performance-progress.md)：実Console CoreCLR93.961→48.542秒、NativeAOT102.559→52.993秒。外部全履歴・幾何検査、codecと完全保存を維持。12report／1,909 runtime検査＋script54、4別PID128Tick、SDK8 CoreCLR、画像一致、正常5 owner計525／525・live／allocation0。全履歴コストにより現在も数十秒かかる。
- [制作接続](physics-mutable-controller-development-progress.md)：直前のGame／Lab／SDK8・Console／Reloadは2 source段階で10,248検査・10別PID128Tick・85全bytes比較。公開SDK8の通常closeは別21、旧SDK7 CoreCLRの公開起動／close回帰は別33。これらを最新4 authority sourceの同一source全matrix再検証とは扱わない。
- [Session v15](physics-mutable-controller-progress.md)：可変地形・Capsule寸法／質量CAS、Ground／段差／保留床targetの完全ownerと単一64Hz Step。直前数値受入8,200検査・4別PID128Tickは専用進捗の範囲であり、今回全旧suiteを再実行したものではない。

最新統合原本は `artifacts/controller-load-snapshot-v1/artifacts/load-v2/report.json`、SHA256 `e6aca048d9bf1621767e4404fd6d1dd02a3a8cdfa9ebd7ca7f4a39ab22086dfb`。補足受入は `artifacts/physics-controller-load/acceptance-v1/report.json`、SHA256 `05cabf1c0b7dc62b9c4cb4cd50d2b9829d26ec1d5bde87a88f3593157694fec1`。task11 sourceの元workspace／測定snapshot一致と、4再開の12全bytes比較117,220,922bytes、旧製品／shader／原本の137file監査を確認した。参照監査にはbaseline開始後の事後pinを含むことを明記する。

今回の4 authority sourceはMutableControllerSession、MutableControllerSnapshot、MutableControllerGame、CapsuleControllerWorld。source hash・計測frontend／Probe／helperを含む11fileの範囲は `artifacts/physics-controller-load/acceptance-v1/task-sources.json`、SHA256 `888f949a17034bc554c52c3913c88c665d084b577b7a1bb324147f2f1a8fcc84` に確定した。仕様は[証明再利用・計測契約](../spec/physics-controller-load-performance-v1.md)。私有検証は固定したRendering依存source snapshotを使い、元workspaceの別描画laneを再認証していない。

## 保持する失敗・制約

最新 `load-v1` はverification-only binary offset誤りでfailedのまま保持し、成功した変更前結果だけをhash付きで継承した。初回wire測定のdebug環境不足、補足監査helperの変数衝突／集計nullも失敗原本を残した。直前の60秒Console timeout、共有Source guard中断、公開close初回失敗は制作進捗の履歴を保持し、正常資源回収や全工程成功へ混ぜない。

static／並進kinematicの単一直立Controller profileで、dynamic押し返し、回転床、一般Controller／Joint混在は残る。Capsule内部の追加proof最適化、長期・大規模性能、ARM64／他Target、全旧回帰／G5／fresh clone／CI／正式保存点を今回受入していない。描画と物理をmainへ統合した製品の受入は、統合担当の新Build・検証・保存点で確定する。
