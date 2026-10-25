# エンジンへの反映とエンジンビルドの公開・参照 v1

2026-10-25、ユーザー指定。エンジン本体の改良と、他セッションの作業のうちエンジンへ戻すべき部分は、必ず `engine` ブランチへマージする。マージ後に `engine` からビルドしたSDKを共通の置き場へ公開し、**どのセッションでもゲームを作るときはこの公開済みエンジンビルドを参照する**。

## 1. エンジンへの反映

- 反映先は `engine` だけ。`main`、旧 `codex/*`、ゲームブランチへエンジン変更を積み上げて、そこを正としない。
- 作業は `engine` の先端から短命ブランチを切って行い、`engine` へ `--no-ff` でマージする（[ブランチ運用](git-branch-workflow-v1.md)）。ゲームブランチで見つけたエンジン修正は、エンジン部分（`src/Engine.*`、エンジン共通の `eng/`・`spec/`・`assets/shaders` 等）だけを分けて戻す。
- マージ後に通常 SDK Build が通ることを確認してから `origin/engine` へ push する。他セッションが `engine` の作業フォルダを使っている場合は、未commit変更を巻き込まない。

## 2. エンジンビルドの公開

push 済みの `engine` の先端で、`engine` の作業フォルダ（tracked 変更なし）から実行する。

```powershell
pwsh -NoProfile -File eng/publish-engine-sdk.ps1
```

- 置き場：`C:\Users\tiger\UnityProj\LLMGameEngine\artifacts\engine-sdk\`（repository の共通 root 配下）。
  - `builds/<UTC時刻>-<commit7>/EngineSdk/` … 公開した SDK 本体（`binary-sdk.json` を含む）。
  - `builds/<id>/publish.json`、`current.json` … commit・SDK path・`binary-sdk.json` の SHA256・公開時刻。
  - `history.jsonl` … 公開履歴（追記のみ）。
- スクリプトは、branch が `engine`／tracked 変更なし／`origin/engine` と一致を確認し、通常 `sdk build` を作業フォルダ内で実行する。Build 中に tracked file（lock 等）が変わったら公開しない。コピー先で `--verify-binary-sdk` が通った場合だけ `current.json` を差し替える。失敗時は `current.json` を変えない。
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
