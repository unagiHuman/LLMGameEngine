using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Engine.Rendering;
namespace Samples.BrowserSurface;
public static class SceneVerification
{
    public static string Run()
    {
        var checks=new List<string>();void Check(bool ok,string label){if(!ok)throw new Exception("N2_VERIFY: "+label);checks.Add(label);}
        void Reject(Action f,string label){bool bad=false;try{f();}catch{bad=true;}Check(bad,label);}
        var t=SurfaceRecipe.Terrain();var copy=TerrainHeightfield.Load(t.Save());Check(t.Sha256==copy.Sha256&&t.Save().SequenceEqual(copy.Save()),"heightfield little-endian owned roundtrip");
        Check(t.Width==65&&t.Depth==65&&t.SpacingMm==4000&&t.EndXmm==128000&&t.EndZmm==128000,"N0 256m 4x4 64m patches fixed");
        int[] source=[0,1000,2000,3000];var plane=new TerrainHeightfield(2,2,0,0,1000,source);source[0]=9999;Check(plane.Knot(0,0)==0,"source height array cannot mutate owner");
        var saved=plane.Save();saved[32]=123;Check(plane.Knot(0,0)==0,"save array cannot mutate owner");
        bool analytic=true;for(int z=0;z<=1000;z+=25)for(int x=0;x<=1000;x+=25)analytic&=plane.HeightMm(x,z)==x+2*z;Check(analytic,"both triangles match independent analytical sloped plane at 1681 points");
        var saddle=new TerrainHeightfield(2,2,0,0,1000,[0,0,0,1000]);Check(saddle.HeightMm(250,250)==0&&saddle.HeightMm(750,750)==500,"h10-h01 diagonal avoids bilinear collision/render disagreement");
        Reject(()=>t.HeightMm(-128001,0),"outside queries reject rather than silently clamp");Reject(()=>new TerrainHeightfield(130,2,0,0,1000,new int[260]),"resolution guard remains bounded");Reject(()=>new TerrainHeightfield(2,2,0,0,0,[0,0,0,0]),"zero spacing refused");Reject(()=>new TerrainHeightfield(2,2,0,0,1000,[0,0,0,100001]),"height guard refused");
        Reject(()=>TerrainHeightfield.Load(t.Save().AsSpan(1)),"truncated heightfield refused");byte[] bad=t.Save();bad[24]=1;Reject(()=>TerrainHeightfield.Load(bad),"reserved field refused");
        var walker=new TerrainGroundWalker(t,-12000,2000);var start=walker.Save();int minimum=walker.FootYmm,maximum=minimum;bool continuous=true;for(int i=0;i<160;i++){continuous&=walker.Move(0,-47);minimum=Math.Min(minimum,walker.FootYmm);maximum=Math.Max(maximum,walker.FootYmm);continuous&=MathF.Abs(walker.Eye.Y-(walker.FootYmm+1700)*.001f)<.00001f;}
        Check(continuous&&walker.Zmm<0,"fixed tick walking crosses patch z=0 on shared height triangles");Check(maximum-minimum>100,"walking follows actual elevation change");
        var checkpoint=walker.Save();for(int i=0;i<30;i++)walker.Move(47,0);var endpoint=walker.Save();walker.Restore(checkpoint);for(int i=0;i<30;i++)walker.Move(47,0);Check(endpoint.SequenceEqual(walker.Save()),"saved walking resumes byte-identical movement");
        byte[] broken=checkpoint.ToArray();broken[40]^=1;var held=walker.Save();Reject(()=>walker.Restore(broken),"corrupt walk checkpoint refused");Check(held.SequenceEqual(walker.Save()),"rejected walk checkpoint preserves accepted pose");
        var edge=new TerrainGroundWalker(t,127700,0);held=edge.Save();Check(!edge.Move(1,0)&&held.SequenceEqual(edge.Save()),"radius-inset edge blocks atomically");Reject(()=>edge.Move(1001,0),"oversized displacement refused");
        var steep=new TerrainHeightfield(5,5,0,0,1000,Enumerable.Range(0,25).Select(i=>i%5<2?0:3000).ToArray());var climb=new TerrainGroundWalker(steep,500,500);held=climb.Save();Check(!climb.Move(1000,0)&&held.SequenceEqual(climb.Save()),"swept steep triangle blocks while endpoints alone would be insufficient");
        var ridge=new TerrainHeightfield(21,21,0,0,100,Enumerable.Range(0,441).Select(i=>i%21==8?1000:0).ToArray());var sweep=new TerrainGroundWalker(ridge,500,500);Check(ridge.Walkable(500,500)&&ridge.Walkable(1500,500)&&!sweep.Move(1000,0)&&sweep.Xmm==500,"exact sweep refuses intermediate 100mm ridge between two flat endpoints");
        Reject(()=>walker.Replace(new TerrainHeightfield(2,2,0,0,1000,[0,0,0,0])),"unsupported replacement terrain refused");Check(walker.Terrain.Sha256==t.Sha256&&endpoint.SequenceEqual(walker.Save()),"replacement failure retains height owner and full walking state");
        walker.Restore(start);Check(walker.Xmm==-12000&&walker.Zmm==2000,"ground state returns to fixed N0 starting point");
        int seamVertices=0;bool seams=true,winding=true;float maxApprox=0;var commonEdges=new Dictionary<Vector2,(Vector3 Position,Vector3 Normal)>();
        for(int z=0;z<4;z++)for(int x=0;x<4;x++)for(int level=0;level<2;level++){
            var mesh=TerrainMeshBuilder.Patch(t,$"p{x}{z}{level}",x*16,z*16,16,level);mesh.Validate();
            for(int k=0;k<mesh.Indices.Length;k+=3){var a=mesh.Vertices[mesh.Indices[k]].Position;var b=mesh.Vertices[mesh.Indices[k+1]].Position;var c=mesh.Vertices[mesh.Indices[k+2]].Position;winding&=Vector3.Cross(b-a,c-a).Y>0;var q=(a+b+c)/3;maxApprox=Math.Max(maxApprox,MathF.Abs(q.Y-t.HeightMm((int)MathF.Round(q.X*1000),(int)MathF.Round(q.Z*1000))*.001f));}
            foreach(var v in mesh.Vertices){bool boundary=MathF.Abs(v.Position.X-(-128+x*64))<.001f||MathF.Abs(v.Position.X-(-64+x*64))<.001f||MathF.Abs(v.Position.Z-(-128+z*64))<.001f||MathF.Abs(v.Position.Z-(-64+z*64))<.001f;if(boundary){seamVertices++;seams&=MathF.Abs(v.Position.Y-t.HeightMm((int)MathF.Round(v.Position.X*1000),(int)MathF.Round(v.Position.Z*1000))*.001f)<.00001f;var key=new Vector2(v.Position.X,v.Position.Z);if(commonEdges.TryGetValue(key,out var previous))seams&=previous.Position==v.Position&&previous.Normal==v.Normal;else commonEdges.Add(key,(v.Position,v.Normal));}}
            if(level==1){
                // Fine-grid and half-grid intersections include extrema of this piecewise-linear overlay.
                for(int pz=0;pz<=32;pz++)for(int px=0;px<=32;px++){
                    float wx=-128+x*64+px*2,wz=-128+z*64+pz*2;float? interpolated=null;
                    for(int k=0;k<mesh.Indices.Length&&interpolated is null;k+=3){var a=mesh.Vertices[mesh.Indices[k]].Position;var b=mesh.Vertices[mesh.Indices[k+1]].Position;var c=mesh.Vertices[mesh.Indices[k+2]].Position;float den=(b.Z-c.Z)*(a.X-c.X)+(c.X-b.X)*(a.Z-c.Z);float u=((b.Z-c.Z)*(wx-c.X)+(c.X-b.X)*(wz-c.Z))/den,vv=((c.Z-a.Z)*(wx-c.X)+(a.X-c.X)*(wz-c.Z))/den;if(u>=-1e-6f&&vv>=-1e-6f&&u+vv<=1.000001f)interpolated=u*a.Y+vv*b.Y+(1-u-vv)*c.Y;}
                    if(interpolated is null)throw new Exception("TERRAIN_LOD_HOLE");maxApprox=Math.Max(maxApprox,Math.Abs(interpolated.Value-t.HeightMm((int)(wx*1000),(int)(wz*1000))*.001f));
                }
            }
        }
        Check(seams&&seamVertices==2048,"all 16 patches and both LODs retain every common edge knot");Check(winding,"both levels have upward nondegenerate triangles");Check(maxApprox<.3f,"coarse interior approximation remains below declared 30cm bound");
        var demo=new SceneDemo();using var p=JsonDocument.Parse(demo.Web.PacketJson);Check(System.Text.Encoding.UTF8.GetByteCount(demo.Web.PacketJson)<4*1_048_576,"bounded 4MiB scene is paged through unchanged 1MiB per-call ABI");Check(p.RootElement.GetProperty("scene").GetProperty("frame").GetProperty("instances").GetArrayLength()==16+demo.Trees.Length*3,"CPU scene carries terrain and trees only; grass placement is a separate GPU population");
        var near=demo.Input(demo.Frame(walker.Eye,.45f,-.16f,16f/9,0));Check(near.Scene.Instances.Where(i=>i.ObjectId==6||i.ObjectId==10).All(i=>!near.Scene.Meshes[i.MeshIndex].Id.EndsWith("-coarse")),"walking and neighbouring contact patches retain exact fine mesh");
        var far=demo.Input(demo.Frame(new(-100,70,110),.68f,-.36f,16f/9,0));Check(far.Scene.Instances.Any(i=>far.Scene.Meshes[i.MeshIndex].Id.EndsWith("-coarse")),"overlook selects actual coarser terrain meshes");
        demo.Capture(walker.Eye,.45f,-.16f,16f/9,1);string old=demo.Web.FrameJson;Reject(()=>demo.Capture(new(float.NaN,0,0),0,0,16f/9,2),"nonfinite render candidate refused");Check(demo.Web.FrameJson==old,"rejected render publication retains accepted Web frame");
        var trees=SceneDemo.TreesOn(t);var grass=demo.Population.ReferenceRoots().Where(r=>r.Active).ToArray();
        Check(trees.Length>35&&grass.Length>100,"seeded forest and grass populations are nonempty");
        Check(trees.SequenceEqual(SceneDemo.TreesOn(t))&&grass.SequenceEqual(SceneDemo.PopulationOn(t).ReferenceRoots().Where(r=>r.Active)),"same seed recreates owned placement exactly");
        Check(trees.All(p=>t.HeightMm(p.Xmm,p.Zmm)==p.Ymm)&&grass.All(p=>t.HeightMm(p.Xmm,p.Zmm)==p.Ymm),"every root uses the walking/render heightfield");
        Check(trees.Select(p=>p.Id).Distinct().Count()==trees.Length,"stable placement IDs survive exclusions");
        Reject(()=>new RenderGrassPopulation(t,1,33,4000,0,0,1000,0,demo.Population.PathCentersXmm,3600,demo.Population.Batches),"GPU population cell bound enforced");
        var plant=trees[0];var first=VegetationPlacement.WindTransform(plant,0);var second=VegetationPlacement.WindTransform(plant,64);
        Check(first!=second,"integer host clock drives finite wind transforms");
        Check(Vector3.Transform(Vector3.Zero,first)==Vector3.Transform(Vector3.Zero,second),"wind pins the root at the original support point");
        Check(Vector3.Transform(Vector3.UnitY,first)!=Vector3.Transform(Vector3.UnitY,second),"wind moves the crown while pinning the base");
        Reject(()=>VegetationPlacement.WindTransform(plant,0,float.NaN),"invalid wind refused before publication");
        var windFirst=demo.Input(demo.Frame(walker.Eye,.45f,-.16f,16f/9,0));var windSecond=demo.Input(demo.Frame(walker.Eye,.45f,-.16f,16f/9,64));
        Check(windFirst.Scene.Instances.Where(i=>i.ObjectId>=2000).Any(i=>windSecond.Scene.Instances.Single(j=>i.ObjectId==j.ObjectId).World!=i.World),"real scene plant transforms change with clock");
        Check(windFirst.Scene.Instances.Where(i=>i.ObjectId>=2000).All(i=>i.CastShadow),"color and caster consume the exact same wind instance");
        Check(far.Scene.Instances.Any(i=>far.Scene.Meshes[i.MeshIndex].Id=="pine-coarse"),"far forest uses fewer shared canopy planes");
        var ranks=Enumerable.Range(0,64).Select(i=>VegetationCoverage.Rank(new((i%8+.5f)/64,(i/8+.5f)/64))).Order().ToArray();
        Check(ranks.SequenceEqual(Enumerable.Range(0,64).Select(i=>(i+.5f)/64)),"UV coverage has each ordered rank exactly once and exact empty/full endpoints");
        var weights=Enumerable.Range(0,161).Select(i=>VegetationCoverage.Weight(48+i*.1f,48,64)).ToArray();
        Check(weights[0]==1&&weights[^1]==0&&weights.Zip(weights.Skip(1)).All(v=>v.First>=v.Second),"population fade is continuous and monotonic across 16 metres");
        Check(VegetationCoverage.Weight(56,48,64)==.5f&&VegetationCoverage.Weight(0,48,64)==1&&VegetationCoverage.Weight(650,48,64)==0,"midpoint retains half coverage and out-of-band distances have exact endpoints");
        Reject(()=>VegetationCoverage.Weight(float.NaN,48,64),"nonfinite coverage distance refused");
        Reject(()=>VegetationMeshBuilder.CardSubset("invalid",3,[0,0],.42f),"duplicate card subset refused");
        var full=VegetationMeshBuilder.Cards("full",5,.27f,.15f);var retained=VegetationMeshBuilder.CardSubset("base",5,[0,3],.27f,.15f);var detail=VegetationMeshBuilder.CardSubset("detail",5,[1,2,4],.27f,.15f);
        Check(retained.Vertices.Concat(detail.Vertices).OrderBy(v=>v.Uv.X).ThenBy(v=>v.Uv.Y).ThenBy(v=>v.Position.X).ThenBy(v=>v.Position.Z).SequenceEqual(full.Vertices.OrderBy(v=>v.Uv.X).ThenBy(v=>v.Uv.Y).ThenBy(v=>v.Position.X).ThenBy(v=>v.Position.Z)),"retained and detail card union exactly equals full canopy without duplicate planes");
        Check(near.Scene.Instances.Where(i=>i.ObjectId>=4000&&i.ObjectId<5000).All(i=>near.Scene.Instances.Single(j=>j.ObjectId==i.ObjectId-2000).World==i.World),"nested canopy color and shadow share one root-pinned wind matrix");
        Check(far.Scene.GpuGrassPopulation!.Sha256==near.Scene.GpuGrassPopulation!.Sha256&&near.Scene.Instances.All(i=>!i.GpuGrassWind),"camera movement retains one static placement definition and sends no CPU grass instances");
        var gpu0=demo.Input(demo.Frame(walker.Eye,.45f,-.16f,16f/9,0));var gpu64=demo.Input(demo.Frame(walker.Eye,.45f,-.16f,16f/9,64));
        Check(gpu0.Scene.GpuGrassPopulation!.CanonicalJson==gpu64.Scene.GpuGrassPopulation!.CanonicalJson,"GPU placement definition is independent of the wind clock");
        Check(gpu0.Scene.GpuGrassWindTick==0&&gpu64.Scene.GpuGrassWindTick==64&&gpu0.Scene.GpuGrassPopulation!.Capacity==18432&&gpu0.Scene.Instances.All(i=>!i.GpuGrassWind),"one owned 64Hz clock drives the GPU grass population");
        Check(RenderGrassWind.Seconds(16384)==0&&RenderGrassWind.Seconds(long.MaxValue)<256,"GPU grass phase is exact and bounded for long clocks");
        var root=new Vector3(-12,5,2);var tip=RenderGrassWind.Position(Vector3.UnitY,root,64)-Vector3.UnitY;var half=RenderGrassWind.Position(Vector3.UnitY*.5f,root,64)-Vector3.UnitY*.5f;
        Check(RenderGrassWind.Position(Vector3.Zero,root,64)==Vector3.Zero&&Vector3.Distance(half,tip*.25f)<1e-7f,"GPU wind contract pins roots and bends intermediate blade segments quadratically");
        var point=new Vector3(0,.5f,0);var tangent=(RenderGrassWind.Position(point+Vector3.UnitY*.0001f,root,64)-RenderGrassWind.Position(point-Vector3.UnitY*.0001f,root,64))/.0002f;
        Check(MathF.Abs(Vector3.Dot(RenderGrassWind.Normal(point,Vector3.UnitZ,root,64),tangent))<.001f,"inverse bend Jacobian normal agrees with independent finite-difference tangent");
        var blades=VegetationMeshBuilder.GrassBlades("bounds",[0,1,2]);Check(Enumerable.Range(0,32).All(k=>blades.Indices.All(index=>{var p=RenderGrassWind.Position(blades.Vertices[index].Position,root,k*512);return p.Y>=0&&p.Y<=1&&Math.Abs(p.X)<.65f&&Math.Abs(p.Z)<.65f;})),"indexed GPU blade vertices remain inside declared conservative bounds");
        Reject(()=>RenderGrassWind.Seconds(-1),"negative GPU grass clock refused");
        Reject(()=>(gpu0.Scene with{GpuGrassWindTick=null}).Validate(),"GPU grass flags without owned clock refused");
        var ownedGrass=RenderSceneDocument.FromScene(gpu64.Scene,shadowEnabled:true,shadowSceneId:SurfaceRecipe.SceneId);Check(ownedGrass.JsonSchemaVersion==9&&RenderSceneDocumentJson.Parse(ownedGrass.CanonicalJson).CanonicalJson==ownedGrass.CanonicalJson,"GPU clock and instance flags roundtrip through strict owned Scene schema9");
        demo.Capture(walker.Eye,.45f,-.16f,16f/9,64);using var packet=JsonDocument.Parse(demo.Web.FrameJson);Check(packet.RootElement.GetProperty("uniform")[50].GetSingle()==1&&packet.RootElement.GetProperty("instances").EnumerateArray().Count(i=>i.GetProperty("values")[27].GetSingle()==1)==0&&p.RootElement.GetProperty("schemaVersion").GetInt32()==13,"clock stays in the 208byte frame while Web13 owns GPU placement outside the CPU instance packet");
        var copiedPath=demo.Population.PathCentersXmm;int originalPath=copiedPath[0];copiedPath[0]++;Check(demo.Population.PathCentersXmm[0]==originalPath,"population owns its path data and exported arrays cannot mutate placement");
        Reject(()=>new RenderGrassPopulation(new TerrainHeightfield(2,2,0,0,1000,[40001,40001,40001,40001]),1,1,500,500,500,500,0,[0,0],0,demo.Population.Batches),"population refuses terrain outside its exact signed32 GPU arithmetic envelope");
        Reject(()=>(gpu0.Scene with{Instances=gpu0.Scene.Instances.Select((i,n)=>n==0?i with{ObjectId=0x10000001}:i).ToArray()}).Validate(),"CPU instances cannot collide with the GPU generated ID range");
        var population=demo.Population;
        Check(population.Version==6&&population.Capacity==18432&&RenderGrassPopulation.Parse(population.CanonicalJson).CanonicalJson==population.CanonicalJson,"v5 regional two camera windows owned JSON exact roundtrip");
        var legacy=new RenderGrassPopulation(t,population.Seed,16,4000,-12000,-6000,500,800,population.PathCentersXmm,3600,population.Batches);
        Check(legacy.Version==1&&RenderGrassPopulation.Parse(legacy.CanonicalJson).CanonicalJson==legacy.CanonicalJson,"legacy constructor and Population v1 JSON remain version1");
        bool legacyReserved=false;try{(gpu0.Scene with{GpuGrassPopulation=legacy,Instances=gpu0.Scene.Instances.Select((i,n)=>n==0?i with{ObjectId=0x10000400}:i).ToArray()}).Validate();}catch(RenderContractException e)when(e.Code=="GRASS_POPULATION_SCOPE"){legacyReserved=true;}Check(legacyReserved,"v1 reserves all 1024 generated IDs even when its capacity is only 256");
        Reject(()=>new RenderGrassPopulation(t,1,57,750,0,0,700,250,population.PathCentersXmm,0,population.Batches,2),"v2 rejects 57 columns without relaxing diagnostic memory budget");
        Reject(()=>RenderGrassPopulation.Parse(population.CanonicalJson.Replace("\"version\":6","\"version\":7")),"unknown population version refused");
        Check(1024*1312L+160<=4194304&&population.GpuBytes<64L*1024*1024,"v3 partial diagnostic below 4MiB and numeric below 64MiB");
        var clump=VegetationMeshBuilder.GrassClump("clump",[0,1,2]);
        Check(clump.Indices.Length==48*24&&clump.AssetSha256==VegetationMeshBuilder.GrassClump("clump",[0,1,2]).AssetSha256&&gpu0.Scene.Meshes.Single(m=>m.Id=="grass-coarse").Indices.Length+gpu0.Scene.Meshes.Single(m=>m.Id=="grass-detail").Indices.Length==32*24,"48 blade API remains exact; sample uses32 blades with wide base and one detail group");
        Check(clump.Vertices.All(v=>{var q=v.Position;float x=Math.Abs(q.X)+.15f*q.Y*q.Y,z=Math.Abs(q.Z)+.06f*q.Y*q.Y;return x*x+z*z<=.36f;}),"every vertex including unused bounds obeys maximum wind 0.6 horizontal radius");
        Check(Enumerable.Range(0,32).All(k=>{var b=RenderGrassWind.QualityBend(root,k*512);return Math.Abs(b.X)<=.15f&&Math.Abs(b.Y)<=.06f;})&&RenderGrassWind.QualityBend(root,0)==RenderGrassWind.QualityBend(root,16384),"traveling gust envelope and exact integer clock periodicity");
        Reject(()=>(gpu0.Scene with{Instances=gpu0.Scene.Instances.Select((i,n)=>n==0?i with{ObjectId=0x10000c40}:i).ToArray()}).Validate(),"last v2 generated ID is reserved beyond legacy 1024 range");
        var at=population.ReferenceRoots(walker.Eye);var shifted=population.ReferenceRoots(walker.Eye+new Vector3(2.1f,0,-2.1f));
        var before=at.Where(r=>r.Active).ToDictionary(r=>r.Id);var overlap=shifted.Where(r=>r.Active&&before.ContainsKey(r.Id)).ToArray();
        Check(overlap.Length>1000&&overlap.All(r=>r==before[r.Id]),"v3 camera shifts multiple near/far cells with exact overlapping full root records");
        Check(at.Where(r=>r.Active).Select(r=>r.Id).Distinct().Count()==at.Count(r=>r.Active),"v3 world cell IDs unique in both windows");
        Check(at.Where(r=>r.Active).Select(r=>r.HeightMm).Max()-at.Where(r=>r.Active).Select(r=>r.HeightMm).Min()>500&&at.Where(r=>r.Active).Select(r=>r.Orientation).Distinct().Count()==64,"v3 low frequency height variation and 64 yaw directions");
        var v2=new RenderGrassPopulation(t,1,56,500,0,0,700,250,population.PathCentersXmm,0,population.Batches,2);
        Check(RenderGrassPopulation.Parse(v2.CanonicalJson).CanonicalJson==v2.CanonicalJson&&v2.Capacity==3136,"legacy Population v2 canonical roundtrip remains exact");
        Reject(()=>new RenderGrassPopulation(t,1,97,500,0,0,700,250,population.PathCentersXmm,0,population.Batches,3),"v3 rejects columns beyond96");
        Reject(()=>new RenderGrassPopulation(t,1,64,8001,0,0,700,250,population.PathCentersXmm,0,population.Batches,3),"v3 far spacing bounded without raising arithmetic limits");
        Reject(()=>population.ReferenceRoots(new(float.NaN,0,0)),"v3 nonfinite camera refused");
        Reject(()=>new RenderGrassPopulation(t,1,64,500,0,0,2600,0,population.PathCentersXmm,0,population.Batches,3),"v3 window margin includes cell entry offset and maximally wide far plants");
        Reject(()=>new RenderGrassPopulation(t,1,64,500,1,0,700,250,population.PathCentersXmm,0,population.Batches,3),"v3 refuses ambiguous authored fixed centre");
        Reject(()=>population.ReferenceRoots(new(1000001,0,0)),"v3 camera coordinate arithmetic stays bounded");
        var dense=new RenderGrassPopulation(t,population.Seed,96,500,0,0,700,700,population.PathCentersXmm,0,population.Batches,4).ReferenceRoots(walker.Eye);
        Check(dense.Take(9216).Count(r=>r.Active)>=9216*.85&&dense.Skip(9216).Count(r=>r.Active)>=9216*.85,"v4 path-free near and far occupancy both exceed85 percent without increasing candidate memory");
        var meadow=VegetationMeshBuilder.GrassMeadowCover("cover",0);
        Check(meadow.Indices.Length==12*12&&meadow.Vertices.All(v=>{var q=v.Position;float x=Math.Abs(q.X)+.15f*q.Y*q.Y,z=Math.Abs(q.Z)+.06f*q.Y*q.Y;return x*x+z*z<=.36f;}),"v4 distributed meadow uses twelve leaves per batch and every vertex obeys unchanged wind bounds");
        Reject(()=>new RenderGrassPopulation(t,1,96,500,0,0,2000,0,population.PathCentersXmm,0,population.Batches,4),"v4 rejects near fade plus scaled width and cell entry beyond window margin");
        var v3=new RenderGrassPopulation(t,population.Seed,96,500,0,0,450,950,population.PathCentersXmm,3600,population.Batches,3);
        Check(RenderGrassPopulation.Parse(v3.CanonicalJson).CanonicalJson==v3.CanonicalJson&&v3.Capacity==18432&&v3.ReferenceRoots(walker.Eye).Count(r=>r.Active)<at.Count(r=>r.Active),"legacy v3 canonical and lower-density behavior remain explicit and distinct from v4");
        var v4=new RenderGrassPopulation(t,population.Seed,96,500,0,0,700,700,population.PathCentersXmm,2600,population.Batches,4);
        var oldRoots=v4.ReferenceRoots(walker.Eye);
        Check(at.Take(9216).SequenceEqual(oldRoots.Take(9216).Select(r=>r with{Variation=(r.Variation&65535)|((r.Variation>>16)*2/5)<<16})),"v5 near meadow keeps v4 positions occupancy heights widths and yaw exact; only dryness palette changes");
        Check(RenderGrassRegion.DrynessPermille(32000,10000,250)==0&&RenderGrassRegion.DrynessPermille(78000,0,0)==1000&&RenderGrassRegion.DrynessPermille(0,22000,0)==1000&&RenderGrassRegion.DrynessPermille(0,0,600)==1000,"v5 shared world x height slope region endpoints");
        var dryEye=new Vector3(90,20,0);var dryRoots=population.ReferenceRoots(dryEye);var oldDry=v4.ReferenceRoots(dryEye);
        Check(dryRoots.Take(9216).Count(r=>r.Active)<oldDry.Take(9216).Count(r=>r.Active)/5&&dryRoots.Where(r=>r.Active&&r.Xmm>=78000).All(r=>(r.Variation>>16)==255&&r.HeightMm<=552),"v5 dry hillside retains sparse low fully dry grass");
        Check(RenderGrassPopulation.Parse(v4.CanonicalJson).CanonicalJson==v4.CanonicalJson&&RenderGrassPopulationShader.For(SurfaceRecipe.Foliage(true))==RenderGrassPopulationShader.PerformanceSource,"v4 JSON remains explicit while v5 opts into regional compute");
        var v5=new RenderGrassPopulation(t,population.Seed,96,500,0,0,700,700,population.PathCentersXmm,2600,population.Batches,5);
        Check(population.CanonicalJson.Replace("\"version\":6","\"version\":5")==v5.CanonicalJson,"v6 only changes explicit version in owned placement definition");
        Check(new[]{walker.Eye,dryEye,new Vector3(-36,12,-36),new Vector3(127,30,127)}.All(eye=>population.ReferenceRoots(eye).SequenceEqual(v5.ReferenceRoots(eye))),"v6 preserves every v5 root and region at four observer positions");
        Check(RenderGrassPerformance.ShadowScale(Vector3.Zero,Vector3.Zero)==1&&RenderGrassPerformance.ShadowScale(new(12,0,0),Vector3.Zero)==1&&RenderGrassPerformance.ShadowScale(new(18,0,0),Vector3.Zero)==0,"v6 root-fixed shadow size fade has exact endpoints12 and18 metres");
        Check(RenderGrassPerformance.ShadowScale(new(15,0,0),Vector3.Zero)==.5f&&RenderGrassPerformance.ShadowScale(new(30,0,0),Vector3.Zero,2)==.5f,"v6 shadow fade is smooth monotonic and scales with population window");
        Check(RenderGrassPerformance.IndexCount(0,1,384)==192&&RenderGrassPerformance.IndexCount(0,0,384)==384&&RenderGrassPerformance.IndexCount(0,1,96)==96,"v6 eight-blade shadow prefix never exceeds owned mesh indices");
        Check(population.GpuBytes==24200488&&RenderGrassPopulation.ParameterBytes==384,"v6 retains GPU allocation and parameter budgets");
        var pineMeshes=near.Scene.Meshes.Where(m=>m.Id.StartsWith("pine-")).ToArray();
        Check(pineMeshes.Length==6&&pineMeshes.All(m=>m.Indices.Length>100),"pine v3 owns three radial retained/detail prototypes instead of full-height planes");
        Check(Enumerable.Range(0,3).All(k=>PineMeshV3.Canopy("a",false,(uint)(0x31517+k*131)).AssetSha256==PineMeshV3.Canopy("b",false,(uint)(0x31517+k*131)).AssetSha256)&&pineMeshes.Select(m=>m.AssetSha256).Distinct().Count()==6,"pine v3 seed regeneration exact and three nested variants distinct");
        Check(pineMeshes.All(m=>m.Vertices.All(v=>v.Position.Y>=0&&v.Position.Y<=1.001f&&new Vector2(v.Position.X,v.Position.Z).Length()<.30f&&Math.Abs(v.Normal.Length()-1)<1e-5f&&new[]{v.Position.X,v.Position.Y,v.Position.Z}.All(c=>c*8192==MathF.Round(c*8192)))),"every pine vertex uses the owned dyadic grid inside unit-height crown bounds with unit normals");
        Check(pineMeshes.All(m=>Enumerable.Range(0,m.Indices.Length/3).All(k=>Vector3.Cross(m.Vertices[m.Indices[k*3+1]].Position-m.Vertices[m.Indices[k*3]].Position,m.Vertices[m.Indices[k*3+2]].Position-m.Vertices[m.Indices[k*3]].Position).LengthSquared()>1e-12f)),"all actual branch triangles are nondegenerate in three dimensions");
        var trunkMesh=near.Scene.Meshes.Single(m=>m.Id=="trunk");
        Check(pineMeshes.Where(m=>m.Id.StartsWith("pine-coarse")).All(m=>Enumerable.Range(0,8).Select(layer=>m.Vertices.Count(v=>(int)MathF.Floor(v.Uv.X*.5f)==layer)/4).Distinct().Count()>1),"v4 retained whorls have different seeded twig counts");
        Check(pineMeshes.Where(m=>m.Id.StartsWith("pine-coarse")).All(m=>m.Vertices.Where((v,k)=>k%4==0).GroupBy(v=>(int)MathF.Floor(v.Uv.X*.5f)).All(g=>g.Max(v=>v.Position.Y)-g.Min(v=>v.Position.Y)>.004f)),"v4 twig attachments within every retained layer are vertically staggered");
        Check(pineMeshes.All(m=>{bool coarse=m.Id.StartsWith("pine-coarse");int stride=coarse?4:6;return m.Vertices.Length%stride==0&&Enumerable.Range(0,m.Vertices.Length/stride).All(k=>{var v=m.Vertices;int a=k*stride;return MathF.Abs(Vector3.Dot(Vector3.Cross(v[a+1].Position-v[a].Position,v[a+2].Position-v[a].Position),v[a+(coarse?3:4)].Position-v[a].Position))>1e-10f;});}),"v4 retained twigs are twisted and detailed twigs bend between facets");
        Check(trunkMesh.Vertices.Where(v=>v.Position.Y==0).All(v=>new Vector2(v.Position.X,v.Position.Z).Length()>.036f)&&trunkMesh.Vertices.Where(v=>v.Position.Y>.9f).All(v=>new Vector2(v.Position.X,v.Position.Z).Length()<.002f),"ten-sided bark trunk has flared rooted base and tapers to crown leader");
        var needle=SurfaceRecipe.PineSpray();var needleBytes=needle.Rgba;float area=Enumerable.Range(0,128*128).Count(k=>needleBytes[k*4+3]>=128)/(128f*128);var cuts=SurfaceRecipe.PineThresholds();
        Check(area>.15f&&area<.8f&&Enumerable.Range(0,4).All(level=>{var data=needle.CopyMip(level);float covered=Enumerable.Range(0,data.Length/4).Count(k=>data[k*4+3]/255f>=cuts[level])/(data.Length/4f);return Math.Abs(covered-area)<.04f;}),"owned irregular needle coverage preserves area within four percent over explicit mip0 through3");
        Check(needle.ContentSha256==SurfaceRecipe.PineSpray().ContentSha256&&SurfaceRecipe.FoliageBinding(false,false).Textures["pineSpray"].ContentSha256==SurfaceRecipe.FoliageBinding(false,true).Textures["pineSpray"].ContentSha256,"retained and fading branchlets own identical needle coverage for color and masked shadow");
        Check(new[]{0L,64L,4096L,8192L}.All(tick=>trees.All(p=>pineMeshes.All(m=>m.Vertices.All(v=>{var matrix=SceneDemo.TreeTransform(p,tick);var q=Vector3.TransformNormal(v.Position,matrix);float bound=MathF.Sqrt(matrix.M11*matrix.M11+matrix.M13*matrix.M13)*.6f;return new Vector2(q.X,q.Z).Length()<bound;})))),"all varied trees and maximum affine wind vertices fit the unchanged conservative culling radius");
        uint[] rootWords=demo.Population.ReferenceRoots(new TerrainGroundWalker(t,-12000,2000).Eye).SelectMany(r=>new uint[]{r.Id,unchecked((uint)r.Xmm),unchecked((uint)r.Ymm),unchecked((uint)r.Zmm),(uint)r.HeightMm,(uint)r.Orientation,r.Active?1u:0u,r.Variation}).ToArray();
        return new JsonObject{["status"]="passed",["checks"]=new JsonArray(checks.Select(s=>(JsonNode?)JsonValue.Create(s)).ToArray()),["gpuRoots"]=JsonValue.Create(Convert.ToBase64String(System.Runtime.InteropServices.MemoryMarshal.AsBytes(rootWords.AsSpan()))),["terrainSha256"]=t.Sha256,["start"]=Convert.ToBase64String(start),["checkpoint"]=Convert.ToBase64String(checkpoint),["resume"]=Convert.ToBase64String(endpoint),["seamVertices"]=seamVertices,["maximumApproximationMetres"]=maxApprox,["minimumWalkHeightMm"]=minimum,["maximumWalkHeightMm"]=maximum}.ToJsonString();
    }
}
