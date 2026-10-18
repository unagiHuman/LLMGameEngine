# River Spear：観察から次の一匹へ

2026-10-18。添付の再設計案を、PR #9 `860d344` から専用branch `codex/river-observation-loop` に実装。[操作・保存・比較試遊の契約](../spec/river-observation-loop-v1.md)。元のrootの開発変更へ混ぜず、後続PRとして提出する。

## 実装

水面と色処理の後に白い2D照準を置き、押した時点のCamera ray上へモリを発射する。原点・方向を整数mmで固定し、64Hz・180mm/Tick、射程6.2m。クリック後のマウス移動で曲がらず、魚は泳ぎ続ける。共有入力に任意Originを足し、既存callerの固定原点を維持した。

同種三匹を岩陰と主流側へ分け、餌を二つの流路へ流す。標準では一匹目の獲得後も続けられ、任意の引き上げ・釣果・別配置への再挑戦へつながる。三匹目の大きさと金色の肩帯は生成時から存在する。捕獲後の抽選はない。既存の因果的な魚AI・Blender素材・共通Windows／Webホストを使う。

三組・六条件を分けた。一匹で終了／三匹まで継続、餌の描画サイズだけ1.8倍、合計／個体別釣果。後二組では魚・餌・命中・RNGのsimulation byte一致を確認。Webの「比較試遊と振り返り」から条件と8配置を選び、自由回答を保存できる。Windowsは共通CommandとR／Nを使う。

Save schema3は条件・世界・発射軌道・釣果・回答・過去8試行を含む。Webの既存schema別キーに加え、Windowsも `saves/<gameId>/schema-<n>/current.save` へ分離した。旧Saveは上書きせず、同版の旧配置ファイルだけ互換読込する。schema2の自動移行はない。

## 検証と製品

生記録と配布物は `artifacts/river-observation-20261018/`。[小さな追跡可能receipt](../docs/evidence/river-observation-20261018/evidence.json)にSource、Build、画像のhashと制限を残した。

| 対象 | 結果 |
| --- | --- |
| CPU・照準／試行契約 | 35 passed。異なる深さの同ray、一定速度、固定方向、途中終了、別配置、釣果保持、Save復元、不正入力保持、共通Planの色空間 |
| CPU・魚の生活と素材 | 35 passed。既存の採餌・逃走・向き付き命中・Blender素材を維持 |
| Node共通ホスト | 15 passed。押下原点のdeep copy、入力欄のSpace／Backspaceを追加 |
| Windows実GPU | 最終Player DLLで12 passed。実マウス、照準の水面非依存、三匹捕獲、R／N、候補拒否、資源回収。441通常Present、画像読み戻し・CPU画像転送0 |
| 独立Windows Player | 10 passed。Cook0、旧Save保持、同版legacy読込、三匹到達、回収。通常194Present |
| 共通Windows保存境界 | 既存Lantern Trailで29 passed。欠落／破損／書込失敗を拒否し旧世界・画面を保持 |
| NativeAOT-LLVM WASM | 六条件すべてCoreCLRと状態／Save完全一致、192入力、生活7checkpoint、回答と別配置、invalid状態保持 |
| Chrome／WebGPU | 既存14＋実UI8 passed。条件切替、回答欄、任意引き上げ、前回記録、プレビュー中切替拒否。終了資源0／errors=[] |

最終CPU build 4.30秒、Windows検証用build 11.67秒、警告0・error0。Windows配布は保存先修正後の `player-final4/player` を使う。Webは `web-final/site`。最終Web272入力とWindows作者41入力は、検証時manifestと現在Sourceが全byte一致。CPU時間やこれらの件数をGPU速度・全engine受入へ読み替えない。

実1920×1080の[近景](../docs/evidence/river-observation-20261018/near.png)／[全景](../docs/evidence/river-observation-20261018/overview.png)／[水面なし](../docs/evidence/river-observation-20261018/near-clear.png)は同Tick64、同Scene・照明・解像度。Camera移動24Present、固定64Hzの採餌→入水→逃走→復帰は131 PNG（8Tickおき）と近遠・水面有無20画像を保存。これは実時間の安定FPS測定ではない。

本人限定の[試遊サイト](https://llm-game-lab-lantern-clockwork.red-kiwi-9143.chatgpt.site/river-spear/)を更新した。Site source `b72050ae47554242063bd5a25365008aa457245b`、deployment `appgdep_6ad449e9d480819187dcbfce576f4066` succeeded。公開範囲は変更していない。[反映後の実画面](../docs/evidence/river-observation-20261018/published-comparison.jpg)。

## 試遊と残務

人による比較試遊は未実施。6〜10人、A/B順序の分散、新配置への転用、未成功・途中終了も含める手順を契約へ用意した。各条件を切り替える前に記録を保存する。過去試行には釣果と回答を保持するが、host入力テープは上限8192Tickの診断であり、操作・読込・条件切替を含む無期限の完全リプレイではない。イベントは現在試行256件まで。

水面の規則的な反射筋、魚の弱いシルエット、単純な岸、尾だけのhingeは残る。特徴を捕獲前に自然に見分けられるか、餌の強調がマーカー追従にならないか、待つことが理解につながるかは人の試遊が必要。写実相当の水・面白さ改善・安定60FPSは未受理／未認証。

初期の色空間不整合は完全PlanのCPU検査と実GPUで修正した。Windows保存先の初回追補は書込側に旧経路が残りPlayer検査が失敗し、`player-final3` で修正。必須JSON項目の欠落も拒否応答へ統一した `player-final4` でGPU12／Player10／保存境界29を再確認した。失敗製品・ログは上書きせず保持。rootはHEAD `6a2284f6…`、611 status行、index SHA-256が開始時と一致し、既存未コミット変更を保持した。

## 再実行

専用worktreeを作業ディレクトリにし、固定工具とcacheを使う。出力先は毎回新しいdirectoryを指定する。

```powershell
.tools/dotnet/dotnet.exe artifacts/river-observation-20261018/cpu-final4/Samples.LanternTrail.WebBuild.dll --verify-trial <new-trial-report.json>
.tools/dotnet/dotnet.exe artifacts/river-observation-20261018/cpu-final4/Samples.LanternTrail.WebBuild.dll --verify-spear <new-life-report.json>
artifacts/river-observation-20261018/player-final4/player/Samples.LanternTrail.Windows.exe --verify-spear . artifacts/lantern-trail/windows-release/fixed-shaders/a <new-gpu-output>
artifacts/river-observation-20261018/player-final4/player/Samples.LanternTrail.Windows.exe --verify-player --data <outside-install-directory>
```

Webの再生成は `eng/publish-lantern-trail-web.ps1 -Game river-spear`、Windowsは `eng/publish-lantern-trail.ps1 -Game river-spear`。Emsdk／package cacheは既存の固定設定を使い、実行時にcheckoutやShader compilerを渡さない。
