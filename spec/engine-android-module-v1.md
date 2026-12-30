# Windows から Android 用 APK を作るモジュール v1

2026-12-30　段 1 の設計案 ｜ 基点 `14044a66` ｜ **最小 APK の組み立てと静的検査まで確認。モジュールは未実装。**

## まず何ができるようになるか

Windows で作った標準の `js-three` を、ゲームのフォルダーから次の手順でデバッグ署名付き APK にする。コアだけを使う人には Android の実行部も道具も配らない。以下の操作と出力名は提案。

```powershell
engine modules add android-arm64 --source D:\Downloads
engine build -Target android-arm64
```

| 知りたいこと | 初版のおすすめ |
|---|---|
| 何を用意するか | 使っている Windows SDK と同じ版の追加 ZIP。PC には JDK 21、Android SDK Platform 33 と Build-Tools 36.0.0、Node 24、シェーダー収集用の Vulkan GPU が必要。Unity、Android Studio、NDK、Android workload はゲーム作者には不要とする |
| 何ができるか | 例は `deliverables/android/Lake-debug.apk` と検査記録 `inspection.json`。検査前には前回の成功品を置き換えない。端末への転送・起動、ストア用の鍵と AAB は扱わない |
| どんな端末を狙うか | ARM64、Android 13（API 33）以上、Vulkan 1.3 と[必要な機能](#device)。OS が新しくても対象外の GPU がある |
| 何を配るか | エンジン側で Java の入口、.NET 10 NativeAOT の本体、QuickJS を先に作る。ゲームごとに差し替えるのはアプリ ID、表示名、JS、素材、変換済みシェーダー。追加 ZIP は **約 20 MB の仮予算**。実測は[内訳](#size)参照 |
| どこで止まるか | 不足している版・容量・設定先をまとめて表示。別版の ZIP、未対応の C# 拡張、素材欠品、シェーダー不足、署名失敗を区別する。インストールや許諾への同意は自動化しない |

**今回の根拠。** Windows で Java → C# → QuickJS の呼出しを組み込んだ **1,671,742 バイト**の ARM64 APK を作り、署名、DEX、JNI の入口、ライブラリ間の参照、16 KiB 配置を検査した。アプリ ID を変えても同じ実行部で再署名できた。そこで、実行部は配布側で固定する。Android 端末での実行は未確認。JS の計算結果と three.js の一部の読込みは Windows の別試験で確認した。

**最大の残件。** この NativeAOT 経路は実験扱いで、Java 連携は自作になる。QuickJS から既存の描画命令を送る接続、Android の画面と GPU、ゲーム全体のビルドは未確認。次は JS と C# の接続を Windows で小さく試す（1 人で 6〜10 作業日）。着手前に[末尾の 3 点](#choices)を確認する。

---

<a id="probe"></a>
## 1　試験で通った範囲

証拠は共通ルートの `artifacts/engine-android/probe/`。この仕様だけを checkout しても試験 APK は付いてこない。`README.md` に再現手順、`logs/` に検査出力を置く。

| 操作 | 結果と検査し直す場所 |
|---|---|
| Windows x64 で C# の共有ライブラリを作る | `Probe.csproj` は `net10.0`、`linux-bionic-arm64`、`NativeLib=Shared`、`PublishAot=true`、`PublishAotUsingRuntimePack=true`、`DisableUnsupportedError=true`。SDK 10.0.403、Runtime 10.0.14。空の CLI ホーム・NuGet・HTTP キャッシュ、nuget.org のみで `dotnet publish -c Release -p:RestoreLockedMode=true` 成功。復元時は既存の lock を使用。クロス OS 制限を外す設定は試験専用プロジェクトに限定した |
| JS を呼ぶ | [QuickJS 2026-06-04](https://bellard.org/quickjs/) の公式ソース 621,500 B。NDK clang で本体と `bridge.c` をコンパイル。`Entry.cs` の `DirectPInvoke` 対象を直接リンクし、未解決をリンク時に検査。Java の `onCreate` から引数なしの native メソッド → `UnmanagedCallersOnly` → `run_js` → `JS_Eval` で Uint8Array の 20 と 22 を加算するコード。期待値は 42 |
| 梱包 | PC にあった Unity 2022.3.34f1 の NDK 23.1.7779620 と Android Studio の JBR 21.0.6 を試験でだけ使用。SDK はユーザー領域の Platform 33 rev.3 と Build-Tools 36.0.0。AOT のリンク先は android21、QuickJS は同 NDK 上限の android31。アプリの min/target/compile はすべて 33。Vulkan の要求を宣言したが、この試験の画面は TextView だけ |
| 署名後の実物 | `stage1.apk` の SHA-256 は `2742753b866d823c1c9ed71be826df92aa1983493624e5d6bbff0c3a1405a62c`。`inspect.ps1` で 8 項目を再展開。通常の apksigner 検証は v3、検証下限だけを 24 に広げた別検査で v2 も確認。これは API 24 対応を意味しない。自己署名鍵は試験後に破棄 |
| 参照の追跡 | `dex.txt` の `MainActivity.probe:()I` と `loadLibrary("probe")`、`libprobe.txt` の JNI 公開名、`DT_NEEDED=libprobejs.so` と未定義の `run_js`、`libprobejs.txt` の同名定義が対応。両方 ELF64 AArch64、他の依存は libc、libdl、libm のみ。LOAD は全 8 本が 0x4000。非圧縮 .so の ZIP 内開始位置は 16,384 と 737,280。実ロードは未確認 |
| 固定実行部の再利用 | `repack.ps1` で PATH から dotnet と clang を外し、`org.example.engineprobe` → `org.example.secondprobe` に変更。Activity の完全修飾名は固定。別鍵で署名、v3・zipalign 合格。DEX・2 本の .so・表示文 3 件の SHA-256 がすべて同じ（`repack.txt`）。新しい PC での検証は未実施 |

**空の PC で失敗する条件。** 通常の `dotnet restore --locked-mode` の後に Release の `publish --no-restore` を行うと、通常版の Runtime を取得していて NativeAOT 版が欠け、`NETSDK1112`。どちらも取得は 5 個で、件数だけでは分からない。`packages.lock.json` のほか、発行で実際に取得した 5 個の名前・版・長さ・ハッシュを `logs/packages.csv` に残した。これだけを別のローカル feed に置き、新しいキャッシュで発行と JNI・JS 参照の照合を再度通した。端末用エンジン全体の依存は段 3 で採り直す。

**JS の補助試験。** `windows-smoke.ps1` は標準 `src/index.html` と JS、three r174 の写しを Node 24.13.1 と既存の `bundle.mjs` で束ねた。検査用に OrbitControls と prepare の公開も指定。42 モジュール、2,741,307 B。Windows x64 で同版の QuickJS に `jsc/web.js` と束を読み、8 ジョブを実行。結果 `174,5,24,function,function` は版、Vector3(3,4,0) の長さ、BoxGeometry の position 数、OrbitControls と prepare の型。C の入口で式の 42 も確認。ページの開始、WebGLRenderer、描画、C# コールバックは含まない。

Windows 用 clang の MSVC ABI では 3 ビットの列挙型に 7 を入れると −1 になり、最初の実行は QuickJS のクロージャー作成中に停止した。小さな C の照合で Android 向けは 7、Windows 向けは −1（`win/enum.c` と `logs/*-tag.ll`）。Windows 試験用の写しだけ符号なしに変更し、pthread を使わない構成と時刻の補助を使った。Android 用ソースは原版。Windows 版の差は固定して試験し、同一動作の保証に使わない。

## 2　使う人の手順と不足時の案内

`engine new js-three Lake` で浅い場所に作成済みの例。既存ゲームは `game-sdk-manifest.json` の相対 SDK と固定ハッシュを起点にする。新しい SDK の導入だけで既存ゲームを書き換えない。

1. `cd Lake` → `engine modules list` でこの SDK の ID、対応先、追加 ZIP 名と実バイト数を確認。信頼する配布元から同じ ID の ZIP を用意する。
2. `engine modules add android-arm64 --source D:\Downloads`。フォルダーか ZIP を指定。SDK に本体を一度だけ導入し、このゲームの対象に追加する。他のゲームの選択は変えない。導入済みなら照合だけで再利用する。
3. `engine build -Target android-arm64`。明示パス設定、`JAVA_HOME`、`ANDROID_HOME`、Node の実行先を検査し、全不足を一度に示す。ゲームの固定版を照合し、入力の収集から署名・検査まで実行。普通の `engine build`、`dev`、`release`、`web` の挙動は維持する。
4. 初回はゲーム名から有効なデバッグ用 application ID を提示して固定し、衝突は拒否する。例は `dev.llmgame.lake`。版番号、表示名、ID、保存用 ID を次回も使う。再ビルド時の証明書や ID の変更は既存アプリを更新できない可能性として知らせる。選択解除で APK・鍵・保存を消さない。

| 停止箇所 | 表示例と復帰方法（`ANDROID_*` は新設案） |
|---|---|
| 版に非対応・追加物なし | `SDK_MODULE_UNAVAILABLE` は固定版と対応版を示す。`SDK_MODULE_SOURCE` は必要な ZIP 名、バイト数と上記 add 行を表示 |
| 破損・取り違え | `SDK_MODULE_ARCHIVE_HASH`、`SDK_MODULE_VERSION`、`SDK_MODULE_HASH`、`SDK_MODULE_INCOMPLETE` に先頭の不一致と同版の再導入手順。旧製品・既存の固定先を保持 |
| 開発道具 | `ANDROID_TOOL_MISSING` に例として `%ANDROID_HOME%\platforms\android-33\android.jar`、検出版・要求版、下表の取得元と量。NDK は配布側の作成時だけ検査 |
| 内容 | `ANDROID_UNSUPPORTED` に import 元と行、未対応の機能。標準外 C#、動的に確定しない参照、未移植アドオン、Node 固有 API は欠いたまま通さない。素材のパス重複・大文字小文字の違いも報告 |
| GPU・シェーダー | `ANDROID_COOK_GPU` は Windows の GPU と不足機能、`WEBGL2_SHADER_NOT_PACKAGED` は経路・フレーム・キーを示す。試す場面を追加して再収集。GPU なしでは既知の試験データの梱包検査まで |
| 鍵・検査 | `ANDROID_SIGN` または `ANDROID_APK_INVALID` に工程・終了値・該当ファイル。パスワードは出さない。復帰方法を `engine explain` にも登録 |

### 道具を誰が用意するか

転送量は Windows x64、1 MB = 1,000,000 B。Android の数字は [Google 配布目録](https://dl.google.com/android/repository/repository2-3.xml) の Windows または共通 ZIP。既に合う物は再取得しない。許諾の必要な新規導入は利用者の判断を待つ。今回、同意操作、PC 全体への導入、共有 `.tools` の変更は行っていない。

| 必要な人 | 道具と取得量 | 取得元・条件 |
|---|---|---|
| 作者 | 通常の Windows コア、PowerShell 7.5 以上、.NET SDK 10.0.403、Windows 側 shaderc と Vulkan 環境 | [既存の配布手順](engine-distribution-v1.md)。Android を使わない人の前提を増やさない。初回の shaderc と追加の npm 取得分は Android ZIP の外 |
| 作者 | JDK 21（ZIP 約 205 MB）、Node 24（24.13.1 の ZIP 約 36 MB） | [Temurin](https://adoptium.net/en-GB/temurin/releases?arch=x64&os=windows&package=jdk&version=21) は [GPLv2＋Classpath Exception](https://adoptium.net/docs/faq/)。[Node](https://nodejs.org/download/release/v24.13.1/) は [MIT と同梱分の条件](https://github.com/nodejs/node/blob/v24.13.1/LICENSE)。PC でのみ使用 |
| 作者 | `platforms;android-33` 67,334,237 B、`build-tools;36.0.0` 58,699,878 B。導入管理用の command-line tools がなければ約 148.4 MB 追加 | [Android SDK](https://developer.android.com/studio#command-tools) と [sdkmanager](https://developer.android.com/tools/sdkmanager)。Google の Android SDK License Agreement。導入済みなら通常ビルドに sdkmanager は不要 |
| 配布側だけ | NDK r28c（`28.2.13676358`）748,118,221 B を次の固定候補にする。試験の r23b とは別で未確認 | [NDK 公式アーカイブ](https://developer.android.com/ndk/downloads/older_releases) と [許諾](https://developer.android.com/ndk/downloads)。Vulkan 1.3 のヘッダー、[16 KiB 対応](https://developer.android.com/guide/practices/page-sizes)を考慮。取得・同意は保留 |
| 配布側だけ | .NET 発行用 NuGet 5 個 52,293,488 B、QuickJS ソース約 0.62 MB、Windows の JS 検査用 C コンパイラー | 今回の最小構成。NuGet は [nuget.org](https://www.nuget.org/)、[.NET の MIT 表示](https://github.com/dotnet/runtime/blob/release/10.0/LICENSE.TXT)とパッケージ別の付属文書を保存。Windows 補助試験は既存 VS の clang 19。作者の SDK にコンパイラーを入れない |

## 3　実行方式の選択

### .NET 10 と Java の境界

[既存の対応表](platform-matrix.md)を 2026-12-30 に再確認した。固定するのは .NET 10。[Microsoft の実行方式の説明](https://learn.microsoft.com/en-us/dotnet/maui/deployment/runtimes-compilation?view=net-maui-10.0)と [Android のビルド設定](https://learn.microsoft.com/en-us/dotnet/android/building-apps/build-properties)では、この版の既定は Mono。CoreCLR が既定になる .NET 11 以降とは分けて判断する。

| 候補 | 利点 | 制約と判断 |
|---|---|---|
| **NativeAOT の共有ライブラリ** | JS ゲーム共通の C# を配布側で一度リンクできる。作者は NDK と Android workload を取得せず資材を入れ替えられる。§1 に実測あり | [Android は実験扱いで組み込み Java 連携なし](https://learn.microsoft.com/en-us/dotnet/core/deploying/native-aot/)。[XA1040](https://learn.microsoft.com/en-us/dotnet/android/messages/xa1040) でも実験扱い。今回の範囲では採用。実機向けの品質保証は保留 |
| Mono（.NET for Android） | 10 の既定。C# の Activity、Java バインディング、標準パッケージ処理を使える | `net10.0-android`、workload と対応する SDK Platform を別途そろえる。固定版を隔離し直す費用がある。下記の橋渡しや AOT が成立しない時の第一代替。今回は未試験 |
| CoreCLR | Windows の開発時と同系列の JIT が使える | 10 の Android では実験扱い。Android workload 側の検証と配布物が増える。今回 JIT や開発時の再読込みは不要なので見送る |

[.NET 10 の Bionic 手順](https://github.com/dotnet/runtime/blob/release/10.0/src/coreclr/nativeaot/docs/android-bionic.md)に沿って **SDK の出力先 ID は `android-arm64`、.NET の発行 RID は `linux-bionic-arm64`、APK の ABI は `arm64-v8a`** と分ける。[一般の NativeAOT では OS をまたぐ発行は非対応](https://learn.microsoft.com/en-us/dotnet/core/deploying/native-aot/cross-compile)。今回通った SDK・ILC・NDK の組を固定し、更新ごとに空の Windows 環境から検査する。対応外の設定を共通 props に流さない。

Java の Activity は表示・権限・OS イベントの窓口とし、アプリ ID に依存しないクラス名で `System.loadLibrary` を呼ぶ。JNI の入口は C# の静的な関数に固定し、オブジェクト操作や `ANativeWindow_fromSurface` には NDK の小さな C 関数を使う。例外は境界で止めてエラー番号を返す。JNIEnv とローカル参照を他スレッドに持ち越さない。イベントはコピーし、JS はゲームの所有スレッド、Vulkan は既存の描画スレッドからのみ操作する。

**リンクだけでは見えない依存。** Bionic の `net10.0` で `OperatingSystem.IsAndroid()` が真になる前提を置かず、ホスト種別を明示する。リフレクション・動的コード・P/Invoke・文字列変換・ファイル・スレッド・時刻を個別に検査する。試験の `InvariantGlobalization` で日本語フォントの正しさは分からない。特に `SpirvPackage.cs` は SHA-256 を使う。発行ログには OpenSSL 用静的ライブラリがあるが、最小式はこの API を通らない。OS 内部の非公開ライブラリに依存しないことを調べ、必要なら Java の MessageDigest など実績ある実装を使い、同一入力の結果を Windows と照合する。

### JavaScript と描画命令

| 候補 | 判断 |
|---|---|
| **QuickJS 2026-06-04** | MIT。今回の ARM64 実体は 719,896 B。TypedArray・Promise と r174 の一部を Windows で確認。C の小さな境界を持てる。JIT がなく速度は未知。既存の Node-API に相当する値と寿命の実装が主な費用 |
| JavaScriptCore | iPhone の現行コードに最も近い。Apple のシステム framework を Android では参照できない。別の移植版の公開関数、依存 .so、配布条件と保守を再検査する必要がある |
| V8／libnode | Windows の Node-API 実装に近い。独自 `Engine.LibNode.win-x64` は PE で Android に入らない。ARM64 Bionic 版のビルド・配布・更新と JIT 検査が必要 |
| WebView | ブラウザーの機能は多いが OS ごとに版が変わる。WebGL の命令を既存の Vulkan 描画系へ送る境界が変わるので別の出力先として扱う |

既存の `Microsoft.JavaScript.NodeApi` が公開する `JSRuntime` のうちゲームが通る操作を洗い出す。`QuickJsPageRuntime` と薄い C の橋を追加し、C# に QuickJS の構造体配置を露出させない。参照保持と解放、例外と元ファイル位置、関数の受渡し、外部 ArrayBuffer、TypedArray の offset、Promise のジョブ処理、タイマー、終了時の回収を同じテストで比較する。ジョブには上限を設け、無限にフレームを占有した場合は停止理由を残す。

特に `JsScreenGame` の 2 × 2 MiB の描画命令領域は、GPU に渡した範囲を再利用するまで所有者が必要。外部メモリの解放は一度だけ行い、拡張転送、読み戻し、参照を残したままのページ破棄も試す。JS の式が動く段階と、これを通して最初の箱が出る段階を分ける。

<a id="device"></a>
### 画面・操作・音・保存

| 項目 | 推奨する実装と理由 | 比較した案・除外範囲 |
|---|---|---|
| 画面 | Java Activity ＋ SurfaceView → ANativeWindow → `VK_KHR_android_surface`。端末の `libvulkan.so` を使い、同じデバイスで描画と FIFO 表示を行う。既存の WebGL2 → Vulkan と重ねた HTML を活かせる | NativeActivity は Java UI・保存先との連携が別途必要。OpenGL ES に切り替えるには描画系を追加する必要がある |
| 時刻と休止 | Choreographer の時刻で進める。画面世代ごとにイベントを区別。休止時は CancelAll、blur、保存、音の停止、描画完了待ち。破棄時は旧 Surface の利用を終えて参照を解放する | 同じ Surface と倍率のサイズ変更だけ Resize。密度変更・回転で Surface が替われば表示先を作り直し、古いイベントを捨てる。保持できない状態は再開条件を表示 |
| 入力 | MotionEvent の pointerId と物理画素を `PointerSample` に変換し、CSS への換算は既存側で一度だけ。ドラッグ、2 指、キャンセルを扱う | マウス模倣では OrbitControls の 2 指を失う。物理キーボード・IME・ゲームパッドは以後 |
| 音 | 既存 WebAudioGraph の PCM を [AAudio](https://developer.android.com/ndk/guides/audio/aaudio/aaudio) へ。C 側のバッファーで音声コールバックを JS・GC から切り離す。音声フォーカス喪失・機器変更で停止／再開 | Java AudioTrack も候補だが毎回の JNI 転送が増える。WAV・Vorbis から開始し、MP3・AAC は MediaCodec 等の検証まで拒否 |
| 保存 | `filesDir/js-storage/<StorageId>` に localStorage を保存。既存の一時ファイルとバックアップ復元を活かし、sessionStorage はメモリに限定 | 共用ストレージ権限は不要。APK と資材キャッシュは保存先に使わない。アンインストール後の復元は保証しない |
| 画像と文字 | Android の画像デコードと Paint／Canvas 等で画素・文字計測を供給。標準ページの説明文と読込バーを対象にする | WIC、DirectWrite、CoreGraphics の分岐は使えない。HTML を丸ごと隠すと標準の見本を満たさない |

[Surface の生存期間](https://developer.android.com/reference/android/view/SurfaceHolder.Callback)に従い、破棄通知が返るまでに描画側を止める。画面がない状態での再開、幅または高さ 0、surface lost、swapchain の再作成も扱う。

**対象を絞る理由。** [Android の Vulkan 対応表](https://developer.android.com/games/develop/vulkan/native-engine-support)では 1.3 は API 33 以降で、実際の対応はドライバー次第。[Manifest の uses-feature](https://developer.android.com/guide/topics/manifest/uses-feature-element) に `android.hardware.vulkan.version`、`0x00403000`、required を書き、起動時に次の条件を再照合する。

- 64 ビット ARM のユーザー空間、API 33 以上、Vulkan loader と物理デバイスがともに 1.3 以上。32 ビット専用、x86／x86_64、Android 12 以下、Vulkan 1.0〜1.2 止まりの端末は除外。手元の x86_64 エミュレーターも受入機にはならない。
- `WebGl2Backend.cs` と `ForwardFrameRecorder.cs` が要求する dynamicRendering、`VK_EXT_depth_clip_control` と depthClipControl、`VK_KHR_push_descriptor` または 1.4 の pushDescriptor が必要。
- 初版は現在の `RendererDevice` の同期条件を維持する。`VK_KHR_surface`、Android surface、`VK_KHR_get_surface_capabilities2`、`VK_KHR_swapchain`、KHR 同士または EXT 同士の surface_maintenance1 と swapchain_maintenance1、該当機能ビット、表示可能な描画キューが必要。転送先にできる RGBA8/BGRA8 UNORM と BlitDst も検査する。

1.3 対応機でもこの組を欠けば対象外。実際に通る機種・普及率は不明。GPU 名、版、欠けた機能を表示する。maintenance1 に依存しない画像ごとの同期は、対象を広げる必要が出た時の別案。検査だけ外して済ませない。

## 4　既存コードの境界と APK に入れるもの

パスはリポジトリ基準。同じ行の 2 個目以降のファイルは、特記しない限り先頭と同じフォルダー。新設名は案。

| 参照箇所 | 使える部分 | 追加・変更する部分 |
|---|---|---|
| `assets/templates/js-three/sdk-template.json`、`src/Engine.Gameplay.SdkGenerator/JsTemplate.cs` | 標準ページ、three r174、OrbitControls、prepare、素材、固定 SDK の照合 | schema 37、win-x64、JsGame.Run を Windows の開発用に保持。ゲームの csproj を Android RID に書き換えず、固定ホストへゲームデータを渡す |
| `src/Engine.Platform.Ios/IosGameHost.cs`、`src/Engine.Js.Ios/JsIosGame.cs`、`src/Engine.Js.Game/JsScreenGame.cs` | Start、Frame、Resize、Suspend、Resume、SoundAllowed、Stop の順とページ管理 | UIKit、CADisplayLink、AVAudioSession、CAMetalLayer を `Engine.Platform.Android` と `Engine.Js.Android` の Activity・JNI・Surface に置換 |
| `src/Engine.Js/Engine.Js.csproj`、`src/Engine.Js.Game/Engine.Js.Game.csproj` | 共通の JS と C# の接続、WebGL2、DOM | win/osx の RID、独自 libnode、他 RID への LibNode 参照、Platform.Windows 参照を分離。Android 専用の発行プロジェクトから共有部分だけをリンク |
| `src/Engine.Js/JsWebGl2Host.cs`、`JsPageRuntime.cs`、`JsPageScope.cs`、`Jsc/JscRuntime.cs`、`Jsc/JscPageRuntime.cs`、`Jsc/JscNative.cs` | 値とスコープ、イベントループ、外部転送、`__native` の契約 | 今は Bundle があれば JSC、なければ Node。実行部を独立して選ぶ。Apple 固有の JSC 呼出しは流用できない |
| `src/Engine.Rendering.Vulkan/SystemVulkanContext.cs`、`WindowPresentPath.cs`、`SharedGpuPresentation.cs`、`ForwardWindowPresenter.cs`、`ForwardDevice.cs` | 同一 GPU 表示、同期、転送、能力検査 | DLL／MoltenVK の絶対パスとファイルハッシュ前提、Win32／Metal surface、窓サイズ・所有者取得を分ける。システム loader は soname で開き、デバイスとドライバーで識別。ASTC 等は機能照会で決める |
| `src/Engine.Js.Game/Audio/WebAudioHost.cs`、`src/Engine.Rendering/AudioGraph/WebAudioGraph.cs`、`src/Engine.Assets/WebAudio/WebAudioIo.cs`、`WebAudioIo.Mac.cs` | PCM ミキサー、音量と時刻制御 | WASAPI／AudioQueue、Media Foundation／AudioToolbox への分岐を Android から隔離 |
| `src/Engine.Js.Game/JsStorage.cs`、`src/Engine.Rendering/WindowsRgbaImageDecode.cs`、`src/Engine.Assets/HtmlTextRasterizer.cs`、`src/Engine.Js/JsFontOutlines.cs` | 保存形式、デコード後の画素、HTML の配置 | 保存先を注入。画像、文字幅、字形、縦横・アルファの取り扱いを Android 用に追加 |

### 素材とシェーダーの作り方

1. **入力を一つに固定する。** `eng/ios/build-js-game-package.sh` の手順を Windows 用に組み直す。固定した npm・import map・SDK の依存表から `src/Engine.Js/bundle/bundle.mjs` で `page.bundle.js` を作る。`js/engine/game.js` も含め、`src/Engine.Js/js/jsc/web.js` のブラウザー補助と対応するネイティブ機能を検査する。Node 24 の内部 Acorn と `--experimental-import-meta-resolve` に依存するので実行前に確認。結合できない動的 import や Worker は対象を示して止める。端末で npm を解決しない。
2. **PC で実際の場面を通す。** `eng/binary-sdk/build-game.ps1` の従来の任意収集を参考に、Android では必須にする。まず `src/Engine.Js.Game/JsGame.cs` の Windows libnode で標準ページと `shader-package.json` の各 query・フレームを `--self-test --shader-package-out … --collect-scenes` で収集する。設定なしでも標準経路を収集。続けて `--self-test --shader-package …` で翻訳を許さず再生。現状の `--js-bundle` は Windows で JSC を選んで失敗するので、段 2 で選択を分け、最終的には **出荷する束と同じ QuickJS 経路** でも照合する。
3. **収集漏れを失敗にする。** `src/Engine.Rendering.WebGL2/ShaderCompiler.cs` の Vulkan 1.3 向け shaderc を PC に残す。Android は必須パッケージのみ。Windows と Android で `UnfusedArithmetic` を明示してそろえ、`SpirvPackage.cs` の WGL2PKG2、規則・各キー・末尾の SHA-256 を検査する。未到達のシーンや後から生成する材質の網羅は保証できない。端末での再翻訳や空の描画への置換は行わない。
4. **ファイルとして読む資材だけを展開する。** `assets/game/` に束、ブラウザー補助、`src/index.html`、選択素材、`shaders.pkg`、固定 SPIR-V と反射情報、`material-default`、必要なら `pipelines.txt`、各ファイルの長さとハッシュを入れる。端末では AssetManager からアプリ専用の版別一時領域に読み、照合後に切り替える。既存のファイル API を保つためで、直接読出しより初回の時間と展開容量が要る。空き不足、絶対パス、親参照、重複名は拒否。保存データは別に保つ。

## 5　APK の組み立てと合格条件

### 配布側で一度だけ作るもの

Windows 上で標準ゲームに必要な登録を固定して NativeAOT で `libengine.so` を作り、QuickJS と C の橋を `libenginejs.so` にする。Java の Activity は javac と [D8](https://developer.android.com/tools/d8) で `classes.dex` にする。試験のファイル名は `libprobe.so` と `libprobejs.so`。APK ごとの Java ソース生成、Gradle プロジェクト、作者の C# の再コンパイルは標準経路に含めない。

配布側では NDK の llvm-readelf で公開関数、JNI の署名、依存先、ABI、LOAD の配置を検査する。JNI のクラス名は固定し、Java コードがゲーム固有の R クラスや package 定数を要しないようにする。検査済みの DEX・ELF と各ハッシュ、対応するデータ形式、登録表、ライセンスを束に固定する。新しいゲーム固有の C# が必要な時はこの方式の対象外。

### 作者の PC で毎回行うこと

1. ゲームの隣の新しい作業領域を使う。承認済みの入力一覧から [AAPT2](https://developer.android.com/tools/aapt2) で Manifest とリソースを作る。launcher Activity は完全修飾名・exported を明示。min/target/compile 33 は今回のローカル用。デバッグ表示、要求する Vulkan 版、不要な権限がないことを確認する。
2. 固定 DEX、`lib/arm64-v8a/` の 2 本、ゲーム資材、第三者表示だけを追加。区切りは `/` に統一する。試験の初回、Windows の AAPT2 に入れ子の assets を渡すと名前に逆斜線が残った。最終版は ZIP 項目名を明示し、展開後も照合した。秘密鍵、.env、ログ、元の開発ツリー、Windows DLL、libnode、MoltenVK、shaderc は除外。
3. `extractNativeLibs=false` とし、.so は無圧縮で格納。[zipalign](https://developer.android.com/tools/zipalign) の `-P 16 -f 4` を **署名前** に実行する。ELF 自体の配置と ZIP 内オフセットは別々に検査する。
4. [デバッグ署名](https://developer.android.com/studio/publish/app-signing)用の鍵を初回にユーザー専用領域で生成。以後同じアプリは同じ鍵を使用し、紛失時に無断で作り直さない。鍵と秘密は SDK・ゲーム・ログの外に置く。[apksigner](https://developer.android.com/tools/apksigner) で v2/v3 署名し、署名後のファイルを変更しない。ストア配布用の署名とは区別する。
5. 署名済み APK そのものに `apksigner verify --verbose --print-certs`、`zipalign -c -P 16 -v 4`、`aapt2 dump badging` と Manifest の読戻しを行う。証明書、ID、版、権限、Activity、ABI、全項目名、圧縮方法、長さ、ハッシュ、必要素材、シェーダー照合結果を検査。DEX と ELF は配布側で検査したバイト列との一致を必須にする。作者側で NDK を要しない。
6. `inspection.json` に SDK・pack・ゲーム入力・ツールの版、APK の長さと SHA-256、証明書指紋、対象と検査別の結果、`deviceRun: "not-tested"` を残す。合格した組だけを確定する。競合、中断、検査失敗なら前回の組を維持。端末で遊べるという成功表示を出さない。

<a id="size"></a>
## 6　モジュールの配り方、容量、表示

[ビルド先モジュール §5](engine-modules-v1.md#targets) と [分割配布の実績](../plans/engine-modules-stage2b-progress.md) を基準に、**`android-arm64` は出力先**とする。`addons` や `windows-native` の取得を要件にしない。同じ版のコアに対応する `android-arm64-<id>.zip` を別送する。未選択のコアに増やすのは対応先を案内・検査する最小の目録と分岐だけ。旧 SDK の構成や lock は保持する。

| 変更候補 | 現在の境界と実装方針 |
|---|---|
| `eng/modules/owners.json`、`js.json`、`check.cjs` | `platforms/android-arm64/**` に DEX、ELF、雛形、梱包・検査器、Windows 用 QuickJS と接続 DLL、束ねる道具、表示文を集約。`check.cjs` の既定 core に落とさず pack を明示。現状 `jsc/web.js` は apple-jsc 所有。共通化した原本から対象別に出力し、同じ SDK パスを二重所有しない |
| `eng/package-engine-sdk.ps1`、`src/Engine.Gameplay.SdkGenerator/BinarySdkBinding.cs` | 新しい分割版の生成時に専用入力を結び、`files[].pack` の許可リストに追加。現在の `components` の順序や web 判定に割り込ませない。未導入は全件なし、導入済みは全件一致。既存 v1 と一括出力への混入を防ぐ |
| `eng/distribution/modules.ps1`、`engine.ps1` | `distribution.json.packs` の長さと SHA-256、`module.json` の id・pack・binarySdkJsonSha256 と各ファイルを照合。余分な項目・リンク・異なる版を拒否してから一括導入。list、add、対象別 Require、再導入を揃える。現行の Require は windows-native 用 |
| `eng/binary-sdk/game-modules.ps1`、`build-game.ps1` | 現行の対象は win-x64-dev、windows-native、web-js。非 Web を libnode と 5 登録に決め打ちする箇所を分け、明示 add の時だけ `engine.modules.json.targets` と lock に QuickJS・対応登録・固定 pack の識別情報を記録。解決ハッシュに対象固有の入力も含める。既存 lock の読込みや通常の build で自動更新しない |
| 同上と `eng/binary-sdk/game-product.ps1` | `-Target android-arm64` は既存 SDK 照合後に専用スクリプトへ渡す。`-Runtime NativeAOT` との併用は拒否。Windows の exe 実行検査に送らない。復元は選択・固定版を照合し、不足する出力先には同版の add を案内する |

**容量の根拠。** 追加 ZIP の目安 20 MB は予算。今回の APK はゲーム本体のサイズを予測するサンプルには小さすぎる。段 3 で本体、段 5 で転送・展開・初回取得・APK の実量を報告する。

| 区分 | バイトまたは予算 | 算出方法 |
|---|---:|---|
| 最小 APK 内の DEX、NativeAOT、QuickJS | 1,524 ＋ 910,248 ＋ 719,896 B | `logs/files.csv`。署名と表示文などを含む APK は約 1.67 MB |
| 比較用の既存エンジン | 展開 20,754,624 B、Deflate 7,046,198 B | 公開 SDK `20261230-070634-14044a6` の scene-window/coreclr 15 DLL と js/coreclr 4 DLL。各ファイルを Optimal で圧縮した和。Windows の IL であり Android AOT の測定値ではない |
| 追加 ZIP の仮配分 | ARM64 本体 14 MB、QuickJS と DEX 1 MB、Windows の接続・検査・スクリプト・表示文 5 MB | 本体枠は上記 IL 圧縮量の約 2 倍を仮置き。QuickJS は試験 .so の Deflate が 353,498 B。`logs/sizes.csv` 参照。超えれば内訳で再評価。ゲーム別の束と資材は入れない |
| 配布側の作成環境 | .NET 発行用約 52.29 MB、NDK 候補約 748.12 MB | 配布側の負担。ビルド済み方式により、既報の Windows コア約 102.25 MB や作者の Android ZIP に載せない |

**第三者表示。** SDK の追加 ZIP には版、取得元、ハッシュ、パッチ、著作権表示と許諾全文をまとめる。APK には実際に入る [QuickJS](https://bellard.org/quickjs/) の LICENSE と各ソースの権利表示、.NET の LICENSE と THIRD-PARTY-NOTICES、[three.js r174](https://github.com/mrdoob/three.js/blob/r174/LICENSE)、利用する Node-API .NET、Silk.NET、フォント、FSR、追加素材等の該当分を `assets/notices/` に入れ、オフラインで表示する。既存の `eng/ios/write-notices.sh` の一覧と Windows 製品の目録を突き合わせる。NDK のリンク済みランタイムを含め実依存ごとに不足を検査する。開発用 SDK、JDK、Node 本体、秘密鍵は同梱しない。試験 APK では QuickJS と .NET の 3 文書までを確認した。

## 7　以後の段と Windows での判定

1 人の実装と代表試験の概算。機材・許諾待ち、実機最適化、ストア対応は含めない。**今回の作業は段 1 で終了する。**

| 段 | 成果と見積り | Windows 上の合格条件 |
|---|---|---|
| 1　成立性（今回） | 設計と最小 APK | §1 の静的検査、空キャッシュ再発行、異なる ID での再署名。Windows の JS 単体試験は補助資料 |
| 2　JS 接続の試作 | 6〜10 日。QuickJS と C# の間を通し、標準の箱だけを対象にする | 同じ束で r174、OrbitControls、prepare、Promise、例外位置、外部メモリ、読戻し、GC 後の寿命を検査。Windows Vulkan で描画命令・箱と床・HTML の初回表示を現行版と比較。成立しなければ JS 方式と見積りを再検討 |
| 3　Android の実行部 | 8〜14 日。JNI、画面、入力、文字、音、保存、AOT の固定ホスト | 画面の世代交代・休止、2 指とキャンセル、PCM の既知入力、保存再読込・破損復旧を代替入出力で確認。隔離した Windows で候補 NDK と実依存を発行し、全 ELF・DEX と動的依存一覧を検査。Android の実行結果は付けない |
| 4　ゲームの梱包 | 4〜7 日。標準ゲーム 1 本をデバッグ APK にする | 新規資材から全経路を収集・再生。シェーダー 1 件欠落、壊れた素材、除外対象、署名後の破損を検出。異なる 2 ゲームで固定バイナリの一致、ID・資材の分離、再署名と旧製品保持を確認 |
| 5　分割配布と 1 コマンド | 4〜7 日。追加 ZIP、固定・復元、診断と使用手順 | `eng/verify-engine-modules.ps1` を拡張。エンジンソース、Unity、Android Studio、NDK、既存キャッシュのない Windows でコア単体 → 不足 → add → build → 再検査。版違い・中断・壊れた ZIP・古い lock・2 作品を試す。コア増分と Windows／Web の従来結果を照合し、Apple 用の配布入力に混入がないことを確認 |

**実機に残る問い。** Android にインストールできるか、起動時にライブラリが解決されるか、JNI と GC、16 KiB 端末でのメモリ操作、GPU 機能とドライバー、回転・復帰、指と音の遅延、保存の継続、性能・発熱・画質は Windows の静的検査では判定できない。Apple 側の実行回帰も Windows では保証できない。今回の最終到達目標は段 5 の APK と検査記録まで。

<a id="choices"></a>
## 8　着手前に決める 3 点

| 判断 | おすすめ | 別案と負担 |
|---|---|---|
| 最初のゲーム範囲 | **標準 js-three とビルド済み実行部**。作者の NDK を不要にする | 独自 C# や任意の登録まで許す場合はゲームごとのリンク、配布容量、PC の前提が増える |
| .NET の実験経路 | **APK 作成の範囲で NativeAOT ＋ QuickJS を続ける**。段 2・3 の失敗を方式再検討の条件とする | Android の公式バインディングを優先するなら Mono ＋ Android workload から再試験 |
| 対象端末 | **ARM64、API 33、現行 Vulkan 1.3 と追加機能を維持**。不足時は理由を表示 | 広い端末対応を優先するなら、最初に実機を確保し、同期・深度・記述子の代替実装を別に見積もる |
