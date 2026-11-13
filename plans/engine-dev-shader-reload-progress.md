# 開発用 Shader Reload

2026-11-14：前回の常駐Slang実験の単一post reflectionを既存CLI製品と比較し、entry point使用状況一覧以外のJSON一致と、API reflectionを用いた既存package検査の成功を確認。常駐worker・60秒timeout維持を含む統合は未実装で、GPU・実Present・SDK確認は未実施。詳細と原本は共通rootの報告を参照。

2026-11-13、区切り1の途中。`codex/dev-shader-reload`、基点 `1b7f987`。実施条件と生ログは共通rootの `artifacts/engine-dev-shader-reload/stage1/report.md` を参照する。**区切り1は未完了であり、製品への統合・公開はしていない。**

- CoreCLRのLive compilerと既存Cookを使う開発用workerを試作。作者C#を個別にcompileし、collectible ALC内のShader宣言だけを実行し、既存の固定compiler検証と内容cacheを通す。準備probeではColor／Materialの各5編集・cacheへ戻す操作を確認した。ただしMaterialは1変更でcompilerを4回起動し、rendererへのMaterial交換は未実装。
- Colorの交換は既存のGPU1向けcandidate検査に限定する。現在はGPU owner上の準備・検査なので描画を止めないpipeline構築ではない。オフスクリーンGPUで1変更とC#・Shader error／binding変更後の画像保持を確認した。GPU1以外、対応外のbindingやHistory等は既存診断で拒否し、旧版を維持する契約を緩めない。binding診断の作者行と連続Presentの確認は残る。
- 既存browser-surfaceの保存からreload結果までの3回は16.115／15.183／15.692秒。更新後Presentまでの計測ではない。新workerの準備のみはColor約315〜349ms、Material約1.06〜1.17秒で、要求された保存から最初のPresentまでの時間ではない。
- オフスクリーン20交換ではGPU live 97・確保3,417,008 bytesは一定、退役ALC残留0。GC後managed memoryは57,688 bytes増え、probe自身の記録増と分離できていない。常駐Shader compiler、背景GPU pipeline準備、Material交換、専用表示host、SDK作例・検索入口、失敗中の連続Present、B相当の大きなShader、画像hash、SDK export／NativeAOT確認は未完了。隔離SDK exportは空き15.1 GiB／必要20.0 GiBの既存容量検査で失敗し、検査を緩めず原本を保持。

## 2026-11-14 の実窓確認

2026-11-14、`codex/dev-shader-reload`。実装・計測の詳細、各回の負荷・失敗原本は共通 root の `artifacts/engine-dev-shader-reload/stage1/report.md`。

- 固定 Slang 2026.19 を隔離 worker で常駐し、warm Roslyn／collectible ALC、既存の検証と content cache に接続。通常 Vulkan Build には開発 worker の型を含めない。NativeAOT 製品は未確認。
- GPU1 の専用実窓で post と限定 Material の pipeline を背景作成し、検査後に frame 境界で交換、旧 pipeline は fence 後に退役。Material は同一 reflection・vertex／shadow、非透明・非bound・resourceなしに限定し、別 renderer の既存候補描画と有限値検査を行う。
- 保存→初回 Present は post 256.186／212.535／225.342／245.254／239.866ms、Material 1172.509／1099.595／1128.717／1153.196／1144.559ms、post cache 復帰 85.795／62.306／84.545／124.097／47.176ms。Material 4・5回は前3回とは別 renderer／cache。post の heavy process は一部アクセス不可。いずれも再測定で置き換えていない。
- C# error、無効 Shader 入力、binding 変更では旧画像を Present し続け、元ファイルの行を診断。native compiler 由来 error の行は未確認。
- 交換後 post の64×64 GPU RGBA は、同じ Shader の通常 Cook と全byte一致。指定2画像と Material の画像比較は未確認。
- 区切り1全体は未完了。指定2画像 hash、Material の通常 Cook 画像との比較、大きな B、20回交換の managed memory、SDK の検索・診断索引、隔離 SDK export／作例、NativeAOT 製品の確認は未実施。GPU2、一般 Material、dev-game／skeleton／独自 host は未接続。engineへの merge・push・SDK公開なし。
