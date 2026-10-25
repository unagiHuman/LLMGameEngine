# Sceneの透明・加算合成

通常SDKのbrowser-sceneから生成した独立gameへ、公開C#だけで半透明2層と加算1層を追加する例。
`eng/verify-transparency-sdk.ps1` はSourceなし・runtime別空cacheからCoreCLR／NativeAOT／実LLVM WASMを生成・Buildする。`eng/verify-transparency-window.ps1` は近遠／反対側／mouse移動、固定条件の透明・加算切替とDepth／ID保持を実GPUで確認する。

Windowsは右drag＋WASD／QE、Tで透明、Gで加算を切り替える。Webは同じ移動と近景／遠景／反対側／透明／加算button。最終製品の場所と確認結果は `plans/instant-game-transparency-progress.md` に記録する。

色とalphaが変わる2×2テクスチャをLinear補間する。Windowsは`material-alpha/package.json`、Webは同じStraight Alpha Surface IRからCookする。`eng/verify-transparency-material.ps1`は公開APIのCPU評価と実GPUの線形HDR値を比較する。

契約は `spec/scene-transparency-v1.md`。交差・自己重なりを解決するOITや屈折、Deferredとの合成は後続。参照画質・全frame60FPSを認証する例ではない。
