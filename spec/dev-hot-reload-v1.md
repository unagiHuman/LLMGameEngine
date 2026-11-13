# 開発中の C#／Shader 差し替え設計 v1

対象は Windows CoreCLR の既定 game-skeleton の開発 session。Release・NativeAOT・通常の Build／配布に compiler や開発 host を含めない。これは設計であり、実装・計測・受理の証拠ではない。

## C# の段と受理境界

| 段 | 対象 | 受理と fallback |
|---|---|---|
| 1 | 宣言・signature・layout を変えない対応済み method body | Reload Alpha の固定 Roslyn と `MetadataUpdater` の差分発行・適用方式を使う。別 owner の候補に delta を当ててから検査し、旧 owner は最初の Present まで維持する。Compile error は候補を拒否し旧版を動かす。 |
| 2 | 対応済みの logic assembly の型・field 等の変更 | collectible ALC ごとの候補生成を使う。候補に `GameShell.Save` の状態を厳密に `Load` させ、検査成功時のみ frame 境界で logic を切り替える。互換でない保存・型検査・候補例外は旧版を保持する。 |
| 3 | host・build 設定、旧単一 assembly の skeleton、段2で安全に移せない状態 | 現在の候補 process の Build／Save／Load／最初の Present／旧 process 退役を使用する。既存 game を新方式に暗黙変換しない。 |

logic の境界は、host が所有する安定した Input・SceneDraw・HUD・Inspect・保存の契約と engine assembly を共有し、作者型・delegate・反射 object を世代間の共有 cache に残さない。GPU renderer、window、presenter、device、資源と History は host が所有し、段1・2で作り直さない。Physics は旧状態を壊さない候補に復元してから作者状態と一緒に採用する。Tick、以前の入力、未消費の edge、Rules.State と Physics を現行の hash・1 MiB・strict JSON・version の検査のまま扱う。保存 format を変更する場合は旧 reader／旧保存との互換と rejection を別途確認する。

候補の Compile・型検査・生成・Load を受理前に行い、失敗した候補だけを退役する。段1の `MetadataUpdater.ApplyUpdate` は適用後に元の実装へ自動 rollback できる transaction ではない。段1を安全に選択できる範囲を明示し、変更の検査や候補での事前実行に失敗した場合は適用しない。適用後に後から発生した任意コードの外部副作用や例外まで、候補検査だけで巻き戻せるとは主張しない。旧版保持を保証できない変更は段2または段3へ送り、状態復元できない事象は理由付きで拒否する。

### 適用後の例外の扱い

任意の method body を事前実行した成功だけでは、将来の入力や外部副作用まで安全と証明できない。現実装の同一 process は、既定 `GameRules` の `Hud` の文字列リテラル、`StateData` にある public な `int`・`long`・`float`・`double`・`bool` の自動 property／field、および `Step` での入力 bool による条件分岐と数値 state の増減・数値リテラル加減に限定する。残りの宣言と method は既定 template と構文上同等でなければならず、追加 source、任意の呼出し・副作用・独自 accessor・属性やその他の変更は段3へ送る。これは一般の method body、型、signature の変更への対応ではない。Compile error は診断付きで拒否し、型検査・Load・候補 frame 準備の例外も旧 owner を保持する。

適用を開始した後に `ApplyUpdate` 自体が例外を返した場合、結果が旧版に戻ったとは仮定せず、その世代を隔離する。適用成功後の実行時例外でも同じ世代の使用を止め、事前に別 owner として保持した旧 logic と安全な checkpoint へ戻す。既に外へ渡した instance／delegate は API 側から無効化できず、外部副作用も取り消せないため、呼出しの停止と副作用境界の隔離が host の受入前提である。これらが成立しない場合は段1を実行しない。単に例外を catch して更新済み instance を旧版として続行しない。`DevelopmentDelta.Quarantine` はその owner の以後の取得・準備・適用を拒否する補助であり、旧版復元や参照の無効化を実装するものではない。

更新の準備中も旧 host は window の input を受け取り、fixed tick 境界で pending edge を消費する。採用時は同期点で保存した pending／held／previous を候補へ一度だけ渡す。開発 host は Win32 message を一件ずつ dispatch し、4096件の入力 queue に押下と解放を順に残す。queue が満杯の間は残りの message を OS 側に残し、tick で空きができてから再開する。標準 skeleton の keyboard／mouse 操作が対象で、window-script／smoke session は段3へ送る。段3の既存 process 交換時の入力欠落は、別途双方の window 間で安全な引継ぎが実装・検証されるまで既知の制限として残す。

`dev-game.ps1` が観測した `GameRules.cs` の SHA-256 と、常駐 host が一度に読み取った raw bytes を照合し、候補 Load 前と採用直前にも一致を確認する。異なれば候補を拒否する。同一 process の結果 JSON は段・成功・理由・source hash・host 内時間と Present 直後の UTC tick を返し、compiler error は file・行を含む。区間別の詳細計測と全失敗経路の網羅は未実装。保存から新 revision の最初の実 Present までを測るときは呼出側の保存完了時刻と host 時刻を使い、capture 完了を代用しない。失敗や目標未達の原本を保持する。

## Shader との接続（設計のみ）

別系統 `codex/dev-shader-reload` が開発用の compiler／候補 pipeline／frame 境界交換を担当する。この版ではその部品を実装しない。段2以降で、`dev-game.ps1` と skeleton host が変更された作者 file をその開発用 service に渡し、背景準備中は旧 renderer で描画し、同一 device の受理可能な候補だけを frame 境界で採用する。候補の宣言・binding・format・資源所有・寿命を検査し、旧 pipeline は最終 submission の fence 後に解放する。失敗は旧 generation と History を保ち、file／行と理由を返す。非互換は既存 candidate Reload または段3へ明示的に送る。

既存 Live は Roslyn・ALC の候補生成と compiler の idle 時の固定工具検証を再利用候補とする。`PrepareCompilerForDevelopment` は検査を先行するだけで常駐 compiler process を起動しない。既存 browser-surface の candidate Reload は generation 検査・候補拒否・退役の fallback として使う。常駐 compiler の実現性と所要時間は系統 A の実測待ちであり、1秒達成を推定しない。`GAME_DEV_AUTHORING_UNSUPPORTED` は service の入力・互換範囲・診断と失敗時保持が結合検証された対象だけで外し、それ以外は従来の明示拒否を維持する。Release Cook と NativeAOT は既存経路のままとする。
