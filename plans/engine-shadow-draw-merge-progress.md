# Forward 影の draw 結合と頂点配置

Windows Vulkan Forward GPU1 の互換マップと場面光の影に、段別の Vulkan pipeline statistics を追加。GPU 時間は別走行で取得する。CPU で投影・層の選別後のインスタンス行を材質・program・メッシュ・面向きごとに詰め、Coverage 系では結合を既定にした。元の範囲は明示選択できる。名前付き材質の連続 bind は、実際の pipeline と descriptor set が一致する場合に共有する。 [性能ガイド](../eng/binary-sdk/docs/render-performance.md)

視点 1 の試作では、1×1 viewport で近段に約 5.9 ms が残った。静的メッシュの頂点・index を影用のデバイスローカル領域に置く明示選択で、結合と併用した近段は約 1.1 ms。材質の色・変形、影の解像度、層、保存形式はこの選択の対象外。計測条件、マップ照合、製品と回帰の証拠は共通 root の `artifacts/shadow-merge/m1/report.md` を参照。
