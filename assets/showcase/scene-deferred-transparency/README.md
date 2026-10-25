# Deferred 透明・加算合成

共通C#レシピの `GBufferLighting → SortedAlphaLayer → ToneMap` を使う例。法線map付きの不透明物、半透明板2枚、加算板1枚を表示する。カメラ反転で共通C#の描画順も変わる。

通常binary SDKから `browser-surface` / `TransparencyGame` を生成し、このフォルダーの4つのC#ファイルをゲームへ配置してnamespaceを `Generated.TransparencyGame` に変更する。`web/` にはここにある3つのWebファイルを置く。ゲームの `BrowserExports.cs` に公開例と同じ `host_alpha_mode` exportを追加する手順は `eng/verify-deferred-alpha-sdk.ps1` が再現する。

`build-game.ps1 -Project <game> -Runtime CoreCLR|NativeAOT|Wasm` がゲーム自身のC#からShaderとSceneをCookする。エンジンソースへのProjectReferenceは不要。`eng/play-deferred-alpha.ps1` から確認済み製品を起動できる。

右ドラッグで視点、WASD／Q・Eで移動。近景・遠景・反対側、透明／加算切替、保存復元を用意する。`--self-test` は180Presentと近遠・カメラ移動、画素変化、Depth／ID保持、失敗保持、終了解放を確認する。

制約は [deferred-sorted-alpha-v1](../../../spec/deferred-sorted-alpha-v1.md) を参照。実際の完了結果は作業記録へ保存する。
