# 作業指示書：解析用GIF・計測ログをリポジトリから外す（Codex実行用・小規模）

作成：2026-10-25（Claude）。ユーザーの方針：preview GIF は LLM の解析用で、用が済めば不要。今後コミットしない。**push・branch 切替・履歴の書き換えはしない。**

## 対象

- 追跡済みの GIF 8 件（約 21MB）：`assets/showcase/{lightning-lab,line-renderer-lab,vfx-explosion-lab,vfx-fire-lab,vfx-impact-lab,vfx-magic-lab,vfx-slash-lab,vfx-trail-lab}/preview.gif`
- 未追跡：`assets/showcase/sunset-ocean/preview.gif`、ルート直下の `producer-*.ndjson` 9 件

## やること

1. 追跡済み GIF 8 件を `git rm --cached` で追跡から外す（ローカルのファイルは消さない）。
2. `.gitignore` に次を追加する：
   - `assets/showcase/**/*.gif`
   - `/producer-*.ndjson`
3. GIF を参照している metadata（`assets/showcase/ai-samples.json`、各 `ai-sample.json`、`assets/showcase/README.md` など）を確認し、preview GIF が「ローカルのみの解析用で、リポジトリには含まれない」ことが分かる記述にする。参照先のパスを他の追跡ファイルへ書き換える必要はない。AGENTS.md の該当説明も同様に一言補う。
4. 1 つのコミットにまとめる。メッセージは日本語、末尾に `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`。hook は飛ばさない。
5. 他の作業中の変更（例：樹木の画質工程の未コミット変更）は stage しない。今回のコミットは上記のファイルだけ。

## 完了報告（日本語）

コミット hash、外したファイル、`.gitignore` の追加行、更新した metadata、`git status` の要約。
