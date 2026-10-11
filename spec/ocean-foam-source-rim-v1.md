# fresh・輸送泡・Filmの診断と孔縁の形状接続

2026-10-11。Tidal CoveのReference／Continuous／Spectral／Material構成で、既存の型付きC#と汎用頂点fieldを使う制作契約。[前工程](ocean-foam-edge-quality-v1.md)の閉Mesh・atlas・実波面との部分水没を保持する。

## 寄与の見方

`run.ps1 -ShoreLayerDiagnostic None|Layers|Fresh|Transported|Edge`。通常表示はNone、旧Layersは最終泡coverage／raw Film／反射応答の表示を保持する。新三表示は同じ通常Signal制作callbackが返す成分を切り替え、次のRGBへ出す。

| Channel | 意味 |
| --- | --- |
| R | 選んだpost-gate／pre-unionの泡coverage |
| G | 現在の描画位置と同じ地形から得たraw Film coverage |
| B | `max(R,G)`という選択成分だけの比較用合成 |

Freshは同clockのcrest／rest-triangle座標に付いた出生detailと深度gate。Transportedは保持mean-cohortの年齢・出生座標から求めるdetailへcoarse支持、fresh priority、薄い深度gateを適用した成分。Edgeは同frameの水際支持、fresh dense中心と輸送孔のdetailから求める成分である。別の蓄積状態は作らない。

Bは通常の三成分union／display gainやexact-ID Rasterの最終coverageではない。成分は非線形unionで重なり、加算できる光量比率ではない。Filmは泡の発生源ではなく水面の合成coverageである。PNGはtarget presentationのgrade後で、RGB値から厳密な寄与割合を算出しない。同clock・Camera・History初期条件で比較する。

診断候補はAir／Temporal／Lensを省く。CPU閉泡のdeformation correspondenceも、その候補に対応attachmentがないため止める。通常Noneの前成功形状Motionは保持する。新三表示はContinuous／Reference／Spectral／Materialを必須とし、未知mode・矛盾する診断は明示拒否する。

## 同じ孔の支持

既存の固定B mip4／R mip6、輸送material座標・mean age、局所排水thresholdを保持する。`O`を開口応答、`B`をbridge weight、`L`をcore coverageのlive応答、`W`をFold前のWash.Leadingとする。

```text
M = O * B
rim = 4 * O * (1-O)
P = rim * B
U = 1 - (1-M)*(1-P)
S = U * L * (1-W)^2
height = (.0125*M + .055*P) * L * (1-W)^2
held = coverage/(coverage+.01) * S
target = ground + .018*held
lift = positiveC1(target-currentY, epsilon=.003) * held
```

`U`はbodyと隆起rimのunion。孔の内側O=0はM／P／S／height／held／liftが0、半開きの縁O=.5ではraised rimの支持を残す。coverageは既存 `e=q*(1-Smooth(1.5,8,meanAge))` の二乗coreである。旧holdはcoverageだけで約18mmの残留水膜を支え、孔が開いても消えなかった。現在は同じcoarse支持でholdを制限する。元のrunup／Filmそのものを全消去しない。

body1.25cm＋rim5.5cm、holdの18mmと旧9.5cm conservative Boundsを保持する。支持のunion／live／coverage／rearとC1 positive partは型付きC#で積微分する。

cohortのgradientはFold後world-XZ、Wash.LeadingGradientはFold前identity水平mapのrest-X/Z微分。`TangentX/Z`はrest基底の偏微分である。world項は現在接線XZとのdot、rest項は対応axis成分を直接加える。逆J、Normal.y除算、負／垂直Jでの世界高さへの変換を追加しない。

## 同frameの頂点field

ゲームprivate fieldをv2へ更新する。汎用Float4 ABI／engine API／保存schemaは変更しない。

| 成分 | 内容 |
| --- | --- |
| x | fresh clump-weighted支持（fresh rim高さ=x*.14m） |
| y | 元のunlifted Film depth |
| z | fresh Wash.Leading |
| w | Fold後cohort reliefのcoarse body-or-rim支持S |

wは現在のGeometry生成と同じDispatchで作り、画面のsurface-UVと同じ成功済み三角形で補間する。別のworld逆検索や前frame fieldを使わない。光学のview-filtered輸送detailはwを乗じ、細部はcoarse支持の内側を減衰する。wへ含めたrear²を、光学側で別のleading gateとして重複適用しない。Fresh・Edgeの新生dense中心は別の現在支持を保持する。輸送泡のHistory状態は減らさない。

中央の約21cm格子で解像する境界と、2cm程度の細孔Normal／coverageは役割が異なる。細孔すべてを新しい閉Geometryへした契約ではなく、既存triangleの連続補間から細部へ接続する工程である。

## 容量と確認

新Pass／Buffer／History／texture／Native宣言は0。通常24作者Pass／4History、4096nodes／32Native／8resources、Geometry169×193、閉Mesh20,260頂点／119,664indices、Deferred256MiB、Cook32製品／64MiB、owned8MiBを維持する。診断は別候補で、通常構成の24へ診断Passを加算しない。

独立double式の中央差分は正・負・0の水平J、孔0／leading1／live0、liftの負・3mm遷移・正を検査する。これは実ShaderやGPU全frame有限性の認証ではない。凍結Source／受理済みruntimeでの実Present、旧新同clockの診断／通常画面、IR上限、資源回収、計測範囲は専用progressへ記録する。参照画質と安定60FPSの完成を宣言しない。
