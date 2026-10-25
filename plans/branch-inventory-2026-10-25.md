# ブランチ・worktree 棚卸し — 2026-10-25

取得: 2026-10-25T11:46:46.6173682+09:00。比較基点 engine: `e1e69ae98ccbc33ff8e271bf593329336cf87c44`。Git読み取りのみ。fetch・tag作成・削除・worktree変更なし。remote欄はローカルの追跡refであり、サーバー最新値の取得ではない。aheadは対象だけのcommit数、behindはengineだけのcommit数。日付は先端commitのcommitter date。

全ref 63（local 41、remote 22）、worktree 16。候補は提案のみで、実際の削除・tag作成を許可するものではない。patch相当性やゲーム固有差分の完全監査はしていない。

## 全ブランチ

| ref | 先端 hash | 日付 | ahead | behind | worktree | 推奨・根拠 |
|---|---|---|---:|---:|---|---|
| `refs/heads/codex/binary-game-sdk` | `85bcd912bb7f2cfa440df26889a88ae8848b1ab4` | 2026-10-07T14:02:42+09:00 | 0 | 228 | なし | tag 化して削除候補：先端履歴はengineに包含。tag保存・dirty確認・削除承認が前提 |
| `refs/heads/codex/build-speed` | `ad78a1e1d6ea4809a72ad75580d2ebc139d5c590` | 2026-10-06T18:06:22+09:00 | 0 | 234 | なし | tag 化して削除候補：先端履歴はengineに包含。tag保存・dirty確認・削除承認が前提 |
| `refs/heads/codex/build-speed-validation` | `88d3d69a3cdac0c6a2d20987ff585e0c8ecb669d` | 2026-10-06T18:57:16+09:00 | 0 | 233 | なし | tag 化して削除候補：先端履歴はengineに包含。tag保存・dirty確認・削除承認が前提 |
| `refs/heads/codex/console-rebuild-speed` | `0b31c93cdfa0ff7c7074a556c1d8f252d905c989` | 2026-10-06T21:55:22+09:00 | 0 | 232 | なし | tag 化して削除候補：先端履歴はengineに包含。tag保存・dirty確認・削除承認が前提 |
| `refs/heads/codex/console-rebuild-validation-speed` | `f582d4da80f19e2f694019b869b4019709f487bf` | 2026-10-06T23:52:39+09:00 | 0 | 231 | なし | tag 化して削除候補：先端履歴はengineに包含。tag保存・dirty確認・削除承認が前提 |
| `refs/heads/codex/deterministic-physics-plan` | `cdba8f3b09aec8a28ee9fc997b071376f875726c` | 2026-10-06T00:07:30+09:00 | 0 | 235 | なし | tag 化して削除候補：先端履歴はengineに包含。tag保存・dirty確認・削除承認が前提 |
| `refs/heads/codex/game-engine-build-separation` | `4d9fe1be1bbff055e6073fb6db0212cbffa22856` | 2026-10-07T02:14:55+09:00 | 0 | 230 | なし | tag 化して削除候補：先端履歴はengineに包含。tag保存・dirty確認・削除承認が前提 |
| `refs/heads/codex/integration-vfx-20261009-main-start` | `095e02a571ff0be02cada79b607ca3b5b903fcc9` | 2026-10-08T16:08:46+09:00 | 0 | 226 | なし | tag 化して削除候補：先端履歴はengineに包含。tag保存・dirty確認・削除承認が前提 |
| `refs/heads/codex/integration-vfx-20261009-physics` | `1734f5fa02cdc24eca63e6a77e8640ad3c419c09` | 2026-10-09T00:20:37+09:00 | 0 | 196 | なし | tag 化して削除候補：先端履歴はengineに包含。tag保存・dirty確認・削除承認が前提 |
| `refs/heads/codex/integration-vfx-20261009-render` | `1b2d6a6e3f7f253a9143a97231b97d181040adb3` | 2026-10-09T00:20:38+09:00 | 0 | 218 | なし | tag 化して削除候補：先端履歴はengineに包含。tag保存・dirty確認・削除承認が前提 |
| `refs/heads/codex/integration-vfx-20261009-root` | `c758f1d0b0cbcfe31a183f3c79bb5975b0c21c53` | 2026-10-09T00:20:37+09:00 | 0 | 234 | なし | tag 化して削除候補：先端履歴はengineに包含。tag保存・dirty確認・削除承認が前提 |
| `refs/heads/codex/lantern-trail-delivery` | `c0547f4b391839f469063b4687d3c3c05511d486` | 2026-10-18T00:31:23+09:00 | 4 | 61 | なし | 保持：ゲーム／実験の固有履歴。共通変更だけ別途抽出 |
| `refs/heads/codex/lantern-trail-gpu-view` | `ca4c51f30cc226a0380a3cd6ea9a1379641ba5e1` | 2026-10-17T21:30:50+09:00 | 0 | 61 | なし | tag 化して削除候補：先端履歴はengineに包含。tag保存・dirty確認・削除承認が前提 |
| `refs/heads/codex/learning-walk-experiment` | `6349ab311fdd910436192d80cd46741e25ed2107` | 2026-10-25T11:10:00+09:00 | 1 | 219 | <root> | 保持：統合先／保護対象／別checkoutで作業中 |
| `refs/heads/codex/llm-collect-game` | `16ceb55aa3c186a407faa5fd23f2d114f3259533` | 2026-10-17T17:46:52+09:00 | 0 | 65 | <root>/artifacts/worktrees/llm-collect-game | tag 化して削除候補：先端履歴はengineに包含。tag保存・dirty確認・削除承認が前提 |
| `refs/heads/codex/local-main-integration-20261011` | `a2ebd6515f31437a3bd4c4ce4543ef06a3bdd689` | 2026-10-11T09:56:05+09:00 | 0 | 76 | <root>/artifacts/worktrees/main-integration-20261011 | tag 化して削除候補：先端履歴はengineに包含。tag保存・dirty確認・削除承認が前提 |
| `refs/heads/codex/local-snapshot-graphics-overlay-20261011-initial` | `bcbf2bcd53fede1e5ea628fe303546cb10135612` | 2026-10-11T09:36:49+09:00 | 1 | 230 | なし | engine へ載せ直す候補：engine外の履歴あり。差分を確認し共通変更だけ小さく取り込む |
| `refs/heads/codex/local-snapshot-root-20261011-final` | `07db7dc82dca759a9221152bde380600c57fd1a9` | 2026-10-11T09:44:18+09:00 | 0 | 230 | なし | tag 化して削除候補：先端履歴はengineに包含。tag保存・dirty確認・削除承認が前提 |
| `refs/heads/codex/local-snapshot-root-20261011-initial` | `3714cc8c6c1a108335bf7493bd90549f08cf6233` | 2026-10-11T09:36:46+09:00 | 0 | 231 | なし | tag 化して削除候補：先端履歴はengineに包含。tag保存・dirty確認・削除承認が前提 |
| `refs/heads/codex/local-snapshot-root-20261011-stopped` | `07db7dc82dca759a9221152bde380600c57fd1a9` | 2026-10-11T09:44:18+09:00 | 0 | 230 | なし | tag 化して削除候補：先端履歴はengineに包含。tag保存・dirty確認・削除承認が前提 |
| `refs/heads/codex/local-snapshot-venison-20261011-initial` | `c801e5811cd5c4af786160ee2a2b0b6052f55595` | 2026-10-11T09:35:48+09:00 | 0 | 107 | なし | tag 化して削除候補：先端履歴はengineに包含。tag保存・dirty確認・削除承認が前提 |
| `refs/heads/codex/local-snapshot-webgpu-20261011-final` | `bbd792120e8499e83e7aa61b90cf250477ed700b` | 2026-10-11T09:44:19+09:00 | 0 | 110 | なし | tag 化して削除候補：先端履歴はengineに包含。tag保存・dirty確認・削除承認が前提 |
| `refs/heads/codex/local-snapshot-webgpu-20261011-initial` | `88995c11566236fbb7806c47440e01af1927cea6` | 2026-10-11T09:36:47+09:00 | 0 | 111 | なし | tag 化して削除候補：先端履歴はengineに包含。tag保存・dirty確認・削除承認が前提 |
| `refs/heads/codex/local-snapshot-webgpu-20261011-stopped` | `bbd792120e8499e83e7aa61b90cf250477ed700b` | 2026-10-11T09:44:19+09:00 | 0 | 110 | なし | tag 化して削除候補：先端履歴はengineに包含。tag保存・dirty確認・削除承認が前提 |
| `refs/heads/codex/physics-controller-next` | `f5bd2ec7bc29581cd824c8782b9ec2d458d98afd` | 2026-10-11T09:23:56+09:00 | 0 | 137 | <root>/artifacts/physics-next/worktree | tag 化して削除候補：先端履歴はengineに包含。tag保存・dirty確認・削除承認が前提 |
| `refs/heads/codex/project-cli` | `268db696370a6997f044204caf484c3087755043` | 2026-10-02T10:48:56+09:00 | 0 | 246 | なし | tag 化して削除候補：先端履歴はengineに包含。tag保存・dirty確認・削除承認が前提 |
| `refs/heads/codex/render-thread` | `7f7a914d1d36102d2ad5ef36d1cfd70f518a3015` | 2026-10-09T01:07:16+09:00 | 0 | 218 | <root>/artifacts/worktrees/render-thread | tag 化して削除候補：先端履歴はengineに包含。tag保存・dirty確認・削除承認が前提 |
| `refs/heads/codex/rendering-main-integration` | `095e02a571ff0be02cada79b607ca3b5b903fcc9` | 2026-10-08T16:08:46+09:00 | 0 | 226 | なし | tag 化して削除候補：先端履歴はengineに包含。tag保存・dirty確認・削除承認が前提 |
| `refs/heads/codex/rendering-snapshot` | `b1a6c1504f678a13da0521d26dd513e95fe81c59` | 2026-10-08T15:59:19+09:00 | 0 | 234 | なし | tag 化して削除候補：先端履歴はengineに包含。tag保存・dirty確認・削除承認が前提 |
| `refs/heads/codex/river-fish-life` | `860d34494fc8980856c41e615e639d94d8c3cd19` | 2026-10-18T11:18:20+09:00 | 9 | 61 | なし | 保持：ゲーム／実験の固有履歴。共通変更だけ別途抽出 |
| `refs/heads/codex/river-observation-loop` | `7620055b69cc6013d24c890912f7deb1d82e7b8f` | 2026-10-18T13:32:05+09:00 | 10 | 61 | <root>/artifacts/worktrees/lantern-trail-gpu-view | 保持：ゲーム／実験の固有履歴。共通変更だけ別途抽出 |
| `refs/heads/codex/river-spear` | `9e3ee92725a3fb440086842b687f8b79d87c7da2` | 2026-10-18T09:17:02+09:00 | 5 | 61 | なし | 保持：ゲーム／実験の固有履歴。共通変更だけ別途抽出 |
| `refs/heads/codex/river-spear-playtest-20261018` | `e0a7eab324794dbabf2898e4ba93476486ecd76e` | 2026-10-18T18:42:35+09:00 | 7 | 61 | <root>/artifacts/worktrees/river-spear-minimal | 保持：ゲーム／実験の固有履歴。共通変更だけ別途抽出 |
| `refs/heads/codex/sample-project-open` | `299815c021c0077cae60aa1af624d87406461780` | 2026-10-03T16:13:59+09:00 | 0 | 236 | なし | tag 化して削除候補：先端履歴はengineに包含。tag保存・dirty確認・削除承認が前提 |
| `refs/heads/codex/venison-butchery` | `3098116c49eb9f1ad938ac57b35a6654e18c276f` | 2026-10-23T23:56:46+09:00 | 41 | 45 | <root>/artifacts/worktrees/venison-butchery | 保持：ゲーム／実験の固有履歴。共通変更だけ別途抽出 |
| `refs/heads/codex/vfx` | `7f33b713d413be09af92a964a5aaa28276e33781` | 2026-10-09T05:12:58+09:00 | 0 | 169 | <root>/artifacts/worktrees/vfx | tag 化して削除候補：先端履歴はengineに包含。tag保存・dirty確認・削除承認が前提 |
| `refs/heads/codex/vfx-campfire` | `d0af0eff20a398a308ae212dc7ea7e2e0851dd26` | 2026-10-09T17:48:26+09:00 | 0 | 168 | なし | tag 化して削除候補：先端履歴はengineに包含。tag保存・dirty確認・削除承認が前提 |
| `refs/heads/codex/vfx-lightning` | `bd5749a456749c3457cb559a80e3d4f39a88c3b7` | 2026-10-10T00:09:29+09:00 | 0 | 167 | なし | tag 化して削除候補：先端履歴はengineに包含。tag保存・dirty確認・削除承認が前提 |
| `refs/heads/codex/webgpu` | `3dfcde7b1b350669b282114b45e8c7d6fd8ca128` | 2026-10-10T22:30:50+09:00 | 0 | 112 | <root>/artifacts/worktrees/webgpu | tag 化して削除候補：先端履歴はengineに包含。tag保存・dirty確認・削除承認が前提 |
| `refs/heads/engine` | `e1e69ae98ccbc33ff8e271bf593329336cf87c44` | 2026-10-25T11:44:04+09:00 | 0 | 0 | <root>/artifacts/worktrees/engine | 保持：統合先／保護対象／別checkoutで作業中 |
| `refs/heads/main` | `af23924fd86de55a898b33266502a918bc5b5a47` | 2026-10-11T10:19:07+09:00 | 0 | 75 | <root>/artifacts/worktrees/build-speed | 保持：統合先／保護対象／別checkoutで作業中 |
| `refs/remotes/origin/codex/binary-game-sdk` | `85bcd912bb7f2cfa440df26889a88ae8848b1ab4` | 2026-10-07T14:02:42+09:00 | 0 | 228 | なし | tag 化して削除候補：先端履歴はengineに包含。tag保存・dirty確認・削除承認が前提 |
| `refs/remotes/origin/codex/game-design-critique-skill-20261018` | `be1a2238ac4d6f949c1f90ab1537b7556a2cb695` | 2026-10-18T12:19:15+09:00 | 12 | 61 | なし | 保持：ゲーム／実験の固有履歴。共通変更だけ別途抽出 |
| `refs/remotes/origin/codex/lantern-trail-delivery` | `c0547f4b391839f469063b4687d3c3c05511d486` | 2026-10-18T00:31:23+09:00 | 4 | 61 | なし | 保持：ゲーム／実験の固有履歴。共通変更だけ別途抽出 |
| `refs/remotes/origin/codex/lantern-trail-gpu-view` | `2b780d1737406ed6e663f076efca5d53075221f5` | 2026-10-17T21:29:46+09:00 | 0 | 63 | なし | tag 化して削除候補：先端履歴はengineに包含。tag保存・dirty確認・削除承認が前提 |
| `refs/remotes/origin/codex/learning-walk-experiment` | `6a2284f6767358432d4e14709c0febced56b4915` | 2026-10-11T21:32:22+09:00 | 0 | 224 | なし | tag 化して削除候補：先端履歴はengineに包含。tag保存・dirty確認・削除承認が前提 |
| `refs/remotes/origin/codex/llm-authoring-composition-20261017` | `d5d3b107af4ea4b8036dc29681c018191af31298` | 2026-10-17T12:19:34+09:00 | 0 | 73 | なし | tag 化して削除候補：先端履歴はengineに包含。tag保存・dirty確認・削除承認が前提 |
| `refs/remotes/origin/codex/llm-authoring-host-bridge-20261017` | `cadea13706ef7f9f6f066eb8b21fe9ffcf711634` | 2026-10-17T13:02:08+09:00 | 0 | 71 | なし | tag 化して削除候補：先端履歴はengineに包含。tag保存・dirty確認・削除承認が前提 |
| `refs/remotes/origin/codex/llm-collect-game` | `16ceb55aa3c186a407faa5fd23f2d114f3259533` | 2026-10-17T17:46:52+09:00 | 0 | 65 | なし | tag 化して削除候補：先端履歴はengineに包含。tag保存・dirty確認・削除承認が前提 |
| `refs/remotes/origin/codex/llm-rendering-authoring-review-20261017` | `b232c118699716d0a5d68733cf3b43ce25342381` | 2026-10-17T14:32:24+09:00 | 0 | 69 | なし | tag 化して削除候補：先端履歴はengineに包含。tag保存・dirty確認・削除承認が前提 |
| `refs/remotes/origin/codex/render-thread` | `7f7a914d1d36102d2ad5ef36d1cfd70f518a3015` | 2026-10-09T01:07:16+09:00 | 0 | 218 | なし | tag 化して削除候補：先端履歴はengineに包含。tag保存・dirty確認・削除承認が前提 |
| `refs/remotes/origin/codex/rice-relative-com-reuse` | `169fa96cdfa9277009df47ab66733cd9b1a51fb1` | 2026-10-16T00:14:33Z | 0 | 45 | なし | tag 化して削除候補：先端履歴はengineに包含。tag保存・dirty確認・削除承認が前提 |
| `refs/remotes/origin/codex/river-fish-life` | `860d34494fc8980856c41e615e639d94d8c3cd19` | 2026-10-18T11:18:20+09:00 | 9 | 61 | なし | 保持：ゲーム／実験の固有履歴。共通変更だけ別途抽出 |
| `refs/remotes/origin/codex/river-observation-loop` | `7620055b69cc6013d24c890912f7deb1d82e7b8f` | 2026-10-18T13:32:05+09:00 | 10 | 61 | なし | 保持：ゲーム／実験の固有履歴。共通変更だけ別途抽出 |
| `refs/remotes/origin/codex/river-spear` | `9e3ee92725a3fb440086842b687f8b79d87c7da2` | 2026-10-18T09:17:02+09:00 | 5 | 61 | なし | 保持：ゲーム／実験の固有履歴。共通変更だけ別途抽出 |
| `refs/remotes/origin/codex/river-spear-playtest-20261018` | `e0a7eab324794dbabf2898e4ba93476486ecd76e` | 2026-10-18T18:42:35+09:00 | 7 | 61 | なし | 保持：ゲーム／実験の固有履歴。共通変更だけ別途抽出 |
| `refs/remotes/origin/codex/venison-butchery` | `53841c54f08a51281ab3a76e2da8b2a6da8432c3` | 2026-10-10T15:24:59+09:00 | 0 | 115 | なし | tag 化して削除候補：先端履歴はengineに包含。tag保存・dirty確認・削除承認が前提 |
| `refs/remotes/origin/codex/vfx-campfire` | `d0af0eff20a398a308ae212dc7ea7e2e0851dd26` | 2026-10-09T17:48:26+09:00 | 0 | 168 | なし | tag 化して削除候補：先端履歴はengineに包含。tag保存・dirty確認・削除承認が前提 |
| `refs/remotes/origin/codex/vfx-lightning` | `bd5749a456749c3457cb559a80e3d4f39a88c3b7` | 2026-10-10T00:09:29+09:00 | 0 | 167 | なし | tag 化して削除候補：先端履歴はengineに包含。tag保存・dirty確認・削除承認が前提 |
| `refs/remotes/origin/codex/webgpu` | `3dfcde7b1b350669b282114b45e8c7d6fd8ca128` | 2026-10-10T22:30:50+09:00 | 0 | 112 | なし | tag 化して削除候補：先端履歴はengineに包含。tag保存・dirty確認・削除承認が前提 |
| `refs/remotes/origin/codex/webgpu-generic-build-linux` | `1115ca32a252aa4084fd727f9bb8e88f351906ac` | 2026-10-11T07:07:49Z | 0 | 70 | なし | tag 化して削除候補：先端履歴はengineに包含。tag保存・dirty確認・削除承認が前提 |
| `refs/remotes/origin/codex/webgpu-ocean-local-20261011` | `540f1fb615c6bcdd0d18825efa4f8756e115f1f5` | 2026-10-11T20:14:59+09:00 | 0 | 69 | なし | tag 化して削除候補：先端履歴はengineに包含。tag保存・dirty確認・削除承認が前提 |
| `refs/remotes/origin/main` | `ca4c51f30cc226a0380a3cd6ea9a1379641ba5e1` | 2026-10-17T21:30:50+09:00 | 0 | 61 | なし | 保持：統合先／保護対象／別checkoutで作業中 |

## 全 worktree

登録数は原則3以下を超えるが、今回整理は行わない。pathの存在だけを確認し、他checkoutのworking treeは変更・復元しない。

| path | branch | 先端 hash | 日付 | ahead | behind | 存在 | 推奨 |
|---|---|---|---|---:|---:|---|---|
| `C:/Users/tiger/UnityProj/LLMGameEngine` | `refs/heads/codex/learning-walk-experiment` | `6349ab311fdd910436192d80cd46741e25ed2107` | 2026-10-25T11:10:00+09:00 | 1 | 219 | True | 保持 |
| `C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/graphics-showcase-main/source` | `detached` | `4d9fe1be1bbff055e6073fb6db0212cbffa22856` | 2026-10-07T02:14:55+09:00 | 0 | 230 | True | 保持（detachedの用途・未保存差分を確認） |
| `C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/physics-next/worktree` | `refs/heads/codex/physics-controller-next` | `f5bd2ec7bc29581cd824c8782b9ec2d458d98afd` | 2026-10-11T09:23:56+09:00 | 0 | 137 | True | tag 化して削除候補 |
| `C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/worktrees/build-speed` | `refs/heads/main` | `af23924fd86de55a898b33266502a918bc5b5a47` | 2026-10-11T10:19:07+09:00 | 0 | 75 | True | 保持 |
| `C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/worktrees/engine` | `refs/heads/engine` | `e1e69ae98ccbc33ff8e271bf593329336cf87c44` | 2026-10-25T11:44:04+09:00 | 0 | 0 | True | 保持 |
| `C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/worktrees/lantern-trail-gpu-view` | `refs/heads/codex/river-observation-loop` | `7620055b69cc6013d24c890912f7deb1d82e7b8f` | 2026-10-18T13:32:05+09:00 | 10 | 61 | True | 保持 |
| `C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/worktrees/llm-authoring-fix` | `detached` | `d5d3b107af4ea4b8036dc29681c018191af31298` | 2026-10-17T12:19:34+09:00 | 0 | 73 | True | 保持（detachedの用途・未保存差分を確認） |
| `C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/worktrees/llm-collect-game` | `refs/heads/codex/llm-collect-game` | `16ceb55aa3c186a407faa5fd23f2d114f3259533` | 2026-10-17T17:46:52+09:00 | 0 | 65 | True | tag 化して削除候補 |
| `C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/worktrees/llm-host-review` | `detached` | `cadea13706ef7f9f6f066eb8b21fe9ffcf711634` | 2026-10-17T13:02:08+09:00 | 0 | 71 | True | 保持（detachedの用途・未保存差分を確認） |
| `C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/worktrees/llm-render-enhance` | `detached` | `b232c118699716d0a5d68733cf3b43ce25342381` | 2026-10-17T14:32:24+09:00 | 0 | 69 | True | 保持（detachedの用途・未保存差分を確認） |
| `C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/worktrees/main-integration-20261011` | `refs/heads/codex/local-main-integration-20261011` | `a2ebd6515f31437a3bd4c4ce4543ef06a3bdd689` | 2026-10-11T09:56:05+09:00 | 0 | 76 | True | tag 化して削除候補 |
| `C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/worktrees/render-thread` | `refs/heads/codex/render-thread` | `7f7a914d1d36102d2ad5ef36d1cfd70f518a3015` | 2026-10-09T01:07:16+09:00 | 0 | 218 | True | tag 化して削除候補 |
| `C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/worktrees/river-spear-minimal` | `refs/heads/codex/river-spear-playtest-20261018` | `e0a7eab324794dbabf2898e4ba93476486ecd76e` | 2026-10-18T18:42:35+09:00 | 7 | 61 | True | 保持 |
| `C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/worktrees/venison-butchery` | `refs/heads/codex/venison-butchery` | `3098116c49eb9f1ad938ac57b35a6654e18c276f` | 2026-10-23T23:56:46+09:00 | 41 | 45 | True | 保持 |
| `C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/worktrees/vfx` | `refs/heads/codex/vfx` | `7f33b713d413be09af92a964a5aaa28276e33781` | 2026-10-09T05:12:58+09:00 | 0 | 169 | True | tag 化して削除候補 |
| `C:/Users/tiger/UnityProj/LLMGameEngine/artifacts/worktrees/webgpu` | `refs/heads/codex/webgpu` | `3dfcde7b1b350669b282114b45e8c7d6fd8ca128` | 2026-10-10T22:30:50+09:00 | 0 | 112 | True | tag 化して削除候補 |

手順は[ブランチ運用 v1](../spec/git-branch-workflow-v1.md)。機械可読の全件は artifacts/engine-followup/branch-inventory.json。engineが後続commitで進めば差分数は変わるため、本表の固定基点を使って読む。
