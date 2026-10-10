# ビルド操作の整理とスキル

2026-10-07。ビルド方法をスキル化する前に人間向け操作を検討するというユーザー依頼。`codex/binary-game-sdk` の続きとして実装し、primaryの並行変更は扱わない。計画索引、既存Build進捗、長期§11／§12、W73のSDK境界を参照する。[操作ガイド](../spec/build-workflow-v1.md)、[スキル](../.agents/skills/llmgameengine-build/SKILL.md)。

## 操作上の問題と変更

- Engine CLIの起動Build、配布SDK、ゲーム、広いverifyが混ざり、必要な入口が判別しにくかった。配布エンジンは `eng/engine.ps1 sdk setup|build`、独立ゲームはSDKのnew-game／build-game、Consoleは既存project create／openへ整理した。
- 配布exportは固定.NETと復元済みarchiveを暗黙に必要としていた。`sdk setup` が固定工具とlock／framework manifestのexact packageを準備する。neutral PackageDownload Restoreだけで、エンジン／ゲームのCompileやlock更新をしない。
- SDKと製品の出力名を毎回手入力する必要があった。SDK／ゲーム製品の既定出力を自動採番し、絶対pathを表示する。既存出力の上書き拒否は維持する。
- ゲーム名、template、csproj、runtime、outputを繰り返し指定していた。生成はNameだけ、Buildはゲームfolder／現在位置で実行可能にした。既定templateは既存Source作成と同系統のGravity development、RuntimeはCoreCLR。Physics等は明示選択する。
- PowerShellのValidateSetは大小文字を区別しないが旧dispatchが `-ceq` だったため、`nativeaot` がCoreCLRへ流れた。Runtimeをcanonical値へ正規化して明示Native選択を維持する。
- 通常PATHは.NET 8.0.205のみで、固定.NETを省略した試行は実Build前に拒否された。生成／Buildは準備済み祖先host、DOTNET_ROOT、PATHからSDK 10.0.401を選ぶよう整理した。30秒以内のversion検査だけで、配布wrapperはdownloadやSource Compileをしない。明示Dotnetは従来通り渡す。

manifest pin、payload検査、SDK local feed、runtime別lock、source除外、失敗旧製品保持、出力の重なり／junction拒否を維持する。binary Console、Native別link、SDK自動更新、新Targetは追加しない。

## 確認

SDK wrapperのNoBuild spy fixture `artifacts/binary-sdk-interface-spy/report.json` は22/22。既定生成／exact manifest project選択、同一コマンドの固有出力、lowercase Nativeの実publish引数／lock選択、旧明示指定、出力拒否、verify／Restore／Build各失敗のexit伝搬を確認した。実MSBuildの証明とは区別する。

Sourceの `sdk --help` はBuildせず表示した。`sdk setup` は準備済み固定.NET／Slang／13archiveを再利用したneutral Restoreが成功した。完全clean machineへのdownload／導入は未確認。

SDKの出力先省略による実exportは別名の3世代で成功。最新は `artifacts/binary-sdk/EngineSdk-20261007-045245-92da9b`、binary manifest SHA256 `37be914b9e70d62b6d48f3265418265c3557d5237b88c15755d9231252e40629`。4 engine IL bundle／generatorの受理済み製品を再利用し、配布payloadとAI参照sourceにスキルを含めた。原本は `artifacts/binary-sdk-export/4ff9cc0297aa4ca18dfbf3fc12a654f6/report.json`。

`artifacts/u3/report.json` はNameだけのゲーム生成、ゲーム内のProject／Runtime／Output／Dotnet省略CoreCLR Build、同コマンド再実行、`-Runtime nativeaot` の実publishすべてexit 0。通常PATHにSDK 8.0.205のみでも固定10.0.401を自動選択した。初回CoreCLR製品62fileの全SHA256は再Build／Native publish後も一致し、再実行製品は別dirへ保存された。MSBuildの表示時間は初回CoreCLR6.03秒、再実行1.87秒で、工具探索・検査・Restoreを含む総wallや一般性能改善の証明ではない。

実CoreCLR／Nativeの2 binlogを `eng/verify-binary-sdk-compile-inputs.ps1` で読み取り、29/29確認。Cscはゲームだけ、engine projectの実行とengine／SDK参照sourceのCompileは0、Runtime別DLL参照とNative全体ILC／linkを確認した。新SDKで出力境界／junctionのNoBuild guardも12/12成功。原本は `artifacts/u3/compile-inputs/` と `artifacts/u3/path-guards/`。

`skill-creator` の標準validatorでSource版と `C:/Users/tiger/.codex/skills/llmgameengine-build` の設置版が成功。3fileを同一bytesでコピーした。独立Agentによるスキルの読み取り試行は既存ゲームのpinを選び、SDKを更新せずNative入口と旧SDKの明示host条件を正しく案内した。操作・失敗伝搬・スキル文書の別レビューでも実害ある問題は検出なし。読み取り試行を実Build成功やLLM制作評価と混同しない。

今回の実確認は準備済みWindows x64工具／package cache上の操作とCompileに限定する。完全clean導入、全templateの再matrix、CPU／GPU／Console実起動、他Target、正式保存点受入は追加認証していない。

ユーザーの清掃指示に従い、重複した途中SDK2世代、旧操作fixture、初回setupのRestore fixture、再実行の重複製品、検証ゲームのbin／obj、validator用の一時PyYAMLを削除した。全8対象の絶対path／workspace境界／祖先・subtreeのreparseを検査し、約1,135.16MiBを回収。最終SDK、ゲームSource、初回CoreCLRとNative製品、必要なmanifest／結果／非空log・binlogを残し、共有engine／NuGet／工具cacheは維持した。清掃原本と旧metadataは `artifacts/u3/cleanup-evidence/`。
