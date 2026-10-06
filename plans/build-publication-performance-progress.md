# Build成果物検証の高速化

2026-10-06の「1を最優先でどうぞ」に対応。前工程`ad78a1e`を保持し、`codex/build-speed-validation`へ分岐した。実装worktreeは前工程と同じ`artifacts/worktrees/build-speed`。元checkoutの未確定変更は取り込まない。[計画索引](README.md)、[前工程](build-performance-progress.md)、[契約](../spec/build-product-cache-v2.md)を参照する。関連は制作・Reload・Buildの長期設計と週計画W23/W27/W73/W101。

## 変更と検査境界

- 移動後に検査した完全manifestをaccepted receiptとCoreCLR root bin証明へ共有し、同じ成果物の3回目のhashを省いた。移動前後の完全集合・全bytes比較、呼出しごとのhit検査、Native compiler binと依存obj/binの別観測を維持する。
- treeをhidden/system込みの一回の列挙へ変更し、下降・open前にreparseを拒否する。Ordinal順、stream長、SHA256を保存する。Restoreではobjルートだけをhashするが全subtreeのreparse検査は維持する。
- 同じ入力観測内のdigestをread-lock付きで共有する。成功・拒否ともfinallyで解放し、Build後は新しくSource・工具を観測する。
- 新しい成果物の最初のopen待ちを最大4 workerで重ねる。全file bytesを検査し、失敗したworkerの部分manifestを受理しない。準備は遅延し、warm製品hitには型のCompileを要求しない。
- publicationを入力再照合、製品走査、移動後検査、project状態記録、receipt更新の5工程へ分解する。

## 測定

変更前は`ad78a1e`のhelperへ計測だけを追加したsnapshot。SHA256は`cbf7581fa77b1633df12cee9a6c0be2b3321fdedc52a91e63dac9dc6af561fa8`、原helperのGit blobは`503f2afaf0ec86b103f5b3615dbd6f31c367c51e`。before/afterは同じコピーしたRendering/Vulkan/Showcase閉包と異なるprivate cacheを使い、hostだけの同一comment変更をmtime保持で3回、実行順を交互にする。実hostは引数拒否exit2と出力一致を確認する。GPUは起動しない。

初期`publication-comparison-v1`では単純な重複削減だけでは改善しなかった。変更前全準備中央値12.307秒に対し、変更後12.595秒、publication4.430→4.961秒。結果は保持する。診断`profile-publication-v1.json`ではrootの13 fileの読み取り3.251秒中、主に`File.Open`が待ち、実hashは数msだった。原因となる外部サービスまでは特定していない。この診断だけはv1測定終了後のworking cacheを利用し、独立snapshot測定とは区別する。v1の測定reportと当時の製品は保持する。

最大4 worker追加後の`publication-comparison-v2`は各caseをfresh PowerShellで実行し、初回型準備も含む。MSBuildのbinlog/performance summary付きで全準備中央値13.010→11.935秒、publication4.167→3.195秒。前工程の7.231秒とはログ・process条件が異なるため、直接つながる同条件の値として扱わない。

最終`publication-comparison-v3/report.json`は通常CLIと同じ診断off、fresh PowerShell、固定SDK 10.0.401／Release win-x64／warm NuGetの同条件比較でpassed。3回中央値は以下。Sourceとhelperの実行前後不変、copy bytes、同じ入力key、mtime保持、各実hostの拒否出力一致を確認した。

|工程|変更前|今回|比較|
|---|---:|---:|---|
|成果物検証・確定（publication）|4.312秒|3.118秒|約27.7%短縮|
|GetProduct全準備|12.931秒|12.033秒|約6.9%短縮|
|PowerShell起動・helper読込・結果保存を含む準備|13.607秒|12.599秒|約7.4%短縮|
|MSBuild|7.337秒|7.639秒|この工程の改善は主張しない|

変更なしは単回1.348→1.258秒、両方Restore/Build 0。初回全準備19.658→13.944秒も単回で、cold順序・工具/OS cacheの影響と分ける。編集1では全準備12.931→15.712秒と悪化し、編集2/3だけ短縮した。中央値だけで毎回の短縮を保証しない。前工程の7.231秒と同じ測定process・測定時点ではないため、今回の値へ連続して短縮したと解釈しない。

## 正しさと範囲

`publication-scanner-v4/report.json`は18検査passed。旧scannerとの完全file集合・bytes一致、serial/parallel一致、hidden/system/read-only/日本語/空file、Ordinal順、同mtime同size破損、追加・欠落・読取拒否、worker lock回収、digest lockと新観測、入力Graph成功・拒否時のlock解放、root/ancestor/nested reparse拒否を確認した。

`publication-product-cache-v2/report.json`はCoreCLR/NativeAOTの24検査・14成功実行case passed。前工程の差分Compile/Restore/破損修復/逆依存/fallbackに加え、Core root stateとaccepted manifest一致、移動直後の同mtime bytes変更・追加・欠落の拒否と旧世代/receipt保持、SourceのBuild中変更の拒否、修復retryを確認した。

実CLIは`publication-entrypoints-v2/report.json`でfresh processの`eng/engine.ps1 --help`を2回、exit0・同出力・製品hitとして確認した。v1の実Buildは成功したが、検証側が誤って`help`を渡したためexit2のfailedを保持する。v2はその製品を使った正しい引数の確認で、別のcold Buildとは数えない。

再現入口（いずれも新しいrunフォルダを指定する）:

```powershell
pwsh -NoProfile -File eng/verify-build-publication.ps1 -OutputDirectory artifacts/build-speed/publication-scanner-new
pwsh -NoProfile -File eng/verify-build-product-cache.ps1 -Native -OutputDirectory artifacts/build-speed/publication-product-cache-new
pwsh -NoProfile -File eng/measure-build-publication.ps1 -BaselineHelperPath artifacts/build-speed/publication-baseline/helper.ps1 -Repeats 3 -OutputDirectory artifacts/build-speed/publication-comparison-new
```

BaselineHelperPathは保存した計測付き旧helperの実パスを渡す。別checkoutでは`ad78a1e:eng/private/build-product-cache.ps1`を取り出して渡せる。その場合は旧版にない工程内訳がnullになるが、全準備とpublicationの比較は可能。詳細MSBuildログが必要な比較だけ`-BuildDiagnostics`を付ける。

実装はBuild準備に限定する。GPU/Physics/Shaderの式・品質・予算、未知MSBuildの適格性、世代保持方針は変更しない。全Native engineのcold Compile時間、全verify/GPU、一般MSBuild入力解析、別PC/CI、Console内部の動的Game Build、cache容量管理は別工程。
