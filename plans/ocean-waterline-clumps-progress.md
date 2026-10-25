# 水際の厚い密集泡・不規則な塊の制作結果

2026-10-11。[制作契約と実写参照](../spec/ocean-waterline-clumps-v1.md)。前工程の薄膜・整列した粒に対し、洗い波の支持を修正し、不透明な閉Meshの先端と、形状へ付着する細泡Materialをゲーム側の公開C#で制作した。最終は **stage-v15／clumps-v8／既存product-live-v2**。[水際の拡大GIF](../artifacts/ocean-waterline-volume/recording-clumps-v8/clump-edge.gif)／[全景GIF](../artifacts/ocean-waterline-volume/recording-clumps-v8/preview.gif)／[原本・出所](../artifacts/ocean-waterline-volume/clumps-completion.json)。厚い連続した前縁と不規則な細部は改善したが、全体の滑らかな泡面・大きな水面隆起、自然な崩れと孔の成長は残り、参照画質全体は未達。

## 実写から変えた制作

主参照は[実際の寄せ波動画](https://www.pexels.com/video/sea-waves-crashing-the-shore-leaving-spume-4107141/)の2.60秒近傍の厚い白い先端と、8.43秒近傍の広がった孔のある泡。[通常の洗い波写真](https://www.pexels.com/photo/close-up-of-foam-on-sea-shore-19487606/)も観察した。NOAAの大量蓄積泡は白さと窪みの補助に限定し、通常の高さ基準へ転用していない。指定Xは今回403で実画面を確認できず、今回の観察根拠へ含めない。

- 旧2〜26mmのFilm帯だけでは、十分発達した洗い波の代表Film depth26.864mmが範囲外だった。同じWashのLeadingとunionし、持上げ前支持と正確な積勾配を使う。水面への追加reliefを5.5→14cmにし、同frameのvertex fieldを実raster三角形から読む。
- 先端のfresh中心をcoverage最大.995へ寄せる。後方の輸送coverage／孔と一度だけ合成し、中心全体を透明な孔へしない。
- 新しい一つの閉Meshに128個の大小・不均等なlobeを重ねる。冠をずらし、前後の塊をつなぎ、局所地表から約23cmの上端を作る。3,328頂点／18,432indices、論理Geometry payload180,224bytes。毎FrameのCPU変形・Mesh uploadを伴い、GPU生成や実流体接触ではない。
- seeded local UVを塊へ付着させ、既存Data atlasの不規則な細孔を明示LODで読む。Normal強度2.2／diffuse normal wrap.80、roughness.98、emission0。同Sun／Sky／実Geometry Shadowで白い拡散面と窪みを描く。
- 水面の細泡は回転の異なる115／47.9mmセル、位置jitter最大20%、不均等な径・C2 capへ変更。同じworld cellに同径粒を整列させる見え方を減らす。これは照明細部で、独立気泡Geometryではない。
- CPU変形Meshには正しい前成功変形Motionがまだないため、exact object identityでappearance Historyのconfidenceを0にする。静的Transform由来の誤ったHistoryを受け入れず、水面の既存頂点Motionと4Historyは維持する。

`-WaterlineClumps Auto|On|Off`で独立Meshを選択する。AutoはContinuous＋Surfaceで有効、Onの不適合構成は拒否する。Offは新Mesh／grain特化だけの比較で、水面reliefを旧版へ戻す選択ではない。

独立Material programの追加はCook上限32で拒否されたため、既存plain programを共有する。Fragmentでは有限な`Select`と明示微分TBNを使い、UV特異点には有限な直交frameを選ぶ。`Graph.When`はCompute限定でありMaterialには使わず、生成水面が未対応の暗黙tangent入力も宣言しない。24作者Pass／4History、Native32／nodes4096／resources8／Graph96の既存上限は引き上げていない。

## 最終製品と限定実行

今回Engine Buildは行わず、前工程で受理したproduct-live-v2の19製品をすべて同hashで再利用した。前工程の「Vulkan2再Build／他17再利用」という履歴を、今回のBuild件数へ付け替えない。新Sourceは前工程公開stage-v6からScene／Pipeline／Module／CoastalRecipe／FineWaveTemporalRecipe／run.ps1の6入力を変更、全24入力／16C#を凍結。旧CPU29確認や旧suiteを再実行・合算していない。

| 最終stage-v15／clumps-v8 | 実際の結果 |
| --- | --- |
| Live game Compile | 1,547.3845ms、警告0／error0。Engine全root Buildではない |
| 新Cook／compiler starts／disk hits | 2／7／29。stage別コンパイルを含むstartsとCook件数を区別する |
| producer／共有Swapchain | 1920×1080／1440×810 scaled |
| 実Present／Camera変更 | 900／899、Moving、animation clock1/60・2周期 |
| 通常画像readback／CPU画像転送 | 0／0bytes。要求Capture、CPU Mesh uploadは別経路 |
| 作者Pass／History | 24／4、4世代はすべて1 |
| 全資源・handle回収 | producer4,463生成／4,463破棄、consumer25／25、NT handle9／9、各live0、consumer終了確認 |
| GPU stage中央値／p95 | 25.022112／27.005856ms、warmup30・Capture除外の725件 |
| Draw wall中央値／p95 | 30.1582／37.4644ms |
| native allocation／producer peak | 862,468,416／862,648,640bytes。前工程中央値との差626,496bytes、ピーク差806,720bytes |
| 初回Present待ち | 60,587.3901ms。Compile時間とは別 |
| 実録画 | sequence240〜900の111枚、100ms cadence、11.1秒、frame補間0。水際cropは元画素1050×360、全景は960×540への空間縮小 |

[性能原本](../artifacts/ocean-waterline-volume/performance-clumps-v8.json)は共有publication copy／PresentをGPU spanへ含めない。Capture隣接frameは集計に残る。前工程25.103msと同程度だが別runであり速度改善や安定60FPSを主張しない。毎Frame Mesh交換による資源生成・host費用も増え、次の効率化対象になる。

## 途中候補・画質の残務

stage-v7のC#変数重複、v8のNative括弧数超過、v11のCook capacity、v12のWhen引数型、v13のFragment conditional拒否は失敗原本を保持する。成功フレームへ加算しない。暗黙TBNの生成Geometry非対応はread-only reviewで発見し、実拒否された診断と混同しない。

stage-v9／clumps-v2は細粒とopacityを改善しても平たい帯、v10／clumps-v3は滑らかな楕円のpillowsが残った。v14／clumps-v7で塊をつなぎ細孔を付着させたが石状の硬い陰影が残り、最後にNormal／diffuse応答を調整してv15へ進んだ。各測定・画面を最終製品へ付け替えない。

終了済み中間候補の未使用連続PNG399枚を整理し、代表270／300／360／600／780の存在する画面、凍結Source／製品・失敗原本・性能ログと、最終runの全Capture／GIF入力を保持した。[整理記録](../.cache/ocean-waterline-clumps-prune.json)。取得時点のCapture数と、整理後の中間画像保持数を区別する。

最終300／360等の実画面では、前縁の厚い連続した輪郭と細かな不均等な起伏、従来の孤立した滑らかな楕円の減少を確認した。600は次周期の洗い波が発達する前で、新しい密集Meshがない時刻である。後方には広い滑らかな膜状区間が残り、塊の生存期間・裂ける輪郭・大きな水孔の成長と、巻き崩れから先端への物質輸送を仕上げる必要がある。これを参考動画の泡品質達成とは記録しない。

次は先端と後方の境界を連続したfoam cohort／変形へつなぎ、孔の成長・消散を進める。その際にCPU Meshの常駐buffer／GPU変形と正しい変形Motionを検討し、毎Frame再uploadとHistory拒否の費用・時間品質を改善する。完全owned8MiB、安定60FPS、一般surface contact／gas solver／spray、SDK／NativeAOT／他Target・全rootの残務は保持する。

## 再現

既存Engine v2とCook cacheを再利用し、新しい出力名で実行する。以下は最後の成功構成と同じ条件であり、旧suiteを自動で反復する手順ではない。

```powershell
pwsh -File artifacts/ocean-waterline-volume/run-candidate.ps1 -Stage stage-v15 -Name clumps-next -View CoastSun -Frames 900 -CaptureEvery 6 -CameraMotion Moving -Profile -CookCacheDirectory .cache/ocean-shore-wash-v1
```
