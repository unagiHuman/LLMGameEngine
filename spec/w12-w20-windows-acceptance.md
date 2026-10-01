# W12〜W20: Windows検索・診断Alphaの先行受入

2026-10-01。ユーザーの「W20まで進めれるところまで」に従う試験前基準。週次計画W12〜W20、長期§4/6/15/16/17を参照。原計画のG0/クロスCPU依存・未測定指標をWindowsの成功で埋めない。W1〜W11のfixture/幾何/画像/数値許容差は維持する。

## W12: 凍結課題と測定の区別

初期の公開smoke課題は3種: (1) W11の合法Scene patch→同入力成功→復元、(2) C#のglTF限定Importer実装→正常/壊れたAssetの試験、(3) 閉じた扉のScene不具合をReplay差分→画面/State/Source/関連試験/Contextで調査する。新実装を始める前にこの組を固定する。試行・失敗・修正とwall-clock実行時間を残す。未公開30課題の成功率や異なるLLMの比較とは扱わない。

APIから取得できないモデルID/実LLM token数/人間介入時間/初回原因特定時間はnull＋理由。CLI/テスト所要時間とLLM作業時間を区別する。Context budgetの保守的推定を実LLM消費tokenへ転用しない。少なくとも3操作の端から端の証拠を残すが、未測定があるG2全体は完了扱いしない。

## W13〜W16: Repository API

- 正規ソースはGitとfile。Indexは再構築可能な出力、編集の保存先や唯一のDBにしない。file hash、sourceRevision（取得不可はnull理由）、indexRevision、scope hash、生成物分類、順序固定のsnapshotを保存する。
- 除外は.git/.cache/.tools/artifacts/bin/obj/Agent設定。外へ解決するsymlink/junctionを拒否し、file/総byte/結果数を制限。索引は新規directoryへ出力。検索の前にscopeの追加/削除/全hashを再照合し、差異はINDEX_STALE。Query文字列とcursorをIndex版へ結び、別query/別版/壊れたcursorを拒否。
- 全文substringとtrigram候補絞込みの最終一致を実装。短いqueryも正しく扱い、file/line/column/range/fileHash/revisionを返す。Ordinal順/重複なし/全pageを連結して一致。通常は生成元を優先し、生成物を隠した理由を返す。
- Roslyn cookerは固定SDK10.0.401のCoreCLR開発tool。RoslynをNativeAOT Runtimeへ持ち込まない。project compile set/implicit usings/reference/define/LanguageVersionとcoverageを明示。一般MSBuild loaderの代替とは称さない。Symbolはproject/assembly/完全名/signatureから区別、definition/reference/hierarchy/callsを提供。意味解析の未解決とcompiler診断を返し、syntax一致を意味binding成功にしない。完全bindingの小型fixtureで同名/overload/inheritance/callの期待集合を独立照合する。
- Graphは実descriptor/source-mapのID/3生成物hashを照合し、field→component→Scene/System/Scenarioを限定追跡。Scene v1 Motionと手書きcourseを別型とする。Prefabなど未実装関係はunresolved。文字列一致だけで依存edgeを捏造しない。
- Context Packは要求対象・code/schema/関連試験/診断を必要範囲だけ返す。UTF-8総byteと保守的token上限（1 byteを1 budget unit、実token数ではない）をmetadata/cursor込みで守る。省略理由・継続cursor・source bindingを返し、巨大prompt/秘密file/Repository全dumpを既定で含めない。MCPは同じread-only APIのJSON-RPC stdio adapterとし、追加のshell実行権限を作らない。
- NativeAOTとCoreCLRのqueryは同じcooked Indexを読み、意味/canonical query結果が全byte一致。CoreCLR cookerの2回出力も一致。編集/削除/追加・不正hash・範囲外cursor・outside-root・壊れたsource-mapを負対照にする。

## W17: 構造化ログ

schema/EventId/RunId/Tick/SystemId/EntityId/CodeLocation/buildを付ける。人向け文、観測、派生値、仮説を別fieldにする。最後のwriterや時間近接を原因の証明にしない。既定fieldはallowlist、無制限文字列/巨大配列/secretを流さない。

rate limitとbounded ring bufferにaccepted/dropped/evicted counterを付け、overflowとrate抑制の負対照で正確な件数を確認。Replay入力/必須Stateは別のlossless保存経路。欠落したReplayをcompleteにしない。CoreCLR/AOTで固定event内容一致（wall-clock/性能は正規payload外）。

## W18: AssetとFrameBundle

glTF2の限定Mesh/Material subsetを明示。初期subsetはTRIANGLES/POSITION float VEC3、unsigned indices、baseColorFactorとbounded buffer/accessorを対象にする。拡張・skin/animation・texture・sparse等の非対応は診断し黙って成功にしない。offset/stride/alignment/byte長/indices/NaN/Infinity/不正URI/path escape/重複propertyを保存前に拒否。

source/dependency bytes＋Importer版＋settingsからassetHashを作り、同じ入力の2回cookが全byte一致。表示用floatをSimulationへ返さない。正常triangleの頂点/indices/materialを固定期待と照合。glTFの描画は後続と区別し、box Rendererをimported meshの表示と称さない。

FrameBundleは同じBuild/Asset/Source/input/State/Tick/frame/RGBA/PNG/Run/Epoch/cameraへ結ぶ。別Build/State/画像の混合、壊れた長さ/CRC/hashは拒否。取れないGPU timing/補間/XR等はnull理由。既存W11 capture受入を維持。

## W19: Runner分離と限定Checkpoint

通常診断modeはConsoleと別の実processがSimulation/GPUを所有し、versioned/sequence付きbounded IPCで低頻度のState/RGBA readbackを表示する。stale sequence/frameや別buildを拒否。GPU結果からSimulationを更新しない。

Runnerを実際に強制終了してConsoleのHWND/応答/最後のcaptureと保存logが残ることをnative probeで確認。例外を模したフラグだけでcrash試験を代替しない。既存in-process W11 modeは従来試験用に保持し、新しい通常診断modeの分離と区別する。

Checkpointは限定courseのSource/input/契約/build/正規State/位置/終端を結ぶ。初期入力からprefixを再構築しexact Stateを検証した復元はその方式を明示（一般ECS bufferの直接Snapshot復元ではない）。復元後のsuffix全Stateがfresh replayと一致。不正/異なるsource/input/rule/hash/欠落stateを拒否し、受入済み状態を保持。Replayの入力はlossless、Telemetryのlossとは別。

## W20: 差分・不具合Artifact・測定

全canonical metadataの最初の差異とGameplay fieldの最初の差異を区別して返す。再収束があり得るため単純binary searchを前提にしない。XYZ/status/failure/entity field差分、左右Source/input/build/traceを結び、関連画面/試験/Source/contextへの参照を保存する。

凍結不具合は橋を合法幅へ変更して扉を閉じたままのScene（既存bridge-onlyケース）と合法2field修正後。同inputでDOOR Tick36対SUCCESS Tick55。metadataはScene差でTick0、Gameplay差はstatus/failureのTick36。原W11 geometryを変更しない。調査はこのScene設定不具合の対照であり、未公開code-bug benchmarkと称さない。

負対照はtrace gap/重複Tick/不正hash/別input/terminalの後続State/mixed artifact。不正差分を成功にしない。100k LOCのsynthetic fixtureは生成条件とhash/除外/ページングを固定し、warm queryのp50/p95をwall-clockで計測。log ON/OFFの固定反復・warmup・timingを保存し、目標p95≤1s/log overhead≤5%に達しない場合は失敗/未達をそのまま記録。短時間ノイズや実repositoryのLOCを100kへ換算しない。

## 保存と統合

新しいrunへ全commands/report/Build/file SHA/CPU payload/FrameBundleを保存。通常eng/verify.ps1のlocked restoreとW1〜W11回帰に追加し、source commitのclean clone/hosted CIとcandidateを区別する。実装2系統以内、GPUはrootのみ。未実行のARM64/Mobile/可視UI/未測定LLM指標を残す。
