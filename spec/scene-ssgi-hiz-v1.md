# SSGI Hi-Z v1

`ScreenGlobalIlluminationOptions.HiZLevel` は既定0。0は従来のgraph、1〜6はRender level 1〜NのRGBA32f数値bufferを生成する。full seedと最初の縮小を融合し、全解像度の中間bufferを確保しない。結果はlevel0を作ってから縮小する方式と一致する。各recordはmin/max device depth、any/all surface。ceil除算とpower-of-two groupingでNPOT端を複製する。Depthは現在opaqueと同一View・同一frameであること。

`Trace(..., options, ShaderScreenDepthLevel)` は明示したRender-relative levelと設定の一致を検査する。`Compose` は宣言を自動生成する。旧overloadからHi-Z設定だけを渡してresourceを省略した場合は拒否する。新schemaやBackend専用描画列は追加しない。

`ssgiHiZ` scalar uniformは1で有効、0で同じreference marchへの比較切替。通常は1。有限0/1を渡す。それ以外はGPU数値検査で拒否する。ray位置・step数・refinement位置・hit厚み・全ray平均・seed列は変えない。conditional hierarchy fetchはreceiverとprojectionが有効な場合だけ行う。cellに面がない、またはinverse projectionのdepth monotonicityが成立しray ViewDepthがmin depthのViewDepthより十分手前ならfine Depthを読まない。前方判定にはmax(1e-4,abs(rayDepth)*1e-5)を保守的余白として加える。証明不能ならfine Depthへ戻る。device depthにworld thicknessを加えない。

これは選択levelによる保守的な深度読取culling。可変stepのcell境界移動や全階層のtraversalではない。非単調投影・混在cell・精度境界で積極的なskipをしない。refinementは候補位置を維持し、可能なhitには必ず実Depthを読む。公開`TraceRay`のHi-Z overloadも同じ経路を使い、従来のHi-Zなしoverloadのgraphは保つ。

Hi-Z資源・passはGI Enabled時だけ付く。half GI2History・Motion/reactive・opaque Depth/IDと成功後commitの契約を保つ。通常描画でreadbackやCPU経由の階層生成を行わない。容量は全levelと二世代Reloadを既存予算へ加算する。

SDK入口は`new-ssgi-hiz-game.ps1`。CoreCLR／NativeAOT／Wasmは通常の`build-game.ps1`を使う。実施結果・固定SDKと再現手順は[進捗](../plans/instant-game-ssgi-hiz-progress.md)へ記録する。
