# 作業指示書：Shader cache の既定の file 上限を、製品の予算に合わせる（2026-11-12）

ユーザーの決定「予算に合わせる案」。**Codex は区切り 1 を行い、報告を書いて止まる。** merge、push、公開はしない（統合は `plans/engine-round3-integration-workorder.md` の次の区切りで行う）。

## 背景

- cache の既定は `ShaderCookCacheBudget.Compatibility`（`src/Engine.Rendering.Vulkan/ShaderCookCacheBudget.cs`）。1 file 1 MiB、1 entry 32 MiB、メモリ 64 MiB・32 件、disk 256 MiB・256 件。
- 1 MiB は旧形式の Shader の製品の上限と同じ（`ShaderProductLimits.For`：`DeviceBudget` 以外は 1,048,576）。旧形式の製品は 1 MiB を超えないので、その範囲では足りていた。
- `DeviceBudget` の製品は `InputBudgetBytes` まで大きくできるが、cache の file 上限は 1 MiB のまま。B の `post.comp.spv`（1,177,884 byte）は製品としては作れるが cache に入らず、C# だけの変更でも Cook に 26.5 秒かかった（`artifacts/threejs-b1-replay/stage1/report.md`）。`-ShaderCacheFileBytes 2097152` を明示すると Cook は 4.2 秒。
- `codex/build-failure-hints`（`2e8356f`）で、上限超過を process ごとに 1 回知らせる通知を足した。

## 決めたこと

- **`DeviceBudget` の製品：** 作者が cache の予算を明示していなければ、その製品の file 上限は**製品の予算**（`ShaderProductLimits.For` と同じ値）とする。ただし既存の明示の上限の最大（33,554,432 byte、`invoke-verified-sdk.ps1` の検査と同じ）と、選ばれている entry の上限を超えない。
- **旧形式の製品：** 1 MiB のまま。動きも test の基準も変えない。
- **変えないもの：** `Compatibility` の値、メモリ・disk の総量と件数の上限、明示の C# 予算と `-ShaderCacheFileBytes` の優先、不正な予算の拒否、上限超過の通知（上限の最大を超える製品では今までどおり出る）。
- cache の内容の照合（hash）を弱めない。上限の違う entry を、照合なしに使い回さない。

## 守ること

- 作業場所は `artifacts/worktrees/engine-iteration`。`codex/build-failure-hints` の `2e8356f` から `codex/cache-budget-default` を作る（今の `codex/skeleton-reload` に未 commit の変更がないことを先に確かめる）。
- 同時に別の Codex が統合の区切り S1（`codex/round5-integration`、`engine` への merge と SDK の公開）を行う。その worktree・branch、共有の `artifacts/worktrees/engine`、`artifacts/worktrees/engine-integration`、公開 SDK には書かない。
- `games/cmp-A-1`、`cmp-B-1`、`sdk-cmp`、`sdk-cmp-2`、`rp-b1-old`、`rp-b1-new` には書かない。B の確認には新しい写し（例 `C:\Users\tiger\UnityProj\games\rp-b1-cache`）を作る。
- GPU を開く処理は `artifacts/breaker-swash-r4/gpu.lock` を持つ。他の lock があれば 30 秒ごとに待ち、消さない。dotnet の全 process に `DOTNET_NOLOGO=1`、`DOTNET_SKIP_FIRST_TIME_EXPERIENCE=1`、`DOTNET_GENERATE_ASPNET_CERTIFICATE=false`。Windows・証明書・電源の設定は変えない。commit の題は日本語、末尾に `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`。branch は消さない。
- 時間には CPU 負荷、GPU lock の状態、別の Build との重なりを書く。

## 区切り 1

1. **実装：** 上の「決めたこと」を入れる。cache が製品ごとの予算を知る経路（cooker の構築時か、製品の書込み時か）を選び、理由を書く。公開 API を足すなら最小にし、足した API を一覧にする。SDK の文書（Build を速くする頁、診断の索引の `AUTHORING_PERSISTENT_CACHE_FILE_LIMIT` 等）を新しい既定に合わせる。
2. **確認（主要経路だけ）：**
   - CPU の小例：旧形式の製品は既定 1,048,576 のまま（既存の test がそのまま通る）。`DeviceBudget` の 1,177,884 byte の製品は既定で cache に保存され、2 回目が hit。上限の最大を超える製品では通知が 1 回出て、Cook は成功する。明示の予算が優先される。
   - B の写しで、明示の予算なしに、変更なしの 2 回目と C# だけの変更の Cook の時間。出力の hash が、`-ShaderCacheFileBytes 2097152` を明示した場合と一致すること。
   - tidal-cove の既定画像の hash `d66bb2fad2d688008248d3f673b8d79d7db9184abb561bd257377b4a26dec053`、新しいゲームの既定画像の hash `0f9dafa5f90ca07e1ab8cbb042dfbc45eddcd1dcbf7cfad15202c1c17d0e8d4a`（どちらも変わらないこと）。
   - 変更に関係する `eng/verify-*.ps1`（予算の診断の保持、`eng/verify-build-failure-hints.ps1`）。
3. **報告：** `artifacts/engine-cache-budget-default/stage1/report.md`（日本語、人は they/them）。最後のメッセージは `artifacts/engine-cache-budget-default-last-message-1.md` に、日本語で、最後にだけ書く。**ここで止まる。**
