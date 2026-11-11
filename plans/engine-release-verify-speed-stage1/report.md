# 最終検証と ZIP の時間：区切り 1

## 対象と方法

基点は origin/engine の 0fbcaa87、公開 SDK は 20261111-075813-0fbcaa8。B-1 は別の場所へコピーし C# 17 ファイルの原本一致を確認、SDK 参照だけを変更した。2本の transcript を確認し、1本目は tool 呼び出し417件中にこの最終検証の該当 command がなく、2本目から抽出したコマンドを `transcript-commands.json` に保存した。リポジトリ内の要約・段別集計・抽出結果は `plans/engine-release-verify-speed-stage1/evidence/`、生ログは `artifacts/engine-release-verify-speed/stage1/` にある。実際の最後の作業は B 独自 `scripts/build-product.ps1` → `scripts/verify.ps1` → `scripts/package-zip.ps1` であり、SDK の build-game／verify-game／package-game を直接実行した記録とは区別する。前者は CoreCLR build、ゲーム独自 Cook、NativeAOT publish、製品一覧と hash、全監査、ZIP 圧縮と展開後の再検証を含む。SDK wrapper を使った比較も別途測る。

各計測の時間・CPU・GPU lock・他 Build 観測は `timing-summary.json`、細分化は `timing-segments.json`、生の sampled load と process／イベントログに保存する。短い process の推定区間と実測時間を区別し、サンプル間の別 Build を検出できない可能性がある。GPU 待ち時間は処理時間に含めない。

## 修正前の主な観測

| 条件 | 秒 | CPU % 最小〜最大 | GPU lock | 他 Build |
|---|---:|---:|---|---|
| B Build 1回目 | 251.17 | 0〜70.30 | 所有 | 未観測 |
| B Build 2回目 | 83.58 | 8.13〜43.07 | 所有 | 未観測 |
| B 完全検証 1回目 | 952.57 | 0〜41.79 | 所有 | 未観測 |
| B ZIP・展開後検証 1回目 | 298.38 | 0〜39.41 | 所有 | 未観測 |
| 新規ゲーム NativeAOT Build 初回 | 63.35 | 0〜41.82 | 所有 | 未観測 |
| 新規ゲーム warm Build（失敗した測定を再実行） | 17.32 | 12.52〜28.88 | 所有 | 未観測 |

B の1回目は cold 条件で、最初の CoreCLR Build 151.73 秒。2回目でも Shader の1製品を約30.7秒かけて Cook した。B 完全検証1回目は10視点等の CLI 約322.79秒、B 自作 audit 約567.18秒、stats 約32.17秒、UI 約27.17秒。audit 自身の報告は20,886 frame・565.26秒。2回目も全条件に成功し、audit 20,886 frame・599.09秒。B ZIP 1回目の個別診断は圧縮0.86秒、ZIP readback 0.64秒、展開0.85秒、両方の hash 0.63秒。別途保存した各計測の CPU は約15〜18%、lock は他者所有、他 Build 未観測。この診断は ZIP 全行程と独立した内訳であり、残りは主に元の B による12回の GPU 撮影と UI である。

同じ入力で作った B の NativeAOT 実行ファイルは13,542,400 byteで11 byte異なり、PE 時刻も違った。未変更ソースを根拠に製品全体が同一とみなして監査結果を再利用できない。元の B スクリプトは JSON に失敗を書いても process 自体は 0 を返しうるので、測定用の別 adapter は元の pass 内容も確認する。

## 診断維持の再検討

初回候補は明示予算に伴い cache の退役動作も選び、互換既定の容量超過診断が変わり得ると判明したため、初回候補は採用しない。既存明示 C# 予算は従来どおり退役し、flow オプションでは従来のメモリ件数・量・永続容量の診断を保持するよう修正し、別 SDK で再測定する。以下の after1／after2 はこの修正前の試作結果である。

## 安全性と候補

同一のゲーム独自 PowerShell 内で複数 SDK Build を行う場合に限り、Windows で SDK 全 payload を読み取りハンドルで保持し、全 hash／一覧検査を1回行い、子 process の既存 receipt を同一実行内で共有する入口を追加した。追加・削除などは既存 inventory 検査を通し、不一致なら全量検査へ戻る。ハンドルを得られなければ receipt を渡さず従来の子側全量検査を行う。実行をまたぐ再利用、ゲーム監査、製品 hash、ZIP の検査の省略はしない。ハンドル保持中の上書き・削除、書込可能な mapping の競合、同サイズ・同 mtime の SDK 改変、SDK 検査後のファイル追加を各 fixture で拒否確認した。

B の game-owned Cook に対し明示の `-ShaderCacheFileBytes 2097152` を選んだときだけ、既存の予算付き cache を別のゲーム所有 cache root に使う入口を追加した。互換既定1 MiB、明示のコンストラクタ予算優先、他のメモリ／容量総枠、不正値拒否、元の cache root の非変更を確認した。Shader の通常 `-O2`、iteration 製品拒否、content hash／ABI の検査を維持する。

壊れた製品、試行用 Shader、展開後 ZIP の改変は、修正前・候補経路でいずれも拒否された。`negative-fixtures.json`、`negative-final.json`、`sdk-addition-result.json`、`sdk-corruption-result.json`、`cache-budget-fixture.json` と失敗原本を参照する。今回の SDK 全量検査共有は温かい状態で常に速くなるわけではない。公開 SDK に対する2回の全量検査は3.48＋3.57秒、candidate wrapper は 8.31秒だった（各々 lock 他者所有、CPU は `timing-summary.json`）。SDK Build 内ですでに共有済みの新規ゲームに wrapper を重ねる効果は主張しない。

追加 binlog 診断で B の `IlcCompile` 12.15秒、`LinkNative` 0.83秒。親の publish 30.10秒、CPU 12.26〜41.12%、GPU lock 他者所有、別 Build 未観測。GPU の B 検証と同時実行したため、診断側と SDK 経由 B 検証側の双方で並行条件を明示する。新規ゲーム無変更2回目の target は IlcCompile 約0.01秒、LinkNative 約0秒と再利用されていた（親 Build 18.50秒、CPU 11.28〜31.33%、lock 所有、別 Build 未観測）。

公開 SDK の B `verify-game` に元の全検証を adapter から接続した追加測定は1046.01秒、CPU 0〜40.95%、lock 所有、別 Build と重複。前後の製品 hash は一致し、両端の hash 時間は0.68／0.72秒、CPU 9.35／38.37%、lock 他者所有、別 Build 未観測。新規ゲーム2回目の全検証は8.73秒（CPU 3.75〜28.67%、lock 所有、別 Build 未観測）、ZIP と展開後検証は16.68秒（CPU 13.37〜26.99%、同）。`negative-candidate.json` では候補 SDK そのものによる破損・iteration・改変 ZIP の3件とも拒否。

候補初回は B Build 99.68秒（CPU 7.46〜38.14%、lock 所有、別 Build 未観測）、新しい budget namespace の Cook 43.720秒。生成した `coast.dpv` は公開 SDK の前後で同じ SHA-256 `358cc131fe1c40b59e64da787e57b9aa03beff62f555ca37347b3229361d2b85`。新規ゲーム候補初回 Build 50.67秒（CPU 0〜40.96%、lock 所有、別 Build 未観測）は SDK 切替に伴う NativeAOT compile を含み、初回全検証8.90秒（CPU 5.72〜25.37%、lock 所有、別 Build 未観測）で製品前後 hash は一致した。

候補の B 無変更2回目 Build は46.58秒（CPU 9.39〜37.33%、lock 所有、別 Build 未観測）、前の公開 SDK 2回目83.58秒（CPU 8.13〜43.07%、lock 所有、別 Build 未観測）より37.00秒短い。ゲーム自身の Cook 表示は30.714秒から1.342秒。元の `cache hits` 表示は process 内 memory hit のみで disk hit を数えないため、表示 `0 cache hits` を disk miss と解釈しない。候補の Shader package は修正前・候補初回・候補2回目で同一 SHA-256。公開 SDK 2回目の結果と namespace 初回を混ぜない。
候補 cache 内で旧1 MiB上限を超える `post.comp.spv` は1,177,884 byte。過去の1,173,236 byteは別 SDK／別 run の参考値であり、今回の値と区別する。

候補 B の1回目は完全検証1021.12秒（CPU 0〜40.21%、lock 所有、別 Build 未観測）、ZIP・展開後307.33秒（CPU 1.23〜30.61%、同）、どちらも成功。完全監査と ZIP のゲーム固有 GPU 実行は今回短縮していない。新規ゲームの候補1回目 ZIP は17.91秒（CPU 10.97〜33.41%、lock 所有、別 Build 未観測）、候補2回目 Build は17.90秒（CPU 14.36〜36.11%、同）。修正前の新規ゲーム初回 ZIP 再測定は17.17秒（CPU 9.59〜29.24%、同）で成功した。

診断修正版の source Build は成功。`budget-preserve-source3.json` でメモリ件数・メモリ量・永続 entry 数の上限診断を確認し、flow では退役せず既存 entry 256個を保持すること、既存の明示 C# 予算では退役が従来どおり有効であることを確認した。GPU 上の試作検証と CPU Build が重なったので、対応する時間は負荷ログを参照する。
試作 B 2回目は完全検証1008.04秒（CPU 0〜99.90%、lock 所有、別 Build 重複）、ZIP 266.27秒（CPU 11.44〜40.92%、lock 所有、別 Build 未観測）で成功。試作新規ゲーム2回目は完全検証14.13秒（CPU 11.37〜26.08%、lock 所有、別 Build 未観測）、ZIP 17.56秒（CPU 9.88〜28.89%、同）で成功。これらは診断修正前の実測である。

診断修正版 SDK の DLL 自体でも `budget-preserve-final.json` と `cache-budget-fixture-final.json` により容量診断・既定値・明示予算の優先・不正入力拒否を確認し、`negative-production-candidate.json` により破損製品・iteration Shader・改変 ZIP を拒否した。診断修正版 SDK は非公開の作業フォルダに生成し、公開 SDK は変更していない。

## 診断修正版の再測定

診断修正版 SDK 生成は673.11秒（CPU 3.98〜100%、lock 所有、別 Build 未観測、compiler server の活動可能性あり）。B 1回目 Build 56.62秒（CPU 0〜55.38%、lock 所有、別 Build 未観測）、Cook 1.894秒。2回目 Build 43.92秒（CPU 4.18〜42.39%、lock 所有、別 Build 未観測）、Cook 1.382秒。公開 SDK の無変更2回目83.58秒・Cook 30.714秒との差はそれぞれ39.66秒・29.332秒。1回目から試作で生成した同一入力の別 namespace cache を再利用した warm 条件で、cold は試作の43.720秒を参考記録として区別する。B の修正前・診断修正版の1／2回目 `coast.dpv` はすべて同じ SHA-256 `358cc131fe1c40b59e64da787e57b9aa03beff62f555ca37347b3229361d2b85`。

新規ゲームの診断修正版 Build は初回54.55秒（CPU 10.08〜36.02%、lock 所有、別 Build 未観測）、無変更2回目17.00秒（CPU 7.37〜25.99%、同）。初回は SDK 切替による NativeAOT compile を含み、公開 SDK の warm 2回目18.50秒との単純な初回比較はしない。新規ゲーム初回の完全検証は8.60秒（CPU 9.17〜51.92%、lock 所有、別 Build 未観測）、製品の検証前後 hash は一致した。
B 2回目の SDK 全量検査は1回（SDK 1507ファイルの共有ロック約0.216秒、全量照合約4.489秒）、子 Build の receipt 一致2回。公開 SDK の元の B Build は全量検査2回。時間は B Build 全体の同じ CPU／lock 条件に含む。独立の小規模比較では wrapper の方が遅い条件もあったため、SDK 共有単独の確実な短縮とは判定しない。
修正版 B 1回目の完全検証は1001.99秒（CPU 0〜44.83%、lock 所有、別 Build 未観測）、ZIP・展開後検証は314.13秒（CPU 0〜22.39%、同）で成功。2回目の ZIP・展開後検証は311.79秒（CPU 0〜25.79%、同）で成功し、2回目の完全検証は下記のとおり成功。修正版の新規ゲーム1回目 ZIP は17.03秒（CPU 4.35〜29.54%、同）で成功。
新規ゲーム修正版の binlog では初回 IlcCompile 13.66秒・LinkNative 0.80秒、無変更2回目は約0.01秒・0秒で既存中間生成物を再利用していた。上記 Build 各行の CPU・lock・重複条件を適用し、binlog の target 時刻は `new-final1-binlog.json`／`new-final2-binlog.json` を参照。

### 診断修正版の検証と CPU／ロック

下記は全て秒、CPU は各測定中の全体負荷の最小〜最大。短い測定は近傍 sample を使う場合がある。「未観測」は sampling による表現で、重複が存在しなかった証明ではない。別 Build の重複がある行は明記した。詳細な各段・sample と process は `timing-summary.json`、`timing-segments.json`、各 `*-load.jsonl` を参照。

| 対象・工程 | 秒 | CPU % | GPU lock | 別 Build |
|---|---:|---:|---|---|
| B 1回目 完全検証 | 1001.99 | 0〜44.83 | 所有 | 未観測 |
| B 1回目 ZIP・展開後 | 314.13 | 0〜22.39 | 所有 | 未観測 |
| B 2回目 完全検証 | 1017.48 | 0〜62.74 | 所有 | 未観測 |
| B 2回目 ZIP・展開後 | 311.79 | 0〜25.79 | 所有 | 未観測 |
| 新規1回目 hash 前 | 0.99 | 27.67 | 他者所有 | **重複あり** |
| 新規1回目 完全検証 | 8.60 | 9.17〜51.92 | 所有 | 未観測 |
| 新規1回目 hash 後 | 0.74 | 27.71 | 他者所有 | 未観測 |
| 新規1回目 ZIP・展開後 | 17.03 | 4.35〜29.54 | 所有 | 未観測 |
| 新規2回目 hash 前 | 1.30 | 17.31 | 他者所有 | 未観測 |
| 新規2回目 完全検証 | 9.45 | 15.51〜29.41 | 所有 | 未観測 |
| 新規2回目 hash 後 | 0.82 | 10.36 | 不在 | 未観測 |
| 新規2回目 ZIP・展開後 | 17.70 | 8.51〜35.66 | 所有 | 未観測 |

B は各回で integrity 21、10視点・引数、20,886 frame のゲーム独自監査、30秒 stats、UI 9/9、予期しない fatal／Vulkan／device lost／Shader error 各0。監査自身の秒数は1回目562.49秒（親検証 CPU 0〜44.83%、lock 所有、別 Build 未観測）、2回目572.93秒（CPU 0〜62.74%、同）。1回目 stats 平均26.63 ms／p95 36.90 ms、2回目23.16 ms／28.66 ms。これは実測であり60 FPSや画質の受理ではない。ZIP は両回とも元の B のファイル照合、6視点の展開前後比較と UI を通過。

新規ゲームは両回とも full validation の CPU、状態保存／復元、180-present window、製品 hash 前後一致、ZIP 全ファイルの展開後 hash と展開先の 180-present 起動を確認した。初回の旧測定 `new-before1` では実行時 cache が製品内へ生成され前後 hash が不一致となったため失敗原本を保持し、以後の fixture は cache を製品外に置いて同じ検査を再実行した。キャッシュ移動は測定環境の設定であり、製品の hash の対象は減らしていない。

### 採らなかった案と残件

- NativeAOT 実行ファイルは同一ソースでも11 byte 異なり、PE 時刻等が異なる。異なる製品を同一視して検証結果を再利用しない。link の再現性変更は因果と互換性が未検証で採用していない。
- ZIP の圧縮・展開・hash は合わせて数秒未満で、B 固有の監査・撮影が支配的。同一 hash による安全な検証共有を証明できないため、ZIP の実機確認を省略していない。
- SDK の共有ロック方式は Windows の opt-in に限定し、ハンドルを確保できない場合は従来の全量検査へ戻る。温かい小規模 run では共有自体が遅かったため、どのゲームでも速いとは主張しない。
- B のゲーム独自監査は変更していない。新規 clone・他 PC・他 Target・正式配布の網羅確認、長期安定 60 FPS、画質受理は未実施。

GPU を使用する Cook・SDK export・起動・撮影は排他 lock の下で実行した。公開 SDK の変更、engine への merge、push、SDK publish は行っていない。修正は `codex/release-verify-speed` に置く。

診断修正版 SDK の source fingerprint は SDK export 実行時点のもの。export 後に測定 fixture の引数・集計資料・報告／進捗を追記したため、最終 commit の文書・測定スクリプト全体と fingerprint は一致しない。エンジン本体と SDK 出力処理は export 後に変更していない。
