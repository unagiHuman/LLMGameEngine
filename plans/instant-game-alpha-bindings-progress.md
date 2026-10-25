# G7 透明材質のTexture・Uniform・影受信

2026-10-22。今回の限定範囲は実装・SDK統合・通常確認を完了。

BuildBoundStraightAlphaSurfaceと既存MaterialProgramBindingを共通SortedAlphaLayerへ接続した。Texture2D・user Uniformと、opaqueの同frame Shadow producerを使う透明面の影受信を公開する。従来BuildStraightAlphaSurfaceはunbound専用のまま維持し、named programとphaseのIR／ID一致、全透明Materialの明示binding、opaqueへの誤割当・producer所有を検査する。[契約](../spec/straight-alpha-bindings-v1.md)。Shaderの追加Uniform／Texture／Shadow group2をnativeとWebへ結線し、GPU資源予算にも含めた。

Common plan schema11、Vulkan ColorPlan34／DPV4を維持する。bound alphaのWeb packetはschema8。shadow付きとUniformのみの両方でcapacity等を明示する。未宣言Shadow／別program／opaque混入、IR／reflection不一致を拒否する。Shadow planでは作者指定radianceを必須とし、Frameの影を暗黙継承しない。

製品と証拠は artifacts/instant-game-alpha-bindings-20261022。通常 EngineSdk は33profile／995payload・879,143,869byte、参照2296file。manifest SHA256 は38fe9aa92bedd6bf69baf896aee4c584ffbe674b56bb89a29863bbf78d304a41。変更した21 engine sourceは配布参照snapshotと一致、旧33template303fileは同byte。

consumer/report.json と runtime-report.json がSourceなしの最終S/G/Bを指す。個別3空NuGet cache／CLI homeと空EM_CACHEからbrowser-surfaceを生成し、ゲーム9C#／7engine DLL／engine ProjectReference0でCoreCLR／NativeAOT／実LLVM WASMをBuildした。各Host31＋Scene43＝74条件 passed。40byte保存／8192byte PCMを含むHost JSONは3形式同byte、WASMとCoreのScene数値最大差0。raw JSONのsigned-zero表記差を保持する。検証用dim／flat／invalid Sceneはゲーム自身が公開APIで出力し、元エンジンsourceやprototype fixtureを消費側Buildに使っていない。

両Windowsは各180Present、Camera19／移動16、renderer302/302・presenter23/23・handle9/9、通常image readback0。近景・遠景・反対側・mouse回転移動と影切替を実Windowで確認。11PNG組は両runtime同byte、復元／拒否PNGも同一、透明と影の切替でopaque Depth／IDを保持した。

native256×144の直接GPU比較では、opaque背景の影変化がない領域で透明receiver971pixelが変化し、最大linear差0.9371163。Uniform変更3723pixel、normal Texture変更3156pixel。不正なgain=-1を明示ValidatePipelineFiniteOutputsがuser-color-alphaのNONFINITEとして拒否し、正常HDRへ完全復帰、GPU live0を確認した。通常Drawへ毎回の自動全出力検査／rollbackを追加したものではない。

最終実Chrome155 headlessは1207×579／Intel gen-12lp・fallback=false。34条件とcompiled Scene43条件を確認した。透明receiver15,350pixel、Uniform60,150pixel、normal Texture50,992pixelが変化。GPUで不正な照明候補を拒否した後もaccepted HDRは全floatで完全一致、owner数も保持した。従来の不正alpha拒否前後HDR最大差0、698,853 Depth pixel一致、4opaque IDを確認。近遠・反転・DOM右drag／WASDの視点移動、保存復元、nonzero PCM／AudioContext running、終了GPU resource／byte0・audio closedを確認した。画像を目視確認した。

CUAは2回とも起動できず、2回目にCreateProcessSecurityEnvironment HRESULT0x800705AAを確認したため、独立Chromeでゲーム内selfTestを走らせた。物理mouse／trusted deviceの追加確認は行っていない。音声のno-user-gesture-requiredは専用test profileだけに指定し、通常試遊のgesture経路を維持した。

native170標本の記録されたgeometry／lighting＋後段5passのtimestamp中央値はCoreCLR2.606976／NativeAOT2.645792ms、alpha1.348992／1.3464ms、main native allocation287,479,584byte。共有shadow producerの単独費用は分離測定していない。Web warmup4＋12標本のstage sum中央値20.119552／p95 21.757952ms、logical GPU121,666,976／peak229,351,556byteで既存256MiB内。解像度・adapter・精度が異なるためbackendの優劣比較には使わない。queue gap／compositorを含む全frame60FPSは未認証。

配布Web検査器で新しい不正候補17条件、旧unbound11条件の互換性も確認した。prototype中のopaque MRT検査への混入、schema8のfield集合、予算検査のscope誤り等は修正し原ログを保持した。最終SDK以降のengine source変更はない。

私有build／Cook cache・prototype site・専用Chrome profileの2,635file／175,720,721論理byteと、Temp3,424,721,480論理byteを削除し、計3,600,442,201論理byteを整理した。最新SDK、SourceなしS/G/B、shader proof製品、PNG／JSON／ログを保持した。cleanup.jsonに内訳を保存した。

起動は pwsh -File eng/play-alpha-bindings.ps1。Windowsは -Runtime CoreCLR／NativeAOT。右drag＋WASD／QE、Windows T／G、Webは近遠・反対側・透明／加算／影buttonを利用する。

対応は単一primary StandardHalf GBuffer、identity vertexのnamed alpha、非cascadeのowned方向光Shadow。Scene Light table／Cube／field・Temporal、透明cast・屈折／OITは継続。画面には既存PCF経路の細かな帯状濃淡が残り、写実品質は未受理。次は透明材質のScene Light table接続。動く影光源／cascade、LOD遷移、自動watcher／EnC・全game保存と49カテゴリも継続する。
