# N2 樹木品質 v2 — 保持樹冠の密度と青緑の陰影

2026-10-25。[v2作業指示書](../plans/nature-tree-quality-workorder-v2.md)に対応する作者Sampleの版。
`assets/showcase/nature-tree-quality-v2/`、`PineMeshV2`、`new-nature-tree-quality-v2-game.ps1`を追加する。
[v1](nature-tree-quality-v1.md)のSample・Mesh・Texture・生成入口と旧SDK payloadは変更しない。
EngineのAPI／ABI、Population v6、Scene9、Web13、GBuffer package2の変更ではない。

## 形状・UV・決定論

9層・3 seed prototypeを保持する。各層は保持5房、詳細1房。房は折れ面4三角形と垂れ面2三角形。
保持273／詳細54／幹100、計427三角形／木。v1の481から詳細房を減らし、遠景へ残る保持房の量感を優先する。
房の半幅は長さの`.60〜.72`、垂れ幅は`(.095〜.130)*(1-layerHeight)*1.45`。
垂れ面の上端は枝長40%から始め、内側も覆い、上下の層を部分的に重ねる。
従来の9層・5保持枝に対して枚数を増やさず、房の面積と重なりを増す。

UVのUへ`localU+2*layerIndex`を格納する。layerIndexは0〜8、面内で一定。
Surfaceは`localU=U-2*floor(U*.5)`をTexture／連続coverageの入力へ使う。
layerIndexは作者の簡易遮蔽色にのみ使用する。Engineの頂点形式・Texture samplerは変えない。
梢はlayer8を使い、詳細消失後にも残る。保持・詳細の同じTextureと復号UVを色・masked影へ渡す。

Positionの単位高さ1/8192格子、Normalの1/4096方向格子＋double正規化、SHA256資産化はv1と同じ。
未参照を含む全頂点は水平半径.30未満、最大affine風を含む既存の保守半径.6以内。
樹木63個体のseed配置・root・ID・高さ・yawと幹の10角／6ringは保持する。

## Texture・色・距離

128×128 Data Textureに24組の小枝と12対ずつの針葉を整数線分で描く。
整数hashを7×5cell間で整数線形補間した場から房内の空隙を作り、外縁も不規則に欠く。
cellごとの二値削除で四角い穴を作った途中版は不採用。針葉内部alpha224〜255のhash変化は維持する。
基準texel被覆率はv1の29.833984%から40.173340%へ増す。
明示mip0〜3は40.173340／40.917969／40.136719／40.234375%、既存の絶対4 percentage points未満の検査を維持する。
保持房は従来の距離式`clamp(log2(max(1,distance*.055)),0,3)`を使う。
詳細房のみ最大mipを1とし、約36.4mまでにTextureの形を収束させ、その先の84〜108mではordered coverageだけでfadeする。
同時にTexture mipとfade maskが変わる途中版では、移動後の影被覆が60→84mで6texel増えた。quantileを保守側へ寄せた版でも残り、不採用にした。
最終は基準面積のquantileへ戻し、詳細房のmipを安定化して遷移中の再出現を防ぐ。保持房の遠景被覆を削らず、色・影で同じmip上限と主observerを使う。

3色の基本色を深い青緑へ変更する。内側の暗さは復号UV.y、下層の暗さはlayerIndex、垂れ面の暗さはworldNormal.yから作者C#のSurface式で近似する。
具体的には根元〜先端`.40〜.86`、下層〜上層`.76〜1`、下向き〜上向き`.70〜1`の係数を組み合わせる。
小さな新芽色の寄与は`pow(localV,12)`へ限定。Emission係数はv1の.12から.065へ減らす。
これは簡易AOと少量の発光近似であり、森林GIや物理的な両面透過ではない。

保持房は常在、詳細房のみ84〜108mの既存ordered coverageでfadeする。
v1の遠景の薄さは、約30%の元Texture被覆、小さい保持房、詳細18房の消失が重なることによる。
v1のmip面積検査は通過しており、alpha面積保存の不具合と断定しない。投影後subpixelの時間安定性は未認証。
v2は保持房の被覆・重なりを増やし、消える詳細側の割合を下げる。全冠のMesh一括交換や新しい遠景impostorは追加しない。

## 互換・予算・確認入口

草の18432候補・近32／遠20→12刃、区域と地表・材質・風、近景8刃の12〜18m影fade／遠景caster除外、GPU compactionは保持する。
shader1MiB、数値64MiB、Web transaction256MiB、配置・影診断1回4MiBの上限は変更しない。
`eng/export-nature-tree-quality-v2-sdk.ps1`は確定済みv1 SDKの1282 payloadを同byteで保持し、作者preset15fileを加える。
通常の`eng/engine.ps1 sdk build`のexportにもv2を追加する。今回の比較では受理済みEngine DLLを再利用し、作者側の差に限定する。

確認は`eng/verify-nature-tree-quality-v2-sdk.ps1`、`eng/verify-nature-tree-quality-v2-browser.ps1`。
同一Chromeプロセス・Tick0・初期化後10秒・warmup4／12sampleの3世代比較は既存`eng/measure-nature-grass-performance.ps1`を使う。
v2指示の性能目安は草の性能最終版に対する近遠+20%以内。超過や悪化原本は実測値のまま残す。
結果・画像・未達は[進捗のv2節](../plans/nature-tree-quality-progress.md#v2-修正工程2026-10-25)を参照する。写実品質／安定60FPSは未受理。
