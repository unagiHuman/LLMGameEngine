# 標準の配布前検証：区切り1

`codex/release-verify-standard` で、宣言による標準検証、製品 hash を結び付けた receipt、ZIP 展開後の照合、任意のゲーム固有 hook と `release-game.ps1` を追加。従来の adapter 経路と Shader guard を維持する。B 固有監査の標準化対象と対象外は[調査表](engine-standard-release-verify-stage1/investigation.md)、実行条件・結果・未確認は共通 root の `artifacts/engine-standard-release-verify/stage1/report.md` を参照する。

隔離 SDK の skeleton と屋外3視点、既存画像 hash、旧 adapter、負例・旧製品保持を確認。B-1 のコピーでは同一製品で標準 283.98 秒、固有検証 976.20 秒。後者は 20,886 frame と UI 9/9 を含み、標準への置換ではない。

標準検証はゲームの遊びの正しさ、画質、長時間の 60 FPS を保証しない。対象資源の証拠は起動した process 内の Forward renderer／presenter に限定される。この区切りでは engine の merge・push・SDK 公開をしない。
