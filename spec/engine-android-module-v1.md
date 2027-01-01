# Windows から Android 用 APK を作るモジュール v1

2026-12-31　段 5・ゲームごとの通信許可 ｜ **標準 js-three のデバッグ APK を Windows で作成。ARM64 実機の合格判定は保留。**

## 使い方と確認範囲

Android 対応の分割版 Windows SDK で作った標準の `js-three` が対象。ゲームのフォルダーで次を実行する。コアには Android の実行部や梱包ツールを含めない。[利用手順](../eng/binary-sdk/docs/distribution.md#build-an-android-debug-apk)と[エラーの説明](../eng/binary-sdk/docs/errors.md#android_tool_missing)も参照。

```powershell
engine modules add android-arm64 --source D:\Downloads
engine build -Target android-arm64
```

人と動物の姿勢計算には同じ版の `addons-<id>.zip` を用意し、ビルド前に `engine modules add pose --source D:\Downloads` を実行する。`character` と `animation` も選択される。選択した部品だけをゲームの lock のハッシュと照合して APK に入れる。標準の箱の見本では追加する必要はない。

| 知りたいこと | 段 5 の仕様 |
|---|---|
| 何を用意するか | 使っている Windows SDK と同じ版の追加 ZIP。PC には JDK 21、Android SDK Platform 33 と Build-Tools 36.0.0、Node 24、シェーダー収集用の Vulkan GPU が必要。Unity、Android Studio、NDK、Android workload はゲーム作者には不要とする |
| 何ができるか | 例は `.build/android-arm64/Lake-debug.apk` と検査記録 `inspection.json`。検査前には前回の成功品を置き換えない。端末への転送・起動、ストア用の鍵と AAB は扱わない |
| どんな端末を狙うか | ARM64、Android 13（API 33）以上、Vulkan 1.3 と[必要な機能](#device)。OS が新しくても対象外の GPU がある |
| 何を配るか | 配布側で Java の入口、.NET 10 NativeAOT の本体、V8 を含む `libnode.so` を作る。ゲームごとに差し替えるのはアプリ ID、表示名、版、通信許可、JS、素材、変換済みシェーダー。転送量と端末上の容量は[内訳](#size)を参照 |
| どこで止まるか | 検出したツールの不足に、必要な版・取得量・設定先を添える。別版の ZIP、未対応の C# 拡張、素材欠品、シェーダー不足、署名失敗を区別する。インストールや許諾への同意は自動化しない |

**段 2 の結論。** Windows と同じ固定ソースから Android ARM64 用 libnode を作り、既存の `Engine.Js` を組み込んだ NativeAOT と合わせて **72,255,125 B** の試験 APK にした。Android 16 の x86_64 エミュレーターで ARM64 コードを変換実行し、初回と追加 5 回のコールド起動で `PASS 42`。V8 の JIT、JS から C# への呼出し、GC 後の外部 ArrayBuffer を確認した。実機での動作と性能は未判定。

**画面復帰の修正。** [通常版と診断版のビルド](https://github.com/unagiHuman/LLMGameEngine/actions/runs/52784044628)から通常版を固定し、標準ゲームを作り直した。Android 16 エミュレーターの診断版で、ホーム、最近のアプリ、消灯、別アプリにいる間の回転、短い間隔のホーム往復 40 回を試した。箱の角度、カメラ、JS の変数、音の時刻が休止と復帰で一致した。プロセス終了とデバイス喪失の模擬試験では、再起動後に保存値を読み出した。通常版は下記の GPU 条件を維持する。

**段 3〜5 の判定（修正前）。** [固定ホスト](https://github.com/unagiHuman/LLMGameEngine/actions/runs/52765226704) と [V8](https://github.com/unagiHuman/LLMGameEngine/actions/runs/52743001607) の検査済みバイト列で 2 作品の APK を作成。Windows の標準ゲーム 120 コマはエラー 0 件、Web は従来版と 365 ファイル一致。 通常版は実行に必要な Vulkan の機能を起動時に検査する。`ANDROID_VULKAN_UNSUPPORTED` は機能不足を意味する。GPU 名と不足項目を確認し、必要な機能を備えた端末で試す。手元の Android 16 エミュレーターは `VK_EXT_depth_clip_control` と `VK_KHR_push_descriptor` が不足したため、通常版では理由を表示して停止。診断専用ビルドでのみ頂点の深度変換と記述子プールを使い、標準ページの箱・地面・HTML、2 指、休止、画面再作成、保存、PCM、10 分の連続描画を確認した。端末性能・音の聞こえ方・通常版の描画は [実機で判定](#device-tests)する。

---

<a id="probe"></a>
## 1　段 2 の接続試験の記録（ICU なしの旧版）

証拠は共通ルートの `artifacts/engine-android/stage2/` に保管。公開リポジトリには [専用 workflow](../.github/workflows/android-libnode.yml) と [ビルドスクリプト](../eng/libnode/android/build.sh) を置き、試験用の APK、端末ログ、鍵は含めない。

| 操作 | 結果と検査し直す場所 |
|---|---|
| libnode | [ビルド 52740445869](https://github.com/unagiHuman/LLMGameEngine/actions/runs/52740445869) の `android-libnode-arm64` を回収。API 33、AArch64、`libnode.so` の SHA-256 は `fcf768c28fa75db53f9aff3f9596e0766c04c1ac9be543076f75990cd4a09239`。GitHub の成功表示だけで判断せず `node/SHA256SUMS` と現物を照合する |
| C# の発行 | Windows x64 から SDK 10.0.403、Runtime 10.0.14、`net10.0`、`linux-bionic-arm64`、`NativeLib=Shared`、`PublishAot=true`、`PublishAotUsingRuntimePack=true`、`DisableUnsupportedError=true`。試験プロジェクト内だけでクロス OS 制限を外す。手元の Unity 付属 NDK 23.1.7779620 をリンクに使用。Windows 用の印がある `Engine.Js.dll` で CS8012 が出る。IL のみであることと、ARM64 のリンクマップへの収録、変換実行を確認。製品では対象に合わせて発行する |
| 既存の接続 | `host/Probe.cs` は公開 SDK `20261230-070634-14044a6` の `Engine.Js` と Node-API .NET 0.9.47 を参照。`JsTool.Run` → `NodePageRuntime` → `import.cjs` → `.mjs` で Promise とタイマーを実行する。別の実行環境で C# のコールバック、共有配列、GC を試す。ゲームの描画は含まない |
| Windows x64 の対照 | 同じ固定版の Windows DLL で NativeAOT を実行。`%GetOptimizationStatus` は 41（この版の最適化済みと TurboFan のビットあり）。直接参照と動的読込みはともに Node-API 10。別スレッドの強制 GC 8 回を挟んで外部 ArrayBuffer 上の計算結果 42 を確認。`host/logs/WinAOT.run.log` |
| JNI 単体の対照 | API 36 の x86_64 エミュレーター（ARM64 変換 `libndk_translation`、4 KiB）で検査。初回、GC 8 回後に C# が成功を記録した直後、Java に戻る前に `RhFailFast` で停止した。初回の JNI 入口に `stackalloc` があると .NET 初期化前のスタック保護値を保存する。入口を薄くし、初期化後のインライン化しない関数へ移して解決。Java と画面で 41 を確認。`host/logs/jni-*-symbols.txt`、`emulator/jni-second.txt` |
| 署名後の実物 | `apk/stage2.apk` の SHA-256 は `9dd5cb4b33c6afe1ac57dbf3b3180fee79665301e6a3f3f8121965e0ad09caf6`。`apk/logs/inspection.json` に v3 と下限を変えた v2 検査、Manifest、DEX、JNI `probe([B)I`、表示文 14 件を記録。全 8 LOAD が 16 KiB。ZIP 内開始位置は 409,600 と 69,812,224 B。実際の画面で Node の許諾本文を確認 |
| ELF と依存 | `libprobe.so` は `libnode.so` の `napi_get_version` を直接参照。両方のシステム依存は libc、libm、libdl、liblog のみ。API 33 スタブとの名前照合で強い参照の不足 0、任意の弱い参照は TLS 初期化 3、Zstd トレース 4 が未解決。Node 関連の公開関数 189、.NET 側が定義する 174 すべてあり、追加 15。ゲームがすべてを呼ぶ意味ではない |
| ARM64 変換実行 | `emulator/v8-first.txt` と `repeats.txt`。Java が 2 本をロードし、全 174 関数を動的検索。直接と動的の両方で Node-API 10。`abc` の SHA-256 は Java の MessageDigest、Node の crypto と既知値が一致。最適化状態 41、強制 GC 8 回の後も所有スレッドと共有配列の値 42 を確認。`sigaction` で読めたハンドラーと `SA_SIGINFO` に変化なし。Java に復帰しプロセスの生存を確認 |

**ビルドを再現する。** `codex/engine-android` への push のうち workflow・`eng/libnode/android/`・固定版 JSON の変更だけで起動する。既設の NDK r30 を使い、Linux 用ツールと ARM64 用本体を両方 clang 21 で作る。`mksnapshot` は Linux 側の `libatomic` を明示。取得したソースの写しにだけ、OpenSSL の ARM64 ヘッダー選択、zlib の `getauxval` 使用、V8 のホストと端末での WebAssembly トラップ処理の無効化を適用。ソースの照合、`-z defs`、公開名、ELF、strip 後の SHA-256 の検査を通してから成果物を渡す。キャッシュ利用時の所要時間を初回の見積りに使わない。

段 1 の証拠は同じルートの `probe/` に保存。QuickJS 版の最小 APK は 1,671,742 B。`repack.ps1` で dotnet と clang を PATH から外し、異なるアプリ ID で同じ DEX と 2 本の .so を再署名できた。この結果を V8 版のサイズやゲームの動作判定には使わない。

**復元の注意。** 段 1 では Release 発行前に別条件で復元すると `NETSDK1112` が出た。現在は `eng/android/locks` の 15 件を作業領域にコピーし、Linux で発行と同じ条件のままロック付きで復元する。

**診断の限界。** ARM64 変換では実機のシグナル配信やメモリ保護を再現しきれない。初期化前後の比較は瞬間的な変更を検出しない。段 3 から両 ELF にビルド ID を付け、.NET のシンボルとリンク・公開名の検査結果は GitHub の別成果物に保管する。保存期間のある成果物は配布時に退避する。

## 2　使う人の手順と不足時の案内

`engine new js-three Lake` で浅い場所に作成済みの例。既存ゲームは `game-sdk-manifest.json` の相対 SDK と固定ハッシュを起点にする。新しい SDK の導入だけで既存ゲームを書き換えない。

1. `cd Lake` → `engine modules list` でこの SDK の ID、対応先、追加 ZIP 名と実バイト数を確認。信頼する配布元から同じ ID の ZIP を用意する。
2. `engine modules add android-arm64 --source D:\Downloads`。フォルダーか ZIP を指定。SDK に本体を一度だけ導入し、このゲームの対象に追加する。他のゲームの選択は変えない。導入済みなら照合だけで再利用する。
3. `engine build -Target android-arm64`。JDK 21、Android SDK、Node 24 を照合する。`-Project`、`-Dotnet` は指定可。`-Runtime` や `-OutputDirectory` の併用は拒否する。既存の `build`、`dev`、`release`、`web` には Android 用ツールを要求しない。
4. 初回に `android.json` を作り、プロジェクト識別子、アプリ ID（例 `dev.llmgame.lake`）、表示名、版番号・版名を保存。申告が重なる別ゲームを拒否する。更新には同一 ID・署名と前回以上の版番号が必要。鍵は `%LOCALAPPDATA%\LLMGameEngine\Android\keys` に ID 別に作り、パスワードは Windows DPAPI で保護する。ゲームと SDK の外に保管。前回の証明書記録がある時は鍵を再生成しない。鍵と記録を両方失った場合は従来の端末に上書きできない。選択解除で APK・鍵・保存は消えない。
5. 同じ場所に同版のコアを入れ直したら `engine modules restore --locked --source D:\Downloads`。必要な ZIP を同じフォルダーに置く。選択解除は `engine modules remove android-arm64`。追加先の指定と lock はゲームに含め、既存ゲームを自動移行しない。

| 停止箇所 | 表示例と復帰方法 |
|---|---|
| 版に非対応・追加物なし | `SDK_MODULE_UNAVAILABLE` は固定版と対応版を示す。`SDK_MODULE_SOURCE` は必要な ZIP 名、バイト数と上記 add 行を表示 |
| 破損・取り違え | `SDK_MODULE_ARCHIVE_HASH`、`SDK_MODULE_VERSION`、`SDK_MODULE_HASH`、`SDK_MODULE_INCOMPLETE` に先頭の不一致と同版の再導入手順。旧製品・既存の固定先を保持 |
| 開発道具 | `ANDROID_TOOL_MISSING` に例として `%ANDROID_HOME%\platforms\android-33\android.jar`、検出版・要求版、下表の取得元と量。NDK は配布側の作成時だけ検査 |
| 内容 | `ANDROID_UNSUPPORTED` に該当ファイルや import 元と未対応の機能を表示。標準外 C#、動的に確定しない参照、未移植アドオン、ネイティブ拡張 `.node`、無効な組込み機能を検出する。素材のパス重複・大文字小文字の違いも報告 |
| GPU・シェーダー | `ANDROID_COOK_GPU` は Windows での実行時のエラー、`WEBGL2_SHADER_NOT_PACKAGED` は経路・フレーム・キーを示す。試す場面を追加して再収集。GPU なしでは既知の試験データの梱包検査まで |
| 鍵・検査 | `ANDROID_SIGN` または `ANDROID_APK_INVALID` に工程・終了値・該当ファイル。パスワードは出さない。復帰方法を `engine explain` にも登録 |

### ゲームごとの通信許可

初回ビルドで作る `android.json` の `"internet": false` を、通信が必要な場合だけ `true` にして作り直す。省略した旧設定も権限なし。重複、未知のキー、大文字小文字の違い、文字列や数値での指定は `ANDROID_CONFIG` で止める。既定の固定 Manifest のハッシュ検査後に、許可したゲームだけ `android.permission.INTERNET` の宣言を一つ加える。署名後に AAPT2 の xmltree と badging で余分な権限・不足・条件付き宣言を拒否し、再生成したバイナリ XML とも照合する。完成表示と `inspection.json` の `internet` に設定を、`verified.permissions` に読戻した配列を出す。

- Windows と同じ Node のクライアントで fetch、WebSocket、XHR、EventSource を使う。部屋に参加する場合は同じ版の追加 ZIP から `engine modules add room --source D:\Downloads` を実行する。サーバーは別に用意する。
- 通信許可はアプリ全体に及ぶ。HTTPS と WSS を推奨し、証明書の検証を維持する。Node のソケットでは HTTP と WS の平文も通るため、テスト用のデータに限る。Windows 側のシェーダー収集はこの設定にかかわらず実行される。外部へ書き込まない検査用の場面を用意する。
- 動的な fetch などはローカル読み出しにも使えるため、通信らしい箇所の事前通知だけではビルドを止めない。権限なしの APK では署名対象の `js/engine/android-offline.json` を目印に、ページと Worker が通信前に `JS_FETCH_NETWORK` で設定方法を知らせる。端末上の権限は OS が管理する。再インストール後は新しい一覧の資材が使われる。休止中の接続維持は保証せず、ゲームで失敗や再接続を扱う。

### 道具を誰が用意するか

転送量は Windows x64、1 MB = 1,000,000 B。Android の数字は [Google 配布目録](https://dl.google.com/android/repository/repository2-3.xml) の Windows または共通 ZIP。既に合う物は再取得しない。許諾の必要な新規導入は利用者の判断を待つ。今回、同意操作、PC 全体への導入、共有 `.tools` の変更は行っていない。

| 必要な人 | 道具と取得量 | 取得元・条件 |
|---|---|---|
| 作者 | 通常の Windows コア、PowerShell 7.5 以上、.NET SDK 10.0.403、Windows 側 shaderc と Vulkan 環境 | [既存の配布手順](engine-distribution-v1.md)。Android を使わない人の前提を増やさない。初回の shaderc と追加の npm 取得分は Android ZIP の外 |
| 作者 | JDK 21（ZIP 約 205 MB）、Node 24（24.13.1 の ZIP 約 36 MB） | [Temurin](https://adoptium.net/en-GB/temurin/releases?arch=x64&os=windows&package=jdk&version=21) は [GPLv2＋Classpath Exception](https://adoptium.net/docs/faq/)。[Node](https://nodejs.org/download/release/v24.13.1/) は [MIT と同梱分の条件](https://github.com/nodejs/node/blob/v24.13.1/LICENSE)。PC でのみ使用 |
| 作者 | `platforms;android-33` 67,334,237 B、`build-tools;36.0.0` 58,699,878 B。導入管理用の command-line tools がなければ約 148.4 MB 追加 | [Android SDK](https://developer.android.com/studio#command-tools) と [sdkmanager](https://developer.android.com/tools/sdkmanager)。Google の Android SDK License Agreement。導入済みなら通常ビルドに sdkmanager は不要 |
| 配布側だけ | GitHub の Ubuntu 24.04 に既設の NDK r30（`30.0.16248370`、clang 21）と JDK 21 で実行部をビルド | [NDK](https://developer.android.com/ndk/downloads) と [16 KiB 対応](https://developer.android.com/guide/practices/page-sizes)。Windows の Unity 付属 NDK は試験にだけ使用 |
| 配布側だけ | 固定ソースの圧縮ファイル 116,231,840 B、Linux の clang・Ninja・ccache、Linux の .NET 発行環境と Node-API .NET | [Windows と同じ出どころ](../eng/libnode/libnode.json)をハッシュで照合する。作者への配布物にはソース、コンパイラー、ビルドキャッシュを入れない |

## 3　実行方式の選択

### .NET 10 と Java の境界

[既存の対応表](platform-matrix.md)を 2026-12-30 に再確認した。固定するのは .NET 10。[Microsoft の実行方式の説明](https://learn.microsoft.com/en-us/dotnet/maui/deployment/runtimes-compilation?view=net-maui-10.0)と [Android のビルド設定](https://learn.microsoft.com/en-us/dotnet/android/building-apps/build-properties)では、この版の既定は Mono。CoreCLR が既定になる .NET 11 以降とは分けて判断する。

| 候補 | 利点 | 制約と判断 |
|---|---|---|
| **NativeAOT の共有ライブラリ** | JS ゲーム共通の C# を配布側で一度リンクできる。作者は NDK と Android workload を取得せず資材を入れ替えられる。§1 に実測あり | [Android は実験扱いで組み込み Java 連携なし](https://learn.microsoft.com/en-us/dotnet/core/deploying/native-aot/)。[XA1040](https://learn.microsoft.com/en-us/dotnet/android/messages/xa1040) でも実験扱い。今回の範囲では採用。実機向けの品質保証は保留 |
| Mono（.NET for Android） | 10 の既定。C# の Activity、Java バインディング、標準パッケージ処理を使える | `net10.0-android`、workload と対応する SDK Platform を別途そろえる。固定版を隔離し直す費用がある。下記の橋渡しや AOT が成立しない時の第一代替。今回は未試験 |
| CoreCLR | Windows の開発時と同系列の JIT が使える | 10 の Android では実験扱い。Android workload 側の検証と配布物が増える。今回 JIT や開発時の再読込みは不要なので見送る |

[.NET 10 の Bionic 手順](https://github.com/dotnet/runtime/blob/release/10.0/src/coreclr/nativeaot/docs/android-bionic.md)に沿って **SDK の出力先 ID は `android-arm64`、.NET の発行 RID は `linux-bionic-arm64`、APK の ABI は `arm64-v8a`** と分ける。[一般の NativeAOT では OS をまたぐ発行は非対応](https://learn.microsoft.com/en-us/dotnet/core/deploying/native-aot/cross-compile)。今回通った SDK・ILC・NDK の組を固定し、更新時は Linux でロック付きの再発行と Windows での空キャッシュ試験を行う。対応外の設定を共通 props に流さない。

Java の Activity は表示・権限・OS イベントの窓口とし、アプリ ID に依存しないクラス名で `System.loadLibrary` を呼ぶ。JNI の入口は C# の静的な関数に固定し、オブジェクト操作や `ANativeWindow_fromSurface` には NDK の小さな C 関数を使う。例外は境界で止めてエラー番号を返す。JNIEnv とローカル参照を他スレッドに持ち越さない。イベントはコピーし、JS はゲームの所有スレッド、Vulkan は既存の描画スレッドからのみ操作する。

**実行時の依存。** `linux-bionic-arm64` で `OperatingSystem.IsAndroid()` の値に頼らず、ホストが明示的に Android 用の設定を渡す。リフレクション、動的コード、P/Invoke、文字列変換、ファイル、時刻を個別に調べる。試験の `InvariantGlobalization` は日本語フォントやロケール依存の変換を保証しない。

`SpirvPackage.cs` 等の SHA-256 には、固定ホスト専用の [eng/android/host.targets](../eng/android/host.targets) で `Engine.Core.AndroidSha256` と `AndroidIncrementalHash` を指定する。JNI 経由で Java の `MessageDigest` を呼び、Android 内部の libssl や libcrypto をアプリから開かない。Node 内蔵の OpenSSL は Node の管理下に置く。

### JavaScript と描画命令

| 候補 | 判断 |
|---|---|
| **V8／libnode を採用** | Windows と同じ [Microsoft v8-jsi の固定版](https://github.com/microsoft/v8-jsi/tree/18d5241173e8111c0aeba6d3415cac010a816a7f/deps/nodejs)から Android 用を作る。Node 26.15.0、V8 14.6.202.34-node.58。JIT とポインター圧縮を有効にし、V8 sandbox は無効にして外部 ArrayBuffer を使う。信頼する同梱コードだけを実行する |
| JavaScriptCore | iPhone の現行コードに最も近い。Apple のシステム framework を Android では参照できない。別の移植版の公開関数、依存 .so、配布条件と保守を再検査する必要がある |
| [QuickJS 2026-06-04](https://bellard.org/quickjs/) | V8 固有の問題が実機で解消できない場合の戻り先。段 1 の ARM64 版 719,896 B は軽いが JIT がなく、値の寿命、コールバック、外部メモリ、ジョブ処理に別の橋渡しが要る。切替は利用者と決める |
| WebView | ブラウザーの機能は多いが OS ごとに版が変わる。WebGL の命令を既存の Vulkan 描画系へ送る境界が変わるので別の出力先として扱う |

`Microsoft.JavaScript.NodeApi` で Windows と同じ値・関数・例外・イベントループを使う。`libnode.so` は同じプロセスに一度だけロード。ページを閉じたらその実行環境を破棄し、プラットフォームは再利用する。Android は `NoDefaultSignalHandling` と `NoStartDebugSignalHandler` を `JsPageRuntime.cs` で明示する。段 2 の固定 SDK は macOS のみ条件があり、試験コードで先にプラットフォームを初期化して渡している。製品で非公開フィールドへの書込みや JIT 診断用 `--allow-natives-syntax` は使わない。

Android は **full ICU 78.3** を組み込む。ICU なしでは標準ページの `\p{L}` で失敗した。数値・和暦・照合・正規表現・正規化・文字コードの試験結果は Windows と一致した。C# 側は引き続き `InvariantGlobalization`。Temporal、inspector、組込み TypeScript、FFI、SQLite、起動用スナップショットとコードキャッシュを省く。外部から得た JS やアドオン、開発用デバッガー接続は対象外。Node・V8・OpenSSL・.NET の更新は配布側で再ビルドし、試験と版固定をやり直す。

特に `JsScreenGame` の 2 × 2 MiB の描画命令領域は、GPU に渡した範囲を再利用するまで所有者が必要。外部メモリの解放は一度だけ行い、拡張転送、読み戻し、参照を残したままのページ破棄も試す。JS の式が動く段階と、これを通して最初の箱が出る段階を分ける。

<a id="device"></a>
### 画面・操作・音・保存

| 項目 | 推奨する実装と理由 | 比較した案・除外範囲 |
|---|---|---|
| 画面 | Java Activity ＋ SurfaceView → ANativeWindow → `VK_KHR_android_surface`。端末の `libvulkan.so` を使い、同じデバイスで描画と FIFO 表示を行う。既存の WebGL2 → Vulkan と重ねた HTML を活かせる | NativeActivity は Java UI・保存先との連携が別途必要。OpenGL ES に切り替えるには描画系を追加する必要がある |
| 時刻と休止 | Choreographer の時刻で進める。画面世代ごとにイベントを区別。休止時は CancelAll、blur、保存、音の停止、描画完了待ち。破棄時は旧 Surface の利用を終えて参照を解放する | 同じ Surface は Resize。世代交代では古い入力とフレームを捨て、新しい表示先を同じ GPU に接続。寸法と倍率が変われば出力を更新 |
| 入力 | MotionEvent の pointerId と物理画素を `PointerSample` に変換し、CSS への換算は既存側で一度だけ。ドラッグ、2 指、キャンセルを扱う | マウス模倣では OrbitControls の 2 指を失う。物理キーボード・IME・ゲームパッドは以後 |
| 音 | 既存 WebAudioGraph の PCM を [AAudio](https://developer.android.com/ndk/guides/audio/aaudio/aaudio) へ。C 側のバッファーで音声コールバックを JS・GC から切り離す。音声フォーカス喪失・機器変更で停止／再開 | Java AudioTrack も候補だが毎回の JNI 転送が増える。WAV・Vorbis から開始し、MP3・AAC は MediaCodec 等の検証まで拒否 |
| 保存 | `filesDir/js-storage/<applicationId>` に localStorage を保存。既存の一時ファイルとバックアップ復元を活かし、sessionStorage はメモリに限定 | 共用ストレージ権限は不要。APK と資材キャッシュは保存先に使わない。アンインストール後の復元は保証しない |
| 画像と文字 | Android の画像デコードと Paint／Canvas 等で画素・文字計測を供給。標準ページの説明文と読込バーを対象にする | WIC、DirectWrite、CoreGraphics の分岐は使えない。HTML を丸ごと隠すと標準の見本を満たさない |

[Surface の生存期間](https://developer.android.com/reference/android/view/SurfaceHolder.Callback)とゲームの生存期間を分ける。通常版・診断版とも [GameActivity](../eng/android/platform/GameActivity.java) → [GameHost](../src/Engine.Js.Android/GameHost.cs) → [JsScreenGame](../src/Engine.Js.Game/JsScreenGame.cs) → [描画スレッド](../src/Engine.Rendering.Vulkan/AndroidWindowPresentation.cs) を通る。

- ホーム、アプリ切替、消灯で休止する。指を取り消し、音を止め、blur の後で localStorage を書き出す。Android のページでは `performance.now()` とそれを読む requestAnimationFrame から休止時間を除く。実時刻やタイマーの期限は進み得る。
- `surfaceDestroyed` で未完の表示を待ち、swapchain と Vulkan Surface を破棄し、ANativeWindow の参照を返してから通知を終える。JS ページ、GPU デバイス、描画資源、音声グラフ、保存領域を保持する。新しい画面に寸法とフォーカスがそろったら、同じデバイスで再接続してから focus と音を戻す。画面が残ったときは再接続不要。
- `VK_ERROR_DEVICE_LOST` では実行部を閉じ、同じ画面での再起動は 1 回まで。OS によるプロセス終了や Activity 終了後も新しいページになる。ゲームが保存した値を起動時に読む。JS 変数や sessionStorage の自動復元はしない。

**対象を絞る理由。** [Android の Vulkan 対応表](https://developer.android.com/games/develop/vulkan/native-engine-support)では 1.3 は API 33 以降で、実際の対応はドライバー次第。[Manifest の uses-feature](https://developer.android.com/guide/topics/manifest/uses-feature-element) に `android.hardware.vulkan.version`、`0x00403000`、required を書き、起動時に次の条件を再照合する。

- 64 ビット ARM のユーザー空間、API 33 以上、Vulkan loader と物理デバイスがともに 1.3 以上。32 ビット専用、x86／x86_64、Android 12 以下、Vulkan 1.0〜1.2 止まりの端末は除外。手元の x86_64 エミュレーターも受入機にはならない。
- `WebGl2Backend.cs` と `ForwardFrameRecorder.cs` が要求する dynamicRendering、`VK_EXT_depth_clip_control` と depthClipControl、`VK_KHR_push_descriptor` または 1.4 の pushDescriptor が必要。
- 初版は現在の `RendererDevice` の同期条件を維持する。`VK_KHR_surface`、Android surface、`VK_KHR_get_surface_capabilities2`、`VK_KHR_swapchain`、KHR 同士または EXT 同士の surface_maintenance1 と swapchain_maintenance1、該当機能ビット、表示可能な描画キューが必要。転送先にできる RGBA8/BGRA8 UNORM と BlitDst も検査する。

1.3 対応機でもこの組を欠けば対象外。実際に通る機種・普及率は不明。GPU 名、版、欠けた機能を表示する。maintenance1 に依存しない画像ごとの同期は、対象を広げる必要が出た時の別案。検査だけ外して済ませない。

## 4　既存コードの境界と APK に入れるもの

パスはリポジトリ基準。Java と JNI は `eng/android/platform/`、C# の入口は `src/Engine.Js.Android/GameHost.cs`。Android 固有の宣言は `eng/android/build-host.sh` だけから読み込み、Windows の固定ビルド設定を維持する。

| 参照箇所 | 使える部分 | 追加・変更する部分 |
|---|---|---|
| `assets/templates/js-three/sdk-template.json`、`src/Engine.Gameplay.SdkGenerator/JsTemplate.cs` | 標準ページ、three r174、OrbitControls、prepare、素材、固定 SDK の照合 | schema 37、win-x64、JsGame.Run を Windows の開発用に保持。ゲームの csproj を Android RID に書き換えず、固定ホストへゲームデータを渡す |
| `src/Engine.Platform.Ios/IosGameHost.cs`、`src/Engine.Js.Ios/JsIosGame.cs`、`src/Engine.Js.Game/JsScreenGame.cs` | Start、Frame、Resize、Suspend、Resume、SoundAllowed、Stop の順とページ管理 | UIKit、CADisplayLink、AVAudioSession、CAMetalLayer を Java の `GameActivity` と `bridge.c`、`Engine.Js.Android` の JNI・Surface に置換 |
| `src/Engine.Js/Engine.Js.csproj`、`src/Engine.Js.Game/Engine.Js.Game.csproj` | 共通の JS と C# の接続、WebGL2、DOM | 発行時に RID を固定し、`host.targets` で他 RID 用 LibNode のパッケージ参照を除外。Windows 用コードの分岐は使わない。標準の登録は `Engine.Js.Game.JsScreenGame` に限定 |
| `src/Engine.Js/JsWebGl2Host.cs`、`JsPageRuntime.cs`、`JsPageScope.cs`、`js/import.cjs` | Node のスコープ、イベントループ、外部転送、`__native` | `Bundle` は未指定で `NodePageRuntime` を選ぶ。`LibNodeFileName` の現行 win/mac 分岐に頼らず `libnode.so` と展開先を渡す。JSC 専用の `--js-bundle` や Apple の補助 JS は使わない |
| `src/Engine.Rendering.Vulkan/SystemVulkanContext.cs`、`WindowPresentPath.cs`、`SharedGpuPresentation.cs`、`ForwardWindowPresenter.cs`、`ForwardDevice.cs` | 同一 GPU 表示、同期、転送、能力検査 | DLL／MoltenVK の絶対パスとファイルハッシュ前提、Win32／Metal surface、窓サイズ・所有者取得を分ける。システム loader は soname で開き、デバイスとドライバーで識別。ASTC 等は機能照会で決める |
| `src/Engine.Js.Game/Audio/WebAudioHost.cs`、`src/Engine.Rendering/AudioGraph/WebAudioGraph.cs`、`src/Engine.Assets/WebAudio/WebAudioIo.cs`、`WebAudioIo.Mac.cs` | PCM ミキサー、音量と時刻制御 | WASAPI／AudioQueue、Media Foundation／AudioToolbox への分岐を Android から隔離 |
| `src/Engine.Js.Game/JsStorage.cs`、`src/Engine.Rendering/WindowsRgbaImageDecode.cs`、`src/Engine.Assets/HtmlTextRasterizer.cs`、`src/Engine.Js/JsFontOutlines.cs` | 保存形式、デコード後の画素、HTML の配置 | 保存先を注入。画像、文字幅、字形、縦横・アルファの取り扱いを Android 用に追加 |

### 素材とシェーダーの作り方

1. **入力を一つに固定する。** Windows 製品と同じ `js/engine/`、`import.cjs`、`game.js`、ゲームの `src/`、three r174 と使用する npm パッケージを選ぶ。`src/Engine.Js/js/scripts.js` の import map と `node_modules/packages.json` を保ち、相対参照と大文字小文字を検査する。アプリ専用の展開先に `package.json` を置き、上位探索を抑える。端末で npm を実行しない。
2. **PC で同じファイルを通す。** `eng/binary-sdk/build-game.ps1` の任意収集を Android では必須にする。`src/Engine.Js.Game/JsGame.cs` の Windows libnode で標準ページと `shader-package.json` の各 query・フレームを `--self-test --shader-package-out … --collect-scenes` で収集する。設定なしでも標準経路を収集。続けて `--self-test --shader-package …` で翻訳を許さず再生。Android 用の省略機能と端末依存の差は別に検査する。
3. **収集漏れを失敗にする。** `src/Engine.Rendering.WebGL2/ShaderCompiler.cs` の Vulkan 1.3 向け shaderc を PC に残す。Android は必須パッケージのみ。Windows と Android で `UnfusedArithmetic` を明示してそろえ、`SpirvPackage.cs` の WGL2PKG2、規則・各キー・末尾の SHA-256 を検査する。未到達のシーンや後から生成する材質の網羅は保証できない。端末での再翻訳や空の描画への置換は行わない。
4. **ファイルとして読む資材だけを展開する。** `assets/game/` に JS 一式、`src/index.html`、選択素材、`shaders.pkg`、固定 SPIR-V と反射情報、`material-default`、各ファイルの長さとハッシュを入れる。AssetManager からアプリ専用の版別一時領域に読み、照合後に切り替える。ファイル API と `file:` URL を保つため、初回の時間と展開容量が要る。空き不足、絶対パス、親参照、重複名は拒否。保存データは別に保つ。

## 5　APK の組み立てと合格条件

### 配布側で一度だけ作るもの

[libnode](../.github/workflows/android-libnode.yml) と [固定ホスト](../.github/workflows/android-host.yml) は GitHub の Ubuntu 24.04 でビルドする。Java の Activity は javac と [D8](https://developer.android.com/tools/d8) で `classes.dex` にする。ゲームごとに Java や Android 用 C# をリンクしない。Windows のゲームを仮ビルドして入力資材とシェーダーを用意する。

[固定表](../eng/modules/android-runtime.json)の run に対応する `android-host-arm64` と `android-libnode-arm64` を別々に展開する。診断版は受け付けない。Windows の分割版を作る側だけが次を行う。`EngineSdk` はこの版の新規書き出しで、Android を含めない。別の実行部に更新する場合、バイト列が変わるため固定表、公開名、ライセンス、端末の再検証が必要。

```powershell
pwsh -NoProfile -File eng/modules/prepare-android.ps1 -HostDirectory host -NodeDirectory node -Destination runtime
pwsh -NoProfile -File eng/package-engine-sdk.ps1 -Sdk .\build\EngineSdk -AndroidRuntime runtime -OutputDirectory .\out
```

配布側では NDK の llvm-readelf で公開関数、JNI の署名、依存先、ABI、LOAD の配置を検査する。JNI のクラス名は固定し、Java コードがゲーム固有の R クラスや package 定数を要しないようにする。検査済みの DEX・ELF と各ハッシュ、対応するデータ形式、登録表、ライセンスを束に固定する。新しいゲーム固有の C# が必要な時はこの方式の対象外。

#### 固定部品を更新するとき

[通常版と診断版のビルド](https://github.com/unagiHuman/LLMGameEngine/actions/runs/52862848140)では、`node eng/make-pose-cs.mjs --check` で生成済み C# と JS を照合し、[host-inputs.cjs](../eng/android/host-inputs.cjs) が `host-inputs.json` に姿勢計算の印、プロジェクトごとの入力、`libengine.so` と `classes.dex` のハッシュを記録する。更新時は通常版の同じ実行から固定表の `host`、`hostRun`、`files`（サイズと SHA-256）、`hostInputs`（記録の内容）をまとめて更新する。libnode は別に固定する。

- 作り直しの要否は `node eng/android/host-inputs.cjs` で確認できる。Android 用 lock のあるプロジェクトの C# とビルド設定、Android の入口などが対象。改行を揃え、生成先や Android から除外した文字描画は含めない。対象ファイル内のコメントだけの変更でも再確認が必要になる。
- `prepare-android.ps1` は通常版の記録と実体を照合する。Android を含める梱包では準備済みの実行部でも再検査し、書き出した SDK の `pose-solve.js` の本文と印も照合する。古ければ `PACKAGE_ANDROID_RUNTIME` で止める。Android を付けない SDK や Windows のゲーム作成では実行しない。
- 実行時は `pose-solve.js` の `MARK` と本体の印が一致し、対応する骨格なら C# を使う。対象外は JavaScript で計算する。実行の確認には診断版の `globalThis.__enginePoses.counts()` を使う。ページ内で計算を完了した人と動物の回数を順に返す。結果の値や印の一致だけでは実行の証拠にならない。

通信許可の回帰検査は、準備した通常版を使って Windows で実行する。AAPT2 で旧設定・無効・有効の Manifest を比較し、別の権限、重複、SDK や端末機能による条件付き宣言などが混じった場合の拒否を確認する。

```powershell
pwsh -NoProfile -File eng/verify-android-network.ps1 -RuntimeDir runtime -OutputDirectory .\permission-checks
```

### 作者の PC で毎回行うこと

1. ゲームの隣の新しい作業領域を使う。承認済みの入力一覧から [AAPT2](https://developer.android.com/tools/aapt2) で Manifest とリソースを作る。launcher Activity は完全修飾名・exported を明示。min/target/compile 33 は今回のローカル用。デバッグ表示、要求する Vulkan 版、不要な権限がないことを確認する。
2. 固定 DEX、`lib/arm64-v8a/libengine.so` と `libnode.so`、ゲーム資材、第三者表示だけを追加。区切りは `/` に統一し、展開後も照合する。秘密鍵、.env、ログ、元の開発ツリー、Windows DLL、他 OS の libnode、MoltenVK、shaderc は除外。
3. `extractNativeLibs=false` とし、.so は無圧縮で格納。[zipalign](https://developer.android.com/tools/zipalign) の `-P 16 -f 4` を **署名前** に実行する。ELF 自体の配置と ZIP 内オフセットは別々に検査する。
4. [デバッグ署名](https://developer.android.com/studio/publish/app-signing)用の鍵を初回にユーザー専用領域で生成。以後同じアプリは同じ鍵を使用し、紛失時に無断で作り直さない。鍵と秘密は SDK・ゲーム・ログの外に置く。[apksigner](https://developer.android.com/tools/apksigner) で v2/v3 署名し、署名後のファイルを変更しない。ストア配布用の署名とは区別する。
5. 署名済み APK そのものに `apksigner verify --verbose --print-certs`、`zipalign -c -P 16 -v 4`、`aapt2 dump badging` と Manifest の読戻しを行う。証明書、ID、版、権限、Activity、ABI、全項目名、圧縮方法、長さ、ハッシュ、必要素材、シェーダー照合結果を検査。DEX と ELF は配布側で検査したバイト列との一致を必須にする。作者側で NDK を要しない。
6. `inspection.json` に SDK と実行部のハッシュ、ゲーム入力の指紋、ツールの版、APK の長さと SHA-256、証明書指紋、対象と検査別の結果、`deviceRun: "not-tested"` を残す。合格した組だけを確定する。競合、中断、検査失敗なら前回の組を維持。端末で遊べるという成功表示を出さない。

<a id="size"></a>
## 6　モジュールの配り方、容量、表示

[ビルド先モジュール §5](engine-modules-v1.md#targets) と [分割配布の実績](../plans/engine-modules-stage2b-progress.md) を基準に、**`android-arm64` は出力先**とする。`addons` や `windows-native` の取得を要件にしない。同じ版のコアに対応する `android-arm64-<id>.zip` を別送する。Windows の SDK と追加 ZIP は同じ梱包処理で作った組を使う。ID が同じでも `binary-sdk.json` のハッシュが違う組は使えない。未選択のコアに増やすのは対応先を案内・検査する最小の目録と分岐だけ。旧 SDK の構成や lock は保持する。

| 実装箇所 | 配布・選択の境界 |
|---|---|
| `eng/modules/owners.json`、`js.json`、`check.cjs` | `platforms/android-arm64/**` に DEX、ELF、雛形、梱包・検査器、表示文を集約。`import.cjs` などの core、`core/web` の共通 JS を再利用。Windows 側の libnode は従来の開発用を使い、`platforms/apple-jsc` とファイルを共用しない。所有元の欠落・重複と core の依存違反の検査を維持 |
| `eng/package-engine-sdk.ps1`、`src/Engine.Gameplay.SdkGenerator/BinarySdkBinding.cs` | 新しい分割版の生成時に専用入力を結び、`files[].pack` の許可リストに追加。現在の `components` の順序や web 判定に割り込ませない。未導入は全件なし、導入済みは全件一致。既存 v1 と一括出力への混入を防ぐ |
| `eng/distribution/modules.ps1`、`engine.ps1` | 追加 ZIP の長さと SHA-256、`module.json` の id・pack・binarySdkJsonSha256 と各ファイルを照合。余分な項目・リンク・異なる版を拒否し、`platforms/android-arm64` を一括導入。未完の物は検証して再導入し、内容が変わっている物は上書きしない |
| `eng/binary-sdk/game-modules.ps1`、`build-game.ps1` | 初期選択は従来どおり。明示 add で `engine.modules.json.targets` に Android を追加し、lock に libnode の版・ハッシュ、登録、実行部一覧と pack のハッシュを記録。Android 選択時だけ対象固有の入力を解決ハッシュに含める。通常の build で lock を更新しない |
| `eng/binary-sdk/android/` | SDK と選択を照合してから `build.ps1` を実行。`game-files.cjs` で静的な参照と大小文字、標準起動部、許可した資材を確認。`shaders.ps1` で収集・再生し、`pack.ps1` で署名・検査。再生していない動的な参照や全形式の復号は保証しない |

**修正後の容量。** 追加 ZIP 49,669,025 B（展開 133,103,454 B）、通常 APK 134,426,557 B。ホスト 22,531,688 B、DEX 35,392 B。以下は圧縮方式を比較した修正前の値。

**容量の根拠。** 段 5 の手元の分割版と標準ゲーム Lake の署名済み APK で比較。1 MB = 1,000,000 B。インストール後は ARM64 変換エミュレーターの `du -ak` でアプリ本体と初回展開データを別々に計測。端末・保存量・OS の最適化で変動する。

| 区分 | 実測 | 条件 |
|---|---:|---|
| libnode | 69,389,584 → 108,696,408 B | ICU なしの段 2 から full ICU へ。gzip -9 は 22,483,235 → 37,530,847 B |
| 追加 ZIP | 49,664,014 B | ホスト 22,522,176 B、DEX 33,792 B、libnode、許諾文、梱包・検査器等を圧縮。Android を選べるようにした分のコア内側 ZIP 増分 1,654 B |
| 通常 APK | 134,410,173 B。導入後 131,272＋13,928 KiB | `.so` を無圧縮で置き、16 KiB 配置して直接開く |
| 圧縮試験 APK | 52,559,805 B。導入後 179,504＋13,928 KiB | `.so` を圧縮し `extractNativeLibs=true` で別に展開。転送は軽くなるが端末容量が増える |
| 配布側の作成環境 | 取得元の圧縮ファイル約 116 MB ほか | NDK、.NET 発行用パッケージ、展開したソースと中間物は、既存の Windows コアにも Android 追加 ZIP にも含めない |

**削減の余地。** 英語中心に絞る場合は他言語の数値、日付、照合、複数形、利用可能な文字コードの結果が変わり得る。既存 JS との互換性を優先し採用を見送った。機械語のサイズ最適化と未使用の公開名の削減は、Node-API、外部メモリ、JIT、障害調査に必要な情報を維持できるかを別ビルドで調べる。

**第三者表示。** 追加 ZIP には版、取得元、ハッシュ、パッチへの参照、著作権表示と許諾全文をまとめる。APK には v8-jsi、Node 本体と V8・OpenSSL など同梱分、NDK のリンク済みランタイム、.NET と Node-API .NET の表示文を `assets/notices/` に入れ、オフラインで表示する。ゲームでは [three.js r174](https://github.com/mrdoob/three.js/blob/r174/LICENSE)、Silk.NET、フォント、FSR、追加素材等も実依存に合わせて足す。開発用 SDK、JDK、Node CLI、秘密鍵は入れない。

## 7　段階と合格条件

当初の見積りと合格条件。段 5 まで実装し、実機の確認を以下に分けた。ストア提出、実機最適化、独自 C# のリンクは範囲外。

| 段 | 成果と見積り | 判定 |
|---|---|---|
| 1　成立性 | 設計と最小 APK | 空キャッシュ再発行、異なる ID での再署名、Windows の JS 単体試験 |
| 2　NativeAOT ＋ V8（接続試験） | 固定版の ARM64 libnode と接続試験 APK | §1 のビルド、公開名と依存、リンク、動的読込み、署名と配置を照合。Windows、変換実行、実機の結果を分ける |
| 3　Android の実行部 | 8〜14 日。JNI、画面、入力、文字、音、保存、AOT の固定ホスト | 下の 1〜3 はエミュレーターで先行して確認し、実機は保留。標準の箱と HTML、画面の世代交代・休止、2 指とキャンセル、PCM の既知入力、保存再読込・破損復旧を確認。描画を含む全 ELF・DEX と動的依存を再検査 |
| 4　ゲームの梱包 | 4〜7 日。標準ゲーム 1 本をデバッグ APK にする | 新規資材から全経路を収集・再生。シェーダー 1 件欠落、壊れた素材、除外対象、署名後の破損を検出。異なる 2 ゲームで固定バイナリの一致、ID・資材の分離、再署名と旧製品保持を確認 |
| 5　分割配布と 1 コマンド | 4〜7 日。追加 ZIP、固定・復元、診断と使用手順 | `eng/verify-engine-modules.ps1` を拡張。エンジンソース、Unity、Android Studio、NDK、既存キャッシュのない Windows でコア単体 → 不足 → add → build → 再検査。版違い・中断・壊れた ZIP・古い lock・2 作品を試す。コア増分と Windows／Web の従来結果を照合し、Apple 用の配布入力に混入がないことを確認 |

<a id="device-tests"></a>
### 実機で最初に試す順序

1. ARM64 で API 33 の 4 KiB 端末と 16 KiB 対応の新しい端末を用意し、同じ試験 APK をコールド起動。ページサイズ、2 本のロード、JNI、SHA-256、全必須名の検索、Node-API の版、JIT による最適化結果をログに残す。
2. タイマーと Promise、C# へのコールバック、共有メモリを更新中の GC、シグナル処理の変化、Java への復帰・スレッド終了・プロセス生存を確認。長時間の負荷と繰返し起動で停止・クラッシュ・解放漏れを探す。
3. 端末で失敗したら JNI 単体、V8 初期化、JIT、外部メモリの順で切り分ける。JIT を止めないと動かない、GC やシグナル競合で固まる、非公開の OS ライブラリが要る場合は画面の統合を止め、原因側の方式を見直す。
4. Vulkan 機能を計測してから画面へ進む。指を置いたままホームへ移り、最近のアプリ、消灯、離れている間の回転と連続 20 往復を試す。カメラやアニメーションの連続性、指の取り消し、音の重複、GPU 資源数を確認。プロセス終了後は保存から起動することを別に試す。入力と音の遅延、性能・発熱・画質は実機判定とする。

<a id="choices"></a>
## 8　採用方針と見直し条件

| 判断 | 採用方針 | 別案と負担 |
|---|---|---|
| 最初のゲーム範囲 | **標準 js-three とビルド済み実行部**。作者の NDK を不要にする | 独自 C# や任意の登録まで許す場合はゲームごとのリンク、配布容量、PC の前提が増える |
| 実行方式 | **NativeAOT ＋ V8（libnode）**。リスクを分けて実機で判定 | .NET 側の問題なら Mono ＋ Android workload、V8 固有なら QuickJS の費用を再評価。自動切替はしない |
| 対象端末 | **ARM64、API 33、現行 Vulkan 1.3 と追加機能を維持**。不足時は理由を表示 | 広い端末対応を優先するなら、最初に実機を確保し、同期・深度・記述子の代替実装を別に見積もる |
