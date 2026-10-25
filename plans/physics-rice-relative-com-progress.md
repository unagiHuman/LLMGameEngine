# 球形米の相対COM差・摩擦行準備の再利用

2026-10-11。[Cloud引継ぎ](physics-codex-cloud-handoff.md)からLinux CPU開発を再開した結果。[数値・適用契約](../spec/physics-rice-relative-com-v1.md)／[同process比較Probe](../tests/Engine.Physics.RiceComparison.Probe/README.md)。

## 変更

SphereCcdの接触探索で入口の相対COM差をdrift・分離証明・Sphere witness／normalへ渡す。正接触の再利用を先に行い、counter・known slot・候補順を保つ。SphereCcdの摩擦行ではpairの反対向きarmと等方慣性を使い、B側Jacobian／ResponseをA側の負値、B側角DotをA側の丸め済みDotから作る。wallのゼロB側計算も省く。

Q16 RNE、分母の左結合、逆質量除算、tangent／Impulseの準備と適用順は維持する。新cache・配列・Tick割当は追加しない。genericのVelocityAxisと旧solver経路を残し、公開API・W08・既定cached／Capsule・品質0.25mm／最大32repairを変更しない。

## 実行条件と比較

baselineは編集前 `af23924fd86de55a898b33266502a918bc5b5a47`。Linux x64、Intel Xeon Platinum 8573C、CoreCLR10.0.12、固定SDK10.0.401、Release、worker1。SDK配布のSHA512を公式releases metadataと照合し、managed Core／Physics／RiceProbeだけを私有restore／buildした。tracked lockとglobal.jsonは変更していない。

baselineでTick128とTick256のW08を一度生成し、同processの独立AssemblyLoadContextへ両製品を読み込む。各入力warm32後に元保存を再Load、measure32、各Tickの先行順を交互にする。profileは両側true、自然GC、tiering／PGO／affinityを変更していない。Load／Save／全統計照合は時計外、Stepのdelegate費用は含む。比較処理のGC／cacheやCloud host負荷による影響は残る。

最終版と編集前の全Tick時間（ms、baseline→candidate）：

| 入力 | 平均 | 中央値 | p95 | 最大 | 15.625ms超過 |
| --- | ---: | ---: | ---: | ---: | ---: |
| Tick128→160 | 35.475→34.870 | 30.392→29.392 | 82.820→81.270 | 87.544→81.368 | 32→32 |
| Tick256→288 | 38.009→37.837 | 31.993→32.106 | 80.148→79.788 | 82.836→80.044 | 32→32 |

平均短縮は初回1.705%、二回目0.454%。両窓の全64測定Tickが予算超過で**64Hz未達**。二回目中央値は微増し、この短窓から強い全体速度利益は確定しない。ContactRows平均は5.539→5.248ms／6.016→5.824ms、Preparation平均は18.153→17.631ms／19.273→19.112ms。接触準備の演算削減と厳密一致を確認した限定改善として採用する。割当平均は両側同じ6,090／6,096bytes。phaseの内訳をTotalへ加算しない。

各窓のwarm32＋measure32、合計128のpaired TickでSave全byteと整数統計29項目が一致。Tick160最終Saveは `894b3a3a358b997dcc311718eb2130a1eae0688db173812e732ca1e1dd5ecd19`、Tick288は下記品質確認と同じhash。最終Physics製品SHA256は `1435b6a2983cc60475e8a95a96786ae8712f1b5b9094808a47ea57a2cb4ac98c`。

相対COM共有だけの第一stageは接触探索平均が初回4.628→4.419ms、二回目4.756→4.512msだったが、全Tickは37.104→37.279ms／39.203→38.409msで利益が小さい。これを受け摩擦行の重複演算も削減した。旧Windows約22.5msとの改善率は算出しない。

## 一致・品質

摩擦軸のdirect differentialは783normal×2tangent×2sign×wall／pairの6,264caseで全5vector・3scalarのrawが一致。微小Cross成分raw1／2を32個、arm scalingのRNE tieを12個含む。Cross／Responseのhalf境界はcoverage0で未確認。適用外のoverflow／zero-direction10診断は同じ例外type／messageだったが、全Int64合成入力の例外順保証へ広げない。最終RiceProbe Buildは36.83秒、比較Probeは2.86秒、direct Probeは3.07秒、いずれも警告0／error0。独立reviewで数値契約・比較時計の修正事項なし。

最終製品のCCD12はbaseline report全fieldと一致。通過防止、新partner、terminal repair、fast-bodyのpile非干渉、繰返し拒否とSave／Tick／統計／Timingsの保持・再試行を確認した。Tick256→288のあおりはReplay16／Load32／negative・copy checkが成功、独立侵入oracleも通過。最大米間0.248718mm、鍋床0.192719mm、逃出0。最終Saveは `111a4e7fb856ff003218663a799d234db38eeb007190dbfbbc34854a3b50ee3d`。

第一stageで旧cached／Capsule256、persistent／Capsule16、local／Capsule16、sphere／Sphere16の各4Tickを比較し、Save全byteと全非時間report fieldが一致。追加の摩擦helperはSphereCcd限定で、これらのgeneric経路を変えていないため同じ確認を反復していない。

必要な短い原本はignored `artifacts/physics-rice-relative-com-cloud-20261011/` に保持する。source／製品／入力hash、paired samples・phase、CCD／品質report、失敗原本を保存。再開入力は `before-first-toss.rice.bin` のTick128一つへ整理し、Tick256はbaselineの初回32Tick→追加96Tickで再生成できる。削除した重複保存のhash・生成CLIも残す。再開確認CLIで `--grains 1000` を省いた一回は既定粒数不一致 `RICE_SNAPSHOT_GRAIN_COUNT` でStep前に失敗し、ログを保持して粒数指定後に確認した。受理済み性能値にこの失敗は含めない。GitHubへはsource・契約・この進捗・比較Probeを渡す。

## 再開と残り

私有Buildの手順は[Cloud引継ぎ](physics-codex-cloud-handoff.md#codex-cloudの環境準備)、測定CLIは[比較Probe](../tests/Engine.Physics.RiceComparison.Probe/README.md)を使う。保存入力はignoredのため別環境では必要になった時だけbaselineで生成する。baselineの製品を先に凍結し、短い変更対象の確認を続ける。

LinuxのこのCPU窓はWindows hostの64Hz・描画・GPU・NativeAOT・SDK配布・他CPU・複数worker・一般Worldを認証しない。既存Vulkan／RiceLabはWindows依存でこの環境では描画確認していない。次はCandidateCoverageとVelocityの大きい処理について、実行回数や同じ入力の重複計算を測って削減対象を選ぶ。候補削減の近似、丸め・反復数・品質の緩和を速度利益へ置き換えない。
