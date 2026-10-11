# 肉Sampleの品質を保つ処理再利用

2026-10-11。Windows CoreCLR／HDR Forwardの有限Sample。柔らかさは通常strain 4500／slice 1200、volume 70000、120Hz・6反復・4barrierを保つ。切断の候補、guard、分離、床と主肉AABBの接触、30連続frameの静止確認も保つ。[実装・測定の進捗](../plans/soft-meat-deadline-progress.md)。

## モデルとsurface

Faceの接続数は全入射を数え、非多様体を二つだけのFaceとして受理しない。SplitNodeFansはdense parent／epochと順序付きgroupで候補の列挙順・node生成順・remapを保つ。成功候補の公開と失敗時の旧状態保持は従来通り。

strain／volume complianceとrest情報を成功TopologyRevisionでcacheし、alphaはdt変更でも更新する。位置、変形gradient、lambdaは各制約で更新する。double除算と加算順を保ち、逆質量の乗算への置換や反復削減は行わない。

内部`UpdateSurface()`はrevisionごとのboundary Faceを再利用する。現在位置からwinding・退化判定・normalを毎回求める。内部配列は次の更新までの借用で、公開`ExportSurface()`は5配列を複製するためcallerの保持・書換えから独立する。

MeatSceneのvertex／index／UV streamも同期Drawまでの借用。Rest座標の順序をbytesで比較し、cut・winding・退化による並びの変更時にUVを更新する。現在normalをcache済みRest情報で代用しない。材質式・texture・tile・roughness・照明・描画解像度を減らさない。

Inspectは質量・rest体積・rest band・剛体fitのrest情報をrevisionで再利用する。現在の有限性・床・速度・変形・接触は毎回確認し、剛体fitの40反復と集計順を維持する。

## 描画側の所有と更新

Vulkanの非legacy Meshで、native vertex／index bufferとprivate比較snapshotの両方が新入力と厳密に同じ長さの場合だけ再利用する。旧GPU処理の完了後で、記録中のframeがない経路に限定する。長さが変わる入力とlegacyは従来の交換経路を使う。

入力spanからhashを計算し、vertex／index両Writeが成功した後にprivate比較bytesとhashを更新する。callerの配列を保持しない。Write失敗時のowner poison、不正入力時の旧状態保持、資源回収を維持する。この再利用を、任意の並行Mesh更新や別Targetの認証に読み替えない。

物理batchの完了・drain・観測は[Jobs契約](soft-meat-jobs-v1.md)を参照する。主測定ではPNG・latency・allocation・JobTimingを停止し、録画と診断を別runにする。frame処理の期限は1000/60msを使い、平均60Hzだけで全frameの合格としない。
