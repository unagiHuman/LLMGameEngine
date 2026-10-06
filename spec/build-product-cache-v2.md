# エンジンの差分Build・工具環境共有 v2

2026-10-06。CoreCLRの日常変更とNativeAOTの製品Buildを短縮する。[進捗と原本](../plans/build-performance-progress.md)を参照。ゲーム・描画・Shaderの公開C#契約は変更しない。

## Build製品

既存の `Get-EngineCliProduct Root Project Identity Assembly` を保ち、任意の `-Runtime CoreCLR|NativeAOT`、`-GameDevelopment`、`-CacheDirectory`、`-EvidenceDirectory` を追加する。通常は `.cache/cli-build` を使う。返る `Products` は成功した世代の実パスであり、固定した旧ディレクトリ名を組み立てて実行しない。

- 入力は参照project閉包のSource・明示入力・lock、祖先のprops/targets/config/global.json/.editorconfig、選択SDKのCompiler/MSBuild/props/targets、helper、実行環境とprofileを内容hashで比較する。秘密を含む環境値はreceiptへ書かずhashにする。
- RestoreとCompileのkeyを分ける。C#だけの変更ではlocked Restoreを省ける。環境・依存設定・工具条件の変更はRestoreも無効化する。
- 各projectには自分と推移的な参照Sourceの版、global条件、obj/binの完全file集合とbytesを保存する。変更projectと参照元を無効化し、private compiler出力を除去してからMSBuildを使う。mtimeを保持した変更も検出する。別hostによる共有library更新も参照版で検出する。
- bin/objはprofile別で共有し、cache lockで処理全体を直列化する。成功したroot出力は同じcache内の新GUID世代へ移動し、移動後の完全file集合・bytesを再検査する。CoreCLR rootのbin証明はその世代へ結び付け、次missでMSBuildがroot binを再生成する。依存libraryのstable bin/objは保持する。
- 必須DLL/deps/runtimeconfig、またはNative EXEを検査する。成功した候補だけaccepted receiptを原子的に更新する。失敗候補は旧receipt・旧世代を上書きしない。hitは製品の全file集合・bytesを再検査する。

これは任意MSBuildの依存解析ではない。単一TFM・標準SDK・このrepositoryの宣言profileに限定する。未知のproperty/item/metadata、property function、外部lock、独自Import/Target/工具/出力制御、外部Native libraryなどは、通常のlocked Restoreとfull Buildへfallbackし、永続再利用を主張しない。開発用の動的Source生成を持つSample/SDKもこのfallbackを使う。明示project内のGameDevelopment既定を勝手に変更しない。

Source/cacheのredirected pathを拒否する。共有read-only `.tools` は内容照合で読む。NuGetの通常の復元済みpackage cacheと固定SDKを前提とし、全package・全SDK fileの改竄認証は提供しない。SourceのBuild前後照合は、外部編集者が検査間だけ変更して元に戻す場合の完全なsnapshot証明ではない。

2026-10-06の成果物検証改善では、同じInputGraph観測内のdigestだけを共有し、観測終了まで`FileShare.Read`のstreamを保持する。成功・拒否ともfinallyで解放する。Build後は新しい観測でSource・工具を再hashする。Sourceの変更をmtime/sizeだけで判断しない。

成果物treeはhidden/systemを含む一回の列挙でfile/directoryのreparseを下降・open前に拒否し、Ordinal順の相対path、stream長、SHA256を記録する。Restoreはobjルートfileだけをhashするが、全subtreeのreparse検査は残す。ビルド後の新しいtreeだけ最大4 workerで全file bytesを読む。型の準備は遅延し、warm製品hitの検査は準備を要求しない。worker失敗時は完全manifestを受理しない。

移動後の完全manifestを移動前と比較し、その検査済み観測をaccepted receiptとCoreCLR rootのbin証明へ共有する。Native compiler binと依存libraryのobj/binは別に再観測する。別transactionのmanifestを流用せず、新しい呼出しのhit検査も省かない。返り値には`PublicationSourceMs`、`ProductScanMs`、`MoveCheckMs`、`ProjectStateMs`、`ReceiptMs`を追加し、従来の`PublicationMs`を分解する。

世代は自動削除しない。実行中の旧製品保持を優先し、cache容量管理は後続工程とする。生成Gameの出力はproject Source directoryの外へ置く。Source directory内の成果物も保守的に入力へ数えるため、その配置では再利用率が下がる。

## NativeAOTの工具環境

`Get-EngineNativeBuildEnvironment` は固定ILCompilerの探索を一度行い、同process・子processへ検査済みPATH/LIBを渡す。親の環境は変更しない。主要工具exe/bat/targets/txtはSHA256照合し、子の実行中はread-lockを保持する。選択VS・WindowsSDK/library directoryはmetadata照合で、全library bytesの証明ではない。

Native製品hitより前にも工具を照合し、Fingerprintを製品keyへ含める。初回に固定NuGet工具が無ければ、package root内の不足に限りWindowsSDKとprojectをlocked Restoreしてから工具を再取得する。VS未導入など別の失敗を成功扱いしない。

`eng/verify.ps1` はRootのNative publishと後続PowerShell suiteへ同じ工具環境を渡す。既存検証の工程・assertionは保つ。親の工具照合/lockが子の寿命を覆うが、既存子suiteの個別publishごとの検査を追加したという保証ではない。

## 固定P6 Shader

`Get-EngineP6ShaderProduct -Root ...` をConsole/Game/Labで共有する。全Shader Source、helper/build script/toolchain lock、固定archiveとinstalled compiler exe/DLLを照合し、入力と工具をread-lockする。cold時は従来の独立a/b CompileとSPIR-V/reflection全bytes一致検査をそのまま実行する。hitは全製品bytesとpassed reportを検査してSlang起動を省く。fresh世代・成功時のみreceipt更新・失敗時旧製品保持をBuild cacheと同様に行う。

これは固定P6製品の準備用であり、既存の一般Shader Cook cacheやVulkan pipeline cacheとは別の契約である。
