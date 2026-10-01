# W3 描画・Reload成立性試験

2026-10-01、試験前の範囲と受入基準。Windows先行というユーザー指示に従う。正式なBackend採否はW4。長期計画書§11・13、週次W3に対応する。

## GPU描画

Silk.NET.Vulkan 2.23.0のC# Bindingを使い、Vulkan 1.1 / SPIR-V 1.3で256×256のRGBA8_UNORM画像に三角形を描画する。頂点は(-0.65,-0.65)、(0.65,-0.65)、(0,0.65)。初期色は(0.15,0.55,0.95,1)、交換色は(0.95,0.35,0.15,1)。floatは描画専用でSimulationへ戻さない。

- 実GPUのcolor attachmentからtransfer/readbackでraw RGBAとPNGを保存する。CPUによる画像の模造は行わない。
- 内部の色、外周の背景、三角形の被覆を独立に確認する。UNORM色の丸め差は最大2/255とする。画素境界上は除外して幾何と照合する。
- 同じRenderer/Device内で、新fragment pipelineの作成とGPU完了を確認して交換する。RenderEpochを1から2へ進め、異なる実画像を保存する。
- 壊れたSPIR-Vを診断して拒否し、旧pipelineで再描画する。交換後の画像とraw全byteが一致し、RenderEpochは2を維持する。
- CoreCLRとNativeAOTを別の実行として記録する。GPU不在のhosted CIでは描画を成功扱いにしない。

画像をユーザーへ提示するが、window/swapchain、入力、validation layer、Android/Quest/Metalの実行はこの試験に含まない。製品Resource管理・リーク計測・100回交換はW22以降。

## Shader再現ビルド

公式Slang 2026.19のWindows x86_64配布物と公式release digestを固定する。ソース、compiler配布物、実行compiler、完全なCLI引数、SPIR-VにSHA256を付ける。別の出力フォルダへ2回compileし、全byte/hashが一致することを確認する。無効sourceはcompile失敗し、出力がないことを確認する。

現repoには移行対象の既存GPU Shader資産がない。今回新規のcanaryの再現成功と、未提供の既存Shader資産の移行・再現は区別して記録する。compilerはbuild時toolでありRunnerに埋め込まない。

## CoreCLRコード更新

固定.NET SDK 10.0.401のRoslynで生成したmetadata/IL/PDB deltaをMetadataUpdater.ApplyUpdateで適用する。同じprocessでメソッド本体の結果が変わり、Hostの継続状態が維持されることを確認する。署名変更とcompile失敗は適用前に診断して拒否し、旧メソッドの結果を再確認する。

対象は限定したmethod bodyの成立性で、任意コードのHot Reload対応を保証しない。NativeAOTの動的コード更新は対象外。製品のCode/SimEpoch、ALC、移行、再起動復元はW23〜28。

## 証拠

新しいrunにコマンド/終了結果、source revisionと作業ツリー差分、ソース/生成物hash、compiler metadata、GPU情報、実画像、コード更新delta/診断を保存する。Commitしたソースでcleanな作業ツリーの最終検証を行い、画像と対応Commitを記録する。ARM64・他OSの未実行を明示する。
