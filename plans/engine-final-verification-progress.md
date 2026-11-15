# 完全検証とZIPの再利用（2026-11-15）

完全検証の合格受領書を製品外に出力し、製品全file、adapter／フォルダ、標準宣言・hook・入力、SDK manifest、Win32_VideoController一覧、schemaが一致した時だけ再利用する。adapterフォルダ64 MiB超またはGPU識別不能は再利用不可。release間はゲームの `.runs/release-receipts/` に受領書と参照画像を保存し、画像を再照合する。`-NoReuse` は再利用を無効にする。製品の前後照合、Shader scan、ZIPと展開後file・代表画像の照合は維持。保存先が製品内となる場合は保存しない。

NativeAOTだけに決定的Compileと `/Brepro` を指定。skeletonの3製品hashは一致し、既定画像も従来hashと一致。初回検証後の同一release内packageと次回releaseの検証を再利用し、`-NoReuse` と製品・宣言・adapterフォルダ・status・参照画像の負例を代表確認。製品破損、iteration Shader、改変ZIP、64 MiB超の拒否も確認した。旧GPU資源・画像品質・全Targetの正式受入ではない。

Bコピーの完全検証は実GPUで1回成功、UI 9/9。ZIPは製品フォルダ名の前提違いで一度失敗した原本を保持し、同byteコピーで受領書を使って再実行・照合成功。2製品のNativeAOT exeには76 byte、Cookにも差があり、決定性は未達。全offsetと失敗・条件・時間は共通rootの `artifacts/engine-final-verification/report.md` と `b-determinism.json` を参照。B監査の600非撮影frameは計測専用製品・GPU profiling有効でCPU準備平均1.901 ms、Present全体20.990 ms、GPU区間11.747 ms。Present側の画像取得／present-fence待ちは平均0.023／0.033 ms、producer GPU完了fence待ちは12.104 msで、値は重複する。

統合・SDK公開および追加の境界・入口・文書検査の結果は共通rootの専用報告を参照する。Bで決定性が得られなかった原因の調査は後続課題とし、今回回避策を追加しない。
