# 同frame海面に接続する連続波頭

2026-10-11。直前の[分節白波試作](ocean-breaking-crest-progress.md)では、32断面の硬い帯と48の丸い小片を画質受理しなかった。今回は[公開C#制作仕様](../spec/ocean-continuous-crest-v1.md)に従い、一つの一般parametric海面へ置換する。Engine／Liveは受理済み19製品を再利用し、対象ゲームの16C#・7manifest・wrapperを新stageへ凍結する。

一つの97×193 parametric GPU海面へ、同frameのFFT／event／Runup／Film／保存泡の尾部reliefと、同packet phaseの水平foldを接続した。32の固定curl断面と48小片はContinuousで生成せず、毎frameの80姿勢更新も外した。前成功三頂点による一般Geometry Motionは既存sea Historyの置換で、24作者Pass／4Historyを維持する。細波とは独立に、尾部reliefのGeometry clockを保持する。

初回stage-v6は実900共有Present・2周期、通常画像転送0・全回収まで通ったが、青い壁状の波頭を画質受理しなかった。固定3.6秒の`layers-v7b`実診断では波の前面がR泡／Gsurfaceの黄色として残り、coverage欠落仮説を採用しなかった。既存の実ProfileとSourceの読み取りでは水Color→Air→Motion→Temporalの順とTransient寿命が整合し、上書き事故の根拠も見つからない。低いSunを背にした面で`normalize(N+.75Y)`の直接光がゼロになる泡照明を切り分け、Continuousだけ旧opaque capと同じ3Yのmicro-surface応答へ揃えた。Emission・露出・実Normal・Fresnelは変えていない。stage-v8の実画像では白い泡面へ変化した。

Source見直しで、fold前restに加えた細波Gをfold後worldで差し引く不整合を発見した。最終stage-v9は`GeometryDetail Virtual`を明示し、細波GのGeometry加算／後段減算をともに外した。同actual world点のPをNormal／集光の仮想細波として読み、BRDFの消失分散を維持する。AutoはContinuousだけVirtualを選び、明示Gridはwrapper／直接C#入口で拒否する。折り返すsurface basisへ細波を輸送するAPIを整えるまで、Geometry細部の対応済みとは記載しない。旧Off／Curved／BreakingとCameraLodのGrid経路は維持する。

限定CPU7群は[原本](../artifacts/ocean-continuous-crest/cpu-probe/full-v1.json)へ保存。18721頂点／36864三角のrest map逆変換最大誤差8.43e-8、Fold位置誤差2.67e-7m・接線7.18e-7、有限差分180点の最大誤差9.36e-5を確認した。負の水平Jを許容するfoldで、代表fixtureのcross²最小.009678、追加変位は.06m／.62m包絡内。実公開Buildの小factoryは495nodes／4Native／0resources。CPU fixtureは全FFT／Coast／時刻の非退化、GPU／Motion／画質の認証へ拡張せず、先行署名2群を7群へ加算しない。成功済み旧suiteとfull CPUは再実行していない。

最終stage-v9／coastsun-v9は実1080p producer・共有480Present／Camera479変更、4History世代1、通常image readback／CPU画像転送0、producer／consumer／共有handleの正常回収を確認した。480Tickは8秒の作者clockで7.5秒のpacket周期を越える。最終C# Compile2.127秒・警告0／error0、24作者Pass／4Historyを維持する。新Cook5／実compiler起動5／検証済みdisk cache hit26。seedの36entry／320fileは輸入した在庫数で、実hitや全ShaderのIR確認へ加算しない。今回書き出した5IRは最大2055nodes／32Native／7resourcesで、再利用した全Shaderの新規IR認証とは区別する。

[GPU計測原本](../artifacts/ocean-continuous-crest/performance-v9.json)はwarm30とCapture frameを除外した375件。GPU native producer stage中央値19.874176ms／p95 20.508576ms、host Draw中央値31.7902ms／p95 50.709ms。Capture近傍は含み、GPU範囲は共有publication copy／Presentを含まない。安定60FPSや高速化比較の証明ではない。native peak861,410,720bytesでBreaking-v7より1,659,536bytes増。sea streamは301,088→599,072bytes、前成功頂点Historyも大きくなる。80姿勢更新を外したことをVRAM削減へ読み替えない。初回Present204.371秒はCompile2.127秒とは別に、候補準備／Cook／初期化の待ちを含む。

最終[実録画](../artifacts/ocean-continuous-crest/recording-v9/preview.gif)は80枚の実PNGから10fps／8秒へ構成し、補間生成は行わない。凍結[入力・製品台帳](../artifacts/ocean-continuous-crest/stage-v9/freeze.json)は24game入力／16C#・baselineから8入力変更・受理済みEngine／Live19製品再利用。限定CPU7群は[最終helper同一性](../artifacts/ocean-continuous-crest/cpu-probe/lineage-v9.json)で継承し、再実行していない。[完了記録](../artifacts/ocean-continuous-crest/completion.json)へ表示・計測・CPUの証拠範囲を個別に残す。

stage-v1／v2のFloat2 API誤使用、v4のWorldPosition semantic、v5のUV symbol重複、layers-v7のRegex timeout原本は保持する。失敗Liveはいずれも0frameで、記録されたowner回収を確認した。layers-v7bは同Sourceで必要な失敗診断だけを再試行した。900frameのv6は青い面の未受理候補、480frameのv8は細波Gの残余不整合を持つ候補であり、最終480の件数や品質受理へ合算しない。

再現はrepo rootから `& artifacts/ocean-continuous-crest/run-candidate.ps1 -Stage stage-v9 -Name <未使用名> -Frames 480 -CaptureEvery 6 -CameraMotion Moving -Profile`。凍結source／受理済みproduct／専用cacheを使用し、Continuous＋CoastalParametric＋Virtual、CoastSun／Reference／Spectral／Material／SunSkyの条件は[run原本](../artifacts/ocean-continuous-crest/coastsun-v9/run-conditions.json)に記録する。

最終画像では硬い分節の殻が一続きの波頭へ置き換わったが、まだ薄い板状の面と縦筋が残り、参考動画の画質は未受理。次は実面の厚みと内側への巻き込み、輪郭の不規則な破断、着水／砂浜へ広がる泡を同packetから仕上げる。その後surface basis／metricに沿うGeometry細波を戻す。内部空洞／水面裏側の光学、一般Camera追従LOD、SDK／Native／他Target、完全owned8MiB、初回候補待ちと長期60FPSは継続する。
