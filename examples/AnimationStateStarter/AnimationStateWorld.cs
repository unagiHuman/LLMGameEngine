using System.Numerics;
using Engine.Assets;
using Engine.Core.Numerics.Prototypes;
using Engine.Gameplay;
using Engine.Rendering;

internal sealed class AnimationStateWorld : IDisposable
{
    public GltfSceneAsset Asset { get; }
    public RenderSceneBuilder Builder { get; } = new();
    public GltfAnimatedInstance Main { get; }
    public GltfAnimatedInstance Second { get; }
    public AnimationStateWorld(string model)
    {
        Asset = GltfSceneImporter.ImportFile(model, new(IncludeSkinsAndAnimations:true));
        if (Asset.Skins.Count == 0 || Asset.Animations.Count == 0) throw new AssetImportException("SKELETAL_EXAMPLE_MODEL", "skins/animations");
        Builder.AddCamera("main",ForwardCamera.Game);
        var floor=Builder.CreateGeometry(PrimitiveFactory.Plane("floor",Fix64.Parse("14"),Fix64.Parse("14")).Mesh);
        var material=Builder.CreateMaterial(new ForwardMaterial("floor",new(.22f,.27f,.3f,1),0,.8f,[255,255,255,255],GameFormat.Hash("floor"),"AnimationStateWorld.floor"));
        Builder.CreateInstance("floor",floor,material,Matrix4x4.Identity,1,false);
        Main=GltfAnimatedInstance.Register(Asset,Builder,"left",Matrix4x4.CreateScale(.015f)*Matrix4x4.CreateTranslation(-1.1f,0,0),10);
        Second=GltfAnimatedInstance.Register(Asset,Builder,"right",Matrix4x4.CreateScale(.015f)*Matrix4x4.CreateTranslation(1.1f,0,0),20);
    }
    public RenderSceneFrame Frame(ForwardCamera camera,int tick)
    {
        Builder.SetCamera("main",camera);string state="{\"tick\":"+tick+"}",hash=GameFormat.Hash(state);
        return Builder.BuildFrame(new("skeletal-scene",hash,state,hash,hash,tick,1,1),"main",shadowEnabled:false);
    }
    public void Dispose(){Second.Dispose();Main.Dispose();}
}


