using System.Numerics;
using Engine.Rendering;
var output=args[0];Directory.CreateDirectory(output);
var demo=new Generated.SurfaceGame.SceneDemo();
var views=new List<string>();
var plan=Quality.SurfaceRecipe.Plan(true,true);
foreach(var view in new[]{("near",new Vector3(6,4,8),-.55f,-.3f),("far",new Vector3(16,10,24),-.55f,-.3f),("mouse",new Vector3(5,4,7),-.4f,-.2f)}){
 var input=demo.Input(demo.Frame(view.Item2,view.Item3,view.Item4,16f/9,0));
 views.Add("\""+view.Item1+"\":{\"frame\":"+new RenderWebScene(input,plan,Quality.SurfaceRecipe.SceneId).FrameJson+"}");
}
File.WriteAllText(Path.Combine(output,"views.json"),"{"+string.Join(",",views)+"}");
var initial=demo.Input(demo.Frame(new(6,4,8),-.55f,-.3f,16f/9,0));
foreach(var mode in new[]{"reference","candidate"}){
 var path=Path.Combine(output,mode);Directory.CreateDirectory(path);
 File.WriteAllText(Path.Combine(path,"plan.json"),Quality.SurfaceRecipe.Plan(true,true,true,mode=="candidate").CanonicalJson);
 File.WriteAllText(Path.Combine(path,"scene.json"),RenderSceneDocument.FromScene(initial.Scene,shadowEnabled:true,shadowSceneId:Quality.SurfaceRecipe.SceneId).CanonicalJson);
}
