# 岸際一本の波：泡形状の根本再制作

2026-10-14。[実写参照台帳](../spec/shore-foam-lab-reference.md)。旧 Tidal Cove の画質調整とは別の小さな制作 Scene を作り、先端・孔縁の実形状と後方の接続／破断を比較する。標準 C# の作者コードから公開 Scene／Material／Shadow／Pass を使う。画質の受理前に全景へ統合しない。

## 判断の基準

実画素を今回閲覧した主参照は、Eleana Melidis の [Pexels 水際写真](https://www.pexels.com/photo/close-up-of-foam-on-sea-shore-19487606/)。既存の [保存済み写真](../artifacts/shoreline-quality-20261012/reference-pexels-waterline.jpg) を使用し、新たな遠隔媒体の取得はしていない。写真の前縁の丸い白 body、後方の太さが異なる枝、濡れ砂が見える開口と比較する。尺度／光／Camera が異なるため RGB 差や実寸一致を認定しない。

実写動画はブラウザーの起動障害で新規閲覧できていない。Pexels 4107141 の過去工程で記録された player 時刻と形状観察は参照台帳に限定継承を明記した。新規の時間追跡、孔 identity の実写追跡や速度認証へ付け替えない。

## 試作と不受理

| 候補 | 実結果 | 判断 |
| --- | --- | --- |
| CPU v1 | ゲーム Compile で `ReuseInput` が受理済み DLL に存在しないことを検出。検査コード自身の hash メンバー名と未使用変数も誤り | 公開 `Input` へ修正。Engine Build と数えない。原本は `cpu-v1` |
| CPU v2 | 実形状 38,588 頂点／231,996 indices で既存 index 上限を超過 | 上限を変更せず格子を 160×112 に縮小。初期の下端 crop も修正 |
| GPU v1 | C# Compile 成功、初回 Draw で `TEMPORAL_NOT_CONFIGURED`、Present 0。共有退役の cleanup failure も記録 | History／Motion を宣言しない構成にも自動 Reset を要求する Engine 不具合。失敗と cleanup 原本を保持 |
| GPU v2 | 1080p、300 Present、通常画像転送 0、cleanup failure なし | 実 90／144／210 Capture は、均一な白板に楕円孔を抜いたゴム状の外観。3 画質条件は不受理。砂と泡の共通細縞も残る |

GPU v2 の [実 90](../artifacts/shore-foam-rebuild-20261014/close-v2/consumer/aureole-90.png)、[144](../artifacts/shore-foam-rebuild-20261014/close-v2/consumer/aureole-144.png)、[210](../artifacts/shore-foam-rebuild-20261014/close-v2/consumer/aureole-210.png) は受理画像ではない。実孔の壁が存在することだけで自然な泡と扱わない。

## 基盤修正と限定確認

`RenderPipeline` の自動 Reset を、設定済み Motion または Color History がある場合へ限定した。明示 Reset の拒否や、History ありの既存経路を変更しない。受理済み 256 input のうち当該 1 file の 1 guard だけを新しい凍結 source へ適用し、Vulkan を限定 Build。9.9495 秒、警告 0／error 0、DLL／PDB 2 file を替え、他 21 runtime file を再利用。[Build 原本](../artifacts/shore-foam-rebuild-20261014/build-no-history-v1/build.json)。GPU v2 はこの製品で、History を追加せずに描画した。

CPU v3／v4／v5 は 0／.8／1.5／2.5／3.8／6／8／9.6 秒の実 C# Mesh を確認。活動中の indexed edge はすべて 2 回接続。0 秒の非表示 placeholder は 3 頂点の三角形であり、閉 volume の確認対象から除外する。一部の輪郭で極小三角形が 2〜8 件あり、全 triangle が非退化とは主張しない。孔の空間候補と距離専用経路による削減後も、同 8 clock の vertex／index hash が CPU v3 と一致。[CPU v5 原本](../artifacts/shore-foam-rebuild-20261014/cpu-v5/result.json)。単回の CPU 待ち時間を GPU 時間や安定 FPS と扱わない。

## v3〜v5：実画面を使った制作

| 候補 | 実結果 | 画質判断 |
| --- | --- | --- |
| Shadow on／off | 同じ v2 形状・4.8 秒で各 12 Present。Off 初回は Light が Shadow を要求して拒否、別候補で正しく無効化 | 細い平行縞は Shadow の自己遮蔽だった。On／Off で原因を分離し、照明の符号は変更しなかった。最終は 3.2 m／2048／補間 radius 0 と bounded receiver offset |
| GPU v3 | 正の不等 cell 網、150 Present | 多角形の針金網と長い粘土状の棒になった。輪郭方式の変更だけでは自然さが得られず、不採用 |
| GPU v4 | 写真由来の初期密度・実開口・局所厚み、150 Present | 不規則な先端と後方の枝はつながったが、白い粘土／薄片、共通の濡れが不足 |
| GPU v5 | v4 の共通 chart を保持し、後方の排水・薄化、微細光学、濡れ砂を調整。Close／Side 各 150 Present | 写真由来の一波制作試作として先端体積と枝の局所改善だけ受理。大 body の白ゴム／雪状外観、後方の板状小片と自然な破断は未達 |

初期形状は、主参照写真の crop `[0,180,563,380]` から白色密度を抽出し、256×128 の density と signed edge 推定値へ変換した。写真を画面に貼り付ける方法ではなく、作者用の初期場として標準 C# の圧縮数値データを読む。[生成・出典 receipt](../artifacts/shore-foam-rebuild-20261014/guide-receipt.json)。作者は Eleana Melidis、Pexels License。2.2×.80 m は作者が設定した寸法で、写真の実寸・厚み・流速の復元ではない。8 近傍距離は推定値であり、exact Euclidean distance と扱わない。

同じ material chart から密度・輪郭・年齢・排水を求め、192×160 の格子を三角形 clipping し、top／bottom と丸い外壁・孔壁を閉じる。輪郭の侵食は 2〜10 mm の局所排水から生まれ、色を消すだけではなく実形状を変える。後方の高さも age と密度で減らす。共通 `WaterHeight`／`SandHeight` の seat、現在と過去の Front からの `Wetness` を砂色・roughness へ渡す。10 秒の作者イベントを明示的に再演する。二相流体や空気量の保存ではなく、出生 chart の補間を使った作者モデルである。

微細光学は同じ chart の二つの不等 site 帯域から最大 0.6 mm の bounded Normal proxy、cavity、roughness を作る。Fragment footprint で弱める。実 Geometry の厚み・孔・輪郭を置き換えない。現在の泡は Opaque PBR で、密度・厚みからの透過や濡れた孔縁の光学は未接続。このため小さい薄片も白く硬く残ることが、実画面の不自然さの一因と考えられる。

## 最終入力と限定確認

最終は `candidate-v5`、7 入力の SHA256 `85d78d38f643d6407be07417a6f311cca772e6dd80401ff08d27adb4838c0e50`。現在の 6 C#／manifest、凍結 source と runtime 23 file を hash 照合した。[凍結 receipt](../artifacts/shore-foam-rebuild-20261014/candidate-v5/receipt.json)。Live 内部 compiler hash は別の算出法であり、上記の recipe hash と混同しない。

[CPU v9](../artifacts/shore-foam-rebuild-20261014/cpu-v9/result.json) は 8 clock の実 C# Mesh、有限／単位 Normal、同 clock 再生成 hash を確認。活動中の 7 clock の indexed edge はすべて 2 回接続。標本最大 25,046 頂点／149,700 indices、厚み最大約 22.12 mm。0 秒の非表示 3 頂点 placeholder は閉 volume から除外。極小 triangle は最大 11 件（cross² < 1e−18）残る。全時刻の予算上限・全 triangle 非退化・GPU 有限 readback の認証へ拡大しない。現在 source とは行末正規化を除き同じ本文である。

最終の [Close](../artifacts/shore-foam-rebuild-20261014/close-v5/live.json)／[Side](../artifacts/shore-foam-rebuild-20261014/side-v5/live.json) は同じ source・runtime で各 150 Present。1920×1080 producer の実 Capture、1440×810 consumer の実 Present、通常 imageReadback／CPU imageTransfer 0。両 run の failure／cleanup failure なし、native object／allocation 0、共有 handle 全閉鎖。作者 clock は約 10 秒、実行速度と別。History／Motion は 0 であり、既存 Tidal の 6 History と付け替えない。[集約・照合](../artifacts/shore-foam-rebuild-20261014/completion-v5.json)／[保存点](../artifacts/shore-foam-rebuild-20261014/latest-checkpoint.json)。

- [実 GPU 録画・近景](../artifacts/shore-foam-rebuild-20261014/close-v5/recording/wave.gif)：実 Capture の縮小、作者 clock の再生。計測 FPS ではない。
- [実写と実 Capture の比較表](../artifacts/shore-foam-rebuild-20261014/comparison-v5/comparison.png)：写真原本・使用 crop・寄せ／滞留／引き／横角度。原本画素の crop／縮小とラベルだけ。光・尺度・Camera が違うため RGB match ではない。
- 操作用起動は `run.ps1 -Name demo-v5 -Stage candidate-v5 -View Close -Frames 0 -CaptureEvery 0 -AnimationStep 0`。Free Camera の WASD／右マウス／Q/E／Shift／F。独立した書き換え用 source copy を使い、凍結原本は保持する。

NoProfile で GPU 時間／60 FPS は未認証。毎 clock の CPU 再 meshing と 3 Mesh 更新があるため、高速化済みの本海 Scene と同等の performance は主張しない。

## 残る制作課題と順番

工程 1 の参考品質は未完で、全景統合／沿岸部品化／自動画像修正へは進めない。斜め画像の先端体積・不規則な孔／枝は局所受理したが、以下の三項目を次の制作対象とする。

1. 同じ密度・厚みを泡の透過／白さ・水の反射・濡れ縁へ接続する。薄い残片を厚い先端と同じ不透明白材質にしない。大きい body の粗さも気泡の尺度と合わせる。
2. 後方の同一枝について、伸長→neck の細化→切断→残片を連続 Capture で追跡する。現在は孔／接続の増減と薄化までで、135 の横並びの薄片や自然な破断が不足している。
3. 実写動画を直接再生できる状態で時間比較する。現在の実写は静止写真と過去台帳の限定継承で、新しい動画の連続比較ではない。その後、近景の実気泡と全景への統合を判断する。

一本の Scene の起動と新方式の成立は確認できたが、三つの画質条件の完全受理・参考品質完成とは扱わない。
