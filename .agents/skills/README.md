# エンジンスキル置き場

このプロジェクト固有のエンジン操作スキルは、repository rootの `.agents/skills/` を正本とする。個人用の共通スキルとは分け、Sourceと一緒に管理する。

```text
.agents/skills/
  README.md
  <skill-name>/
    SKILL.md
    agents/openai.yaml
```

各フォルダ名は `SKILL.md` の `name` と同じ小文字・数字・ハイフンにする。手順はSKILL.md、表示名と起動promptは任意のagents/openai.yamlへ置く。補助script／参照資料は必要になった場合だけ追加し、runログ・cache・Build成果物はここへ置かない。追加時はこの索引とrootのAGENTS.mdから参照する。

|スキル|使う場面|
|---|---|
|[game-design-critique](game-design-critique/SKILL.md)|MDA、レンズ型の問い、パターン、バランス理論でゲームの面白さを机上診断し、改善仮説と試遊手順を作る|
|[llmgameengine-physics-logging](llmgameengine-physics-logging/SKILL.md)|物理ControllerのConsole／Lab／SDK9で、試遊・通常テスト・詳細調査のログ量を選ぶ|
|[llmgameengine-gpu-profiling](llmgameengine-gpu-profiling/SKILL.md)|Nsight Graphicsの接続・GPU負荷計測・結果照合と同条件の速度比較|
|[llmgameengine-ios-port](llmgameengine-ios-port/SKILL.md)|Windows・Mac・ブラウザなど JIT が効く環境のゲーム（three.js、C#）を iPhone に対応させる手順、症状別の対処、実測と失敗の記録|
|[llmgameengine-testflight](llmgameengine-testflight/SKILL.md)|「TestFlightでビルドして」と頼まれた時に、iPhone用のゲームをビルド・検査して送る（Mac）|

呼出し例：`$llmgameengine-physics-logging 普段のテスト用にLabを起動してください`。

GPU計測の呼出し例：`$llmgameengine-gpu-profiling この製品のGPU負荷をNsightで調べてください`。

branch／worktreeごとに実装の対応範囲が異なる。スキルの配置先とエンジン実行先を区別し、対応するcheckoutを確認してから実行する。スキルの存在だけで全手順の実行を依頼されたとは扱わない。

Codexのrepositoryスキル配置規約は[公式ドキュメント](https://learn.chatgpt.com/docs/build-skills#where-codex-loads-local-skills)に従う。スキル一覧へ反映されない場合はCodexを再起動する。

ゲームデザインの呼出し例：`$game-design-critique Lantern Trailを面白さの観点でレビューして`。付属の机上レビューと検証器は[ゲームデザインSkill](game-design-critique/SKILL.md)にまとめる。人間のプレイテストの代わりにはしない。
