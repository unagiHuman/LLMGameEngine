# 開発用 Shader Reload

2026-11-14：前回の常駐Slang実験の単一post reflectionを既存CLI製品と比較し、entry point使用状況一覧以外のJSON一致と、API reflectionを用いた既存package検査の成功を確認。常駐worker・60秒timeout維持を含む統合は未実装で、GPU・実Present・SDK確認は未実施。詳細と原本は共通rootの報告を参照。

2026-11-13、区切り1の途中。`codex/dev-shader-reload`、基点 `1b7f987`。実施条件と生ログは共通rootの `artifacts/engine-dev-shader-reload/stage1/report.md` を参照する。**区切り1は未完了であり、製品への統合・公開はしていない。**

- CoreCLRのLive compilerと既存Cookを使う開発用workerを試作。作者C#を個別にcompileし、collectible ALC内のShader宣言だけを実行し、既存の固定compiler検証と内容cacheを通す。準備probeではColor／Materialの各5編集・cacheへ戻す操作を確認した。ただしMaterialは1変更でcompilerを4回起動し、rendererへのMaterial交換は未実装。
- Colorの交換は既存のGPU1向けcandidate検査に限定する。現在はGPU owner上の準備・検査なので描画を止めないpipeline構築ではない。オフスクリーンGPUで1変更とC#・Shader error／binding変更後の画像保持を確認した。GPU1以外、対応外のbindingやHistory等は既存診断で拒否し、旧版を維持する契約を緩めない。binding診断の作者行と連続Presentの確認は残る。
- 既存browser-surfaceの保存からreload結果までの3回は16.115／15.183／15.692秒。更新後Presentまでの計測ではない。新workerの準備のみはColor約315〜349ms、Material約1.06〜1.17秒で、要求された保存から最初のPresentまでの時間ではない。
- オフスクリーン20交換ではGPU live 97・確保3,417,008 bytesは一定、退役ALC残留0。GC後managed memoryは57,688 bytes増え、probe自身の記録増と分離できていない。常駐Shader compiler、背景GPU pipeline準備、Material交換、専用表示host、SDK作例・検索入口、失敗中の連続Present、B相当の大きなShader、画像hash、SDK export／NativeAOT確認は未完了。隔離SDK exportは空き15.1 GiB／必要20.0 GiBの既存容量検査で失敗し、検査を緩めず原本を保持。
