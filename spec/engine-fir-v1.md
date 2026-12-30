# JS のモミとアドオンの解除

## 木

`engine modules add fir` は `fir.js` と、共通関数の `outdoor` を選ぶ。
`import {fir} from 'engine/fir'` の `fir({height:24, seed:1})` は地面を原点とする
`THREE.LOD`。引数は省略できる。高さは m 単位の目安で 0.1 以上、seed は有限数で整数推奨。
未知の指定は TERRAIN_SETTING、数値違反は TERRAIN_NUMBER。既存の pine は独立。

- 幹と樹冠の順で各段を作る。大枝の高さ、方角、たわみを共通にし、近くでは芯と折った小枝、
  中間では芯と少ない房、遠くでは大枝ごとに折った面を描く。樹皮と針葉の画像は全 seed で共有。
  clone は形と材質も共有する。単木は通常の three.js 照明で描く。距離は高さの 1.4 倍と 5 倍で切替。
- `terrain` の `land.plant` では原型の `userData.plantDefaults` から、投影半径の下限
  `pixels:[290,100,1.5]`、幹の当たり `solid:'post'`、影の段 `shadowLevel:2` を読む。
  利用側の pixels と solid が優先。指定のない原型は従来通り。風と天候は地形の更新に従う。
- `land.reveal` 中は枝先と枝の途中を視線に対して評価し、同じ枝の全頂点を同率で幹に寄せる。
  葉の透過判定、影と当たりは変えない。単木には地形の風と reveal は適用しない。
- [見本](../src/Samples.ThreeJs/js/pages/fir/src/index.js) は 1〜4 で木の下、広場、斜面、移動。
  T で昼と夕方。形状は `node eng/verify-js-fir.mjs`、画像の確認は [距離別の基準](render-distance-quality-review-v1.md)。

## ゲームから外す

分割配布のゲームで `engine modules remove <id>` を実行する。宣言と lock を照合し、ゲームの
排他中に直接選択から名前を除き、依存を解決し直す。消える依存も含めて既存の静的検査を通し、
成功時にだけ add と同じ退避・復旧付きの保存を使う。共有の取得物、ほかのゲーム、ソースは変更しない。
開いている開発窓は `engine dev update` で再起動する。

|拒否|理由|
|---|---|
|SDK_MODULE_DEPENDENCY|残るアドオンから要求される。要求元の名前を列挙する|
|SDK_MODULE_IN_USE|消える名前の使用が残る。リテラルの import・再公開・import() はファイルと行を示す。計算した名前は対象外|
|SDK_MODULE_NOT_SELECTED / SDK_MODULE_UNKNOWN|直接選択していない、または目録にない。配布 ZIP の削除は扱わない|
|SDK_MODULE_GAME / SDK_MODULE_UNAVAILABLE|ゲーム記録がない、または固定先がこの操作に未対応|

[配布の検証](../eng/verify-engine-modules.ps1) で解除前後のファイル、不要になる依存、共有依存、拒否時の旧記録を確認する。
