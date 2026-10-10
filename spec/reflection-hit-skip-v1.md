# 命中後の反射trace計算を省く公開制作契約

2026-10-09。`WaterSceneReflectionOptions.SkipInactiveTraceWork`は公開C#の`When`と数値成分取得を使い、不要になった反射traceの式を評価しない。既定falseは従来の生成経路を維持する。`ReuseProjectedViewDepth`とは独立に選べる。

```csharp
var screen = WaterSceneReflectionAuthoring.Trace(shader, main, excludedLayer,
    receiverSurface, waterVisible, normal, roughness,
    new() { Steps = 16, RefinementSteps = 4, ReuseProjectedViewDepth = true,
        SkipInactiveTraceWork = true });
```

## 範囲と命中の保持

- marchの各stepは`eligible && !found`の場合だけ、World位置・投影・donor depth・再構築・crossing・Takeを計算する。step数や距離／厚みを減らす品質設定ではない。
- 交差区間だけが成立している段階ではmarchを続ける。精密化に失敗したとき、後続のstrict slab hitが必要になり得る。
- coarse hitが見つかっても、先行するbracketの精密化は続ける。より近いfine hitを採用する旧条件を維持する。精密化はalive=falseになった後だけ省き、final fineもaliveで評価を選ぶ。
- roughness・normal・origin・directionのcheckpointとconfidenceの有限性・範囲検査は条件付き範囲の外に残す。全Uniform／Bindingの検査は従来どおりで、不要画素の入力を省略できる契約ではない。

Whenの内部値を外へ漏らさず、stepの必要結果をFloat4のUVxy／rayDepth／flagsへ返す。flagsはValid=1／candidate=2／take=4の小さい整数で、candidateとtakeはValidを含むため値は0／1／3／5／7になる。公開`Components<T>`／`Component`から型付き値を取得し、制御状態を更新する。この内部packはゲーム作者に手作業を要求しない。

## 一般API・保存・容量

成分取得は[数値Shaderの成分取得](numeric-shader-components-v1.md)の汎用Compute APIであり、反射専用Backend分岐ではない。新操作使用時だけIR27／`numeric-components-v1`を使い、When／投影Depth／proof／outlined検査と同じ保存・能力・Scope検査へ接続する。旧Temporal Surface IR26を変更しない。

step packは1つの再利用Native。Tidalは従来31→32Native、既存32上限を維持する。追加GPU Pass／Resource／Uniform／Historyはない。Graph上限を超える作者設定は従来どおり具体的に拒否する。候補失敗時の旧版保持、Cook済み実行、Simulationとの境界を維持する。

実際にGPU費用が減るかはbranchの分岐・命中分布にも依存する。同一製品・同一Sceneで画像とGPU時間を測定して採用し、未実行範囲の数値結果を検査済みとはしない。
