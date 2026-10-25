# SSGI View深度区間の事前計算 v1

`ScreenGlobalIlluminationOptions.PrecomputeDepthIntervals=true` は `OccupiedDepthSkip=true` を要求し、既存RGBA32 Hi-Zの4成分をdevice min/max・View min/maxとして使う。追加buffer・追加passは不要。背景は `(1,1,0,0)`、coverageはdevice min/maxから求める。View再構築に失敗した占有pixelは `[0,float.MaxValue]` を保持し、区間判定を省略できないようにする。

各full-resolution pixelを現在Cameraで一度だけView depthへ再構築してから、6段のmin/maxを生成する。NPOT端は従来どおりclampした子を重複させる。背景をView最小値の集約から除外し、背景混在cellでも有効surfaceの範囲を保持する。Camera・Scene更新後の同frameで生成し、履歴や前frameの階層を流用しない。

`ShaderScreenDepthLevel.HasViewDepthBounds` でrecord layoutを明示する。通常device hierarchyとの混在や誤ったSSGI／SSR経路へのbindingを拒否する。旧APIの既定値・device-only階層・旧presetは維持する。

新preset `new-ssgi-interval-web-game.ps1` の `ssgiDepthSkip` は0=空cellのみ、1=従来のqueryごとの同次区間変換、2=事前計算したView区間比較。通常は2。`ssgiTraversal=0` は全階層queryを無効にした固定格子参照。両端・直前点のView depth、Thickness、少なくとも0.001／100ppmの余白で証明する。巨大値は演算を行う前に細かい格子へfallbackする。ray格子・最初の交差bracket・refinement・seed・GI平均は維持する。

終了条件は、source-free SDKから3個の空cache／空EM_CACHEを使うCoreCLR・NativeAOT・WASMの生成／Build、近景・遠景・回転・NPOTで固定格子／空cell／query変換／事前計算のGI・HDR・Depth・ID比較、CPU min/max参照、Windows表示と実Chrome・trusted mouse／keyboard・資源回収。GPU比較は同じframe・phase0・reuse0・解像度でmode1→2、4warmup＋12sampleを用い、min/max生成費用を両側に含める。旧製品との別run比較は制御比較と分ける。64MiB数値／Web256MiB transaction／1MiB shader上限を維持する。

GPU stage sumとCPU wall、compositorを区別し、全frame60FPSや他deviceの高速化をこの確認から認証しない。実行結果は[進捗](../plans/instant-game-ssgi-interval-web-progress.md)に記録する。
