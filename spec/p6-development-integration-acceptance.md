# P6追加受入 — 新ゲームの開発操作とReload統合

2026-10-01。ユーザーの追加依頼により、W75のGameView統合とW76の新ゲーム通し受入を補足する。原計画、実装前に凍結したP6受入・fixture、旧W1〜W28の証拠は変更しない。本追加条件の実装・検証は未完了。以前の候補試験の成功を本条件の成功として扱わない。

対象はWindows x64のGravity Gateと、公開SDKから生成するゲームテンプレート。既存の開発Console・Reload基盤を公開境界から接続し、ゲーム内Start/PauseやSave/Loadだけで開発機能の統合済みとはしない。Unity同等の総合Editorや画面の埋め込みは要求しない。

## W75 — 開発操作

- 開発Consoleから対象ゲームを選び、Play/Pause/Step/Reset/Captureを操作できる。Playは検証済みBuildを起動または再開し、変更がなければ再ビルドを必須にしない。初回・変更後のbuild失敗は構造化通知し、旧Buildを新Buildとして表示しない。
- Pause後は入力・描画・診断操作でauthoritative Tickが進まない。Stepは進行可能な状態で正確に1固定Tick進め、実ゲームの入力記録・State・描画に反映する。title/goal等の非進行状態では明示的に拒否またはno-opを記録する。Resetは保存済み編集Sceneから初期状態を再構築し、実行中の変更を編集元へ暗黙保存しない。
- 実ゲームのObjectId選択をInspector、field provenance、source/code jumpに接続する。Capture操作は同一の受理済みフレームに対応するColor/Depth/ObjectId、正規State、Tick、Source/Build/Asset識別子を保存し、異なる状態の混在を拒否する。
- W19の別Runner方式を新ゲームにも接続する。Runner終了後もConsoleと最後の受理済み診断情報を保持し、再起動操作を提供する。

## W75〜W76 — Reloadと状態保持

- Data更新を新ゲームのTick境界で候補検証後に適用し、旧値・新値・理由・transactionとepochを記録する。適用・Undo・不正候補拒否を実ゲームで確認し、失敗時の半適用を許さない。
- P6が対応するTexture/Mesh/Shaderの更新を実描画へ接続する。成功時の表示・RenderEpoch更新、破損候補時の旧表示保持、GPU完了後の旧資源回収を実GPUで確認する。対応subsetを列挙する。
- CoreCLRの対応メソッド変更をGravity Gateの実ルールへ適用し、状態保持と次Tickの新ロジック実行を確認する。非対応変更は明示的に再ビルド・状態移行・再起動へ誘導する。
- CoreCLRとNativeAOTの実再ビルド・別process再起動で、新Buildへの全State/入力cursor/pending入力/設定/Scene・Asset契約の復元を確認する。NativeAOTの再起動を動的コード更新と称さない。移行・compile失敗は旧Runner/Stateを維持し、候補検証と復元完了後に切り替える。
- 同ロジックへの復元は記録済み入力suffixの全正規State一致を確認する。ロジック変更時はCode/SimEpochとReplay branchを記録し、旧ロジックとのState一致を要求しない。新ロジックが実行された独立の期待値を検査する。

## W76 — 証拠と完了判定

Gravity Gateで上記の実操作を通し、生成テンプレートでもengine内部patchなしで同じ開発経路を利用できることを検証する。CoreCLR/NativeAOTの対応差、実process IDとBuild hash、更新前後のState・画像・epoch、失敗と回復、資源回収を新runへ保存する。変更なし起動、変更後build→起動、対応Reload、状態復元の所要時間を別々に実測し、既存予算を緩めない。

正式Sourceのfresh cloneと同Sourceのhosted CPU CIで再現確認する。GPU/UIは実Windows検証を必要とし、CPU CI成功で代用しない。自動native操作と人間の可視操作、Windowsと他Targetの未検証を区別する。本追加条件を満たすまでは、P6の新ゲーム向け開発操作・Reload統合を未完了として進捗に残す。
