# Live制作：差分反映と比較Session

2026-10-12。①の差分反映と④の比較Sessionを、Windows CoreCLRのGraphicsShowcase Live hostへ追加した。[制作契約と操作例](../spec/live-authoring-session-v1.md)を参照する。

## 実装

- Moduleが`IRenderLiveDeltaModule`を明示した場合、候補の型付き宣言と同clockのSceneを比較する。同じShader／Bindingの数値と互換Scene値は受理済みRendererへ反映する。候補のGPU handleは移さず、数値を元のBindingへ接続する。
- Shader IR、Pass／Resource／History、Mesh・静的Texture、Target・extentなどの変更は完全候補を使う。生成GeometryのScene値変更も完全候補へ送る。Compile失敗は旧Module／Rendererを保持する。
- `eng/render-session.ps1`からpause／play／seek、Camera bookmark、時間列のcold replay Capture、A/B比較を操作できる。Capture条件とrevision／Source／Cameraを実Presentの返信へ対応付けて保存する。
- 比較は解像度・Camera・clock列・reset範囲・PNG SHAを照合する。取得失敗は既存labelを保持し、条件違いは既存比較を上書きしない。任意CPU Simulationの完全再現とは区別する。

## 代表確認

対象成果物は`artifacts/live-authoring-session-20261012`。CoreCLR Releaseのbuild-v2は警告0／error0。宣言差分CPU19、Session CPU23を確認した。Shader製品・GPU出力を使わないCPU結果と、次の実Present結果を区別する。

[AUREOLE実A/B比較](../artifacts/live-authoring-session-20261012/gpu-v3/live/session/comparison-A-B.html)はbuild-v1による限定確認。Materialのlinear色、Shader Uniform、コメントのみの復旧ではRendererを再利用し、Cook／Compiler起動0。Steps16→8では完全候補へ移り、新Cook1／Compiler起動1。Compile不正・revision違い・比較時間列違いの拒否、旧版／旧比較の保持も確認した。

| 変更 | Main切替 | 候補準備を含むTotal |
| --- | ---: | ---: |
| Materialのlinear色 | 105.12ms | 1109.22ms |
| Shader Uniform | 15.09ms | 381.13ms |
| コメントのみの復旧 | 13.77ms | 346.04ms |
| Steps16→8 | 88.36ms | 2196.56ms |

Main切替は事前drain全体を含まず、Totalはbackground準備を含むのでframe停止時間そのものではない。C# Compile／constructor／Composeの費用は残る。新Shaderの初回Compileまで常に一瞬になるとはしない。

同runは1920×1080 producer／1440×810共有466Present、Session Capture4、通常画像readback／CPU画像転送0。native、共有handle、render thread、collectible contextの回収を確認した。GPU profilingを追加しておらず、安定60FPSや海の参照画質の認証には使わない。

build-v2の変更はfallback Materialの4byte色をnative 1×1 Textureとして扱い、完全候補へ送る分類補強。これはlinear色変更とは別契約で、CPU19で確認した。

## 最終統合と途中の失敗

Tidal Cove Beach／Staticでは4Historyと毎frameのParametersを使う。初回の確認で、コメント変更後のRenderer再利用は成立したがCook22／Compiler32を再実行した。共有disk cacheが256entry上限に達し、初回と同じ22製品を保存できていなかった。上限を拡張せず、制作Session内のbounded製品再利用へ補う。

最終build-v3（警告0／error0）へ`ShaderCookCacheSnapshot`を接続した。32製品／64MiBのseedとjob cacheを分け、使用した製品だけを次jobへ残す。初回main cacheは引継ぎ後に解放し、worker idle時も旧job cacheを解放する。明示`ReleaseCookCache`の解放契約は保つ。製品保持CPU12、レポート原子的置換CPU11を追加確認した。成功済みSession23やAUREOLEの全操作を繰り返していない。

[Tidalの最終A/B比較](../artifacts/live-authoring-session-20261012/tidal-session-v4/live/session/comparison.html)／[原本summary](../artifacts/live-authoring-session-20261012/tidal-session-v4/summary.json)はbuild-v3の限定確認。同じBeach／Static、clock0..12・刻み1/60秒、4Historyをcold replayした1920×1080のA/BはPNG SHA一致。コメントのみの候補が`LIVE_DELTA_NO_CHANGE`でRendererを再利用し、memory hit31／Cook0／Compiler起動0。新ModuleのParameters再接続後も描画を継続した。

| 海のコメント編集 | Cook／Compiler起動 | Authoring | Main切替 | Total |
| --- | ---: | ---: | ---: | ---: |
| 途中v3・disk満杯、Session保持なし | 22／32 | 91464.83ms | 45.03ms | 94165.17ms |
| 最終v4・Session保持あり | 0／0 | 656.62ms | 53.47ms | 2497.04ms |

最終のC# Compileは1150.33ms、constructorは622.86ms。old ownerで準備中127frameを描いた。初回Totalは107179.60msで、満杯cacheの初回Compile待ちは解消していない。途中v3は後のレポート保存で失敗したrunであり、完走性能・全frame停止時間の比較とはしない。

最終v4は共有554Present、Parameters2770更新、Session Capture2、通常画像readback／CPU画像転送0。producer864／864、consumer25／25、NT9／9、process1／1、native live0／allocation0、render thread閉鎖・collectible context2／残留0を確認した。実画面は既存Beachの構成で、最新FoamCloseなど全7Viewや任意ゲーム内部状態の認証ではない。GPU profiling・安定60FPS・参考画質はこの変更で確認していない。

途中のAUREOLE fixtureで、ToneMapが使用しないCamera Exposureを変更して画像差を期待した判定と、不許可のFog Steps12を使った判定は無効。意味のあるMaterial値変更と許可済みSteps8でgpu-v3を確認した。Tidalの初回固定Shader bundle不足、共有cache上限、レポート置換時の一時的AccessDeniedは各失敗原本を保持する。拒否条件を緩めて成功扱いしない。

## 次の工程

変更Pass／ResourceだけのGPU候補準備、Console内の比較UI、host再起動後のSession復元、clock／CPU replay能力の明示、実際のLLM制作課題による成功率・修正回数・完成時間の評価。既存の成功済み旧suite・SDK・AOT・他Targetをこの変更の確認で反復しない。
