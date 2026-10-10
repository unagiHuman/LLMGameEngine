# 群衆物理の実表示（2026-10-10）

更新：[脚・足接触停止の修正](physics-crowd-recovery-progress.md)で、同Sceneを変更せずv5のbounded recoveryにより512 Tick／8秒の進行と両runtime一致を確認した。現在の製品は `product-v2`、新しい実GIFは修正進捗から参照する。以下は初回表示で発見した停止の履歴。

ユーザーの「沢山のラグドールと沢山のBoxを実際に見たい」に対応し、独立した `Engine.Physics.CrowdLab` を追加した。16ラグドール・128 Box、368 Dynamic Body・224 Jointを一つの `BatchedRigidWorld` で動かす。Game／一般ECSへの新Solver統合はこの工程に含めない。

## 表示と操作

既存Humanoidと同じ15 Body／14 Jointの形状・質量・骨座標・制限を使用する。表示は保存済みアニメーションではなく、受理した物理COM位置・Quaternion・実衝突形状から作る。Sphere／Box／寸法別Capsuleの固定Mesh、色分けしたInstanceを一括描画する。毎TickのSave／Contacts生成やSkin Meshの再制作は行わない。

CoreCLR／Vulkanの実1920×1080 attachmentを、Win32の960×540表示へ接続した。旧256固定のReadback量・診断面offset・Capture戻り寸法を実attachment寸法へ直した。通常の256設定は同じ算式になる。初回全診断Captureと以後Color-only Prepared Previewで1080pのRGBA長を実確認した。

物理は既存 `DevelopmentFixedStepLoop` の64Hz・最大8 Tick catch-up、描画は最大30Hz。停止中は同一画面をGPUで繰り返し描画しない。Spaceで開始／停止、Nで1 Tick、Rで初期状態へ戻す。左右矢印でCameraを周回、上下で拡大縮小、Escで閉じる。リセット後は停止する。

```powershell
# この物理checkoutから。最初だけ対象5projectをBuildし、私有obj/cacheは回収する。
pwsh -File eng/physics-crowd-lab.ps1 -Ragdolls 16 -Boxes 128 -Paused

# 今回保存した製品と同梱Shaderを再利用して開く。
pwsh -File eng/physics-crowd-lab.ps1 -Product artifacts/physics-crowd-lab/product-v2 -Paused
```

録画は `-CaptureSeconds 8`。実GPU PNGと描画Tick／単調wall時刻だけを有限記録し、`eng/encode-physics-crowd-gif.py <run-directory>` でGIFへ変換する。GIFは連続する同じ画像のholdをまとめ、実wall時間を保持する。PNGを残す必要はなく、今回の中間列は変換後に回収した。

## 実表示で見つかった未解決事項

速度測定の限定fixtureを、一般の倒れ込みの品質へ拡張できないことが分かった。品質上限・角速度上限は緩めていない。

| 条件 | 最後に受理したTick | 次Tickの拒否 |
|---|---:|---|
| 左右±10度の初期姿勢、1×8 | 17 | 足15／床の侵入約12.74mm |
| 同姿勢、4×8 | 73 | `RIGID_ANGULAR_SPEED` |
| 既存fixtureと同じ直立姿勢、1×8 | 64 | 右大腿13／足15の侵入約10.61mm |

最終の実表示・GIFは直立姿勢の1×8、SurfaceManifolds／SweptPairs／LocalBlocks／Colored／4 worker、gravity −2m/s²。8秒の実wall録画に76 Capture、10種類のRGBA、0〜64 Tick（物理1秒）を含む。拒否後は最後の受理姿勢を表示して停止し、HUDへ具体的な失敗を出す。倒れ込みを最後まで成功した映像、実時間64Hzの認証とはしない。

次の物理修正対象は、この固定Sceneの脚と足の自己接触・Joint連成、着地後のWarm startと角速度応答。自動リセット・失敗の無視・架空の姿勢補間で動いて見せない。Scene変更や設定の探索を多数の性能runへ広げず、まず今回の再現入力で拒否原因を調べる。

## 記録と確認範囲

- [実GIF](../artifacts/physics-crowd-lab/live-v3/preview.gif)／[時刻・Tick・拒否](../artifacts/physics-crowd-lab/live-v3/summary.json)／[GIFのSHAと時間](../artifacts/physics-crowd-lab/live-v3/gif-receipt.json)。画像原本は全RGBA SHAを照合してから変換した。
- 新しい可視exeと必要5projectのRelease Buildは警告0／error0。Shader5製品は現物理checkoutのSourceと既存製品のSHAを照合して再利用した。rootの後発Rendering DLLは混用しない。
- 最終表示専用修正は停止中の再描画抑止。Physics／Core／Rendering／Vulkan DLLは録画版と同じ。停止状態の1秒可視起動→通常終了はexit0、Dispose時のNative live／allocation0検査を通した。
- NativeAOT・他Target・全root・旧全suiteの再受入は実行していない。今回の実表示に必要なBuild、短いScene進行、実Captureと正常終了だけを確認した。
- Runnable製品・GIF・小さい再現記録を残す。私有Build cache、重複PNG、中間ログは削除する。
