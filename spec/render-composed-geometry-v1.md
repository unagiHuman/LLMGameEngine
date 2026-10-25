# 複数Geometryと追加Computeの明示profile v1

2026-10-14作成、2026-10-15更新。Vulkanの公開C# `RenderResourceProfile.ComposedGeometry` とColor Plan JSON schema31の容量・保存契約。既存 `ExtendedGeometry` の個別32Pass／6History内でも、複数Geometryと追加Computeのcombinedが40を超える構成を、明示opt-inへ分ける。2026-10-15のworld泡場と6個の局所抽出Geometryの構成で、ComposedGeometryだけcombined48→64へ変更した。旧profileを広げず、per-Shader、byte、有限値、owner検査を保持する。

今回の入口は[閉泡footprint](breaker-foam-footprint-v1.md)。30作者Pass＋6History＋2Geometry×3＝42となり、旧combined40へ収まらなかった。これはprofile選択の具体的な動機であり、任意のPass数やGPU性能を許可する契約ではない。

## 公開C#の選択

enumは `Engine.Rendering.Vulkan.RenderResourceProfile` の末尾に `ComposedGeometry` を追加する。既存 `Standard`／`Extended`／`ExtendedGeometry` の値と既定Standardを保持する。作者は次のいずれかで明示選択する。

```csharp
using Engine.Rendering.Vulkan;

// RenderAuthoringComposerのcallbackでは、宣言前に選ぶ。
composer.Resources.UseResourceProfile(RenderResourceProfile.ComposedGeometry);

// 直接ColorPipelineBuilderを使う入口。
var resources = new ColorPipelineBuilder(RenderResourceProfile.ComposedGeometry);
```

`RenderAuthoringComposer.Resources` は公開 `ColorPipelineBuilder`。`UseResourceProfile` は定義済みenumだけを受理し、Pass／buffer／Historyのいずれかを宣言した後の変更は `RENDER_RESOURCE_PROFILE_BEFORE_DECLARATIONS` で拒否する。profile未指定をComposedへ自動昇格させず、作者の宣言・JSONの選択を保持する。

## 有限容量と旧profile

| 作者profile | Pass | buffer | History | combined | graph resources | fixed reservation |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Standard | 16 | 16 | 4 | 17 | 64 | 18 |
| Extended | 24 | 24 | 4 | 32 | 96 | 18 |
| ExtendedGeometry | 32 | 32 | 6 | 40 | 128 | 0 |
| ComposedGeometry | 32 | 32 | 6 | 64 | 128 | 0 |

combinedは `passes.Count + images.Count + histories.Count + geometryInputs.Count×3`。個別Pass／buffer／History上限とgraph resource推定を別に検査する。ComputePairの追加出力、textures、History、Geometry、previous-world fallback、surface／Motion等は既存推定式で数え、combined64だけで受理としない。超過は既存 `COLOR_HISTORY_GRAPH_BUDGET` へphase、profile、count／limitの診断を付けて拒否する。

今回の131資源候補はcombined枠の拡張後も `GRAPH_BOUNDS` で拒否された。backend128を拡張せず、world／stateを1つのatlasとHistoryへ格納して収めた。限定Vulkan Build1／7.825秒、23runtime中21file再利用。新しい枠・GPU製品・失敗原本・画質判定は[流送場と局所形状の進捗](../plans/tidal-foam-eulerian-progress.md)を参照する。以下の2026-10-14の検査数は旧combined48時点の履歴であり、新枠全体の再認証ではない。

ComposedGeometryのfixed reservation0は、明示Geometry構成の作者資源推定を使う既存ExtendedGeometryの方針を継承する。source raster、lighting、attachment alias、診断資源は、完成backend graphを最初のDraw／History commit前に完全検査する。予約0をGPU resource検査の省略として扱わない。

backendには新しい無制限枠を追加しない。`RenderImageGpu` はComposedGeometryとExtendedGeometryを既存 `RenderGraphCapacity.ExtendedGeometry` へ写し、128resources／64Passを保持する。Standardは64／32、Extendedは96／48の既存backend枠のままである。

各Shaderの4096nodes／32Native／8resources、StorageBuffer budget、Deferred owned byte上限256MiB、所有・format・finite・clock検査は変更しない。ComposedGeometryを選んだだけでmemory budgetを増やしたり、implicit prune／resource aliasへ依存したりしない。

## JSON schema31と保存

公開保存入口は `ColorPipelineJson.Write(ColorPipelinePlan)`、読取入口は `ColorPipelineJson.Load(string path)`。JSONはpackage／textureの参照を持つbounded authoring manifestであり、portable Snapshot closureを新しく保証しない。

ComposedGeometryは既存schema31へ次を明示する。下記はmanifestのprofile部分の抜粋である。

```json
{
  "schemaVersion": 31,
  "resourceProfile": "ComposedGeometry"
}
```

writerはComposedGeometryまたはExtendedGeometry、あるいはGeometryPreviousWorldを持つplanへschema31を選ぶ。Standard以外はenum名を `resourceProfile` へ書く。既存profileのenum値、旧featureによるschema選択、他の宣言のserial形式を保持する。

readerはschema1〜31の既存範囲と定義済みprofileを検査する。version<31でExtendedGeometry／ComposedGeometryを指定したmanifestは `GEOMETRY_PREVIOUS_WORLD_JSON_VERSION` で拒否する。schema31のcanonical条件は `UsesGeometryPreviousWorld || profile==ExtendedGeometry || profile==ComposedGeometry` であり、schema31であることとこの条件が一致しなければ同じcodeで拒否する。ComposedGeometryにGeometryPreviousWorldを必須とせず、profile自体がschema31を選ぶ理由となる。

resourceProfile省略は従来どおりStandard、未知のenum名は `RENDER_RESOURCE_PROFILE`。profileを読んだbuilderで同じ容量・writer・History・Geometry・deferred契約を検査し、serialized profileを別のprofileへ黙って置き換えない。schema31の追加branchで旧Standard／Extended planを自動変更しない。

## 複数Geometryの検査receipt

`GeometryComputeGpu.BatchedGeometryReceipts` は、profileがExtendedGeometryまたはComposedGeometryで、GeometryInputsが2以上の時だけ既存receipt集約を使う。profileのor条件とcount条件の双方を要求する。1Geometryや他profileの既存経路は保持する。

集約するのはreceipt schedulingであり、各streamのguard、safe stream、16byte flag／readback、失敗identity、completed Fence検査を削除しない。finite geometryとprevious World、成功後のHistory commit、失敗候補の旧owner保持を継承する。複数Geometryを一つの未検査streamへ結合するAPIではない。

## 対象製品と確認範囲

今回のSource変更はVulkanの `RenderImageResources.cs`、`RenderImageGpu.cs`、`ColorPipelineJson.cs`、`GeometryComputeGpu.cs` の限定4file。ComposedGeometry用の限定Vulkan v8 Buildは37.59秒、警告0／error0で成功し、本工程Engine Build1へ数える。C# enum/API、schema31のexplicit parse／serialize branch、property patternと旧数値を静的に照合した。

同じ23製品を使った[独立CPU fixtureの28条件](../artifacts/shoreline-quality-20261012/composed-geometry-profile-cpu-v1/receipt.json)で、enum0／1／2／3、4profileのToneMap Planのcanonical JSON往復、schema1／11／31／31、Composed schema30・未知profile・宣言後profile変更の拒否を実確認した。fixture Build3.74秒、警告0／error0、追加Engine Build0／GPU0。前後の製品hashを照合した。

この限定検査をJSON全構成の実round-trip、全profileのGPU成功、全Target／SDK／全root、GPU速度／60FPSの認証へ数えない。closed-foam候補の実Cook／GPU／画質は[footprint進捗](../plans/breaker-foam-footprint-progress.md)の最終Sourceと製品で確認する。既存ExtendedGeometryの成功数を新profileへ付け替えない。
