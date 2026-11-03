# GPU frame の私有コピーと検査証明

GPU2 の `RenderSceneFrame` 経路では、完全に検証された私有 frame から renderer 専用の入力コピーを作る。owner は、そのコピーの mesh と検証済み source の mesh を、順序、識別子、provenance、固定 topology 属性、全 vertex byte と全 index で比較する。Camera と budget の参照が source と同じで、source の private receipt が有効な場合だけ、既存の `ValidateOwned` の検査結果再利用を使う。instance 頂点の結果は、同じ私有 instance と mesh の同一性、および既存の World／Camera receipt または保守的 headroom の証明がある場合に限る。LOD 等で証明できない場合は従来の全頂点検査へ戻す。

mesh の payload・metadata が1つでも異なればその mesh の完全検査を行い、該当 instance の頂点も完全検査する。receipt がない、Camera や budget が異なる、配列の対応を証明できない場合は完全検査へ戻す。scene の形・容量、現 Camera、instance・material・binding・UI その他の値は従来どおり検査する。proof は exact な renderer 専用入力に結び付け、公開の mutable `ForwardFrameInput` や別入力を受理する入口は作らない。コピー比較から検査終了までは permanent owner が私有入力を所有し、worker のコピーは join 済みである。

同一 payload の検査結果を使う方式であり、非有限値・範囲・履歴・資源所有権の受理範囲は変えない。描画時の計時、GPU timestamp、倍率、Present mode や frames in flight の変更は含まない。
