# SSGI 占有セルの深度区間skip v1

`ScreenGlobalIlluminationOptions.OccupiedDepthSkip=true` を `HierarchicalTraversal=true`／`HiZLevel=1..6`／`Steps=8|16` と組み合わせる。既定falseは既存graphを維持する。SDK生成入口は `new-ssgi-interval-game.ps1`。共通のView深度範囲operationをIR schema33／view-depth-bounds-v1として追加する。既存schema1〜32・資源ABI・各上限を維持する。

## 判定

16／8／4候補を含む現在の区間が、有効投影・正のclip W・同じ階層cell内の1pixel余白に収まる場合に問い合わせる。前後のray device-depthがcellのmin/maxと重なる範囲は安価な候補棄却で除く。この判定だけではskipしない。

占有cellのtexel-center矩形と、最小／最大device depthを共通のView深度範囲処理へ渡す。逆VP行列・eye／forwardから同次分子・分母の係数を直接求め、UV矩形上の係数の区間演算で[0,1]全域の分母下限が正で極がなく、device depth→View depthの傾き分子下限が正であることを確認する。分子の下限÷分母の上限、分子の上限÷分母の下限から保守的なView-depth範囲を得る。world逆投影・再投影と四隅loopは使わず、除算は2回。分子と分母の相関を外すため、範囲は四隅の正確な極値より広がる場合がある。

rayのView depthはworld線分に沿うアフィン式なので、現在区間の両端で深度を覆う。奥側の証明だけは直前点の有効性と深度も含める。直前点のUVが同じcellにある必要はない。ray全体がcellの最小View depthより手前、または最大View depth＋Thicknessより奥にあるときだけskipする。比較には少なくとも0.001、または比較深度絶対値の最大×0.0001の余白を加える。最大depth=1を含むcellでは奥側の証明を行わない。投影・単調性・有限値の条件を満たさなければ従来の細かい候補へ降りる。

奥側の比較深度に直前点を含めることで、奥側skipが「直前は手前、現在は奥」という最初の交差bracketを捨てない。格子位置、最初のbracket、refinement、Thickness、seedとGI平均は元のまま。手前側もcoarse hit／bracketを生成しないことを証明してから飛ばす。

## APIと診断

`RenderViewShader.DepthBounds`／`RenderViewInputs.DepthBounds` と共通CPU評価が、同次係数からの範囲計算を公開する。`ScreenSpaceRayDepthInterval.CanSkip` は同一cellが確認された区間に上記のView-depth証明を構成する。`ScreenSpaceHierarchicalRay.Trace` の追加optionと `IntervalStatistics` がSSGIへ接続する。

新presetの `ssgiDepthSkip=0|1` は占有区間skipの比較切替。`ssgiTraversal=0` は全階層queryを無効にした固定格子の共通fine kernel、1は階層表示、2は全skip／leaf／query／earlyの既存統計、3は占有skip／空cell skip／query／earlyの診断信号。2・3の値は各pixelのray平均であり、実ハードウェアtexture命令数ではない。診断後は通常表示へ戻し、履歴をcoldにする。

占有skip数・階層query数・全skip数はfloat整数域内の別桁へ格納し、誤差なく復号する。新optionでは既存の有限literal証明を再利用する。固定参照／空cell／占有区間のfine kernelを共通化し、1MiB shader上限内へ収める。広範な検査関数化は採用せず、runtime値・演算・sampleの検査を維持する。

## 確認

同じSDK／frame／phase0／reuse0／解像度で、固定step、空cellのみ、占有区間skipのGI／HDR／Depth／IDを比較する。GPU時間の制御比較は `ssgiTraversal=1` のまま `ssgiDepthSkip=0→1`。階層作成費用、関数化等の生成方針は両側に含める。既存の64MiB数値buffer／Web256MiB transaction予算、Motion／局所reactive・LOD・成功後commitを維持する。

実施結果は[進捗](../plans/instant-game-ssgi-interval-progress.md)へ記録する。今回のWindows計測では短縮、Chrome Intelでは増加したため、一般APIは既定無効の明示optionを維持する。Webでの費用改善は継続する。占有セルを含めた全域での可変距離march、画面外補完・変形、全device／全frame60FPSをこの契約だけで認証しない。
