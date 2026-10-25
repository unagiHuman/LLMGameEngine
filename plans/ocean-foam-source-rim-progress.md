# fresh・輸送coverage・Filmと孔縁の形状接続

2026-10-11。[前工程](ocean-foam-edge-quality-progress.md)で残った広い白い膜を切り分け、Tidal Coveのゲーム側C#を修正した。[制作契約](../spec/ocean-foam-source-rim-v1.md)／[実記録](../artifacts/ocean-foam-source-rim/completion.json)。

## 切り分けと見た目

`-ShoreLayerDiagnostic Fresh|Transported|Edge`を追加した。通常と同じSignal制作callbackのpost-gate／pre-union成分をR、現在のraw Film coverageをG、選んだ二成分のmaxをBへ出す。旧Layersと通常Noneを保持する。PNGはgrade後の実画面で、非線形unionの各成分を加算光量や寄与割合へ読み替えない。

同clock6秒の個別画面では、freshの白さは主に波頭、輸送泡は後方の広い白面、Filmは泡の孔を含む広い水面へ出ていた。修正後Edge表示では、手前の水際に広いdense帯が残ることも確認した。これはfresh水際中心を `.94+.06*pore` で満たす既存方針による寄与で、今回の輸送孔の接続だけでは消えない。保持coverageだけで地表へ約18mmのwet residueを支える処理があり、泡の孔を開いてもholdが残っていた。水深15mmでFilm coverageが十分になるため、薄い残留高さでも広い面が残る。

Geometryで使うbody maskとraised rimのunionを、liveとfresh後方支持 `(1-Wash.Leading)^2`へ掛けたcoarse支持Sを作る。地表holdを `core/(core+.01)*S`へ更新し、空の孔で追加holdを0にする。実行中のrunupや元のFilmを一律に消す処理ではない。

同じSを現在の既存Float4頂点field.wへ載せ、画面の同surface-UV／三角形で読み、輸送泡のview-filtered細部をその内側へ限定する。補間後に別leading gateを重ねない。freshの波頭と水際dense中心、輸送状態そのものは保持する。body1.25cm／rim5.5cmと前工程の閉Meshも維持する。

Fold前Washのgradientはrest基底、cohortはFold後world-XZだった。これらを混ぜて現在接線へdotしていた処理を、world項のdotとrest項のaxis偏微分へ分けた。negative／vertical Jに逆変換を使わない。Film holdとreliefの積微分も同じ基底へ接続した。

[同時刻の通常画面](../artifacts/ocean-foam-source-rim/recording/comparison-360.png)では、後方の孔に残る水膜と泡の表示が支持から外れる箇所が弱まった。大きな白い面と波面隆起は残っており、参考動画の泡品質へ届いていない。中央約21cm格子のcoarse境界とfine coverageの接続であり、2cmの全孔を独立した閉Geometryへしたものではない。

## 凍結製品と確認

Engine Build0。受理済み[部分水没build-v5](../artifacts/ocean-foam-submersion/build-v5/receipt.json)の25runtimeファイルをhash照合して再利用した。最終stage-v3はLive16C#、union17C#／2manifestを凍結し、変更入力はPipeline／CoastalRecipe／Module／Sceneの4つ。Sceneの変更は診断時のCPU Motion correspondence停止で、閉泡の形状は変えていない。通常Noneの前成功形状Motionは保持する。wrapperにもmode検査・条件metadataを追加した。

独立double式の[微分fixture](../artifacts/ocean-foam-source-rim/derivative-check.json)は36case／550確認passed。正・負・0の水平J、空mask／leading1／live0とliftの負・3mm遷移・正を中央差分へ照合し、最大誤差8.4103e-11。旧基底混合式の最大誤差.407456を原本へ残した。この550は実C# ShaderやGPUのassert件数ではない。閉Meshを変えていないため、前工程の成功済み70Mesh確認／旧GPU suiteは再実行しなかった。

最終moving-final-v3はWindows CoreCLR／Vulkan Deferred／GPU1、Continuous／Reference／CoastSun／SurfaceMatched／Raster。Live Compile1.842秒・警告0error0、Cook0／compiler starts0／cache hits35、renderer準備61.942秒・初回Present71.460秒。1920×1080 producer／共有1440×810 scaledで600Present、Camera599変更、24作者Pass／4History世代1、通常readback／CPU画像転送0・全回収を確認した。

新Cook原本は同じstage-v3／SourceSha256の先行moving-v3にあるGeometry3971nodes／32Native／5resources、Signal1729／29／8の2本。Geometryは前3922から49nodes増。先行runは記録IOで失敗しており、成功runの原本として付け替えない。最終runは同Source・同runtime・同条件のcache再利用で、原本の出所と使用条件をcompletionへ記録する。

[診断記録](../artifacts/ocean-foam-source-rim/diagnostic-report.json)は、修正前Fresh／Transportedと修正後Fresh／Transported／Edgeの5候補を区別する。各360Present／Camera359、実19Pass／1History、通常画像転送0・全回収。Air／Temporal／LensとCPU correspondenceを診断候補だけで省く。診断PassとHistoryを通常24／4へ加算せず、診断は通常の時間品質の認証でもない。

初回before-fresh-v1は診断候補にCPU correspondence attachmentがなく、`CPU_DEFORMATION_MOTION_LAYOUT_REQUIRED`で拒否された。Scene側で診断時だけ停止し、baseline-v2で描画確認した。stage-v2のFloat2 Component使用はCS1503で拒否され、既存Dot2とaxis basisへ修正してstage-v3を凍結した。これら失敗原本を成功へ加算しない。

先行moving-v3は517Frameまで描画したが、実行中のGet-ContentによるWindowsファイル共有とreport置換が競合してSaveのUnauthorizedAccessExceptionで失敗した。pending原本はfailed、producerの資源・共有handle0とconsumer終了を記録するがconsumer teardown欠落を全回収証明へ読み替えない。ログを終了後に読む形で同Sourceをmoving-final-v3へ再実行し、正常終了と全回収を確認した。renderer変更による修復と扱わない。

## 容量・性能と再開点

新Pass／Buffer／History／texture／Native宣言0。既存169×193の水格子、閉Mesh20,260頂点／119,664indices・1,126,976論理bytesを維持する。4096nodes／32Native／8resources、Deferred256MiB、Cook32製品／64MiB、owned8MiB等の上限を上げていない。tracked allocation884,955,856bytesは前工程と同量。

[短期Profile](../artifacts/ocean-foam-source-rim/performance.json)はwarmup30／Capture等を除く522件。GPU stage中央値25.150128ms／p95 28.256ms、Draw wall30.9478ms／p95 34.9011ms。共有copy／Presentを含まず、Capture近傍費用は残る。前工程25.445msとは別runであり、厳密な高速化比較ではない。安定60FPSは未達。

[実泡GIF](../artifacts/ocean-foam-source-rim/recording/foam-source-rim.gif)／[全景GIF](../artifacts/ocean-foam-source-rim/recording/preview.gif)は実GPU Captureだけから作り、時間補間は0。cadenceを実壁時計FPSへ読み替えない。Source／runtime／条件／原本hashはcompletionへ保存する。

次の画質は、残る水際Edgeのdense帯とfresh／輸送の白面を実比較で調整し、現在のfresh形状に付いた開口支持、coarse孔縁と細い筋の解像度・陰影・時間変化を仕上げること。全fine孔の独立Geometry、CPU生成／hash／upload、安定60、隠れたfirst-hit／Camera水没・裏側、参照品質、完全owned8MiB、全root／SDK／NativeAOT／他Targetは別の残務として保持する。
