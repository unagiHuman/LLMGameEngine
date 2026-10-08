# 小型モデルのための CPU Walk 環境

既存 `PhysicsWalkGame.cs` と `PhysicsWalkScene.cs` を Compile Link し、公開 `Engine.Physics.Session` だけを参照する。既存エンジンと既存 Walk の source を変更せず、Renderer、Console、実時間待機を必要としない。小さな模倣学習の実験用であり、LLM の一般言語能力や高速な並列学習環境の完成を示すものではない。

## stdin/stdout 境界

`--serve`（引数なしでも同じ）は UTF-8 の一行 JSON request を一つ読み、一行 JSON response を一つ返して Flush する。stdout は JSON のみ。予期しない物理エラーの診断は stderr に書き、`ENGINE_FAILURE` response 後に exit 1 とする。close または stdin EOF は exit 0。起動時の追加 handshake はない。

```json
{"op":"reset","seed":17,"instruction":"右へ進め","horizon":16}
{"op":"reset","seed":17,"instruction":"右へ進め","horizon":16,"goalSteps":12}
{"op":"step","action":1}
{"op":"step","action":0}
{"op":"close"}
```

成功 response は `ok`, `done`, `success`, `observation`。拒否には `ok:false` と `error:{code,message}` を付け、現在の観測・done・success を返す。reset 前は observation が null。未知 field、重複 field、未知 op、不正型も拒否する。JSON は 4096 文字、depth 8 以内。

observation は `xRaw`, `yRaw`, `zRaw`, `grounded`, `tick`, `episodeStep`, `horizon`, `instruction`, `initialXRaw`, `targetXRaw`, `remainingXRaw`。raw 座標は Q32.32 整数を lossless の十進 **文字列** として返す。1 unit は `4294967296` raw。tick は既存 Simulation の Tick、episodeStep は pre-roll 後を 0 とする。seed や train/test split は policy 観測に含めない。

## 課題と初期状態

両指示で観測する marker は `initialXRaw + goalSteps × Scale/64`、remaining は marker との差。reset の optional `goalSteps` は整数 1〜16、未指定時は 8 で v1 と同じ `initialXRaw + Scale/8`。同じ seed・goalSteps では instruction 以外の初期観測と完全物理保存 bytes が一致する。WAIT に対して marker を初期位置へ差し替えず、指示なし baseline へ課題を漏らさない。goalSteps 自体は observation に追加せず、距離は既存の target/remaining から分かる。

action 0 は WAIT、1 は RIGHT（毎 Tick `+Scale/64` の X displacement）。どちらも Jump と Y/Z displacement は使わない。毎 Tick `QueueFloor(false)` で床を固定し、離散 action を既存の完全 command tape に記録する。RIGHT の教師は remaining が正なら 1、それ以外は 0。WAIT の教師は常に 0。

seed は非負 Int32。決定的 hash から 1〜4 Tick の pre-roll を生成する。各 Tick の X量は `1〜16 × Scale/8192`、Z量は `1〜16 × Scale/16384`。seed 0〜999 は正 X/Z、1000 以上は負 X/Z。初期移動の最大絶対量は X が `Scale/128`、Z が `Scale/256` で、床中心付近に閉じる。seed 1000 以上は学習側で使わない負の配置を確認するための小さな分布変更であり、一般的な未知環境への汎化を保証しない。

horizon は 1〜32、既定 16。終了は episodeStep が horizon に達した時点。success はそのときだけ確定する。RIGHT は marker 到達、WAIT は初期 X の維持を評価し、X 誤差と Z drift は `Scale/1024` 以内、Grounded が true、X が `(-Scale/2,Scale/2)`、Z が `(-Scale/8,Scale/8)` にあることを要求する。RIGHT は goalSteps Tick（既定 8 Tick）で marker へ到達でき、残りは WAIT。horizon が goalSteps 未満の RIGHT 課題は到達不能でも有限時間で終了する。距離拡張は床中心付近の短い直線移動だけを対象とし、action・許容・観測 schema・評価条件を変更しない。

reset は新しい Game の初期状態から pre-roll を行い、検査が成功した候補だけ交換する。完了後の step と不正 action は状態を変えない。学習モデル・指示・評価器の設定は物理保存へ追加しない。

## 確認

```powershell
.tools/dotnet/dotnet.exe build src/Samples.LearningWalk/Samples.LearningWalk.csproj -c Release
.tools/dotnet/dotnet.exe <Samples.LearningWalk.dll> --verify --output <new-directory>
.tools/dotnet/dotnet.exe <Samples.LearningWalk.dll> --serve
```

`--verify` は従来の再現 reset、指示間の観測漏洩、train/test 配置、action、床固定、不正入力保持、両教師の成功と誤指示行動の失敗、有限 horizon、短い完全 Save/Load/Replay の 18 検査を維持する。距離 4/12 の教師成功、距離 10 の paired 観測と物理 bytes、不正 goal の拒否保持、未指定と明示 8 の互換、時間不足、距離 12 の完全 Save/Load/Replay を 7 検査追加して計 25 検査とする。`report.json` と既定距離 8 の `episode.phywalk` を新しい directory に保存し、既存実験の保存成果物を書き換えない。

通常 Step は既存 Walk の Save/Load による候補検査を維持する。高速化された学習専用 Physics、並列 world、大量学習、Render 統合、一般的な自然言語指示はこの sample の範囲外。実際の処理速度とモデル性能は外側の実験で別々に測る。
