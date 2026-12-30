# Mac 用 js-three モジュール 段 0（2026-12-30）

[設計 §7](../spec/engine-mac-module-v1.md) の初回試験を [Mac 担当者の手順](../eng/mac/PROBE.md) にまとめた。対象は Apple Silicon の標準の箱。Mac 実機での成否、製品 SDK の配布・導入、画質と性能は未確認。

## 実行と証拠

- `eng/mac/probe-js-app.sh` は新しい結果先に HOME、工具とキャッシュを作る。取得は `probe/downloads.txt` の公式 19 件に限定し、長さと SHA-256（.NET SDK は SHA-512）が一致した物を使う。PowerShell 自体の取得に失敗しても Apple の道具で可能な照合と列挙を試す。
- `factory` は checkout の必要部分の写し。scene-window 11 DLL に対して JS 4 DLL を作る。ゲーム側は候補 ZIP を `test` と `native-test` に別々に展開し、同封の DLL と feed を参照する。復元は構成ごとに初回と locked 用で計 8 個の空キャッシュ。既存 lock は比較のみ。`sourceLockDiff` の <= が従来、=> が候補、`changed` は locked 復元時に内容が変わったファイル。
- `probe/shaders.zip` は公開 SDK `20261230-043912-8fb8d8c` の `shaders/` から forward・shadow・ui・ui-overlay の SPIR-V 9 本、forward.frag.spv.reflection.json と material-default 一式を相対名で格納した固定入力（33 ファイル）。更新時は同じ公開元の必要ファイルを照合し、`build.ps1` の SHA-256 と一緒に更新する。候補 ZIP は復元用全パッケージ込みで、設計 §2 のコア ZIP とは内訳が異なる。
- 開発窓は同一 PID の世代 1 → 2 → 2 → 3、失敗時の構文診断、フレーム進行、PNG 中央の赤・青の強弱と終了を調べる。平置きと通常・Hardened の ad hoc 署名は、各々自己検査と 10 秒の stats を実行。アプリは MacOS から Frameworks と Resources へ内部相対リンクを張り、実プロセスの dyld 観測と署名検査を残す。

## Windows での確認

共通 root の `artifacts/engine-mac-module/検証 5/result.json` と `logs/`、`locks/`。日本語と空白を含むパス、Windows 版 .NET SDK 10.0.403、PowerShell 7.6.11。試験用の引数 `-WindowsDotnet` で Windows 版 dotnet を指定。Mac SDK 内の BundledVersions.props に合わせ NativeAOT の復元時だけ SDK の通常・portable RID をともに osx-arm64 とした。19 件の取得と照合、3 dylib 抽出、15 DLL と CoreCLR 起動用 DLL のビルド、18 lock の再復元を確認。NativeAOT は復元まで。入力作成と ZIP 展開を含む約 235 秒はダウンロードを含まない。

空 feed で ASP.NET Core Runtime の不足、子プロジェクトの Windows 用 libnode 選択、Windows ホスト用 ILCompiler の要求を検出した。取得表と RID 指定を修正。欠品・同サイズ破損の拒否と独立段の続行は `欠品 1`、模擬応答での制御は `制御試験2`、`署名制御試験2`。失敗時の原文を残し、再作成できる中間物は整理した。

次は実機の `result.json` を確認する。平置きで止まる場合はリンク・トリミングと libnode、移動後だけなら内部リンクと署名、Hardened だけなら V8 の JIT とライブラリ検証を切り分ける。Developer ID、権限の追加緩和、公証は試さない。
