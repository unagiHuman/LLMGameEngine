# named 方向付き影の値更新：調査メモ

`RenderDirectionalShadow.HasSameLayout` は ID・scene・light・方向・単一／cascade・filter・cascade の順序／ID／サイズを同一とする。射影行列、bias、PCF と、cascade の selection view・split・blend は同じ layout で更新できる。`WithProjection`／`WithCascades` は元の方向を保つ。サイズや cascade 数が変わらない方向変更そのものが画像の再確保を必須にするという証拠はない。一方、constructor は射影の深度方向と光方向の一致を検査し、camera や方向の変更後の cascade 範囲は明示的な再 fit と被写体範囲の検討が必要。

既存 `SetDirectionalShadowValues` は元の shadow を持つ material・GBuffer lighting・color pass の binding と保持中 plan を検証し、GPU buffer の値を更新するが、照明の `RenderLighting` の方向は同時に変えない。material と GBuffer はそれぞれ光と影の方向一致を必須とする。逆に既存の `SetDeferredSceneLights`／`SetDeferredLightingBatch` は現行の shadow binding を使って検証するので、光を先に変えても矛盾する。雲の地面影では cloud medium の sun 方向と幾何影も照合する。独立 owner が同じ ID を使う場合も拒否される。ゲームが一般 uniform や独自 graph に複製した方向まで自動推定する契約はない。

したがって現行 setter の方向一致だけを外す実装は、整合性と候補失敗時の旧状態保持を保証できず採らない。新規の明示的な一括値候補として、作者が変更する shadow・対応する各 light binding・依存する cloud／uniform 値を指定し、固定の所有者と資源形状、全 cascade の新射影、変更先すべての閉包を先に検証したうえで、旧 GPU byte を保持して一度の fence 後に適用し、失敗を復元して owner・revision・History を保つ設計を次に検討する。独自 graph の依存値をどこまで表明し検査できるか、shared／standalone owner・material・deferred output／layer の対応、NativeAOT・連続 frame・失敗・全回収の確認が残る。値のみの新 API が原理的に不可能と断定するものではない。今回は方向を毎 frame 更新する新経路・その frame 時間と確保数は未実装・未計測。

根拠 source：`src/Engine.Rendering/RenderDirectionalShadowValues.cs`、`RenderDirectionalShadow.cs`、`MaterialBindingAuthoring.cs`、`GBufferLightingShader.cs`、`src/Engine.Rendering.Vulkan/DirectionalShadowValuesGpu.cs`、`DeferredLightingReload.cs`、`CloudGroundShadowAuthoring.cs`。変更対象はコードではなく調査のみ。
