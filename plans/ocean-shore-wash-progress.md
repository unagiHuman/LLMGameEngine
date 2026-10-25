# 砂浜へ進む洗い波と残留泡

2026-10-11。[制作仕様](../spec/ocean-shore-wash-v1.md)。前回の着水源拡幅では、砂へ到達する水の前線と、後退後の砂上表示が不足していた。現在は同packetの地表に沿う洗い波と、同保持泡を使う砂のMaterial表示を接続する。

基準は[whitewater-shore stage-v5](../artifacts/ocean-whitewater-shore/stage-v5/freeze.json)。24入力／16C#のうちPipeline・CoastalRecipe・CausticsRecipe・Scene・Moduleの5入力を変更し、同19 Engine／Live製品を再利用する。Camera／露出を変更せず、実砂浜の表示を確認する。

## 実装と確認

- GeometryとCoastの同clock／同water heightへ、地表+.08mを目標とする有限洗い波を接続。勾配・rateはlobe移動を含む同支持の積微分。
- 洗い波が実wet条件を満たした部分で出生し、既存岸向きflow／Coast material Historyへ接続。
- SandProgramは同coverageをalbedo／roughnessへ反映。既存owned foam atlasを同輸送出生座標と平均年齢で読み、光学gain後に孔を掛ける。水膜のdepth gateで砂上の泡まで消さない。
- [最終数式確認](../artifacts/ocean-shore-wash/review-swash-math-final.json)：600点中247点で支持が有効、中央差分の最大誤差6.61×10⁻¹⁰、空支持9条件では元の高さ・微分を保持。.05mの初回提案原本は保持し、この結果と区別する。
- stage-v1／v2のCrestPathフィールド誤参照によるCompile失敗を原本保持。旧helperを変更せず、新しいrate付きhelperを追加してstage-v3で修正。
- stage-v3／coastsun-v3は実480Movingで砂上の白い面を確認したが、均一で塗ったように見えるため最終画質として受理せず、stage-v4で輸送座標の孔を追加。

stage-v4／coastsun-v4は初回Drawの`MATERIAL_TEXTURE_BINDING`で拒否された。Shaderに追加した泡textureを実Sceneの砂／同SandProgramの石へ供給し忘れたため、最終stage-v5で明示bindingを追加した。既存Appearance3textureへ同owned foam atlasをマージする。失敗原本は保持し、失敗を画質確認成功へ読み替えない。

最終[stage-v5](../artifacts/ocean-shore-wash/stage-v5/freeze.json)／coastsun-v5は、game Inspect1.415秒／Live Compile1.532秒、警告0／error0。実1080p producer／共有1440×810 scaled480Present、Camera479変更、24作者Pass／4History世代1、通常画像転送0・全GPU資源／共有handle回収を確認した。[8秒の実録画](../artifacts/ocean-shore-wash/recording-v5/preview.gif)は実PNG80枚を10fpsのengine-clock間隔で再生するもので、wall-clock録画や表示60FPSの証明ではない。

最終runは新Cook0／compiler0／validated disk hit31。stage-v3で書いた変更Computeは3056nodes／Native30／resources5と3402／29／4、stage-v4で書いた同Materialは各201／29／7。v4とv5はMaterial Shader本文が同じでbindingだけを修正したことを[読み取りレビュー](../artifacts/ocean-shore-wash/audit-stage-v5-sand-binding.json)へ記録した。cache使用全Shaderの依存keyはLiveから取得できず、新IRを書かない最終runを全GPU製品hash一致の認証へ読み替えない。

[性能記録](../artifacts/ocean-shore-wash/performance-v5.json)のwarm非Capture375件はGPU stage中央値22.999520ms／p95 24.392160ms、Draw wall中央値27.1644ms／p95 35.1938ms。native peak861,767,072bytes、旧whitewater runから356,352bytes増。初回Present58.244秒。解像度とPass／Historyは同じだが安定60未達。Capture近傍を含む短い代表runで、同時対照の高速化比較ではない。

砂浜へ白い泡が伸び、後退後も砂が透ける孔と白い残留模様が出た。初回v3の均一な白い面より欠けた砂上の表示になったが、まだ平たい筋とwater格子の輪郭があり、参考画質は未受理。成功済み旧suite／全root Build／SDK／NativeAOT／他Targetを再実行せず、今回の変更と実画面へ絞った。

## 再現

同製品と凍結Sourceで、新しい出力名を使う。

```powershell
& artifacts/ocean-shore-wash/inspect.ps1 -Stage stage-v5 -Output artifacts/ocean-shore-wash/inspect-new.json
& artifacts/ocean-shore-wash/run-candidate.ps1 -Stage stage-v5 -Name coastsun-new -Frames 480 -CaptureEvery 6 -CameraMotion Moving -Profile
```

## 次の画質

砂上の泡を確認した後も、粗いwater格子の筋、まとまった白波面、自然な分裂／先端の細い巻き込み／sprayを残務として保持する。出生座標はcoverage加重平均であり、個々の気泡の保存ではない。参考動画の画質と安定60FPSは未達。
