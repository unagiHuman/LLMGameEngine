# 柔らかい肉をつかんで自由切断する最小サンプル

`codex/venison-butchery` の独立Windows CoreCLRサンプル。肉をつかむと体積が変形し、マウスで選んだ位置・向きの刃で切れ込みを入れ、横断すると分離する。分離した片も柔らかく、再びつかみ、再切断できる。

追加の最適化候補として、一方向の接触情報公開とtetの読取り集約を実装し、両方とも旧版の10,314行と厳密一致した。候補は個別patchと実buildで保存し、通常Sourceは受理済みv7を維持する。ほかの開発が継続中のため、最終の速度比較・採否は終了後まで待機する。[候補の実装・品質・参考測定と再開手順](../../plans/soft-meat-structure-progress.md)。安定60FPSは未達。

現在は、柔らかさ・材質・切断guardを保って、境界面／UV／診断の再利用、Vulkanの完了済みMesh buffer再利用、2個の長い物理callbackへ最適化した。10／15／20mmと自由切断の6809状態・500cut結果・3000frame入力、実画像300枚が柔らかさ調整版と一致する。通常frameの割当中央値は約80KBから16KBへ減ったが、安定60FPSは未達。[今回の実装・再測定と失敗原本](../../plans/soft-meat-deadline-progress.md)／[所有と再利用の契約](../../spec/soft-meat-deadline-v1.md)。

現在の肉は、形状剛性を通常6500→4500、スライス1800→1200へ下げて少し柔らかくした。体積・減衰・切断guardは保つ。既存39確認、grab／切断／静止の実動作が通過し、代表15mmの剛体回転を除いた最大RMS変形は約18%増えた。[調整結果と再測定](../../plans/soft-meat-softness-progress.md)／[同じ品質の実録画](../../assets/showcase/soft-meat-appearance/softer-preview.gif)。柔らかさ調整時の切断〜静止357frameは中央値9.5494ms／p95 17.7306ms、22超過で安定60FPS未達。以下の材質・Jobs・最適化の測定は各工程時点の履歴として読む。

鹿肉らしい深い赤、筋繊維、薄い結合組織と湿った艶を追加した。外面と切断面で材質を分け、変形前の材料座標から模様を肉片へ追従させる。[実画像・録画と性能](../../plans/soft-meat-appearance-progress.md)／[材質の契約](../../spec/soft-meat-appearance-v1.md)／[生成素材とPrompt](../../assets/showcase/soft-meat-appearance/README.md)。物理状態は旧Jobs版と一致し、今回の切断〜静止351frameは中央値9.4581ms／p95 18.2182ms、22超過で安定60FPS未達。現在の起動はSurface材質のためHDRと固定Slang compilerを使う。

1〜2cmの一枚を切り、たわんでまな板に倒れる追加モードは、`-Slice`で起動する。Sで肉塊を戻して有限刃の切断を開始する。既定は1.5cm、`-ThicknessMm 10`〜`20`で厚さを選べる。左でつかむ・右で自由切断・中で視点変更・R/C/Escも使える。[スライスの契約](../../spec/soft-meat-slice-v1.md)／[今回の実録画と測定](../../plans/soft-meat-slice-progress.md)を参照する。代表15mmの切断から静止までの常時60FPSは未達。

連続配列と既存JobSchedulerを使うcomponent-v2の[実行契約](../../spec/soft-meat-jobs-v1.md)／[導入時の品質・性能の進捗](../../plans/soft-meat-jobs-progress.md)を参照する。Hostの既定は2workerで、`-Workers 1`は逐次、`-Workers 2`／`4`は分離したcomponentを並列処理する。現在の代表2片は2graph nodes・1tickあたり1回のSchedule、同時Jobは最大2である。導入時は19nodes、CPU物理単体で配列逐次から約15〜18%短縮したが、描画込みで安定60FPSは未達だった。[Jobs導入時の実録画](../../artifacts/soft-meat-jobs/slice-15mm-jobs.gif)300枚は旧版と画素単位で一致した。

Jobs導入前に処理とallocationを減らしたStage2の品質確認、旧新の同条件測定は[最適化の進捗](../../plans/soft-meat-slice-optimization-progress.md)へ記録する。CPU Cut allocationは約67%減り、主測定の非時間データと実PNG300画像は旧版に一致したが、FPS改善は確認できず常時60FPS未達。[Stage2の実録画](../../artifacts/soft-meat-optimize/slice-15mm-optimized.gif)も保存した。初回とStage1の実測原本は保持する。

このcheckoutで起動する。

```powershell
pwsh -File eng/soft-meat.ps1

# 1.5cmスライス。起動した窓でSを押す。
pwsh -File eng/soft-meat.ps1 -Slice -ThicknessMm 15

# 逐次処理で起動。既定は-Workers 2、4も明示選択できる。
pwsh -File eng/soft-meat.ps1 -Slice -Workers 1
```

| 操作 | 動作 |
| --- | --- |
| 左ドラッグ | 肉の表面をつかんで引く |
| 右ドラッグ | 深い刃で連続切断。肉の外から内側を横切ってもよい |
| Shift＋右ドラッグ | 浅い切れ込み |
| 中ドラッグ | 視点を回す。次の切断面の向きも変わる |
| S（Sliceモード） | 新しい肉塊で一枚を切断し、転倒・静止まで観察する |
| R / C / Esc | リセット / 診断画像を保存 / 終了 |

鹿肉の外面と新しい切断面を、既存の公開Vulkan描画APIへ渡す。皮・骨・調理は次の工程。操作、計算、切断予算と近似の詳細は[契約](../../spec/soft-meat-sample-v1.md)、初回の実測値と実録画は[進捗](../../plans/soft-meat-sample-progress.md)を参照する。

```powershell
# CPU機能確認。既定は2worker、1／4も明示選択できる。
pwsh -File eng/soft-meat.ps1 -Checks

# PNG録画・内部Profilerなしの固定負荷。毎描画frameで120Hzを2step。
pwsh -File eng/soft-meat.ps1 -Benchmark -Paced -Frames 1800 -Warmup 600

# 実画面の録画。録画の時間はFPS評価へ使わない。
pwsh -File eng/soft-meat.ps1 -Benchmark -Paced -Record -Frames 600 -Warmup 0

# スライスの主測定と、30fpsの実画像記録を別runにする。
pwsh -File eng/soft-meat.ps1 -Slice -Benchmark -Paced -Frames 1800 -Warmup 600
pwsh -File eng/soft-meat.ps1 -Slice -Benchmark -Paced -Record -CaptureEvery 2 -Frames 600 -Warmup 0
```

出力は `artifacts/soft-meat/run-*`。`report.json`、`frames.jsonl`、`cuts.json`を残し、終了時にproducer／consumer両側のGPU資源を回収する。`-OutputDirectory`で新しい保存先を指定できる。`-ShadersDirectory`は既存の固定forward SPIR-V一式と`effects.comp.spv`を指定する。現在の既定cacheでは隣の`a/effects.comp.spv`も探す。省略時は祖先checkoutの工具・Shader cacheを使い、工具を自動downloadしない。Surface材質は祖先の固定Slang2026.19とwrapperから起動時にCookし、run専用`material-cook`へ残す。

reportの`PhysicsExecution`は最後のモデルの診断で、scheduled／serial tick数はそのモデルのreset以降を数える。run全体の累積tick数とは異なる。詳細は[Jobsの診断契約](../../spec/soft-meat-jobs-v1.md)を参照する。

通常の操作は60Hz描画・120Hz物理。benchmarkも `-Paced` で60Hz描画を選び、省略時は無待機の負荷試験になる。比較用に `-StrokeEnd`（右ボタン解放時に一括切断）を選べる。上限に達したらRでリセットする。今回の実測は有限の肉塊・切断操作ループであり、無制限の細分化を対象にしていない。
