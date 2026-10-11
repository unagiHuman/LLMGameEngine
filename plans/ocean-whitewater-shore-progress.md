# 白波の細部・内部陰影→岸へ広がる着水泡

2026-10-11。[仕様](../spec/ocean-whitewater-shore-v1.md)に従い、同Continuousの波を順に仕上げる。基準は[breakup stage-v3](../artifacts/ocean-crest-breakup/stage-v3/freeze.json)／同19 Engine製品。今回はゲーム側の公開C#制作を更新する。

第1段階stage-v1は、fresh支持の膨張とoldによる孔の再充填を抑え、.70m patch／.26m pore tile、.85normal wrap／82%方向付きSky・coverageの局所cavity応答を制作した。水面全体の不透明Shadowを有効化すると海底／集光を遮るため、同Sunと既存geometry Shadowを保つ陰影近似を採用する。実自己Shadowや独立泡体積へ読み替えない。

実表示と費用を確認してから、第2段階のImpact支持の拡幅／時間延長・岸への広がりを制作する。全root／SDK／Native／他Targetや旧suiteの反復ではなく、今回の変更に必要な代表表示を確認する。
