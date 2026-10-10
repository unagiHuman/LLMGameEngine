# 着弾・爆発Sampleの制作結果

2026-10-10。ユーザーの「着弾、爆発サンプルを作って」に対応し、独立した二つの有限Sampleを公開C#で制作した。[契約](../spec/vfx-hit-samples-v1.md)／[着弾の制作ガイド・実録画](../assets/showcase/vfx-impact-lab/README.md)／[爆発の制作ガイド・実録画](../assets/showcase/vfx-explosion-lab/README.md)。

着弾は金属板への短い飛来tracer、白い瞬間閃光、32個ずつの暖色／青白い方向付き火花、48segmentの拡張ring、同期Point LightとBloom。0.65／3.00秒の二回の作者eventをGPUの固定512頂点へ再生成し、3.85秒までに消す。火花は解析速度・重力と水平面8cmの作者kill。一般Scene collisionやdamageではない。

爆発は0.65秒の点火、四つの非対称lobeを持つ16stepの体積発光・吸収、24火の粉、遅れて上昇する煙、公開CPU Lineの地表衝撃ring、同期Point LightとBloom。火球は1.85秒、火の粉は2.30秒、煙は3.95秒までに消す。煙64／火の粉32を共有128slotへsortし、余り32は未使用。2枚のoriginal procedural atlasは67,840bytes。固定ellipsoid内の作者fieldと有限curl変位であり、燃焼・流体・爆風や物理破壊は含まない。

| 最終限定結果 | 着弾 | 爆発 |
| --- | --- | --- |
| 作者Pass／Compute／Buffer／History | 8／6／8／0 | 20／15／20／4 |
| 対象focused確認（CPU／API／Cookを含む） | 14 | 14 |
| 描画後owned SaveCurrent | 234,815bytes | 479,604bytes |
| 最終実録画run | impact-video-v1 | explosion-video-v2 |
| 同SourceのNoCapture Profile | impact-profile-v1 | explosion-profile-v2 |
| 各runの共有Present／Camera変更 | 360／359 | 360／359 |
| 通常画像readback／CPU画像転送 | 0／0 | 0／0 |
| Native stage span・warm330中央値／p95 | 1.770688／2.561536ms | 5.034688／7.352736ms |

受理済み`artifacts/line-renderer/products/live-v2`のCore／Rendering／Vulkan／Live hostを全て再利用し、エンジンAPI・Backend・32byte頂点ABI・保存schemaを変更していない。独立Probeの最終Buildは警告0／error0。着弾頂点Native20／nodes42、爆発積分Native26／nodes104。既存24Pass／4History・Native32／nodes4096／resources8・owned512KiBの上限を維持する。爆発の1080p体積recordには既存Extended／StorageBudget128MiBを明示する。

着弾のfocused-v2と最終爆発focused-v4を採用する。各14確認に加えて、受理済み・cold・拒否候補ownerの資源回収を照合した。有限clock／寿命、実GPUのfinite・Bounds・unit Normal、独立ballistic中心、活動中の実面積と時間外の消失、粒子partitionのalive数、体積Amount0のbit exact identity、同clock再現、素材とMaterial defaultsの所有、bindingなしcoldを確認した。爆発のcold画像は双方へ同clock／Cameraを16回与え、透明Historyをsettleしてbit一致を照合する。GPU checkpointやScene Meshの自動保存ではなく、同じcaller Sceneが必要。不正Geometry／不正Volume Steps候補を拒否して旧revision／save／numericsを保持する。

初回の爆発は均一な黄色い塊と規則的な煙を受理せず、煙をvalue noise／FBMへ変更した。体積の斜め筋は3D value noiseへ置換したが、四隅hashを別式で展開した候補には硬いセル境界が残った。最終では八隅を同じoutlined scalar hashで評価し、硬いセル境界の解消を実画像で確認した。火球の細部を柔らかくし、初期の白い点火から橙色への移行を保つ。衝撃ringのgainは静的Materialに対するUV.xで更新し、煙のappearance Historyの毎frame resetを避けた。最終爆発の4Historyは世代1を維持する。

focused-v1の失敗原本は保持する。負clockがController.Seekへ渡るとclampされる点を検出し、SampleのInputへ有限0〜86,400秒の検査を加えた。先行成功・失敗件数や旧VFX／海のsuiteを最終件数へ加算しない。先行録画、Source、各runのDLL・C# hashと資源回収は[原本](../artifacts/vfx-hit-samples/performance-summary.json)／[completion](../artifacts/vfx-hit-samples/completion.json)へ記録する。

最終四runの全Engine／Live DLLは同一で、各SampleのゲームC#は録画と計測の前後・run間で一致する。着弾はNative17stage、爆発は35stageの各warm330件。共有publication copy／consumer Presentを含まず、活動中と終了後のclockを含む短いrunである。値を二つの効果の同時合成費用や安定60FPSへ読み替えない。通常の画像転送0と検証用Capture／Tensor検査を分ける。爆発のCPU ring Mesh uploadは存在する。native peakは着弾302,953,552bytes／爆発760,929,152bytesで、owned保存bytesとは別のRuntime確保量。

各実GPU Capture120枚を960×540へ縮小した6秒GIFをSampleへ保存し、`vfx.impact-sparks`／`vfx.explosion-fireball-smoke`として[AI素材索引](../assets/showcase/ai-samples.json)へ登録した。生成画像・補間frameを使わず、表示cadenceは実機FPSを表さない。

細かな炎の破断、自然な煙の分裂と立体照明、全視点・時間方向の品質には改善余地がある。煙resolve後に火球を合成するjoint opticsは近似。体積Temporal／self shadow／局所影、一般Scene collision・反発・damage、ゲームの命中normalへの自動接続、rigidbody破片・物理破壊、GPU2／SDK同梱／NativeAOT／他Target・全root Buildは今回の認証範囲外。
