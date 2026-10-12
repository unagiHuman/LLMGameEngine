# 球形米の投影・runtime最適化で見送った候補

2026-10-12。[全試行](../../plans/physics-rice-kernel-progress.md)。[tangent-zero.patch](tangent-zero.patch)は基準7879ceeda2b6e3931dd90592d8dc94e2b51ae57eへ独立に適用する3file patchで、専用fixtureとCLIを含む。通常コードは基準の112B接線へbyte復元した。patchは隔離した基準でgit apply --checkを通過した。

t0が持つ厳密X／Yゼロを使い、線形Dotのproduct／additionとApplyのproduct／Round0を省略する。独立BigInteger checked／RNE、旧packing・apply・部分失敗・追跡bitsの確認は通過し、全Save／29統計・公開work・各自Replay／Load・品質は一致した。追加cacheやrow拡大はない。

TieredCompilation=0固定の同process二窓ではmean16.951213→17.235459ms／28.230475→27.831241ms、Velocity4.319759→4.344134ms／7.178469→6.855468msで窓ごとに増減した。branch管理費を上回る対象時間の利益が確認できず、通常採用を見送る。割当は旧新同量、GC0。良い値を探して結果を置き換えず、原本を保持する。

固定ILのReadyToRunもmeanと予算超過が両窓で悪化して見送った。SDK標準publishで再現できるため数値コードpatchは作らず、固定IL／source・新画像hash／native header、正確なrestore・publish引数と失敗／成功ログを専用進捗へ結ぶ。CoreCLRのR2R結果をNativeAOT性能へ転用しない。
