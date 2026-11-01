# 水面 pass の低解像度化（2026-11-01）

`WaterSurfaceAuthoring` の signal、colour、reflection を独立に Full／Half 指定可能にした。既定は従来の Full。Half は render 相対 1/2 の buffer と depth／surface identity／normal による再構成を使い、通常の予算・Inspect に含める。reflection Half は共有 shading の専用 factory による明示宣言を必要とし、非対応は診断して旧候補を保持する。解像度変更は構造変更。契約と公開C#例は [spec](../spec/water-surface-low-resolution-v1.md)。

Windows CoreCLR の対象 Build は警告0・エラー0。旧 engine との水面・FFT 代表6 PNG と Cook package 21件は byte 一致。小水面の reflection、colour＋reflection、3 pass の Half は実GPUで実行し、Full比で変化した表示画素は順に63、3935、3963／24576。Full 水面マスク外の HDR 画素は各0差。Half 資源の Inspect、全3段 Half の保存から compiler 不要の再読込と同画素、全 owner 回収を確認。原寸比較は共通 root `artifacts/water-surface-lowres/` に保存した。

CoreCLR の第1段階A・B（88条件）、C（29条件、CPU）、D（API 83・Live 12）、第2段階a（46）・b（58）、Inspect予算、および水面作者のDeviceBudget確認は成功。実際の tidal-cove では reflection Half を構築し10 frame 動作、Inspect に再構成 pass を確認した。統合・公開と海の画質／速度比較は別途報告する。Half signal では標本に入らない細い泡を復元できず、最終的な組合せ選択は原寸と移動カメラでの確認が必要。全 Target・長期60 FPS・写実品質は未受理。
