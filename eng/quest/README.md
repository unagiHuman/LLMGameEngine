# Quest 3 向け開発用 APK

Windows のエンジン開発用スクリプト `eng/build-quest-apk.ps1` を使う。ゲームは公開 SDK の js-three-v1 プロジェクトで、ゲームの manifest に記録された SDK の build-game.ps1 を使う。通常の Android 用 libengine.so は利用できない。公開 SDK 単体のコマンドには未統合。

## 入力

- `-Project` は EngineXR.register を使うプロジェクト、`-ApplicationId` はアプリ固有の ID、`-OutputDirectory` は未作成のフォルダを指定する。
- `-HostDir` は runtime.json の hostRun にある quest-host-arm64 を展開したフォルダ。SHA256SUMS ごと保存する。Actions の成果物には保管期限がある。再作成する場合、Linux の eng/quest/build-host.sh と .github/workflows/quest-host.yml を参照し、JNI エクスポート、依存先、ライセンスとロックファイルを確認した上で runtime.json を更新する。
- `-NodeRuntime` には eng/modules/android-runtime.json に一致する libnode.so と notices 一式、`-LoaderAar` には runtime.json の loader にある Khronos AAR を指定する。
- Windows、PowerShell 7.5、Node、リポジトリの .tools、GPU ロック、Meta XR Simulator が必要。JDK 21 のルートを -Jdk、Android Build Tools 36.0.0 のフォルダを -BuildTools、API 34 の android.jar を -AndroidJar に指定できる。

## 実行と判定

1. Windows でゲームをビルドし、オフライン資産を選別する。シミュレーターで Multiview と左右個別の各 72 フレームを実行し、両方のシェーダーを shaders.pkg に収集する。両モードを同じパッケージで再実行し、収録漏れ、実行時コンパイル、左右画像の一致、未解放リソースなどを検査する。exercise はサンプルの操作を想定している。別のゲームで未走査のマテリアルや場面は別途テストする。
2. APK をローカルの Android デバッグ鍵で署名する。署名、16 KiB 配置、ABI、権限、ファイルのハッシュを検証したら APK と inspection.json を同時に出力する。秘密鍵は APK に含めない。ストア提出用の署名には使用しない。
3. 実機を接続した後、対象を adb devices で確認する。adb -s SERIAL install -r GAME-debug.apk で同じ署名のデバッグ版を更新できる。起動後に adb -s SERIAL logcat -s EngineQuest EngineGame AndroidRuntime で診断する。EngineGame にランタイム、GPU、セッション状態、Multiview、360 フレームごとのタイミングが出る。タイミングは抜粋のためフレーム落ちの集計には使えない。

Windows の再生テストは ARM64 コードを実行しない。Quest 3 で起動、Vulkan 1.3 と必要な拡張の可用性、左右の表示、操作、スリープ復帰を確認する。リフレッシュレートは OpenXR ランタイムに従う。72 Hz の予算は両眼合計で 13.89 ms。実機で継続的なフレーム間隔と GPU 時間を取得するまで、72 fps の達成や描画上限は未確定。初期状態は解像度 100%、固定フォービエーションと動的解像度は無効。
