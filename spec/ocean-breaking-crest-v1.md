# 前傾・落下する局所白波 v1

2026-10-11。Tidal Coveの `run.ps1 -SurfPacket Breaking` で、既存Curved packetへ局所の立体白波を加える。Reference Surface／Spectral clock／Material foam／通常表示を要求する。実行結果と画質判断は [制作進捗](../plans/ocean-breaking-crest-progress.md) に記録する。参考映像の品質到達や流体砕波の完成を、この仕様から認定しない。

## 公開C#から組み立てる

`Scene.cs` の `BreakingCrestRecipe` が固定curl断面Meshと小さな白波fragment Meshを作る。`RenderSceneBuilder.AddMesh/AddMaterial/AddInstance/SetTransform` を使い、既存Deferred主画面・background・Depth・Normal・Shadow・rigid Motionへ接続する。専用Backend、新しいShader言語、新Compute、Geometry binding、Historyは追加しない。CameraLodのHeightOnly契約はそのまま海面と保存泡へ使用する。

独立GPU Geometryの追加は現24作者Pass／4History／1Geometry bindingのGraph weight31を超えるため、この制作単位は固定MeshとInstance姿勢で形と運動を先に作る。GPU形状を増やす際は公開Passの共有・融合と一般の資源契約を整備し、32枠やNative32／nodes4096／resources8を引き上げない。

## 波頭と時計を共有する

`SurfPacketRecipe.CrestPath(x, phase)` はGPU側と同じ曲率、6 compact C2 lobeの偏位・driftを使う。既存 `.65m wave + .16m roller`、7.5秒周期、岸向き1m/s、泡出生・年齢・物質座標・保存cohortは維持する。白波の姿勢とGPU側 `tidalSurfPhase` へ同じ `PhaseSeconds(elapsed)` を渡し、絶対FFT clock／泡年齢を巻き戻さない。

32個の局所断面を曲線に沿って配置する。時間と横位置の小さな遅れで前傾し、落下後は高さを薄く、岸向きの幅を広くする。48個のfragmentは同じ波頭から離れ、短い落下・展開・消散を表す。単一の周期的な作者演出であり、crestの不安定性・体積保存・破断を解くsolverではない。

固定Mesh／Material／ObjectId／MotionIdentityを保ち、各FrameはWorld transformだけ更新する。非一様正scaleは公開契約のinverse-transpose Normalとrigid Motionを使う。全scaleを非ゼロに保ち、周期端は微小形状を地表下へ退避させる。見える状態のteleport、毎FrameのMesh再生成・upload、画像readbackは行わない。

白波の高さは同packetのCPU参照、mean waterとGroundによる作者anchorである。現在のGPU FFT・Film・実頂点の接触を読み戻す方式ではないため、基底波との厳密な接触や完全な波面共有は未達。局所の浮き・沈み・輪郭を実画像で判断し、必要なら一般の同frame field/Geometry接続へ進める。CPUのO(N²)診断DFTを通常Frameへ挿入しない。

## 照明と合成

白色・非金属・roughness .95・Emission0のOpaque Materialを使用する。Breaking時の既存plain Materialへ公開Uniform `tidalFoamNormalWrap` を加え、泡だけ3、他Materialは既定0とする。`normalize(geometricNormal + wrap*Up)` は逆光の白波を幅広い上向き微細面として照らす作者近似である。真の多孔質散乱や形状法線そのものではなく、Specular／Diffuse／GBuffer Normalへこの微細面法線を渡す。

既存の同Sun／Sky／geometry Shadowで照らし、Sandのwetnessや集光Materialを泡へ転用しない。局所形状の全周期AABBを静的Shadow fitに含める。水面の既存泡と同様に、局所泡はgeometry Shadowを受けるが自分自身はcasterにしない。固い薄板の自影を体積泡の遮蔽へ読み替えない。多孔質volume散乱、泡の自影、透明液滴は残る。

専用foam Material programを追加する初期候補はCookの32製品上限で拒否されたため、最終版は既存plain programを共有する。`Off/Curved` のplain Shader生成経路を保持し、Breaking時だけ法線のUniformを宣言する。公開Material契約はUniformの全項目一致を要求するため、Breakingでは通常のplain Materialにも値0を明示する。detail／Coast programへ未宣言の項目を渡さない。

backgroundの `Exclude(1)` を維持し、白波のIDはmainとbackgroundへ描く。同Depthの白波を水の吸収・屈折対象へ誤分類しない。海面のReflection Temporal、実頂点Motion、保存泡の4Historyを保持する。

## 制作判断

低いCoastSun視点で一周期を先に実描画し、前傾・落下の輪郭が従来height fieldと違うこと、着水と尾部のつながり、過大な白い柱や繰り返す部品がないことを確認する。形を受理できた候補だけ短いCamera移動と複数周期、実GPU時間・容量・通常転送0・回収を確認する。

参照品質、連続した砕波、細かい飛沫、泡の自然分裂、波面の厳密な接触、完全owned8MiB、長期60FPS、SDK／NativeAOT／他Targetは別工程として残す。
