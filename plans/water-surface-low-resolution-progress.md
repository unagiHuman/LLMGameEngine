# 水面 pass の低解像度化（2026-11-01）

実場面の colour Half は作者放射・光路・fallback・donor confidence を Color stage に限定する既存ガードで拒否された。数値 Compute でも同じ有限性・範囲のガードを通して使用できるように修正。泡単独と泡・散乱・透過・光路・fallback・donorの組合せについて実GPUで正常候補を表示し、各不正値の拒否・旧候補保持、全回収を確認。既定 Full の小水面画像は修正前と byte 一致。海の候補側の同種 stage 判定と既存texture再利用を合わせ、作者式のCPU構築は既存予算内で成功した。海の追加実GPU検証・SDK統合は別途記録する。

`WaterSurfaceAuthoring` の signal、colour、reflection を独立に Full／Half 指定可能にした。既定は従来の Full。Half は render 相対 1/2 の buffer と depth／surface identity／normal による再構成を使い、通常の予算・Inspect に含める。reflection Half は共有 shading の専用 factory による明示宣言を必要とし、非対応は診断して旧候補を保持する。解像度変更は構造変更。契約と公開C#例は [spec](../spec/water-surface-low-resolution-v1.md)。

Windows CoreCLR の対象 Build は警告0・エラー0。旧 engine との水面・FFT 代表6 PNG と Cook package 21件は byte 一致。小水面の reflection、colour＋reflection、3 pass の Half は実GPUで実行し、Full比で変化した表示画素は順に63、3935、3963／24576。Full 水面マスク外の HDR 画素は各0差。Half 資源の Inspect、全3段 Half の保存から compiler 不要の再読込と同画素、全 owner 回収を確認。原寸比較は共通 root `artifacts/water-surface-lowres/` に保存した。

CoreCLR の第1段階A・B（88条件）、C（29条件、CPU）、D（API 83・Live 12）、第2段階a（46）・b（58）、Inspect予算、および水面作者のDeviceBudget確認は成功。実際の tidal-cove では reflection Half を構築し10 frame 動作、Inspect に再構成 pass を確認した。統合・公開と海の画質／速度比較は別途報告する。Half signal では標本に入らない細い泡を復元できず、最終的な組合せ選択は原寸と移動カメラでの確認が必要。全 Target・長期60 FPS・写実品質は未受理。

2026-11-01：colour Half の四点再構成は、有限で範囲内のα入力でも重みの正規化の丸めで1を超え、後段PSFレンズが非有限として拒否する場合があった。入力αを検査した上で凸結合の丸めだけを範囲内に戻す。小水面の4構成でframe 0の有限性・α範囲・レンズ・資源回収を実GPU確認し、海のBreaker 170 frameも完走。既定Fullと反射だけHalfは各Breaker 170／170 frame byte一致。画質・速度の評価は別途継続。
