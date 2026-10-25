namespace Samples.BrowserSurface;
public static class Program
{
    public static void Main(string[] args)
    {
#if !BROWSER_SCENE_WASM
        if(args.Length==2&&args[0]=="--export-authoring"){
            var demo=new SceneDemo();Directory.CreateDirectory(args[1]);File.WriteAllText(Path.Combine(args[1],"plan.json"),demo.Plan.CanonicalJson);
            var walk=new Engine.Rendering.TerrainGroundWalker(demo.Terrain,-12000,2000);File.WriteAllText(Path.Combine(args[1],"scene.json"),Engine.Rendering.RenderSceneDocument.FromScene(demo.Input(demo.Frame(walk.Eye,.45f,-.16f,16f/9,0)).Scene,shadowEnabled:true,shadowSceneId:SurfaceRecipe.SceneId).CanonicalJson);return;
        }
        if(args.Length>=1&&args[0]=="--window"){Desktop.Run(args.Skip(1).ToArray());return;}
        if(args.Length==3&&args[0]=="--restart-state")
        {
            using var client=new HostLab();using var host=new Engine.Gameplay.Browser.BrowserGameHost(client,HostLab.Bindings);
            if(args[1]!="-"){
                using var previous=System.Text.Json.JsonDocument.Parse(File.ReadAllText(args[1]));var p=previous.RootElement;
                var view=p.GetProperty("eye").EnumerateArray().Select(v=>v.GetSingle()).ToArray();
                client.Restore(Convert.FromBase64String(p.GetProperty("checkpoint").GetString()!),host,0);client.RestoreView(view[0],view[1],view[2],p.GetProperty("yaw").GetSingle(),p.GetProperty("pitch").GetSingle());
            }else{
                host.Advance(Engine.Gameplay.Browser.BrowserGameHost.ReadPacket("{\"timestamp\":0,\"width\":1280,\"height\":720,\"active\":true,\"paused\":false,\"controls\":[],\"pointers\":[]}"));
                host.Advance(Engine.Gameplay.Browser.BrowserGameHost.ReadPacket("{\"timestamp\":50000,\"width\":1280,\"height\":720,\"active\":true,\"paused\":false,\"controls\":[{\"source\":0,\"control\":\"Space\",\"value\":1}],\"pointers\":[]}"));client.RestoreView(7,5,9,-.7f,-.2f);
            }
            using var stream=File.Create(args[2]);using var w=new System.Text.Json.Utf8JsonWriter(stream);w.WriteStartObject();w.WriteString("codeVersion",SurfaceRecipe.CodeVersion);w.WriteString("checkpoint",Convert.ToBase64String(client.Save()));w.WriteNumber("tick",client.Tick);w.WriteNumber("shots",client.Shots);w.WriteStartArray("eye");w.WriteNumberValue(client.Eye.X);w.WriteNumberValue(client.Eye.Y);w.WriteNumberValue(client.Eye.Z);w.WriteEndArray();w.WriteNumber("yaw",client.Yaw);w.WriteNumber("pitch",client.Pitch);w.WriteEndObject();return;
        }
#endif
        if(args.Length!=1)throw new ArgumentException("Pass a new verification JSON path or --window shaders new-output [--self-test].");
        if(File.Exists(args[0]))throw new IOException("Output exists.");
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(args[0]))!);
        File.WriteAllText(args[0],Verification.Run());
        File.WriteAllText(args[0]+".scene.json",SceneVerification.Run());
        Console.WriteLine("N2 Forest: host / shared height / mesh seams / ground walking checks passed.");
    }
}
