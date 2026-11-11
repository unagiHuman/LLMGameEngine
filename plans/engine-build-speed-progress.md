# Build速度改善の進捗

2026-11-11：区切り3で標準browser-surfaceの明示試行host、候補Reload、試行Build、Desktop再起動状態の保存復元を実装・主要確認。新規ゲームのShader変更11.85／11.97秒、ロジック再起動34.06秒、材質・Scene変更6.63／6.62秒。画像一致、失敗候補のLOD History保持と20回の資源回収を確認。Bの独自host adapter、汎用ゲーム保存、一般の作者C#の安全な切分けは未完了であり、区切り3全体は未完了。[詳細](engine-build-speed-stage3/report.md)。merge・push・SDK公開なし。

2026-11-11：`codex/build-speed` の区切り2bで、Build先頭の全量SDK検査と同一実行receipt、試行用 `-O0` Shader・byte内の目印と配布guard、exporter objの増分化を実装・主要確認。B／新規の通常・iteration画像とGPU時間を比較し、Bには画素差が残る。logic／Shaderの5秒／10秒目安は未達。公開SDKではなく非公開SDKで検証し、最後のreceipt path補強はgeneratorと独立fixtureで再確認した。game独自verifyの単独実行・未知containerはguardの対象外。Scene識別子の分離は今回対象外。[詳細](engine-build-speed-stage2b/report.md)、[前回](engine-build-speed-stage2/report.md)。merge・push・SDK公開なし。
