# 開発中の C#／Shader 差し替え設計 v1

対象は Windows CoreCLR の既定 game-skeleton の開発 session。Release・NativeAOT・通常の Build／配布に compiler や開発 host を含めない。これは設計であり、実装・計測・受理の証拠ではない。

## C# の段と受理境界

| 段 | 対象 | 受理と fallback |
|---|---|---|
| 1 | 対応済みの method body の変更 | 実行中の logic へ `MetadataUpdater` を適用する直前に `GameShell.Save` を取る。適用後の例外では世代を隔離し、直前の成功 source を新しい collectible ALC へ読み込み checkpoint を復元する。Compile error は旧版を保持する。lambda／method group／local function／await／yield を含む body は現在、段2へ送る。 |
| 2 | logic assembly の method・signature・型・field・source file 等の変更 | collectible ALC ごとの候補生成を使う。候補に `GameShell.Save` の状態を厳密に `Load` させ、最初の frame の試行まで旧 shell を保持する。互換でない保存・型検査・候補例外は旧版を保持する。 |
| 3 | host・build 設定、旧単一 assembly の skeleton、段2で安全に移せない状態 | 現在の候補 process の Build／Save／Load／最初の Present／旧 process 退役を使用する。既存 game を新方式に暗黙変換しない。 |

### 段3の現状と境界（計測中）

現行の実装は表の「host・build 設定」の任意変更を自動適用しない。標準 `Program.cs`／`GameShell.cs` の指定された logic 領域を除く部分と生成された build 入力の一致検査に失敗した変更は `GAME_DEV_REBUILD_REQUIRED` として拒否し、明示的な通常 Build／再起動が必要である。これは段3で受理されたという意味ではない。skeleton の `AuthorShaders` の Material／post module は開発 session に接続する。外部 render plan は別形式として診断する。

| 変更・操作 | 現在の扱い | 残る作業 |
|---|---|---|
| logic source の変更 | 対応するものは段1または段2。旧単一 assembly は段3 | 合成 method body は段2の暫定制限を維持 |
| 新しい Windows skeleton の `assets/` だけの変更 | asset tier。内容ハッシュ付き候補を検査し、同じプロセス・ウィンドウで試描画後に採用。拒否時は旧版を保持 | 採用時の renderer 接続更新で GPU History をリセット。C# 等との同時変更と起動時 HDR 設定の変更は段3 |
| 標準 host 以外の一般ファイル変更、明示 reset | 段3 | 新 host は候補を非表示で準備し、旧画面を描画し続けてから状態と入力を移す。旧単一 assembly や旧 host は従来の process 交換に戻る |
| window の resize | 手動または `{"command":"resize","width":800,"height":600}` で同じ process の presenter resize。client 幅320〜7680、高さ200〜4320を検査 | 保存された window 設定の live 適用は未実装 |
| vsync／present mode | `{"command":"present-mode","mode":"Fifo"}`／`Immediate`／`Mailbox`。宣言済み互換 mode に限り同じ process／swapchain の Present ごとに切り替え、非対応は拒否 | device ごとの互換一覧に依存。切替時の画質・全 device は未受理 |
| render resolution | `{"command":"render-resolution","width":1280,"height":720}` で同じ process 内の候補 renderer を生成し、試描画後に presenter へ接続して旧 renderer を退役。既存の幅960〜1920、高さ540〜1080、16:9誤差1画素以内を維持 | renderer の device と資源は作り直すため一時的に重複する。全 device・解像度・画質は未受理 |
| `Program.cs`／`GameShell.cs` の入力変換・入力集約・edge 構築 | `SKELETON_HOT_PROGRAM`／`SKELETON_HOT_SHELL` の明示領域を collectible logic に分離して段2 | その他の host 処理はまだ固定。領域外変更は拒否し arbitrary host を受け入れない |
| managed NuGet package の追加 | `{"command":"add-package","id":"Package.Id","version":"1.2.3","capture":"absolute.ppm"}` または限定した宣言領域の編集で、SDK固定feedまたはゲーム内の固定ローカルfeedにある対応 package を段2で追加 | native／RID固有asset、build／analyzer asset、既存共有依存の別version、package削除は自動採用しない |
| `SceneDraw.cs` など host に結合した描画補助、旧単一 assembly、明示 reset | 段3 | host assembly、GPU 所有と状態復元が同一 process 内で分離されていないため候補 process を使う |
| device capability・native dependency・SDK 版や生成 build 入力の変更 | 現在は自動採用しない | device／native loader または固定 SDK の所有境界をまたぐため、検証済み SDK で明示 Build／再起動が必要 |

新しい skeleton の `Program.cs` は `SKELETON_HOT_PROGRAM_BEGIN`／`END` 内の `SkeletonProgramPolicy.MapInput`、`GameShell.cs` は `SKELETON_HOT_SHELL_BEGIN`／`END` 内の `SkeletonShellPolicy.Accumulate`・`Edges` を作者 logic として扱う。通常製品は同じ作者 code を静的に compile し、開発 host は候補 assembly に収めて状態 Load・試描画後に交換する。各領域外は標準 template と一致させ、marker の欠落・重複、外側の preprocessor／字句範囲へ影響し得る記法、従来禁止の Shader authoring は拒否する。旧 template は元の厳密な host 検査を維持する。任意の `Program.cs`／`GameShell.cs` の全 device 非作成処理を移したわけではない。

残る host の非 device 処理を任意のまま同一 process へ移すことは未実装。具体的には `GameWindow` は `InputActionMap` を readonly で所有し、map の binding も固定される一方、押下中の control と未消費 edge を内部に保持する。binding の途中交換には、その状態と開発 queue を失わない公開移送・候補 rollback が必要である。また `GameShell` の Tick・previous／pending・Physics／Save の所有者は固定 host assembly にあり、CLR の `MetadataUpdater` は適用を取り消せない。これらの境界を分離せず任意 host 編集を受け入れると、失敗した候補の旧版保持を保証できないため、領域外は明示拒否する。

比較や診断では、変更した source の `update` に `"forceProcess":true` を指定すると段1・2を選ばず段3候補を作る。検査・状態移送・失敗時の旧版保持は通常の段3と同じ。省略時はこれまでどおり段1・2を優先する。

開発 compiler 単体には、呼出側が依存 closure を認証した後、指定 SHA-256 の managed DLL を読取 lock の下で immutable byte snapshot にし、既存依存との名前衝突・不一致・native import を拒否して collectible ALC 内で解決する入口を追加した。候補破棄後の回収を単独 fixture で確認している。これは compiler 単体の確認であり、package の restore・closure・MSBuild asset の検査や live host への接続は、以下の別の確認である。

限定した package 宣言について、宣言の領域だけを除いた元 project の byte hash と manifest を照合し、明示的な ID／version 以外の属性・Target・式・重複を拒否する。開発 wrapper にだけ接続し、通常の固定入力検査は従来どおり厳密に行う。候補用の一時 lock と locked restore、read-lock、認証済み closure と候補交換を組み合わせ、parser だけで package を採用しない。

session の restore inventory には、指定 path が実際にその inventory の読取 handle に含まれるか確認する開発用照会を追加した。未保持 path と破棄後の inventory は拒否される。この照会だけで NuGet の内容 hash や closure を認証したことにはならない。

開発用 closure 検査は lock／assets の依存名・解決版・SHA-512、SDK fixed feed の archive と nuspec、Windows RID と通常 target の一致、inventory の読取 lock、archive と抽出 DLL の SHA-256 を照合する。既存共有依存の異版、native／RID固有 asset、実行可能な build asset、未保持または改変 DLL は拒否する。SDK receipt・project／lock／assets の安定性も検査し、既存 lock の解決版・hash を変更しない。対応外を暗黙に代替しない。

開発 host は認証した isolated DLL 集合から別の rules owner を作り、既存の状態 Load・候補 frame・採用／rollback に接続する。Present 後も旧 owner を保持し、wrapper が入力と inventory を再確認してから commit／abort する。親子2 package の fixture で連続追加、hash／入力変更・重複・未提供 package の拒否、物理状態保持と通常 CoreCLR Build を確認した。固定feed外では `archives` に親と依存の `.nupkg` の絶対pathを渡せる。ゲーム内 `packages` へコピーし、固定の追加source、lock の SHA-512、nuspec、archive 内 DLL の SHA-256、依存 closure と全 read-lock を照合する。元 project の宣言領域以外と SDK 検査は維持する。空 cache の通常 `build-game.ps1` でも同じ local source から locked restore できる。既存 NativeAOT lock がある場合は、既存の解決 version／content hash を保持して検証済み managed closure を候補へ反映し、SDK と archive の read-lock を保持したまま NativeAOT の locked restore を通してから双方の lock を更新する。既存 version の不一致や restore 失敗は拒否する。NativeAOT lock がまだない場合は従来の通常 Build が初回作成する。これらは全 package・全 runtime の受理ではない。

開発用 process は既存の device／driver／予算に結び付けた Vulkan driver pipeline cache をゲームの `.cache/dev-pipeline` に置く。既存の cache identity、size、hash、破損時の拒否と通常生成への fallback はそのままであり、driver が個別 pipeline を再利用したことを保証しない。Release／NativeAOT の通常構築にはこの開発用設定を渡さない。

対応 SDK の標準 skeleton 開発 session は CoreCLR 専用の常駐 MSBuild process を使う。MSBuild の固定 SDK／Target／profile 検査と、session read-lock に結び付く SDK receipt の照合は各候補で実行する。server は候補ごとに project と build cache を再評価し、失敗を返した後も旧 game を保持する。tool を含まない旧 SDK では従来の dotnet Build を使う。server は session 終了時に退役し、通常の Release／NativeAOT 製品へ含めない。

restore の再利用は開発 session 内に限る。既知の標準 project・固定 SDK profile・ローカル feed の正確な形と、SDK 全量検証の read-lock／receipt を確認する。固定 .NET 工具と対象 package の全 file を read-lock し、その状態で locked restore を再度実行した後、project／設定／環境、生成済み restore 出力、file 一覧を照合する。変更、link、必要 file の欠落、証拠を作れない場合は lock を解放し、通常 restore を実行する。再利用した Build の後にも証拠を再検査し、変化した候補は採用しない。証拠は最大8,192 file／16,384 entryで、超過時は省略せず通常 restore に戻す。lock は session 終了時に解放し、Release／NativeAOT の経路へ渡さない。初回の証拠準備は大きな負担になる場合があり、時間目標は未受理。

logic の境界は、host が所有する安定した Input・SceneDraw・HUD・Inspect・保存の契約と engine assembly を共有し、作者型・delegate・反射 object を世代間の共有 cache に残さない。GPU renderer、window、presenter、device、資源と History は host が所有し、段1・2で作り直さない。Physics は旧状態を壊さない候補に復元してから作者状態と一緒に採用する。Tick、以前の入力、未消費の edge、Rules.State と Physics を現行の hash・1 MiB・strict JSON・version の検査のまま扱う。保存 format を変更する場合は旧 reader／旧保存との互換と rejection を別途確認する。

新 host の段3候補は非表示 window と別 device／presenter を用意し、旧 host が描画し続ける間に snapshot の Load と frame を試す。実際の採用時に旧 host を一時停止して保存し、候補へ最終 state を Load、旧 queue と未消費 input を hash・容量検査付きで移す。旧ゲームが前面なら候補へ foreground を移し、別アプリが前面なら focus を奪わない。同期 focus message は開発専用 window relay が即応し、その input map への反映は queue の順序で行う。候補の確認に失敗した場合は旧 host を再開する。relay は開発 host にのみ存在し、通常 Release／NativeAOT product には含めない。切替途中の keyboard 注入、同期／投稿 focus 喪失、候補 Load／compile 拒否と旧状態保持の代表条件を確認したが、候補 process の予告ない終了を含む全ての異常時入力の復旧は未確認。

現行 adapter は `GameRules` の `Step`・`Describe`・`Hud`・`Inspect`・`CreatePhysics` と `State`／`Physics` を host 契約として要求する。内部 helper の signature は変更できるが、これら必須入口を壊す変更は診断付きで拒否する。開発 compiler の既存 `unsafe` 無効と source 数・サイズ上限は維持する。状態の class／struct と内容の変更は扱えるが、通常製品の保存契約は `GameRules.StateData` 型名に依存するため、任意の root state 型名への変更を製品 Build まで保証しない。

候補の Compile・型検査・生成・Load を受理前に行い、失敗した候補だけを退役する。段1の `MetadataUpdater.ApplyUpdate` に取消機能はない。「旧版のまま」は適用直前の code と checkpoint へ復帰することを意味する。変更の安全性を事前に証明する契約ではない。Load に互換性がない場合は `GAME_DEV_STATE_INCOMPATIBLE` を通知し、reset は明示操作とする。

### 適用後の例外の扱い

任意の method body を事前実行した成功だけでは、将来の入力や外部副作用まで安全と証明できない。段1の目標は Roslyn が発行できる method body 全般で、段2の対象は logic assembly の変更である。現在の EnC debug／syntax map は合成 method を伴う連続更新に不十分で、lambda を含む連続 delta の実行時に CLR がアクセス違反で終了した。したがって上記の合成 body は段2へ送る暫定制限を設けており、段1の目標は未達である。Compile error は診断付きで拒否し、型検査・Load・候補 frame 準備の例外も旧 owner を保持する。対応範囲の実証は実行報告と区別する。

適用を開始した後に `ApplyUpdate` 自体が例外を返した場合、結果が旧版に戻ったとは仮定せず、その世代を隔離する。適用成功後の例外でも更新済み instance を旧版として続行せず、直前に成功した source の新しい owner を作り checkpoint を Load する。開発専用の制限として、file・network など process 外への副作用は巻き戻さない。既に外へ渡した instance／delegate も無効化できない。結果 JSON では外部副作用を復元しないことを明示する。

更新の準備中も旧 host は window の input を受け取り、fixed tick 境界で pending edge を消費する。採用時は同期点で保存した pending／held／previous を候補へ一度だけ渡す。開発 host は Win32 message を一件ずつ dispatch し、4096件の入力 queue に押下と解放を順に残す。queue が満杯の間は残りの message を OS 側に残し、tick で空きができてから再開する。標準 skeleton の keyboard／mouse 操作が対象で、window-script／smoke session は段3へ送る。旧 host の process 交換時の入力欠落と、新 host の候補の予告ない終了時の入力復旧は既知の未対応として残す。

`dev-game.ps1` が観測した全 logic source の SHA-256 と、常駐 host が読み取った raw bytes を照合し、適用または候補 Load 前と採用直前にも一致を確認する。異なれば候補を拒否する。同一 process の結果 JSON は段・成功・復元・理由・source hash・host 内時間と Present 直後の UTC tick を返し、compiler error は file・行を含む。保存から新 revision の最初の実 Present までを測るときは呼出側の保存完了時刻と host 時刻を使い、capture 完了を代用しない。失敗や目標未達の原本を保持する。

## Shader との接続（設計のみ）

別系統 `codex/dev-shader-reload` が開発用の compiler／候補 pipeline／frame 境界交換を担当する。この版ではその部品を実装しない。段2以降で、`dev-game.ps1` と skeleton host が変更された作者 file をその開発用 service に渡し、背景準備中は旧 renderer で描画し、同一 device の受理可能な候補だけを frame 境界で採用する。候補の宣言・binding・format・資源所有・寿命を検査し、旧 pipeline は最終 submission の fence 後に解放する。失敗は旧 generation と History を保ち、file／行と理由を返す。非互換は既存 candidate Reload または段3へ明示的に送る。

既存 Live は Roslyn・ALC の候補生成と compiler の idle 時の固定工具検証を再利用候補とする。`PrepareCompilerForDevelopment` は検査を先行するだけで常駐 compiler process を起動しない。既存 browser-surface の candidate Reload は generation 検査・候補拒否・退役の fallback として使う。常駐 compiler の実現性と所要時間は系統 A の実測待ちであり、1秒達成を推定しない。skeleton の Material／post module は Live の候補交換を使い、対象外の変更は理由を示して段3に送る。別の authoring 形式は明示的に診断する。Release Cook と NativeAOT は既存経路のままとする。
