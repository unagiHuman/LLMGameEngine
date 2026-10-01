# Repositoryと診断Alphaの使用範囲

2026-10-01。W13〜W20のWindows先行実装。試験前基準は[受入](w12-w20-windows-acceptance.md)、実行成否は[進捗](../plans/w12-w20-progress.md)で確認する。

Repository Indexは編集されたSourceとは別の再生成物。固定SDKのCoreCLR cookerで構築し、Engine.CliのCoreCLR/NativeAOT共通APIで問い合わせる。Queryの開始時にscope全体のfile集合と全SHA256を再照合する。変更後はIndexを新しいdirectoryへ再構築する。Indexを手で編集してSourceを更新する機能は提供しない。

既定のformal profileは`tests/repository/formal-profile-v1.json`。src/tests/assets/spec/engと明示build設定を対象とし、plans/README/AGENTSは含めない。.git/.cache/.tools/artifacts/bin/objとAgent設定は除外する。生成物は生成元を優先し、表示から省いた理由を返す。UTF-16位置はSourceの文字列範囲、budgetはmetadata/cursorを含めたUTF-8応答byte数である。1 byteを1 budget unitとする上限は実LLM token数ではない。

Roslynのcookは明示compile集合・define・implicit using・referenceを持つ。一般MSBuild loader、Source Generatorの全実行、全projectの完全bindingとは扱わない。完全bindingの小型fixtureとformal repositoryのpartial coverageを分ける。Component source-mapに基づく関係と、手書きcourseの関係も区別し、Prefabなどの未実装関係をunresolvedとして返す。
Cookerの依存復元は共有lockと同じ`win-x64 / PublishAot=true`条件を使い、build・実行は`PublishAot=false`のCoreCLRとする。Roslyn cookerのNativeAOT build/publishは禁止する。復元条件と実行形式を混同しない。

MCPは[2025-06-18 lifecycle](https://modelcontextprotocol.io/specification/2025-06-18/basic/lifecycle)と[tools](https://modelcontextprotocol.io/specification/2025-06-18/server/tools)に基づく限定read-only stdio adapter。initializeとinitialized通知を済ませてから同じRepository APIのtoolsを呼ぶ。外部connectorの登録や任意shell実行機能は追加しない。

診断modeでは実Runner processがcourse SimulationとVulkan rendererを所有する。Consoleのquery/validation用の完全reference replayと、Runnerで観測したlive prefixは別記録。RUNNING中にRunnerを終了したprefixをcomplete replayにしない。Consoleは最後の検証済み画像・Stateを保持する。

Checkpointは限定courseのSource/input/build/正規Stateを検証し、初期入力からprefixを再構築してから受理する。一般ECS bufferを直接復元するSnapshotとは異なる。Telemetryのrate抑制やring evictionはloss counterを持ち、必須Replay入力/Stateの保存と分ける。

glTF2のMesh/Materialは限定subsetのcookを行う。glTFの一次基準は[Khronos仕様](https://registry.khronos.org/glTF/specs/2.0/glTF-2.0.html)。診断canvasは既存W11のbox rendererであり、cookしたglTF meshの描画は後続作業となる。

W20の凍結不具合は、橋の幅を修正し扉を閉じたままのScene設定。DOOR Tick36と、扉も開けたSUCCESS Tick55を同じ入力で比較する。Source metadataの最初の差はTick0、Gameplayの最初の差はTick36。再収束のあるtraceを誤判定しないため線形走査を使う。未公開code-bug benchmarkの結果として扱わない。

検索の100k LOCは固定生成のsynthetic fixture。検索p95≤1sとlog overhead≤5%は測定目標であり、functional試験の成功と別に成否を記録する。実LLM token、人間介入時間、初回原因特定時間、ARM64/Mobile、可視UIの人間操作、一般接触物理はこのWindows受入から認証しない。
