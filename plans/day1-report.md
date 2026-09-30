# W1 / Day 1実装報告

実施日: 2026-09-30（日本時間）。Day 1の受入範囲は完了、W1全体は進行中。
ユーザー依頼「day1で進めれるところは進めてください」に基づき実装した。
人間の実作業時間は未計測。104週計画の人間時間へAgentの稼働時間を加算しない。

## 完了したこと

- 計画書を参照してv1要件・C#所有境界・範囲外・検証時期を[要件索引](../spec/requirements.md)へ整理。
- Windows x64、既存.NET/VS/MSVC、Android SDKフォルダ、Quest 3/iPhone/Android所有申告と未確認項目を[対応表](../spec/platform-matrix.md)へ記録。
- .NET SDK `10.0.401` / runtime `10.0.12`を公式SHA512確認後、workspace内へ導入。SDK/TFM/言語版、NuGet source、解決packageとcontent hashを固定。
- 空Coreと共通RunnerをC#で実装。AOT用JSONはsource generationを利用。
- 不足していたWindows SDKライブラリをMicrosoft公式NuGetから復元。CoreCLR/AOTの実起動まで確認。
- PowerShell 7のbootstrap/検証スクリプト、Windows向けCI設定、Git初期化（main）、生成物のignore、SDKのADRを作成。

## 受入結果

最終run: [実行report](../artifacts/day1/run-20260930-142333-820/report.json)。UTCのrun名は日本時間23:23:33頃に対応する。

|確認|結果|証拠|
|---|---|---|
|exact SDK・locked restore|成功|SDK版`10.0.401`、ToolchainとRunnerのrestore log|
|CoreCLR Release build|成功、警告0・エラー0|[build log](../artifacts/day1/run-20260930-142333-820/coreclr-build.log)|
|CoreCLR起動|exit 0、`mode=CoreCLR`、`dynamicCodeSupported=true`|[startup log](../artifacts/day1/run-20260930-142333-820/coreclr-startup.log)|
|NativeAOT publish|成功、実exe生成|[publish log](../artifacts/day1/run-20260930-142333-820/nativeaot-publish.log)|
|NativeAOT起動|exit 0、`mode=NativeAOT`、`dynamicCodeSupported=false`|[startup log](../artifacts/day1/run-20260930-142333-820/nativeaot-startup.log)|
|不正引数|両Runtimeともexit 2|各`invalid-argument.log`とreportの期待/実終了コード|
|証拠の対応|10コマンド・2metadata検査が全成功。ソース15件・生成物9件のSHA256を記録し、独立レビューでも一致確認|`report.json`|

両Runtimeの起動metadataはruntime `10.0.12` / `win-x64` / `X64`。
成立したのは空Coreの`boots`段階。物理の決定性、ゲーム機能、描画、他Targetのvalidated状態は示さない。
画面が無いHeadless起動試験なので、FrameBundleは今回の必要証拠に含めない。

Gitは初期化のみでCommitは未作成。reportのsourceRevisionはnullで理由を明記し、実行ソースは個別SHA256で識別している。
リモートRepository・PR・配布先は未設定。CIは設定済みでGitHub実行は未検証。

## 発生した問題と解消

最初のAOT試行はWindows SDKの`advapi32.lib`不足で失敗。次の試行はSDK package pathのseparator不足で停止した。
ライブラリ復元とpathを修正し、最終runを新しい証拠フォルダで全実行した。以前の失敗logは保存している。
検証スクリプトは証拠フォルダの再利用を拒否し、CoreCLR生成物もrun内へコピーして実行・hash記録する。

## W1の残作業

1. リモート保存先、初期Commit/レビュー運用、実行証拠の保管・共有方針を確定。
2. CIの初回実行と、別のclean環境でのbootstrap/build/launch確認。
3. Quest 3/Android/iPhoneの型番・OS、接続/開発者設定、Android SDK/NDK/JDK、Mac/Xcode/Apple署名環境の棚卸し。
4. 最低対応OS/GPU/指定端末と初期ライブラリ候補を絞り、採用時に版・ライセンス・AOT/ARM64を確認。
5. W2のARM64数値比較に利用する実行環境の確保。固定小数点形式とBackendは予定どおり試験後に判断。

W1全体完了やG0通過とは扱わない。後続のECS/Renderer/物理を先行して作り込んでいない。
