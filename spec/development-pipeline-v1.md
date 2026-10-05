# 開発ConsoleのPipeline保存・復元 v1

2026-10-04追加: ColorPlanのDPV2は[公開History/所有Plan契約](render-history-and-portable-plan-v1.md)と[Console History契約](development-history-v1.md)に従う。History宣言を保存し、別Runnerはcoldで再蓄積する。本資料のDPV1契約と先行未対応範囲は、当時の受入として区別する。

2026-10-03。実装前の範囲・受入。上位設計は[LLM描画環境](llm-rendering-development-architecture.md) §9/§15/§17、週計画W75〜76の診断・再起動・Snapshotを参照。

任意のVisual asset `render-pipeline/render-pipeline`、encoding 1に、RenderPipelineSettings・検証済みMaterialの4製品・任意のPost・UI/固定effect SPIR-Vを所有して保存する。既存8assetのschema 1 Snapshotは変更しない。新assetはVisualHash・RenderEpoch・asset journalへ入る。原Cookフォルダ、GPU handle、process固有pathを保存データの依存としない。Cook成果物は開発者のコードであり、敵対的GPUコードのsandboxではない。

初期Console範囲は内部描画==出力、各辺16〜256。同じ描画からfinal Color・native Depth/ObjectId/Shadowを取得し、拡大したColorと別extentのIDを混ぜない。Neural・異なるrender/output extent・temporal historyは今回の保存契約に含めない。Renderer単独APIの既存extent範囲は変更しない。

portable payloadはDPV1、最大512KiB。固定名の製品closureのみを持ち、全長・個別長・順序・重複・EOF・schema/hash/生成source/Reflection/entryを確認する。一般assetの1MiB、全Snapshot/request/replyの4MiBを緩めない。候補の完全Frameを組み、返信の予算を確認した後にRendererを交換する。旧Shaderのfragment単独交換はPipeline中に拒否する。

新PipelineのShadowは同描画の完全f32をhash名の証拠ファイルへ保存し、Frame観測へhash・extent・bytes・参照を含める。Snapshot自体はこの診断ファイルへ依存せず、別Runnerで再描画・再取得する。設定・Material/Post/payloadの識別子もFrame観測へ出す。旧固定描画のShadow転送形式は変更しない。

通常Data/advance/methodの予算計測には、process内CaptureContextへ実際のCapabilities・Transactions・CodeUpdate・Timingを渡す。これらはSnapshot/JSON wireへ新しいContext項目として保存しない。実Frameと両返信形を計測し、固定envelopeの余裕64KiBを保持する。Data等の予算拒否はState/frame確定前に旧ペアへ戻す。既にlive methodを更新した場合は、従来どおり不可逆更新後のエラーをrollback成功として返さない。

Material/Post/設定交換とPipeline中のmesh/texture交換は、新Rendererの完全Capture成功後に採用し、以前のRendererを完了fence後にDisposeする。失敗、古いRenderEpoch、不正・過大payloadでは旧State・Color・processを保持する。float描画結果をSimulationへ戻さない。

主要確認はWindows Sample CoreCLR/NativeAOTとSDK v2 CoreCLR。旧Snapshotの正規hash、新Pipeline候補、設定更新、Texture v2 linear、Preview→Pause/full、選択/Source、別process完全復元、続きのState/Color同値、失敗保持、Renderer回収を確認する。比較の既存float誤差 .003 / 8bit channel差2は緩めない。今回の復元は同Build別processであり、別PC/全Target/CI/正式保存点の受入を意味しない。性能の再認証や全旧回帰はこの変更の条件に加えない。

追加の失敗境界は、実GPUでNaNを出すCook済みPost候補の拒否・旧ペア保持と資源回収、CPU protocol試験で有効な256件のUnicode Data結果をCapture予算へ渡すこと・予算拒否後の同Server継続を対象にする。CPU試験のmock pixelsをGPU検証とは扱わない。
