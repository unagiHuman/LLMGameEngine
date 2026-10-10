# 波頭透過光・水散乱・白波形状の制作進捗

2026-10-10、10.87。ユーザー依頼「波頭の透過光、水の散乱色、白波の立体感」と「波打ち際と海と空と太陽が映るカメラ」に対応する。[公開C#契約](../spec/ocean-water-lighting-v1.md)／[前工程10.86](ocean-crest-lighting-progress.md)。

## 実装

- 公開ScatteringRadiance／TransmissionRadianceを既存光学合成へ接続。作者が標準C#でSun／Sky／Shadowと明示した波頭厚さを組み立てる。
- Reference Spectralの泡出生supportから最大8cmの白波Geometryを加え、同じ勾配・rate・保持頂点／Motion・集光へ反映。
- CoastSun Cameraと青空CoastalDayを追加。海岸・海・空・太陽を同じ構図で確認する。
- 受理済み10.86の231 Vulkan Sourceから既存3helperだけを変更し、他の17製品は再利用する。新game入力は既存23入力＋CoastSun manifestの24入力。

## 確認状況

最終の独立[白波形状の数値検査v2](../artifacts/ocean-water-lighting/whitewater-checks-v2.json)と[Camera配置](../artifacts/ocean-water-lighting/camera-checks.json)はpassed。薄膜除外前の[v1](../artifacts/ocean-water-lighting/whitewater-checks.json)は旧原本として保持する。数値検査をGPU・画像品質の認証へ読み替えない。

[限定Vulkan Build](../artifacts/ocean-water-lighting/vulkan-build-receipt-v1.json)は231入力中3既存helper変更、Compile19.88秒、警告0／error0。他の17製品は10.86とhash一致。今回の製品は`artifacts/ocean-water-lighting/build/product-live-v1`で、全rootや配布SDKの更新ではない。

[focused API](../artifacts/ocean-water-lighting/verified-v1/report.json)は66項目（CPU48含む）がpassed。[実旧製品baseline](../artifacts/ocean-water-lighting/baseline-cpu-v1/report.json)のnull／泡のみ5構成とIR／HLSL／Uniform・WithOptions更新を完全照合。小GPUの1056対象画素で追加radianceへFresnelとfoamを一度適用する式、従来ScatteringColourとの等価、全面泡での遮断を確認した。不正4候補は厳密にCOLOR_PASS_NONFINITE_RESULTとなり、旧save／画像／revisionを保持。Discovery76/76と8owner各201/201、live0／allocation0。Sceneの実表示件数へ合算しない。

初回[recording-v1](../artifacts/ocean-water-lighting/recording-v1/live.json)はGPU作成前にWorldNormalとWorldDirectionの直接DotでSHADER_SEMANTIC_MISMATCHとなり、19 Cook後に停止。ゲーム側を明示world軸へ射影したscalar内積に修正し、失敗原本を保持した。stage-v2は修正の中間snapshotでGPUへ渡していない。

気泡の宣言とbulk太陽散乱の重複低減を加えた[stage-v3](../artifacts/ocean-water-lighting/stage-v3/freeze.json)はCompile passed後、[recording-v3](../artifacts/ocean-water-lighting/recording-v3/live.json)のGPU finite guardが`user-buffer-tidal-caustics-map`を拒否。太陽28度と白波形状に対して従来の深度bandだけではresidual8cellを保証できなかった。CoastalDay限定で有限の投影sourceを6.8〜7.8cellへ滑らかにfadeし、外側はdepositしない政策を明示する。accepted rayの座標はclampせず、上限8cellと全numeric eager guardを維持する。

stage-v4のCPU InspectではFloat2をFloat4用Componentへ渡したCS1503を確認し、既存の作者NativeでscalarのL∞残差を取得する形へ修正した。[stage-v5](../artifacts/ocean-water-lighting/stage-v5/freeze.json)は24入力／変更8入力（新manifest含む）、[CPU Inspect](../artifacts/ocean-water-lighting/inspect-coastsun-v5.json)はpassed。

stage-v5の[実表示](../artifacts/ocean-water-lighting/recording-v5/live.json)は1080p producer／共有720Present、Camera719変更、通常画像転送0、全回収、24作者Pass／4HistoryとShader予算維持を確認した。[集計の最終版](../artifacts/ocean-water-lighting/recording-summary-v5-final/summary.json)183項目はpassed。初回集計はwrapperが記録したcomma-separated Tensor IDを一要素のまま比較したため誤拒否1件。元の記録を変更せず、実際のLive CLIと同じ明示選択grammarで正規化して厳密照合した。GPUを再実行していない。

720frame後の[明示map診断](../artifacts/ocean-water-lighting/map-summary-v5.json)では全65536float finite、active9426/16384cell、active残差最大6.530014cell、active massは全1。これは末尾fieldだけで、除外したPhoton数／全時刻の包絡proofではない。28,800件の[独立f32余裕](../artifacts/ocean-water-lighting/caustic-domain-checks.json)はGPU生成HLSLと同一の認証ではなく、残差0.2cellの余裕を補足する。

目視で太陽・青空・水際・海を確認した一方、frame360に薄いFilm付近の細い筋を認めた。共通birthとGeometry両方のwet supportを旧0〜25mmから80〜280mmへ変更し、薄膜500条件で高さと導関数0を確認した。[v2独立数値](../artifacts/ocean-water-lighting/whitewater-checks-v2.json)に新Sourceと旧原本を分ける。最終[stage-v6](../artifacts/ocean-water-lighting/stage-v6/freeze.json)／[CPU Inspect](../artifacts/ocean-water-lighting/inspect-coastsun-v6.json)はpassed、Source SHAは`ba00f474b7e27b444cd07ff90bdf039b37d94edd4050d25c02ba8972a9e96bdb`。エンジン製品は変更・再Buildしていない。

## 最終実表示と性能

修正したSceneの[recording-v6](../artifacts/ocean-water-lighting/recording-v6/live.json)は1080p producer／共有1440×810の360Present、Camera359変更、通常画像readback／CPU画像転送とも0。24作者Pass／4History（世代は各1）・Native32／nodes4096／resources8を維持した。[集計153項目](../artifacts/ocean-water-lighting/recording-summary-v6/summary.json)はpassedで、producer／consumer／共有Handle／ALCの正常回収を確認した。APIの成功済み66項目は再実行していない。

末尾の[泡field診断](../artifacts/ocean-water-lighting/tensor-summary-v6/tensor-summary.json)は全131072float finite、coverage最大.850256。[集光map診断](../artifacts/ocean-water-lighting/map-summary-v6.json)は全65536float finite、active10857/16384cell、active残差最大7.688224cell、mass最小.034689。今回はfade域のdonorも含む。末尾fieldだけの値で、全時刻有限性や捨てた光束の測定ではない。

warm30とCapture frameを除いた302件のGPU stage中央値17.795232ms／p95 18.982656ms、Draw wall中央値21.48555ms／p95 26.116ms。GPU queryは共有publication copy／Presentを含まず、Capture近傍の影響とhost最大127.053msを保持する。初回Presentは109.655秒。異なるCamera・Sunの10.86と費用差を比較せず、安定60FPSとはしない。

[実録画GIF](../artifacts/ocean-water-lighting/recording-summary-v6/preview.gif)は同runの実PNGを5fpsへまとめた6秒の記録で、補間frameなし。[最終1080p画像](../artifacts/ocean-water-lighting/recording-v6/consumer/aureole-360.png)で太陽、青空、海、波打ち際を同時に確認した。薄膜の追加shellは除外したが、Film境界の細い筋は残る。原因を追加shellだけと断定せず、既存Filmと格子・屈折境界を次の品質課題に残す。泡はまだ大きな斑点状に見えるため、体積と細部の完成品質とは扱わない。

再現時は[run条件](../artifacts/ocean-water-lighting/recording-v6/run-conditions.json)の明示設定、凍結`stage-v6/source`と`build/product-live-v1`を使う。[完了台帳](../artifacts/ocean-water-lighting/completion.json)へSource／Product／録画と確認範囲を記録する。

旧10.86の成功済みsuiteを繰り返さず、新hookと今回のScene・Cameraへ限定する。凍結SourceとDLL、CPU確認、GPU、実Capture、性能の範囲を分け、全workspaceや全rootを受理済み製品と混同しない。

## 残る品質

local slabは明示厚さによる単散乱近似、白波は瞬間出生shell。次はFilm境界の筋、白波の細かい体積・破断と泡尾部、逆光透過の実画面調整を優先する。水面裏側との交差、保存型砕波solver、microbubble simulation・sprayは残る。その後B4のCamera追従格子へ進む。参考映像の完成品質、安定60、遠景Depth／Motion／一般LOD、完全owned8MiB、SDK／NativeAOT／他Targetは継続する。
