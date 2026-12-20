# エンジンへの反映とエンジンビルドの公開・参照 v1

2026-10-25、ユーザー指定。エンジン本体の改良と、他セッションの作業のうちエンジンへ戻すべき部分は、必ず `engine` ブランチへマージする。マージ後に `engine` からビルドしたSDKを共通の置き場へ公開し、**どのセッションでもゲームを作るときはこの公開済みエンジンビルドを参照する**。

## 1. エンジンへの反映

- 反映先は `engine` だけ。`main`、旧 `codex/*`、ゲームブランチへエンジン変更を積み上げて、そこを正としない。
- 作業は `engine` の先端から短命ブランチを切って行い、`engine` へ `--no-ff` でマージする（[ブランチ運用](git-branch-workflow-v1.md)）。ゲームブランチで見つけたエンジン修正は、エンジン部分（`src/Engine.*`、エンジン共通の `eng/`・`spec/`・`assets/shaders` 等）だけを分けて戻す。
- マージ後に通常 SDK Build が通ることを確認してから `origin/engine` へ push する。他セッションが `engine` の作業フォルダを使っている場合は、未commit変更を巻き込まない。

## 2. エンジンビルドの公開

push 済みの `engine` の先端で、`engine` ブランチまたは `origin/engine` と一致する detached HEAD の作業フォルダ（tracked 変更なし）から実行する。共有 `engine` worktree が使用中なら、隔離した detached worktree を使い、共有フォルダには書き込まない。

```powershell
pwsh -NoProfile -File eng/publish-engine-sdk.ps1
```

- 置き場：`C:\Users\tiger\UnityProj\LLMGameEngine\artifacts\engine-sdk\`（repository の共通 root 配下）。
  - `builds/<UTC時刻>-<commit7>/EngineSdk/` … 公開した SDK 本体（`binary-sdk.json` を含む）。
  - `builds/<id>/publish.json`、`current.json` … commit・SDK path・`binary-sdk.json` の SHA256・公開時刻。
  - `history.jsonl` … 公開履歴（追記のみ）。
  - `components/<名前>-<SHA-256 の先頭16桁>/` … 版間で共有する Web と Windows NativeAOT のオフライン部品。公開時に一時ディレクトリで照合してから追加する。既存部品も全件照合し、不一致なら上書きせずに止める。版の削除時に共用部品を削除しない。配置と容量は [配布契約](binary-game-sdk-v1.md#配布時の共有) を参照。
- スクリプトは `git fetch origin engine` の後に実際の HEAD と `origin/engine` の一致を確認し、通常 `sdk build` を作業フォルダ内で実行する。許可するのは `engine` ブランチと一致する detached HEAD だけで、他の名前付きブランチは拒否する。不一致でも worktree を自動更新しない。
- 既定の公開はブラウザ向けの部品（web、browser-wasm、`browser-*` の template、Wasm）を含まない。`-Browser` を付けると `sdk build --browser` で作り、部品の照合も `web,browser-wasm,windows-native` で行う。2026-12-20 に利用者の指示で、ブラウザ入りの SDK を一度公開した。`-Browser` を付けない次の公開で、`current.json` は再びブラウザなしの SDK を指す。
- detached HEAD では `-AllowUnpushed` を必ず拒否する。従来の `engine -AllowUnpushed` は手元での確認用として維持するが、本番公開では省略する。
- 最終候補を検証済みで、統合の tree がその候補と同一の場合は `-VerifiedCandidate <確認記録.json>` で再 Build せず公開できる。確認記録には候補の `commit`、`tree`、`sdk`、`builtIn`、`binarySdkJsonSha256` を残す。公開スクリプトは push 済み統合の第2親・tree・コピー前後の manifest を照合し、候補ファイルは削除しない。
- Build 前の追跡変更検査と、Build 前後の lock・追跡変更検査を維持する。コピー先で `--verify-binary-sdk` が通った場合だけ `current.json` を差し替える。失敗時は `current.json` を変えない。確認時は `-Destination <一時store>` を必ず指定する。
- 公開記録の `branch` は常に `engine`、`commit` は実際の HEAD、`builtIn` は実際に Build した worktree の絶対パス。隔離した公開用 worktree も公開後に残す。
- Git と内部で Git を呼ぶ Build／公開スクリプトは昇格権限で実行し、Git には `-c safe.directory=*` を指定する。
- 公開済み `builds/` は既存ゲームが絶対パスで参照するため、削除・上書きしない。容量整理の対象から外す（削除はユーザー承認時のみ）。

## 3. ゲームからの参照

- 新しいゲームは、`current.json` が指す SDK の生成スクリプトで作る。ゲームの NuGet.Config は SDK の local feed だけを参照し、`game-sdk-manifest` が SDK manifest を固定する（[binary SDK 契約](binary-game-sdk-v1.md)）。

```powershell
$sdk = (Get-Content C:\Users\tiger\UnityProj\LLMGameEngine\artifacts\engine-sdk\current.json -Raw | ConvertFrom-Json).sdk
pwsh -NoProfile -File "$sdk\new-game.ps1" -Template <template> -Name <Name> -OutputDirectory <new-game-dir>
pwsh -NoProfile -File "$sdk\build-game.ps1" -Project <new-game-dir>\<Name>.csproj -Runtime CoreCLR -OutputDirectory <new-products-dir>
```

- ゲームのセッションでエンジンのソースを直接参照・改変してゲームを成立させない。必要なエンジン変更は §1 で `engine` へ戻し、再公開した SDK へ切り替える。
- 既存ゲームを新しいエンジンビルドへ移すときは、新しい `current.json` の SDK で生成・lock を作り直す（既存 lock を黙って更新しない）。どの公開 id を使っているかをゲームの進捗資料に記録する。
- 例外：エンジン自体の開発・検証（Sample、Showcase、エンジン内テスト）は従来どおり source から Build してよい。

## 4. 置き場所の注意（2026-10-25 の初回公開で確認）

- 初回公開 `20261025-042722-d57b31e` から、`gravity-gate-development` の生成と CoreCLR Build（エラー0）を確認した。
- 生成ゲームの NuGet.Config は SDK の `packages/` を **相対パス** で参照する。深い場所（例：一時フォルダの奥）に作ると Windows のパス上限 260 文字を超えて Build できない。ゲームは浅い場所（例：`C:\Users\tiger\UnityProj\games\<Name>`）に作る。作成後にゲームや SDK を移動しない。
