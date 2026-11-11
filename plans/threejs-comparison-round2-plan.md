# Three.js 比較の再測定（B-2）の計画（2026-11-11）

ユーザー決定「統合後に測る」。11/10 の比較（[結論](../artifacts/threejs-comparison/report.md)）の後に入れた改善で、同じ依頼の B がどれだけ変わるかを測る。**A と C は作り直さない**（既存の A-1 と撮影を基準にする）。

## いつ始めるか

- 3 本の統合（[統合の作業指示](engine-round2-integration-workorder.md)）を engine へ入れ、SDK を公開した後。
- 見た目の 1d が絵として前進していれば、それも統合して公開してから。前進していなければ 1d を待たず、統合済みの SDK で測る。どちらの SDK で測ったかを記録する。
- 制作中は他の Codex の作業を止める（GPU は排他。道具の待ち時間を比べるため、別の Build を重ねない）。

## 変えないもの

- 依頼文：`artifacts/threejs-comparison/prompt/` の `preface-B.md`、`realtime_kaigan.txt`、`addendum-B.md`。**本文は byte 一致**。SDK の置き場所の path が文中にある場合だけ置き換え、差分と SHA256 を記録する。
- 新しい機能（`--gpu2`、`dev-game.ps1`、`CoastalWaterPreset`、FXAA など）の **使い方の助言を依頼文に足さない**。SDK の文書から見つけられるかどうかも測る対象である。
- Opus 5.5、effort max、上限 6 時間、1 回の依頼、隔離（`run-agent.ps1`：repository・`~/.claude`・他の `cmp-*` は読めない、Web 検索なし、subagent なし）。
- 判定の基準（Q2：B が完成し、A 以上の視点が 10 のうち 7 以上）。緩めない。

## 変わるもの（記録する）

- SDK：公開した最新の版を `C:\Users\tiger\UnityProj\games\sdk-cmp-2\` へ写す（既存の `sdk-cmp` には書かない）。.NET も同じ版を写す。
- 作業フォルダ：`C:\Users\tiger\UnityProj\games\cmp-B-2`。run 名 `B-2`。
- Claude Code の版と日付（`run.json` に残る）。前回と違えば明記する。

## 測るもの

| 項目 | 内容 | 比べる相手 |
|---|---|---|
| 完成 | 起動して 10 視点を撮れるか。自分で終えたか、止まったか | B-1（2 回止まり、上限で打ち切り） |
| 画質 | 前回と同じ 10 視点・3 時刻・短い動画。作品の対応を知らない新しい subagent が実写の参照と比べて順位を付ける | A-1、B-1 |
| 速度 | 1920×1080、30 秒、平均と p95。B-2 が標準で選んだ表示経路のまま測り、`--gpu2` などを後から足した測定は別に分けて書く | A-1（上限なし／上限あり）、B-1 |
| 手間 | 全体の時間、費用、道具の待ち時間（Build・Cook・検証の回数と合計秒）、エラーの種類、Reload や試行用設定を使ったか | A-1、B-1 |
| 使った部品 | B-2 が使った公開 API と、自作した部分 | B-1 |

判定と所見は分ける。1 回の観測なので、差が出ても因果は断定しない（SDK の差か、LLM の 1 回ごとのばらつきか）。

## 手順

1. SDK と .NET を写し、短い確認（smoke）で隔離と Build を確かめる。
2. `launch-B-1.ps1` を写して B-2 用にし（Name、Workspace、ReadOnly）、依頼文の差分を記録して実行する。
3. 打ち切りや停止があれば、前回と同じ扱いで記録する（続行は前回と同じ条件のときだけ）。
4. 撮影と速度測定は Codex の作業指示で行う。`games/cmp-A-1`、`cmp-B-1`、`sdk-cmp` には書かない。
5. 目隠しの判定、[結論](../artifacts/threejs-comparison/report.md) と並べた報告を `artifacts/threejs-comparison/round2/report.md` に書く。

## 注意

- B-1 の 1 回目は、アカウントの利用上限（5 時間枠、429）で 3 時間 10 分で止まった。B-2 はこのセッションの作業と利用枠を分け合うので、枠に余裕のある時間に始める。止まった場合は B-1 と同じ扱い（同じ session・設定・隔離で再開、残り時間を上限）にして記録する。
- `addendum-B.md` の 10・12 行目に SDK と .NET の path があるので、ここだけ `sdk-cmp-2` と新しい SDK の版へ置き換える。
