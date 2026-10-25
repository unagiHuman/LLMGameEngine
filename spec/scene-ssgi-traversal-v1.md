# SSGI 可変step階層走査 v1

`ScreenGlobalIlluminationOptions.HierarchicalTraversal=true` と `HiZLevel=1..6`、`Steps=8`または16で有効にする。既定falseは従来graphを維持する。`Compose`はfused level1..Nを生成し、N／max(1,N-2)／max(1,N-4)を明示bindingする。`TraceHierarchical`と`ScreenSpaceHierarchicalRay.Trace`からも利用できる。

基準の走査latticeと最初の交差bracketを維持する。16→8→4の区間の両端を投影し、両端が有効な同一階層cellにあり、そのcellがanySurface=falseのときだけ区間を飛ばす。clip Wが正のfrustumは凸で、線分の投影は両端間にあり、同じcellの内部に留まる。cellの端から1pixelの余白を要求し、境界の丸め誤差付近では証明しない。占有cell・不確かな範囲は細分化し、元の走査点を検査する。depth minによる近似は使わない。hit後は残りのcoarse探索を省き、最初に保存したbracketのrefinementとcoarse hitの早い方を使う。refinement／厚み／平均／seedは従来と同じ。

有界Foldの中に入る固定最大深度のWhen木を使い、IRのloopや命令・資源上限は増やさない。nested Foldは追加しない。新schema／Backend専用SSGI列／通常のreadbackは追加しない。

rayごとの最大17点の投影を共有する。16／8候補の区間はmiddle、4候補はfineを優先し、同じcellに収まらなければcoarseを選ぶ。coarseの包含が成立しない範囲では細かいgridの候補も検査しない。各区間で実際のhierarchy fetchは最大1回。shader容量を抑えるため、3gridを全て順に試す構成にはしない。受信面のないpixelは走査を開始しない。

`ssgiTraversal`は0=固定step参照、1=可変step、2=診断統計。0/1/2以外はGPU数値検査で拒否する。2のraw RGBAは全ray平均の(空cellで飛ばした候補数、leaf訪問候補数、実階層query数、coarse hit後の省略候補数)。背景receiverは全0、他はR+G+A=Steps。leaf訪問数は無効projection等を含む候補数で、ハードウェアの実texture命令数ではない。統計には正常表示用のGIとは異なる意味があるので診断後に1へ戻してHistoryをcoldにする。

同じSDK／解像度／frame／phaseで0/1のraw GI・HDR・Depth・IDとGPU timestampを比較する。階層生成費用は両モードに含む。旧階層なし製品との差は別に記録する。opaque、half signal2History、Motion／reactive、LOD、成功後commitと既存64MiB数値／Web256MiB transactionを維持する。

SDK生成は`new-ssgi-traversal-game.ps1`、通常`build-game.ps1 -Runtime CoreCLR|NativeAOT|Wasm`。実施結果は[進捗](../plans/instant-game-ssgi-traversal-progress.md)へ記録する。
