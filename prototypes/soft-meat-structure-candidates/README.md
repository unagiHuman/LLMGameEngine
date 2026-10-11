# 肉Sampleの処理構造候補

両patchは `fc030521ffc5ba1953fbee28b3820972a9858b29` の
`src/Samples.SoftMeat/SoftMeatJobs.cs`（SHA256 `a5bb8f5cbefe7b2ee4a156a9f97022b1c516b2c70d83d05c13838286464ee921`）へ個別に適用する。
patchを順番に重ねる手順ではない。対象Sourceとpatchのhashは [sources.json](sources.json)。

- [oneway.patch](oneway.patch): 分離済みSliceに主肉の各passのAABBを10個保存し、一方向に公開する。2callback、所有検査、曖昧grab／非対象のfallback、release／acquire、drain後10/10完走確認を含む。6strain＋4barrier、double算式とtet順を維持する。
- [bundle.patch](bundle.patch): 各tetで4ID＋4double質量の48byte不変値を一度読み、7拘束で共有する。各拘束の位置とlambda再読取、除算、加算順を維持する。一方向経路を含まない。

patchは空白のcontext行を含まないcontext 0形式。対象checkoutで上記hashの未編集の基準Sourceを確認してから、例えば `git apply --unidiff-zero --check prototypes/soft-meat-structure-candidates/oneway.patch` で適合を確認し、同じ `--unidiff-zero` を付けて適用する。
適用後は `pwsh -NoProfile -File eng/soft-meat.ps1 -BuildOnly` でWindows CoreCLR SampleをBuildする。

各候補は5シナリオの6809状態・500cut・3000描画入力が厳密一致し、39機能確認と故障検証を通過した。
一方向版は新432項目／10caseと旧fallback290項目／9case、bundle単独版は既存290項目／9caseを確認。
これらの成功は60FPS認証ではない。一方向版の初回の参考測定では改善を確認できず、2回目の終了時には別開発のビルドも検出した。
最終採否・負荷を分離した再測定は [進捗](../../plans/soft-meat-structure-progress.md) を参照する。

通常Sourceは受理済みv7へ復元した。ユーザーから他開発継続中との回答があり、最終比較・採否は他開発終了後まで待機する。現時点の参考測定だけでは、どちらの候補も通常版へ採用していない。

実buildと凍結Source、受理済みv7 Engine3DLL／PDBを再利用した比較製品、raw証拠は
`artifacts/soft-meat-deadlines` に保持する。API／反復／材質／解像度・OS設定を変更する候補ではない。
