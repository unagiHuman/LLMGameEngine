# 現在の週と引継ぎ

更新日: 2026-10-01（日本時間）。現在: W1のローカル環境棚卸し・再現/保存基盤まで確認済み。
全104週の暦日や週末を固定したものではない。

|項目|状態|
|---|---|
|W1の主目的|要件・C#所有境界・SDK/依存・Target/実機・CIを整理し、Windowsで空Coreを実起動する|
|W1全体|進行中|
|Day 1受入|完了。Windows x64 CoreCLR/NativeAOTの空Core起動、locked restore、引数拒否、証拠を確認|
|現在の実装|`Engine.Core`＋共通`Engine.Runner`のbootstrapのみ|
|SDK|10.0.401固定 / runtime 10.0.12 / net10.0 / C#14|
|実行証拠|[Day 1報告](day1-report.md) / [W1の追加作業](w1-progress.md)とそこから辿るreport/log/生成物|
|v1要件/Target状態|[要件](../spec/requirements.md) / [対応表](../spec/platform-matrix.md)|
|人間時間|週20時間は計画仮定。実績は未計測|
|再現/保存点|`2df6116`からGit bundle経由の新規cloneで両Runtime起動確認。空NuGet cache・新SDK展開、証拠ZIP保存|
|Commit/CI|[指定リポジトリ](https://github.com/unagiHuman/LLMGameEngine)へoriginを接続。既存のMIT LICENSEと履歴を保持してローカル統合済み。初回pushは送信承認待ち、GitHub CIは未実行|

## 次に進める作業

W1の残作業はCI初回実行と実機棚卸しの補完。詳細は[W1の残作業](w1-progress.md#w1に残ること)。別PC再現、最低OS/GPU条件の確定、各端末アプリ起動をW1の最低受入へ追加しない。
型番・OS・署名環境の回答が揃うまで、未確認のTargetを成功・非対応と断定しない。
Quest 3/iPhone/Androidに加え、MacとApple署名環境はユーザー確認済み。GitHub保存先は決定済み。最後のADB棚卸しでは接続0台。
W2の数値形式試作へ進む際は、raw比較方法とARM64実行経路を先に整理する。

## 再現コマンド

プロジェクトルートでPowerShell 7を使う。

```powershell
pwsh -File .\eng\bootstrap.ps1
pwsh -File .\eng\verify.ps1
```

共有契約の詳細はまだ未固定。数値形式はW2比較→W4判断、初期描画BackendはW3試験→W4判断。
長期計画書の原本は変更せず、現在の実装・成否・次の作業をこのファイルとDay報告へ記録する。
