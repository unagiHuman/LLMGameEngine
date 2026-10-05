# 公開Depth階層・SSR精密化・空間フィルター — 実装進捗

2026-10-04の後続で[16 / 4容量削減・1080p実測](screen-capacity-and-1080p-progress.md)を完了した。16 / 4品質構成の保存は367,967 B、実AOを含む新構成は412,875 B、相対Hi-Z / 明示Buffer予算を追加しWindows両Runtimeの短時間実1080p Presentを確認した。以下の保存8 / 2・容量超過・1080p未測定は最初の実行時点の履歴として保持する。

2026-10-04の継続「よろしく」。[標準C#制作ロードマップ](llm-rendering-authoring-roadmap.md)のS3 / S5として、公開Resource / Pass上のDepth min / max階層、SSRの同texel binary refinement、AO / SSRのSurfaceを照合する3×3空間filterを追加した。[限定契約と制作例](../spec/screen-space-quality-v1.md)を参照する。既存[AO / SSR](screen-space-effects-progress.md)と[Temporal AO / SSR](temporal-screen-space-effects-progress.md)の結果は各時点の証拠として保持する。

## 現在の状態

Windows x64 / NVIDIA GeForce RTX 4070 Laptop GPU / Vulkan1.4.341。CoreCLRは[新機能run-v8](../artifacts/screen-space-quality/run-v8/report.json)と[関連Temporal回帰](../artifacts/screen-space-quality/regression-core-v1/report.json)、NativeAOTは[統合integration-native-v1](../artifacts/screen-space-quality/integration-native-v1/report.json)の[新機能](../artifacts/screen-space-quality/integration-native-v1/run-NativeAOT/report.json)と[関連Temporal回帰](../artifacts/screen-space-quality/integration-native-v1/regression-NativeAOT/report.json)で確認した。[集計](../artifacts/screen-space-quality/summary-v1/report.json)はこれらraw結果から作ったderived資料である。

|範囲|今回の限定契約|状態|
|---|---|---|
|Depth階層|Float4 / Noneのmin / max / any / all、背景(1,1,0,0)、ceil半分、NPOTの元画素 / 2^level対応、Seedの実View extent一致|両Runtime確認|
|条件付きSampling / View|Float4とDepth fetchのみ条件付き。SSA upstreamは評価し、直接UV / LOD / fallbackは両branchで有限検査。SampleWhenとViewDepthMonotonicのみIR12、旧IR / ABI / Plan8維持|両Runtime確認|
|SSR|旧Trace維持、別ScreenSpaceReflectionQuality.TraceRefined。最初のeligible同Nearest Depth texel負→正bracketを保存し、march後に一度だけ1〜8反復。全marchのcoarse first hitを独立保持。単調性確認とfine texel中心のminimum ViewDepth比較による単一level拒否|両Runtime確認|
|空間filter|Render extent / Nearestの3×3。ViewDepth差 / World Normal cosine / exact ID gate。AO平均、SSRはconfidence付きRGBの正規化・中心miss0|両Runtime確認|
|制作と寿命|公開C#のResource / Compute / Color、候補失敗保持、現在値所有保存とcold復元。新空間filterと既存Temporalの同時構成は未認証|両Runtime確認|

## 確認結果

|確認|CoreCLR|NativeAOT|
|---|---|---|
|新機能CPU / 実GPU検査|78成功|78成功|
|直接関連するTemporal AO / SSR回帰|76成功|76成功|
|実Depth3levelの独立参照最大差|0|0|
|合成NPOT5level縮約の独立参照最大差|`5.9604645E-08`|`5.9604645E-08`|
|NPOT grouped Samplingの独立参照最大差|`3.7252903E-09`|`3.7252903E-09`|
|SSR refinement独立参照の最大差|`2.9802322E-08`|`5.9604645E-08`|
|AO / SSR空間filterの独立参照最大差|`0 / 2.9802322E-08`|`0 / 2.9802322E-08`|
|現在値DPV3 / 元制作参照なし復元 / 別PID cold|494,132 bytes / 同色|494,132 bytes / 同色|
|無効候補のColor / Revision保持|確認|確認|
|新機能正常Renderer / 別PID復元child|8 / 1|8 / 1|
|関連回帰正常Renderer / 別PID復元child|7 / 1|7 / 1|
|全17 Rendererのlive / allocationBytes|0 / 0|0 / 0|

新実Sceneは16×16。合成DepthのNPOTは13×7の5levelから17×11へのSampleで独立縮約 / mappingを確認した。保存構成は作者が明示8step / 2反復を選び、診断用Trace2Passを外したもの。16 / 4と8 / 2の画像同値は主張しない。最大Shader製品は16 / 4の診断製品を含め907,124 bytesで1MiBを維持し、現在値を含む所有DPV3は494,132 bytes / 展開4,039,969 bytesで512KiB / 8MiB以内。両Runtimeの保存全bytesが一致し、SHA256は`af1e2f2f83307c9132cf160c73e5ead9921bd592eac92178db0dfe28c4a1a0f5`。元C# / Cook参照のない所有Rendererと別PIDchildでcoldの色が一致した。通常Drawの画像readback / CPU画像copyは0。

CoreCLR新機能は`build-v12`、関連回帰は`build-v11`で実行した。両buildの`Engine.Rendering.dll`はSHA256 `866d67f4…93f8f61`、`Engine.Rendering.Vulkan.dll`は`0aeeabda…5cad041a`でそれぞれ同一。v12はSPIR-V検査器だけを修正しており、描画実装が異なる結果を同Sourceの回帰と扱っていない。raw report、Buildログ、実行時Source / Runtime / Device、許容差、全対象数と正常回収を保存する。初回失敗を上書きせず、文書だけの修正後は差分確認として扱う。共有objを触るBuildとGPU実行は排他。

## 独立数値参照と条件付きfetch

直交 / Perspective / Oblique各CameraのDepth階層、SSR交差 / 精密化、AO / SSR空間filterを独立参照と比較した。固定絶対許容差0.003を維持し、実Depth / AO最大差0。SSR精密化の最大差はPerspectiveでCoreCLR `2.9802322E-08` / NativeAOT `5.9604645E-08`、SSR空間filterは両Runtime `2.9802322E-08`。残る2Cameraは0。以下の限定fixture値は途中の[run-v6](../artifacts/screen-space-quality/run-v6/report.json)でも確認し、最終CoreCLR / NativeAOTで同じhit / 回復数と分散を確認した。

|限定fixture|Refined hit|旧coarse missからの回復|制御AO分散の入力→空間filter|
|---|---:|---:|---|
|直交|12|12|`0.03999999523162856 → 6.371958329130027E-05`|
|Perspective|6|0|`0.03999999523162856 → 0.0001234566926241465`|
|Oblique|12|12|`0.03999999523162856 → 6.371958329130027E-05`|

これらは限定fixtureの数値確認であり、一般Sceneの動画画質・性能改善へ読み替えない。明示qNaNをUVへ渡したfalse fetchのGPU候補は`COLOR_PASS_NONFINITE_RESULT`で拒否され、旧Revision / Colorを保持した。CPUの算術overflow UVに対するtrue / false双方の拒否とは別の試験であり、GPUの全Color算術overflow検出を追加認証しない。

同じcompiled Shaderでconditional Depth fetchをfalseなら背景1、trueなら実Depthへ切り替えた。SPIR-Vの対象`set=0 / binding=5`は実`OpImageFetch=1`、条件に保護されたfetch1、handleの`OpLoad=1`。positive側の後続blockがfetchを支配し、disabled側からfetchへ到達できないことを検査した。Slangのdefault-only switchは唯一のedgeを辿り、local値はraw Uniformまたは0の既知storeとdefinite assignmentを追跡した。sourceの`if`文字列だけの確認ではない。これは対象fetchの制御依存の検査であり、GPU validation layer / 性能測定の代わりにはしない。

## 初回失敗と構造変更

初回`build-v2`はfixtureのCapture型の不一致で失敗した。[run-v1](../artifacts/screen-space-quality/run-v1/report.json)では各march位置の二分を全てunrollしたSSR製品が既存1MiBを超え、`POST_PACKAGE_SIZE`で拒否された。製品予算を広げず、最初のeligible bracketをmarch中に保存してmarch後に一度だけ精密化する構造へ変更した。旧coarse first hitは全marchで独立保持し、fineが有効かつcoarseより手前の時だけ差し替える。最初のbracket失敗時もcoarseを保持し、後続bracketは精密化しない。旧Traceは変更していない。失敗原本を保持する。

[run-v2](../artifacts/screen-space-quality/run-v2/report.json)は主要mathの後、診断用Trace製品2本を含むDPV保存が既存512KiBを超えて`DEV_PIPELINE_SIZE`で拒否された。診断2Passを作者が明示的に外す構成へ変更し、暗黙削除は追加していない。[run-v3](../artifacts/screen-space-quality/run-v3/report.json) / [run-v4](../artifacts/screen-space-quality/run-v4/report.json)のfixtureは独立参照が一致していたがcoarse miss回復を通さなかったため、交差位置を`-.425`へ設定して精密化の回復条件を検査した。独立参照の許容差は緩めていない。

[run-v5](../artifacts/screen-space-quality/run-v5/report.json)はGPU算術overflowで非有限UVを作る試験で、期待した拒否を確認できず失敗した。GPU生成UVが有限になった可能性はあるが、原因は断定していない。この試験をGPUの全Color算術overflow検出の証拠にはしない。run-v6では明示qNaN UVのfalse fetch拒否を確認できた一方、診断2Passを外しても16step / 4反復のHi-Z + AO + SSR統合Planは保存512KiBを超えた。

作者が明示8step / 2反復へ構造変更した[run-v7](../artifacts/screen-space-quality/run-v7/report.json)は保存・復元を通った後、SPIR-V検査器がCompilerのdefault-only switchを一律拒否して`VERIFY_quality-conditional-spirv-fetch-guard`で失敗した。単一edgeとlocal値のdefinite assignment / known storeを厳密に追跡する検査器へ修正し、run-v8とNativeAOT統合で成功した。検査対象の正側支配 / disabled非到達条件を削除したものではない。16 / 4と8 / 2の画面同値は要求・主張せず、製品1MiB・保存512KiBの予算を維持する。16 / 4統合Planは診断Passなしでも512KiBを超えるため、保存可能としない。

## 探索・日常確認

公開API / 契約 / 制作例は`eng/shader.ps1 catalog --id screen-space.effects`、能力一覧は`eng/engine.ps1 render capabilities`から取得できる。[Catalog v6](../artifacts/screen-space-quality/catalog-v6-final.json)は17契約 / 32,708 UTF-8 bytesで32KiBを維持した。Plan / Shader Inspectで階層Buffer、各producer / consumer、条件付きSamplingと出所を追い、明示Capture / Tensorで値を確認する。

通常確認は`eng/verify-screen-space-quality.ps1 -OutputDirectory <new> -Gpu`。CoreCLR / NativeAOTを逐次Build / GPU実行し、直接関連するTemporal AO / SSRと各別PIDcold復元 / 回収を確認する。`-Runtime CoreCLR` / `-Runtime NativeAOT`で片方だけ確認でき、既存固定Shaderを使う場合は`-ShaderDirectory`を明示する。今回CoreCLRは完成buildを直接実行し、NativeAOTはscriptの`integration-native-v1`で確認した。確認後の文書変更は差分確認として分け、追加GPUを実行していない。通常Drawは画像readback / CPU画像copyを要求しない。

## 限定範囲と残務

Depth階層は既存fixed Buffer各軸1〜512であり、一般Image / mip / subresourceや1080p用の固定階層を受入したものではない。単一levelの保守的Depth拒否は、固定UVでdevice Depth→ViewDepthのpoleがなく微分が正と確認した時だけ、fine texel中心で復元したminimumのViewDepthとprobeを比較する。単調性がfalseなら通常Depthを取得してcoarse hitを検査し、空セルは取得を省略できる。階層ray traversalやGPU cullingとは分ける。SSR精密化は最初のeligible同texel負→正bracket一つだけを対象にする。coarse stepのthickness overshootは有効bracketからhitを回復し得るが、Depth不連続やbracketのないcoarse missを未証明のhitへ変えない。

空間filterは単一View / 不透明rigid / Render extent / Nearest / 3×3。中心SSR missは0を保つ。作者がspatial→temporal→composite、History Store / Resetを選べるが、この新空間filterとTemporalを同時に接続した構成は今回未認証。関連Temporal回帰は既存構成を確認したもの。反射を受けるSurfaceの既存Motionを利用し、反射元やhit位置のMotionは追跡しない。

最大16Buffer / 16作者Pass、History4、Native関数32、Shader製品1MiB、DPV3保存512KiB / 展開8MiBと旧IR / ABI / Plan予算を維持する。性能や広域品質の成功を数値一致だけから推測しない。1080p性能 / 安定60FPS、広範囲動画画質、Console / SDK、他Target Runtime、GPU validation layer、複数View / skin・deformer・透明、階層ray traversal / DDA、variance / atrous / roughness別denoise、反射元Motion / 画面外反射、LLM制作成功率、clone / CI / 正式保存点は今回未認証。
