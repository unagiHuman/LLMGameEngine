using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;

namespace Engine.Rendering.DevelopmentProbe;

internal static class PreviewAssetsSuite
{
    public static int Run(string outputPath)
    {
        string output=Path.GetFullPath(outputPath);if(Directory.Exists(output)||File.Exists(output))return 2;Directory.CreateDirectory(output);
        var checks=new List<ReloadCheck>();string? failure=null;
        void Check(string name,bool passed,string detail)=>checks.Add(new(name,passed,detail));
        void Reject(string name,string expected,Action action)
        {
            string actual="not-rejected";try{action();}catch(RenderContractException error){actual=error.Code;}
            Check(name,actual==expected,"Expected="+expected+"; actual="+actual);
        }
        try
        {
            var source=Fixture();var dynamic=Dynamic(source);var assets=ForwardPreviewAssets.Prepare(source);var initial=assets.CopyFrame(dynamic);ForwardFrameValidation.Validate(initial);
            Check("full-and-prepared-input-match",Same(initial,source),"Private prepared assets preserve the fully validated static and dynamic frame values.");
            var originalVertices=initial.Scene.Meshes[0].Vertices.ToArray();var originalIndices=initial.Scene.Meshes[0].Indices.ToArray();var originalTexture=initial.Scene.Materials[0].BaseColorSrgbRgba.ToArray();
            source.Scene.Meshes[0].Vertices[0]=new(new(float.NaN,0,0),Vector3.Zero,Vector2.Zero);source.Scene.Meshes[0].Indices[0]=uint.MaxValue;source.Scene.Materials[0].BaseColorSrgbRgba[3]=0;
            source.Scene.Meshes[0]=null!;source.Scene.Materials[0]=null!;
            var stable=assets.CopyFrame(dynamic);ForwardFrameValidation.Validate(stable);
            Check("caller-static-array-mutation-isolated",stable.Scene.Meshes[0].Vertices.SequenceEqual(originalVertices)&&stable.Scene.Meshes[0].Indices.SequenceEqual(originalIndices)&&stable.Scene.Materials[0].BaseColorSrgbRgba.SequenceEqual(originalTexture),"Original inner arrays and outer asset slots were mutated after preparation; owned assets remain unchanged.");
            stable.Scene.Meshes[0].Vertices[0]=new(new(float.PositiveInfinity,0,0),Vector3.Zero,Vector2.Zero);stable.Scene.Meshes[0].Indices[0]=uint.MaxValue;stable.Scene.Materials[0].BaseColorSrgbRgba[3]=0;stable.Scene.Meshes[0]=null!;stable.Scene.Materials[0]=null!;
            var second=assets.CopyFrame(dynamic);ForwardFrameValidation.Validate(second);
            Check("diagnostic-static-array-mutation-isolated",second.Scene.Meshes[0].Vertices.SequenceEqual(originalVertices)&&second.Scene.Meshes[0].Indices.SequenceEqual(originalIndices)&&second.Scene.Materials[0].BaseColorSrgbRgba.SequenceEqual(originalTexture),"All exported diagnostic arrays are separate from the private static cache.");
            var caller=Dynamic(Fixture());var callerSnapshot=assets.CopyFrame(caller);var oldInstance=callerSnapshot.Scene.Instances[0];var oldUi=callerSnapshot.Ui[0];caller.Instances[0]=caller.Instances[0] with{World=default};caller.Ui[0]=caller.Ui[0] with{Width=2};
            Check("caller-dynamic-array-mutation-isolated",callerSnapshot.Scene.Instances[0]==oldInstance&&callerSnapshot.Ui[0]==oldUi,"Instances and UI are copied before dynamic validation/export.");
            var invalidMesh=Fixture();invalidMesh.Scene.Meshes[0].Indices[0]=uint.MaxValue;Reject("new-invalid-static-mesh-rejected","MESH_INDEX",()=>ForwardPreviewAssets.Prepare(invalidMesh));
            var invalidTexture=Fixture();invalidTexture.Scene.Materials[0].BaseColorSrgbRgba[3]=0;Reject("new-invalid-static-texture-rejected","MATERIAL_UNSUPPORTED",()=>ForwardPreviewAssets.Prepare(invalidTexture));
            Reject("stale-render-epoch-rejected","PREVIEW_BINDING_STALE",()=>assets.CopyFrame(dynamic with{Binding=dynamic.Binding with{RenderEpoch=2}}));
            Reject("stale-manifest-rejected","PREVIEW_BINDING_STALE",()=>assets.CopyFrame(dynamic with{Binding=dynamic.Binding with{AssetHash=new('c',64)}}));
            Reject("foreign-run-rejected","PREVIEW_BINDING_STALE",()=>assets.CopyFrame(dynamic with{Binding=dynamic.Binding with{RunId="another-run"}}));
            Reject("foreign-build-rejected","PREVIEW_BINDING_STALE",()=>assets.CopyFrame(dynamic with{Binding=dynamic.Binding with{BuildHash=new('d',64)}}));
            Reject("invalid-camera-rejected","CAMERA_LIGHT_INVALID",()=>assets.CopyFrame(dynamic with{Camera=dynamic.Camera with{Exposure=0}}));
            var nanWorld=Matrix4x4.Identity;nanWorld.M11=float.NaN;Reject("nonfinite-world-rejected","INSTANCE_INVALID",()=>assets.CopyFrame(dynamic with{Instances=[dynamic.Instances[0] with{World=nanWorld}]}));
            Reject("singular-world-rejected","INSTANCE_INVALID",()=>assets.CopyFrame(dynamic with{Instances=[dynamic.Instances[0] with{World=default}]}));
            Reject("invalid-dynamic-mesh-index-rejected","INSTANCE_INVALID",()=>assets.CopyFrame(dynamic with{Instances=[dynamic.Instances[0] with{MeshIndex=1}]}));
            Reject("duplicate-object-id-rejected","INSTANCE_INVALID",()=>assets.CopyFrame(dynamic with{Instances=[dynamic.Instances[0],dynamic.Instances[0]]}));
            Reject("finite-transform-overflow-rejected","INSTANCE_NONFINITE",()=>assets.CopyFrame(dynamic with{Camera=dynamic.Camera with{ViewProjection=Matrix4x4.CreateScale(4)},Instances=[dynamic.Instances[0] with{World=Matrix4x4.CreateTranslation(float.MaxValue,0,0)}]}));
            Reject("invalid-ui-rejected","UI_QUAD_INVALID",()=>assets.CopyFrame(dynamic with{Ui=[dynamic.Ui[0] with{Width=2}]}));
            Reject("empty-instances-rejected","SCENE_BOUNDS",()=>assets.CopyFrame(dynamic with{Instances=[]}));
            Reject("state-hash-mismatch-rejected","FRAME_STATE_HASH",()=>assets.CopyFrame(dynamic with{Binding=dynamic.Binding with{StateSha256=new('0',64)}}));
            Reject("invalid-sim-epoch-rejected","FRAME_BINDING",()=>assets.CopyFrame(dynamic with{Binding=dynamic.Binding with{SimEpoch=0}}));
            Reject("invalid-profile-rejected","FRAME_PROFILE",()=>assets.CopyFrame(dynamic with{Profile="unsupported"}));
            var next=Fixture();next.Scene.Materials[0].BaseColorSrgbRgba[0]=220;next=next with{Binding=next.Binding with{AssetHash=new('e',64),RenderEpoch=2}};var replacement=ForwardPreviewAssets.Prepare(next);var nextFrame=replacement.CopyFrame(Dynamic(next));
            Check("replacement-cache-has-new-assets-and-epoch",replacement.RenderEpoch==2&&replacement.AssetHash==next.Binding.AssetHash&&nextFrame.Scene.Materials[0].BaseColorSrgbRgba[0]==220,"A new successful preparation owns the replacement bytes and identity.");
            var retained=assets.CopyFrame(dynamic);ForwardFrameValidation.Validate(retained);
            Check("old-cache-retained-after-rejections-and-replacement",assets.RenderEpoch==1&&retained.Scene.Meshes[0].Vertices.SequenceEqual(originalVertices)&&retained.Scene.Materials[0].BaseColorSrgbRgba.SequenceEqual(originalTexture),"Failed candidates and another prepared cache cannot mutate the old private asset copy.");
        }
        catch(Exception error){failure=error.GetType().Name+": "+error.Message;}
        var buildFiles=Directory.EnumerateFiles(AppContext.BaseDirectory).Where(p=>Path.GetExtension(p) is ".dll" or ".exe" or ".json").OrderBy(Path.GetFileName,StringComparer.Ordinal).Select(p=>new ReloadFile(Path.GetFileName(p),ForwardReloadPayload.Hash(File.ReadAllBytes(p)),new FileInfo(p).Length)).ToArray();string host=Environment.ProcessPath??"";
        var report=new ReloadCpuReport(failure is null&&checks.All(c=>c.Passed)?"passed":"failed",RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT",Environment.ProcessId,[],checks.ToArray(),failure,"CPU-only static private-copy ownership, cache identity and dynamic validation. No Vulkan device, renderer token/native upload, GPU frame or lifetime test executes here.")
        {
            BuildFiles=buildFiles,BuildHash=ForwardReloadPayload.Hash(Encoding.UTF8.GetBytes(string.Join("\n",buildFiles.Select(f=>f.Path+"="+f.Sha256)))),RuntimeHostPath=host,RuntimeHostSha256=ForwardReloadPayload.Hash(File.ReadAllBytes(host))
        };
        File.WriteAllText(Path.Combine(output,"report.json"),JsonSerializer.Serialize(report,ReloadProbeJson.Default.ReloadCpuReport)+"\n",new UTF8Encoding(false));Console.WriteLine(report.Status);return report.Status=="passed"?0:1;
    }
    private static ForwardFrameInput Fixture()
    {
        const string canonical="{\"fixture\":\"prepared-preview\"}";var binding=new ForwardBinding("preview-assets-cpu",new('a',64),canonical,ForwardReloadPayload.Hash(Encoding.UTF8.GetBytes(canonical)),new('b',64),1,1,1);
        var material=new ForwardMaterial("cpu-material",Vector4.One,0,.5f,[32,96,224,255],new('f',64),"PreviewAssetsSuite.Fixture");
        return new(binding,new([ForwardGeometry.Quad("cpu-mesh")],[material],[new(1,0,0,Matrix4x4.Identity,true,"cpu-entity")],ForwardCamera.Patch),"Desktop",true,true,[new(.1f,.1f,.2f,.2f,Vector4.One)]);
    }
    private static ForwardPreviewFrameInput Dynamic(ForwardFrameInput input)=>new(input.Binding,input.Scene.Camera,input.Scene.Instances.ToArray(),input.Profile,input.ShadowEnabled,input.Instanced,input.Ui.ToArray()){DirectionalShadowSelectionCamera=input.Scene.DirectionalShadowSelectionCamera};
    private static bool Same(ForwardFrameInput left,ForwardFrameInput right)=>left.Binding==right.Binding&&left.Profile==right.Profile&&left.ShadowEnabled==right.ShadowEnabled&&left.Instanced==right.Instanced&&left.Scene.Camera==right.Scene.Camera&&left.Scene.Instances.SequenceEqual(right.Scene.Instances)&&left.Ui.SequenceEqual(right.Ui)&&left.Scene.Meshes[0].Vertices.SequenceEqual(right.Scene.Meshes[0].Vertices)&&left.Scene.Meshes[0].Indices.SequenceEqual(right.Scene.Meshes[0].Indices)&&left.Scene.Materials[0].BaseColorSrgbRgba.SequenceEqual(right.Scene.Materials[0].BaseColorSrgbRgba);
}
