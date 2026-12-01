# Forward カスケード影の GPU 費用

2026-12-01、B1。基点は `39dad36d`。作業指示は [影の pass の GPU 費用](../../../../plans/engine-shadow-gpu-cost-workorder.md)。実測、画像、候補 SDK と回帰の集計は [B1 報告](../../../shadow-cost/b1/report.md)。

Windows Vulkan Forward で、影マップ内の連続する材質・プログラム・メッシュ・面向きに opt-in GPU timestamp を追加した。通常の描画順を保ち、同じ材質と面向きが連続する場合に同じ pipeline と descriptor の再設定を省く。強制再 bind、プログラム・メッシュ順、名前付き材質のフラグメント省略を切り分けの比較に使う。 [計測仕様](../spec/gpu-profile-output-v2.md)

渓流の独立コピーで、色の選択は v2 の樹冠を基準にし、影では UV と coverage を読む代理の材質を使う。光源の投影に合わせて mip を選ぶ設定は、既存の明示的な `BuildAlphaToCoverageSurface` と mip 付きテクスチャで選べる。色と影の見た目を既定で切り替える変更は入れていない。 [SDK の作例](../eng/binary-sdk/examples/shadow-proxy-lod/README.md)
