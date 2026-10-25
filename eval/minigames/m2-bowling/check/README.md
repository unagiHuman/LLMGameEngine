# 凍結した判定器

共有RunnerとこのreplayをmanifestのSHA256で固定する。Build・tick進行・状態・入力による到達条件・保存（該当case）を確認する。GPU指定時だけcapture=trueのcaseで実画面P6の黒／単色検査を行う。未指定時は画面未確認。期待値を評価中に変更しない。Check／Finishはeng/eval-minigame.ps1経由で実行し、試行回数を残す。
