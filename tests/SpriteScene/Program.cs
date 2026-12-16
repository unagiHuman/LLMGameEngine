using System.Numerics;
using System.Security.Cryptography;
using Engine.Assets;
using Engine.Gameplay;
using Engine.Gameplay.Scene;
using Engine.Rendering;

if(args.Length!=1)throw new ArgumentException("new-output");string output=Path.GetFullPath(args[0]);GameFormat.NewDirectory(output);int checks=0;
void Check(bool ok,string name){if(!ok)throw new Exception(name);checks++;Console.WriteLine("PASS "+name);}
void Bad(string code,Action action){try{action();throw new Exception("ACCEPTED "+code);}catch(Exception e)when(e is GameException g&&g.Code==code||e is AssetImportException a&&a.Code==code||e is RenderContractException r&&r.Code==code){Check(true,code);}}
bool Near(Vector2 a,Vector2 b,float epsilon=1e-4f)=>Vector2.Distance(a,b)<epsilon;
var atlas=SpriteSamples.Create();var quad=atlas.Get("quad");string descriptor=atlas.ToJson();var loaded=SpriteAtlas.FromJson(atlas.Texture,descriptor);
Check(atlas.Frames.Count==4&&loaded.ContentSha256==atlas.ContentSha256&&loaded.ToJson()==descriptor,"atlas descriptor roundtrip retains texture, rects and ownership");
Check(quad.WorldSize==new Vector2(2)&&quad.Pivot==new Vector2(.5f)&&quad.Uv==new Vector4(0,0,.25f,1),"pixels per unit, pivot and source UV are explicit");
var cornerAtlas=new SpriteAtlas(atlas.Texture,[new("corner",new(0,0,32,32),Vector2.Zero,16)]);var cornerScene=new SpriteScene();cornerScene.Create("corner",new(cornerAtlas.Get("corner")){FlipX=true,FlipY=true});var cornerCamera=new Camera2D(Vector2.Zero,10);var cornerView=new ScreenViewport(0,0,1000,500);var cornerFrame=cornerScene.Build(cornerCamera,1000,500);
Check(Near(cornerFrame.Draws[0].Corners.P0,cornerCamera.WorldToScreen(new(-2,0),cornerView))&&Near(cornerFrame.Draws[0].Corners.P2,cornerCamera.WorldToScreen(new(0,-2),cornerView))&&cornerFrame.HitTest(cornerCamera.WorldToScreen(new(-1,-1),cornerView),true)?.Id=="corner"&&cornerFrame.HitTest(cornerCamera.WorldToScreen(new(1,1),cornerView)) is null,"non-centered Flip mirrors geometry and pick bounds about the world pivot");
var linear=SpriteSamples.Create(TextureFilter.Linear).Get("quad");Check(linear.InsetPixels==.5f&&linear.Uv.X>0&&linear.Uv.Z<.25f,"linear atlas defaults to a half-texel inset");
Check(atlas.Get("coin").SampleAlpha(new(.5f))==0&&atlas.Get("coin").SampleAlpha(new(.25f))==1,"alpha sampling retains the real transparent hole");
Check(atlas.Get("blue").SampleAlpha(Vector2.Zero,true,true)>0&&atlas.Get("blue").SampleAlpha(Vector2.One)==0,"flipped edge alpha stays in the owned region");
Check(SpriteAtlas.Grid(atlas.Texture,4,1,16).Get("frame0003").Rect==new SpriteRect(96,0,32,32),"grid atlas enumerates actual cells");
Bad("SPRITE_ATLAS_GRID",()=>SpriteAtlas.Grid(atlas.Texture,3,1));Bad("SPRITE_FRAME_MISSING",()=>atlas.Get("missing"));
Bad("SPRITE_FRAME_DUPLICATE",()=>new SpriteAtlas(atlas.Texture,[new("x",new(0,0,1,1)),new("x",new(1,0,1,1))]));
Bad("SPRITE_FRAME",()=>new SpriteAtlas(atlas.Texture,[new("x",new(int.MaxValue,0,2,2))]));Bad("SPRITE_FRAME",()=>new SpriteAtlas(atlas.Texture,[new("x",new(0,0,2,2),PixelsPerUnit:0)]));
Bad("SPRITE_FRAME_NAME",()=>new SpriteAtlas(atlas.Texture,[new("\ud800",new(0,0,2,2))]));
Bad("SPRITE_ATLAS_TEXTURE",()=>SpriteAtlas.FromJson(new Texture2DAsset(1,1,[0,0,0,255]),descriptor));
Bad("SPRITE_ATLAS_FORMAT",()=>SpriteAtlas.FromJson(atlas.Texture,descriptor.Replace("\"schema\":1","\"schema\":1,\"schema\":1")));
Bad("SPRITE_ATLAS_SAMPLER",()=>new SpriteAtlas(new Texture2DAsset(1,1,[0,0,0,255],address:TextureAddress.Repeat),[new("x",new(0,0,1,1))]));
var points=new UiQuadCorners(new(40,10),new(90,40),new(60,90),new(10,60));var canvas=new UiCanvas(100,100).AddImageQuad(atlas.Texture,points,uv:new(.25f,1,0,0));
Check(canvas.Count==1&&canvas.Build().Quads[0].Corners==points,"shared textured quad keeps rotated geometry and reversed UV");
Bad("UI_QUAD_CORNERS",()=>canvas.AddImageQuad(atlas.Texture,new(new(0,0),new(10,10),new(0,10),new(10,0))));Check(canvas.Count==1,"invalid quad keeps prior display list");
var legacy=new UiCanvas(100,100).AddImage(atlas.Texture,new(-10,-20,100,200));var old=legacy.Build().Quads[0];Check(old.Corners is null&&old.Bounds==new UiBounds(0,0,90,100)&&old.Uv==new Vector4(.1f,.1f,1,.6f),"legacy rectangle clipping and UV contract remain unchanged");
Check(UiLayer.Compose(canvas.Build(),legacy.Build()).Quads.Count==2,"world sprite and HUD layers compose in painter order");Bad("UI_LAYER_EXTENT",()=>UiLayer.Compose(canvas.Build(),new UiCanvas(1,1).Build()));
var full=new UiCanvas(10,10);for(int i=0;i<UiCanvas.MaximumQuads;i++)full.AddPanel(new(0,0,1,1),Vector4.One);Bad("UI_CANVAS_CAPACITY",()=>UiLayer.Compose(full.Build(),new UiCanvas(10,10).AddPanel(new(0,0,1,1),Vector4.One).Build()));
void Capacity(Action action,string expected){try{action();throw new Exception("capacity accepted");}catch(RenderContractException e)when(e.Code=="UI_CANVAS_CAPACITY"){Check(e.Message.Contains(expected)&&e.Message.Contains("RenderBudgetPolicy")&&e.Message.Contains("reuse",StringComparison.OrdinalIgnoreCase),"capacity detail "+expected);}}
UiCanvas.ValidateCapacity(0,0);UiCanvas.ValidateCapacity(512,32);
var emptyCapacity=new UiCanvas(10,10);Check(emptyCapacity.RemainingQuadCapacity==512&&emptyCapacity.RemainingTextureCapacity is null,"only quads have a fixed count");
var budgetCapacity=new UiCanvas(10,10,new RenderBudgetPolicy());
for(int i=0;i<513;i++)budgetCapacity.AddPanel(new(0,0,1,1),Vector4.One);
for(int i=0;i<33;i++)budgetCapacity.AddImage(new Texture2DAsset(1,1,[(byte)i,1,0,255]),new(0,0,1,1));
Check(budgetCapacity.Count==546&&budgetCapacity.RemainingQuadCapacity is null&&budgetCapacity.RemainingTextureCapacity is null,"budgeted canvas uses input budget instead of fixed counts");
Capacity(()=>UiCanvas.ValidateCapacity(513,0),"quads=513 maximum=512");UiCanvas.ValidateCapacity(45,45);
foreach(var counts in new[]{(-1,0),(0,-1)}){try{UiCanvas.ValidateCapacity(counts.Item1,counts.Item2);throw new Exception("negative accepted");}catch(ArgumentOutOfRangeException){Check(true,"negative capacity");}}
Check(full.RemainingQuadCapacity==0&&full.RemainingTextureCapacity is null,"remaining fixed capacities");
Capacity(()=>full.AddPanel(new(0,0,1,1),Vector4.One),"quads=513 maximum=512");
Capacity(()=>UiLayer.Compose(full.Build(),new UiCanvas(10,10).AddPanel(new(0,0,1,1),Vector4.One).Build()),"quads=513 maximum=512");
var texturesCanvas=new UiCanvas(10,10);var textureLayers=new List<UiLayer>();
var doc = new UiDocument();
for (int i=0; i<45; i++)
{
    var t = new Texture2DAsset(1,1,[(byte)i,0,0,255]);
    doc.AddImage($"label{i}", UiRectTransform.Fixed(0,0,1,1), t);
    textureLayers.Add(new UiCanvas(10,10).AddImage(t,new(0,0,1,1)).Build());
    if (i%2==0) texturesCanvas.AddImage(t,new(0,0,1,1));
    else texturesCanvas.AddImageQuad(t,new(new(0,0),new(1,0),new(1,1),new(0,1)));
}
var layout = doc.Layout(10,10);
Check(texturesCanvas.Count==45 && UiLayer.Compose(textureLayers.ToArray()).Quads.Count==45 &&
    layout.Draw(new UiInteraction()).Quads.Count==45, "distinct images across canvas, composition and document");
var exact = new RenderBudgetPolicy(inputBytes:45*(192+4));
Check(layout.Draw(new UiInteraction(),exact).DeviceBudget==exact, "draw accepts the exact input budget");
var tinyDoc = new UiDocument(new RenderBudgetPolicy(inputBytes:195));
tinyDoc.AddPanel("test", UiRectTransform.Stretch(), Vector4.One);
try { tinyDoc.Layout(10,10).Draw(new UiInteraction()); throw new Exception("missing UI budget rejection"); }
catch (RenderContractException e) when (e.Code=="DEVICE_BUDGET_INPUT")
{ Check(e.Message.Contains("inputBytes: 196L") && e.Message.Contains("UiDocument(policy)"), "document propagates budget with remedy"); }
var camera=new Camera2D(Vector2.Zero,10);var viewport=new ScreenViewport(0,0,1000,500);
Check(camera.WorldToScreen(new(1,1),viewport)==new Vector2(550,200),"camera uses world XY up and physical aspect");
var rotated=new Camera2D(new(2,3),7,.4f);var offsetViewport=new ScreenViewport(20,30,1000,500);var point=new Vector2(-1,4);Check(Near(rotated.ScreenToWorld(rotated.WorldToScreen(point,offsetViewport),offsetViewport),point),"rotated camera projection is invertible with viewport offsets");
var projected=camera.Apply(ForwardCamera.Patch,2);var pixel=camera.WorldToScreen(new(1,1),viewport)-new Vector2(.5f);ScreenRay.TryCreate(projected,pixel,viewport,out var ray);var hitPoint=ray.Origin+ray.Direction*(-ray.Origin.Z/ray.Direction.Z);
Check(Vector2.Distance(new(hitPoint.X,hitPoint.Y),new(1,1))<.0001f,"2D projection matches the actual Forward orthographic ray");
byte[] cameraBytes=rotated.Save();Check(Camera2D.FromBytes(cameraBytes).Save().SequenceEqual(cameraBytes),"camera snapshot roundtrip");byte[] corrupt=cameraBytes.ToArray();corrupt[^1]^=1;Bad("CAMERA2D_SNAPSHOT_HASH",()=>Camera2D.FromBytes(corrupt));Bad("CAMERA2D_POSE",()=>new Camera2D(Vector2.Zero,0).Validate());
var map=new InputActionMap(Camera2DController.DefaultBindings);var a=new Camera2DController(camera);var b=new Camera2DController(camera);
map.Submit(new(InputSource.Mouse,"mouse","right",1));map.Submit(new(InputSource.Mouse,"mouse","delta-x",10));map.Submit(new(InputSource.Mouse,"mouse","right",0));var drag=map.TakeSnapshot();
Check(Near(a.Update(drag,0,viewport).Position,new(-.2f,0))&&Near(a.Frame.Position,b.Update(drag,.1f,viewport).Position),"released short pan is independent of dt");
map.Cancel();map.TakeSnapshot();var zoom=new Camera2DController(camera);Vector2 anchor=new(700,200),worldAnchor=camera.ScreenToWorld(anchor,viewport);map.Submit(new(InputSource.Mouse,"mouse","wheel",120));zoom.Update(map.TakeSnapshot(),0,viewport,anchor);
Check(zoom.Frame.VerticalSize<camera.VerticalSize&&Near(zoom.Frame.ScreenToWorld(anchor,viewport),worldAnchor),"wheel zoom preserves the world point under the cursor");
byte[] acceptedCamera=zoom.Frame.Save();Bad("CAMERA_DELTA_TIME",()=>zoom.Update(map.TakeSnapshot(),float.NaN,viewport));Bad("CAMERA2D_SETTINGS",()=>zoom.Reset(camera with{VerticalSize=101}));Check(acceptedCamera.SequenceEqual(zoom.Frame.Save()),"camera input failures retain accepted state");
var scene=new SpriteScene();var red=scene.Create("red",new(atlas.Get("red")));var coin=scene.Create("coin",new(atlas.Get("coin")){Order=1});var frame=scene.Build(camera,1000,500);
Check(frame.Layer.Quads.Count==2&&frame.HitTest(new(500,250))!.Id=="coin"&&frame.HitTest(new(500,250),true)!.Id=="red","painter order and alpha-aware hit share the same geometry");
scene.Update(red,scene.Get(red).Description with{SortingLayer=2});Check(scene.Build(camera,1000,500).Draws[^1].Sprite.Id=="red","sorting layer precedes order");
scene.Update(red,scene.Get(red).Description with{SortingLayer=0,Order=1});Check(scene.Build(camera,1000,500).Draws[^1].Sprite.Id=="red","equal layer/order has stable ordinal id tie-break");
scene.Update(coin,scene.Get(coin).Description with{FlipX=true,FlipY=true});var flipped=scene.Build(camera,1000,500).Layer.Quads[0];Check(flipped.Uv.X>flipped.Uv.Z&&flipped.Uv.Y>flipped.Uv.W&&flipped.Corners==frame.Layer.Quads[1].Corners,"flip changes UV while preserving pivot and geometry");
string saved=scene.ToJson();var resumed=SpriteScene.FromJson(saved,[loaded]);Check(resumed.ToJson()==saved,"sprite scene saves real frame bindings, transform, sort and flips");
Bad("SPRITE_COLOR",()=>scene.Update(red,scene.Get(red).Description with{ColorLinear=new(float.NaN)}));Check(scene.ToJson()==saved,"failed sprite edit preserves the full scene");
scene.Remove(red);var replacement=scene.Create("red",new(atlas.Get("red")));Check(!scene.IsAlive(red)&&scene.IsAlive(replacement)&&!scene.IsAlive(frame.HitTest(new(500,250),true)!.Handle),"old handles and old pick snapshots cannot mutate a recycled sprite");
Bad("SPRITE_STALE_HANDLE",()=>scene.SetFrame(red,quad));Bad("SPRITE_STALE_HANDLE",()=>new SpriteScene().Get(replacement));
scene.Restore(saved,[atlas]);Check(scene.ToJson()==saved&&!scene.IsAlive(replacement)&&!scene.IsAlive(coin)&&scene.IsAlive(scene.Resolve("red")),"successful restore replaces descriptors and retires all prior handles");
Bad("SPRITE_ATLAS_MISSING",()=>scene.Restore(saved,[]));Bad("SPRITE_SNAPSHOT_FORMAT",()=>scene.Restore(saved.Replace("\"schema\":1","\"schema\":1,\"unexpected\":0"),[atlas]));
Bad("SPRITE_ATLAS_REGISTRY",()=>scene.Restore(saved,Enumerable.Repeat(atlas,33)));Check(scene.ToJson()==saved,"failed candidate restore retains accepted scene and lifetimes");
var graph=new SceneGraph();graph.Create("parent",SceneTransform.Trs(new(2,3,0),Quaternion.CreateFromAxisAngle(Vector3.UnitZ,.4f),new(2,1,1)));graph.Create("child",Matrix4x4.CreateTranslation(1,2,0),"parent");
var world=graph.Get("child").WorldTransform;var transform=SpriteTransform.FromWorld(world);var expected=Vector3.Transform(new(1,2,0),world);Check(Near(Vector2.Transform(new(1,2),transform),new(expected.X,expected.Y)),"2D sprite transform reads the actual parented SceneGraph world matrix");
Bad("SPRITE_WORLD_PLANE",()=>SpriteTransform.FromWorld(Matrix4x4.CreateRotationX(.4f)));Bad("SPRITE_TRANSFORM",()=>SpriteTransform.Trs(Vector2.Zero,0,new(0,1)));
var hidden=new SpriteScene();hidden.Create("outside",new(quad){Transform=Matrix3x2.CreateTranslation(100,0)});hidden.Create("invisible",new(quad){Visible=false});Check(hidden.Build(camera,1000,500).Draws.Count==0,"offscreen and invisible sprites do not consume overlay quads");
var tiny=new SpriteScene();tiny.Create("subpixel",new(quad){Transform=Matrix3x2.CreateScale(.00001f)});Check(tiny.Build(new(Vector2.Zero,1e6f),1000,500).Draws.Count==0,"projection that rounds to zero area is culled without corrupting the scene");
var atCapacity=new SpriteScene();for(int i=0;i<SpriteScene.MaximumSprites;i++)atCapacity.Create("s"+i,new(quad));Bad("SPRITE_CAPACITY",()=>atCapacity.Create("overflow",new(quad)));Check(atCapacity.Count==SpriteScene.MaximumSprites,"sprite capacity rejection preserves current members");
Exception? error=null;var thread=new Thread(()=>{try{scene.Remove(scene.Resolve("red"));}catch(Exception e){error=e;}});thread.Start();thread.Join();Check(error is GameException{Code:"SPRITE_THREAD"},"scene mutation is confined to the owner thread");
File.WriteAllText(Path.Combine(output,"atlas.json"),descriptor);File.WriteAllText(Path.Combine(output,"scene.json"),scene.ToJson());File.WriteAllBytes(Path.Combine(output,"camera.bin"),cameraBytes);
Console.WriteLine($"Sprite scene: {checks} checks passed.");
