using System.Numerics;
using Engine.Assets;
using Engine.Core.Numerics.Prototypes;
using Engine.Gameplay;
using Engine.Gameplay.Scene;
using Engine.Physics;

if(args.Length!=1)throw new ArgumentException("new-output");string output=Path.GetFullPath(args[0]);GameFormat.NewDirectory(output);int checks=0;
void Check(bool ok,string name){if(!ok)throw new Exception(name);checks++;Console.WriteLine("PASS "+name);}
void Bad(string code,Action action){try{action();throw new Exception("ACCEPTED "+code);}catch(GameException e)when(e.Code==code){Check(true,code);}}
const long S=Fix64.Scale;var atlas=TilemapSamples.Atlas();var tiles=TilemapSamples.Tiles(atlas);var map=TilemapSamples.Map(tiles);
Check(map.Count==800&&map.Layers.Count==3,"sparse map owns 800 cells across three layers");
var camera=new Camera2D(new(0,1),8);var frame=map.Build(camera,1280,720,480);
Check(frame.Draws.Count==28&&frame.CandidateCellsVisited<map.Count,"only camera-near cells consume the bounded visible display list");
Check(frame.Draws.Last().Cell.Handle.Cell.Layer=="decor","layer order determines painter order");
var negative=map.WorldToCell("ground",new(-1,-1));Check(negative.X==-1&&negative.Y==-1,"negative raw coordinates use floor rather than truncation");
Check(map.ScreenToCell("decor",camera,camera.WorldToScreen(new(-0.25f,2.5f),new(0,0,1280,720)),new(0,0,1280,720))==new TilemapCellKey("decor",-1,2),"screen selection resolves the same signed orthogonal grid");
Check(map.WorldToCell("ground",new(-S,-S))==new TilemapCellKey("ground",-1,-1),"negative cell boundary remains exact");
var bounds=map.Bounds(new("ground",-2,-1));Check(bounds.Min==new PhysicsVector2(-2*S,-S)&&bounds.Max==new PhysicsVector2(-S,0),"cell bounds share exact fixed grid edges");
var bake=map.BakeCollision(TilemapSamples.Scope);Check(bake.Colliders.Count==7&&bake.Regions.Sum(r=>r.WidthInCells)==24,"solid rows merge into bounded boxes and trigger remains a separate cell");
Check(map.BakeCollision(TilemapSamples.Scope,mergeSolidRows:false).Colliders.Count==24,"explicit unmerged bake preserves one collider per solid or trigger cell");
Check(bake.Regions.Where(r=>r.Layer=="ground"&&r.Y==-1).Select(r=>r.WidthInCells).SequenceEqual([8,8,4]),"horizontal merge never exceeds the native eight metre full width");
var physics=Physics2DScene.Create([TilemapSamples.Character(),..bake.Colliders]);bool wall=false,jump=false,land=false;var kinds=new HashSet<TriggerEventKind>();var trace=new List<string>();
for(int i=0;i<210;i++)
{
    physics.SetInput(physics.Character,new(S/32,i==5));var step=physics.Step();if(i==5)jump=!step.Character.Grounded;if(i>5&&step.Character.Grounded)land=true;
    foreach(var e in step.Triggers)if(bake.TryGetRegion(e.A.Entity,out _)||bake.TryGetRegion(e.B.Entity,out _))kinds.Add(e.Kind);
    wall|=step.Hits.Any(h=>bake.TryGetRegion(h.Target.Entity,out var region)&&region.X==2);var p=physics.Get(physics.Character).Position;trace.Add($"{physics.Tick}:{p.XRaw}:{p.YRaw}:{step.Character.Grounded}:{string.Join(',',step.Triggers.Select(e=>e.Kind))}");
}
Check(jump&&land&&wall&&physics.Get(physics.Character).Position.XRaw<2*S,"baked tile colliders support jump landing and wall stop");Check(kinds.SetEquals([TriggerEventKind.Enter,TriggerEventKind.Stay,TriggerEventKind.Exit]),"trigger tile emits the full lifecycle through real fixed physics");
var old=map.Resolve(new("decor",-6,2));string accepted=map.ToJson();long revision=map.Revision;
Bad("TILESET_MISSING",()=>map.Apply([new(new("decor",-6,2),"brick"),new(new("decor",-5,2),"missing")]));Check(map.ToJson()==accepted&&map.IsAlive(old)&&map.Revision==revision,"failed edit batch retains all cells handles and revision");
Bad("TILEMAP_DUPLICATE_EDIT",()=>map.Apply([new(new("decor",-6,2),null),new(new("decor",-6,2),"arrow")]));
Check(!map.SetCell(new("decor",-6,2),"arrow")&&map.Revision==revision,"an identical edit is a quiet no-op");
map.SetCell(new("decor",-6,2),"arrow",new(3,true,true));Check(!map.IsAlive(old)&&bake.IsCurrent(map),"artwork transform retires its cell handle without changing collision semantics");
map.SetLayer(new("ground",Visible:false));Check(bake.IsCurrent(map)&&map.BakeCollision(TilemapSamples.Scope).Colliders.Count==7,"invisible ground still contributes collision independently of camera");
map.SetLayer(new("ground",Visible:false,CollisionEnabled:false));Check(!bake.IsCurrent(map)&&map.BakeCollision(TilemapSamples.Scope).Colliders.Count==1,"explicit collision-layer disable invalidates the previous bake");
map.Restore(accepted,[atlas]);Check(map.ToJson()==accepted&&!map.IsAlive(old),"full restore retains canonical content and retires all previous handles");
Bad("TILEMAP_JSON_FORMAT",()=>map.Restore(accepted.Replace("\"schema\":1","\"schema\":1,\"schema\":1"),[atlas]));Check(map.ToJson()==accepted,"malformed restore retains the accepted complete map");
Bad("TILESET_ATLAS_MISSING",()=>TilemapMap.FromJson(accepted,[]));
var loaded=TilemapMap.FromJson(accepted,[atlas]);Check(loaded.ToJson()==accepted&&loaded.CollisionSha256==map.CollisionSha256,"descriptor restores atlas frames grid layers and cell transforms");
Bad("TILEMAP_STALE_HANDLE",()=>map.Get(loaded.Resolve(new("ground",0,-1))));
Check(loaded.BakeCollision(TilemapSamples.Scope).Colliders.Select(c=>c.Entity).SequenceEqual(bake.Colliders.Select(c=>c.Entity)),"collision entity identities are stable across save and load");
Bad("TILEMAP_COLLISION_CAPACITY",()=>map.BakeCollision(TilemapSamples.Scope,6));Bad("TILEMAP_VISIBLE_CAPACITY",()=>map.Build(camera,1280,720,10));Check(map.ToJson()==accepted,"draw and physics budget rejection leave source state intact");
var dense=new TilemapMap(new(default,new(S,S)),tiles,[new("dense")],Enumerable.Range(0,1024).Select(i=>new TilemapCellEdit(new("dense",i%32,i/32),"arrow")));
Bad("TILEMAP_VISIBLE_CAPACITY",()=>dense.Build(new(new(16,16),40),1280,720));Check(dense.Build(new(new(2,2),3),1280,720).Draws.Count<64,"a large source can still build a small camera view after overflow");
Bad("TILEMAP_GRID",()=>new TilemapMap(new(default,new(S+1,S)),tiles,[new("layer")]));Bad("TILEMAP_TRANSFORM",()=>map.SetCell(new("decor",0,0),"arrow",new(4)));Bad("TILEMAP_COORDINATE",()=>map.SetCell(new("decor",65536,0),"arrow"));
Bad("TILEMAP_LAYER_MISSING",()=>map.SetCell(new("missing",0,0),"arrow"));Bad("TILEMAP_EDIT_CAPACITY",()=>map.Apply(Enumerable.Repeat(new TilemapCellEdit(new("decor",0,0),"arrow"),4097)));
var selection=new TilemapMap(new(default,new(S,S)),tiles,[new("low"),new("top",1)],[new(new("low",0,0),"brick"),new(new("top",0,0),"arrow")]);
var edge=new TilemapMap(new(default,new(S,S)),tiles,[new("edge")],[new(new("edge",0,0),"brick")]);var close=new Camera2D(new(0.5f),2);var vp=new Engine.Rendering.ScreenViewport(0,0,400,400);
for(int q=0;q<4;q++)for(int fx=0;fx<2;fx++)for(int fy=0;fy<2;fy++)
{
    var transform=new TilemapCellTransform(q,fx!=0,fy!=0);selection.SetCell(new("top",0,0),"arrow",transform);var selected=selection.Build(close,400,400);
    Vector2 At(Vector2 source){if(fx!=0)source.X=1-source.X;if(fy!=0)source.Y=1-source.Y;source=q switch{1=>new(source.Y,1-source.X),2=>Vector2.One-source,3=>new(1-source.Y,source.X),_=>source};return close.WorldToScreen(new(source.X,1-source.Y),vp);}
    var marker=selected.HitTest(At(new(0.0625f)),true);var transparent=selected.HitTest(At(new(0.9f)),true);
    Check(marker?.Cell.Cell.Layer=="top"&&marker.Alpha==1&&Vector2.Distance(marker.SourceNormalized,new(0.0625f))<0.00001f&&transparent?.Cell.Cell.Layer=="low",$"quarter/flip {q}/{fx}/{fy} shares raster mapping with alpha selection");
    edge.SetCell(new("edge",0,0),"brick",transform);Check(edge.Build(close,400,400).HitTest(close.WorldToScreen(new(0,0.5f),vp),true)?.Alpha==1,$"included cell edge survives quarter/flip {q}/{fx}/{fy}");
}
Bad("TILEMAP_PICK",()=>map.ScreenToCell("decor",camera,new(-1,0),new(0,0,1280,720)));
var full=new TilemapMap(new(default,new(S/4,S/4)),tiles,[new("full")],Enumerable.Range(0,TilemapMap.MaximumCells).Select(i=>new TilemapCellEdit(new("full",i%256,i/256),"arrow")));
Check(full.Count==65_536&&full.Build(new(new(0.5f),1),1280,720).Draws.Count<64,"65536 source cells retain a small camera display within the original quad budget");
string fullHash=full.ContentSha256;Bad("TILEMAP_CAPACITY",()=>full.SetCell(new("full",256,0),"arrow"));Check(full.Count==65_536&&full.ContentSha256==fullHash,"capacity rejection preserves a full map");
var farSolid=new TilemapMap(new(default,new(S,S)),tiles,[new("far")],[new(new("far",2048,0),"brick")]);Check(farSolid.Build(camera,1280,720).Draws.Count==0,"far solid tile is outside this camera");Bad("TILEMAP_COLLISION_BOUNDS",()=>farSolid.BakeCollision(TilemapSamples.Scope));
var sensors=new TilemapMap(new(default,new(S,S)),tiles,[new("sensors")],Enumerable.Range(0,64).Select(x=>new TilemapCellEdit(new("sensors",x,0),"sensor")));Bad("TILEMAP_COLLISION_CAPACITY",()=>sensors.BakeCollision(TilemapSamples.Scope));
Check(TilemapTileSet.FromJson(tiles.ToJson(),[atlas]).ToJson()==tiles.ToJson(),"tileset descriptor retains atlas identity color and collision filters");
bool threadRejected=false;var worker=new Thread(()=>{try{_=map.Count;}catch(GameException e)when(e.Code=="TILEMAP_THREAD"){threadRejected=true;}});worker.Start();worker.Join();Check(threadRejected,"map mutations and observations have one owner thread");
File.WriteAllText(Path.Combine(output,"map.json"),map.ToJson());File.WriteAllText(Path.Combine(output,"tiles.json"),tiles.ToJson());File.WriteAllText(Path.Combine(output,"atlas.json"),atlas.ToJson());File.WriteAllBytes(Path.Combine(output,"physics.bin"),physics.Save());File.WriteAllText(Path.Combine(output,"trace.txt"),string.Join('\n',trace));
Console.WriteLine($"Tilemap: {checks} checks passed.");
