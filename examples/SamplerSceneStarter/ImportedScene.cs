using System.Globalization;
using System.Numerics;
using Engine.Assets;
using Engine.Gameplay;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

internal static class ImportedScene
{
    public static void Check(string model,ForwardShaderPaths shaders,string output)
    {
        Directory.CreateDirectory(output);var asset=GltfSceneImporter.ImportFile(model);var hierarchy=asset.CreateHierarchy();
        Vector3 minimum=new(float.PositiveInfinity),maximum=new(float.NegativeInfinity);
        foreach(var placement in asset.Placements)foreach(var vertex in asset.Primitives[placement.PrimitiveIndex].Mesh.Vertices)
        {var p=Vector3.Transform(vertex.Position,hierarchy.Get(placement.NodeId).WorldTransform);minimum=Vector3.Min(minimum,p);maximum=Vector3.Max(maximum,p);}
        var centre=(minimum+maximum)*.5f;float distance=MathF.Max(1.5f,(maximum-minimum).Length()*1.6f);
        Vector3 Eye(float phase)=>centre+Vector3.Normalize(new(3+2*MathF.Sin(phase*MathF.PI),2,4))*distance*(1+2*phase);
        ForwardCamera Camera(Vector3 eye)=>ForwardCamera.Create(eye,centre,centre+new Vector3(5,6,4),centre) with{Ambient=.4f};
        var builder=new RenderSceneBuilder().AddCamera("main",Camera(Eye(0)));
        using var binding=GltfRenderBinding.Register(asset,builder,"imported");using var instance=binding.Instantiate("box");
        var renderer=new ForwardRenderer(shaders);var captures=new List<string>();int nearPixels,farPixels;
        try
        {
            nearPixels=Draw("near",Eye(0));farPixels=Draw("far",Eye(1));
            if(nearPixels<=farPixels||farPixels==0)throw new Exception("IMPORTED_SAMPLER_SCENE_NOT_VISIBLE");
            for(int i=0;i<12;i++)_ = Draw("travel-"+i.ToString("D2"),Eye(i/11f));
        }
        finally{renderer.Dispose();}
        var resources=renderer.Resources();if(resources.Live!=0||resources.AllocationBytes!=0)throw new Exception("IMPORTED_SAMPLER_SCENE_RETAINED");
        File.WriteAllText(Path.Combine(output,"gpu.json"),"{\"status\":\"passed\",\"origin\":\"vulkan-gpu-readback\",\"width\":256,\"height\":256,\"frames\":14,\"nearPixels\":"+nearPixels+",\"farPixels\":"+farPixels
            +",\"assetSha256\":\""+asset.ContentSha256+"\",\"created\":"+resources.Created+",\"destroyed\":"+resources.Destroyed+",\"allocationBytes\":0,\"captures\":["+string.Join(',',captures)+"]}");
        Console.WriteLine($"Imported glTF: 14 frames, near {nearPixels}/far {farPixels} pixels, {resources.Created}/{resources.Destroyed} resources released.");
        int Draw(string name,Vector3 eye)
        {
            builder.SetCamera("main",Camera(eye));string hash=GameFormat.Hash("{}");
            var scene=builder.BuildFrame(new("imported-sampler",hash,"{}",hash,asset.ContentSha256,0,1,1),"main",shadowEnabled:false).ToForwardFrameInput();
            var capture=renderer.Capture(scene);Png.Write(Path.Combine(output,name+".png"),capture.ColorRgba,capture.Width,capture.Height);
            var document=RenderSceneDocument.FromScene(scene.Scene);if(name=="near")File.WriteAllText(Path.Combine(output,"render-scene.json"),document.CanonicalJson);
            captures.Add("{\"name\":\""+name+"\",\"sceneSha256\":\""+document.Sha256+"\",\"rgbaSha256\":\""+GameFormat.Hash(capture.ColorRgba)+"\",\"eye\":["+eye.X.ToString("R",CultureInfo.InvariantCulture)+","+eye.Y.ToString("R",CultureInfo.InvariantCulture)+","+eye.Z.ToString("R",CultureInfo.InvariantCulture)+"]}");
            return capture.ObjectIds.Count(i=>i!=0);
        }
    }
}
