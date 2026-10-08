# 物理Queryの制作API

2026-10-07の「Queryの使いやすさを実装」に対応する公開C#の追加。W43／A11の既存[Query v7](physics-query-filter-v7.md)の判定を便利な入口へ接続する。新しい数値profileや保存形式は追加しない。

## Worldから読む

```csharp
using Engine.Core.Numerics.Prototypes;
using Engine.Physics;

var query = world.Queries;
var origin = new PhysicsVector3(0, Fix64.Scale, 0);
if (query.TryRaycast(origin, -PhysicsVector3.UnitY,
    Fix64.FromInt64(8), out var ground, RigidQueryFilter.Solid()))
{
    var distance = ground.Distance; // Fix64、metres
    var collider = ground.TargetId;
    var normal = ground.Normal;
}

var volume = RigidQueryShape.Sphere(origin, Fix64.Parse("0.25"));
bool occupied = query.CheckOverlap(volume, RigidQueryFilter.Solid());
var overlaps = query.OverlapAll(volume);
var step = new PhysicsVector3(Fix64.Scale / 16, 0, 0);
bool blocked = query.TryShapeCast(volume, step, out var obstacle,
    RigidQueryFilter.Solid());
```

`RigidPhysicsQueries`の入口は次のとおり。`filter`省略はv7のLayer1／Maskall／Triggerを含む挙動を維持する。

|用途|API|
|---|---|
|全Ray hit|`RaycastAll(origin, direction, Fix64 maximumDistance, filter)`|
|最近傍Ray hit|`TryRaycast(origin, direction, maximumDistance, out hit, filter)`|
|Ray hitの有無|`AnyRaycast(origin, direction, maximumDistance, filter)`|
|全overlap／有無|`OverlapAll(shape, filter)`／`CheckOverlap(shape, filter)`|
|全Cast hit／最近傍／有無|`ShapeCastAll(shape, translation, filter)`／`TryShapeCast(shape, translation, out hit, filter)`／`AnyShapeCast(shape, translation, filter)`|
|既存bufferへ結果を書く|`WriteRaycast(..., Span<RigidQueryHit> destination, filter)`／`WriteOverlap(shape, destination, filter)`／`WriteShapeCast(shape, translation, destination, filter)`|

`RigidQueryShape`はID・質量・速度を必要としないimmutableな形状とpose。`Sphere(center, Fix64 radius)`、`Box(center, PhysicsVector3 halfExtents, PhysicsQuaternion? orientation=null)`、`Capsule(center, Fix64 radius, Fix64 halfHeight, PhysicsQuaternion? orientation=null)`を用意する。Boxは半寸法、Capsuleはlocal Yの中心線の半長で、Capsule全高は `2*(halfHeight+radius)`。省略姿勢はIdentity。radius／Box半寸法は1/8〜4m、Capsule半中心線は0〜4m。任意の形状縮小や姿勢の暗黙補正はしない。

`FromBody(ContactBody)`は既存のgeometryとposeを取り込み、Compoundのchild IDやlegacy表現を保持する。元BodyのID・質量・速度・角momentum・static／kinematic指定はQueryへ持ち込まない。自己除外を自動で行わず、Filterで明示する。

`RigidQueryFilter.Solid(layer=1, mask=all)`はTriggerを除外、`IncludingTriggers(...)`は含む。`Excluding(sourceId, layer=1, mask=all, includeTriggers=false)`は既存Colliderの自己とdisabled pairを除外する。sourceのmetadataをqueryのLayer／Maskへ自動転写しない。無効Layer／未知sourceはhitの有無に関係なく拒否する。numeric Worldのsource IDは現在のCollider IDであり、ECS寿命の検査には下記の所有Queryを使う。

## Entityを結果から得る

`MutableRigidSession`、`MutableControllerSession`、`EditableControllerSession`、`LocomotionControllerSession`、`IntegratedControllerSession`、`RoutedControllerSession`、`CoupledControllerSession`は `PhysicsQueries` を公開する。実ECSを持つSample／生成SDK9の `PhysicsControllerGame.PhysicsQueries` も同じAPIを使う。

```csharp
using Engine.Physics.Session;

var query = session.PhysicsQueries; // game.PhysicsQueriesも同じ型
var filter = query.Excluding(actorEntity, RigidQueryFilter.Solid());
if (query.TryRaycast(origin, -PhysicsVector3.UnitY,
    Fix64.FromInt64(8), out var ground, filter))
{
    var entity = ground.Entity;       // UUID
    var handle = ground.Handle;       // index＋generation
    var tick = ground.Tick;           // 照会した確定SceneのTick
    var geometry = ground.Geometry;   // v7の全識別子・raw hit
}
```

`EntityPhysicsQueries`はWorldと同名のAll／Try／Any／Check／Writeを公開し、戻りは `EntityQueryHit`、bufferは `Span<EntityQueryHit>`、filterは `EntityQueryFilter`。Body・Plane・Meshを同じ現在ECSからUUID／完全handleへ対応させる。子形状／triangleごとのhitをroot Entityへ集約・重複除去せず、v7の順序を保持する。

`Owner(entity)`が返す `PhysicsQueryOwner(Entity, Handle, ColliderId)`を `new EntityQueryFilter(Collision: filter, Source: owner)`へ渡せる。`Excluding(entity, collision=null)`はそのtokenを現在ownerから取得する。collision省略時はv7同様Triggerを含むので、障害物だけを見る場合は `RigidQueryFilter.Solid()`を明示する。各Query開始時にSourceのUUID／index／generation／Collider IDを照合し、削除・ID再利用後のtokenを拒否する。`Collision.SourceId != 0` は `ENTITY_QUERY_SOURCE_TOKEN_REQUIRED`で拒否する。

`IsSameLifetime(owner)`は現在も同じ寿命が存在するかだけを返す。古いhitのPoint／Normalが今も有効であるとの保証ではない。Tickが同じでもRestoreや別branchのposeを同一と判断せず、必要なら再Queryする。tokenを別ownerへ渡すときも現在UUIDから取得し直す。

Session／Controller／Gameの入口は保持して使え、成功Step／Scene編集／Game Executeによるowner交換後も毎回最新の確定physics／ECS pairを一度解決する。Query用の完全Save／Load forkは作らない。保留中のBody編集・削除・Controller input・Joint／Material CASを投機適用せず、消費もしない。同期・直列呼び出しと既存busy拒否を維持する。

旧固定numeric Gameのpresentation mirrorは実ECSではないため、`SupportsEntityQueries=false`、Entity入口は `CONTROLLER_GAME_ENTITY_QUERY_REQUIRES_SCENE_OWNER`を返す。numeric Worldの `Queries` は引き続き利用できる。新codecへの移行や旧保存の書換えはしない。

## 件数・順序・診断

Writeの戻りは `RigidQueryWriteResult(TotalCount, WrittenCount)` と `Overflow`。容量不足なら整列済みの先頭だけを書き、完全なTotalCountを返す。空bufferでも全件数を返す。tailは変更しない。全Query・Entity対応が成功してから書き込むため、無効入力や証明不能Castでbufferを途中まで変更しない。通常のTryがhitなしの場合はfalseとdefault hitを返す。

**現在はAll／Try／Any／Writeの内部で全hit配列を確保する。NonAllocやearly-exit性能を保証しない。** 最近傍だけが得られても、後続の未証明形状を無視して成功にしない。v7の8192hit上限と全判定の拒否を維持する。

Rayは0〜64m、位置と端点は各成分±1024m。並進Castは各成分±1/8m、回転Castは未対応、Cast姿勢のsquared norm誤差は8raw以内。形状工場の姿勢許容64rawをCast時に自動補正して通さない。非initial Castは4096rawの近接帯、厳密な任意長first TOIではない。Ray／CastはFraction→target ID→child→triangle→source child→feature、OverlapはIDからの既存決定順。初期insideのNormalは0、OverlapのPoint／Normal／Distance／Fractionは0で、侵入距離やMTDを表さない。

Game／SDK9の `StateInspectJson().queries` とConsoleの `Controller.state.queries` にgeometry／convenience契約、Entity対応、形状、collector、単位、Ray／Cast／hit上限、内部allocationと近接帯を表示する。保存Stateや入力tapeへQuery履歴を追加しない。

対象確認は[進捗](../plans/physics-query-usability-progress.md)。長距離／回転Cast、NonAlloc collector・早期打切り、一般性能、専用Query UI・CLI操作、他Runtime／Targetの正式受入は後続。
