using System.Buffers.Binary;
using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static int StaticProbeAssetRun(string[] args)
    {
        var options=new Dictionary<string,string>(StringComparer.Ordinal);bool gpu=false;
        for(int i=0;i<args.Length;i++)
        {
            if(args[i]=="--gpu"){gpu=true;continue;}
            if(i+1>=args.Length||args[i] is not("--engine-root" or "--shaders" or "--output")||!options.TryAdd(args[i],args[++i]))return 2;
        }
        if(!options.ContainsKey("--output")||!options.ContainsKey("--engine-root")||gpu&&!options.ContainsKey("--shaders"))return 2;
        string output=Path.GetFullPath(options["--output"]);if(Directory.Exists(output)||File.Exists(output))return 2;Directory.CreateDirectory(output);
        var report=new PipelineReport{Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT",ProcessId=Environment.ProcessId,HostPath=Environment.ProcessPath!};
        report.HostSha256=Hash(File.ReadAllBytes(report.HostPath));report.BuildHash=Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,RuntimeFeature.IsDynamicCodeSupported?"Engine.Rendering.PipelineProbe.dll":"Engine.Rendering.PipelineProbe.exe")));
        try
        {
            Check("probe-asset-bounded-standalone",StaticProbeAsset.MaximumBytes==1_048_576,"SPB1 is independent of the unchanged owned Pipeline budget.");
            ProbeAssetReject("truncated-header",()=>StaticProbeAsset.Load("SPB1"u8));
            ProbeAssetReject("over-limit",()=>StaticProbeAsset.Load(new byte[StaticProbeAsset.MaximumBytes+1]));
            AuthoringCatalogCpuChecks();
            if(gpu)
            {
                using var cooker=new ShaderDevelopmentCooker(options["--engine-root"],Path.Combine(output,"cook"));
                StaticProbeAssetGpu(new RenderAuthoringJob(cooker),options["--shaders"],output,report);report.GpuStatus="passed";
            }
            report.Status="passed";
        }
        catch(Exception error){report.Status="failed";report.Failure=error.ToString();Console.Error.WriteLine(error);}
        report.Checks=Checks.ToArray();File.WriteAllText(Path.Combine(output,"report.json"),JsonSerializer.Serialize(report,PipelineJson.Default.PipelineReport)+"\n");
        Console.WriteLine(report.Status+" "+output);return report.Status=="passed"?0:1;
    }

    private static void StaticProbeAssetGpu(RenderAuthoringJob job,string shaders,string output,PipelineReport report)
    {
        var paths=new ForwardShaderPaths(Path.Combine(shaders,"forward.vert.spv"),Path.Combine(shaders,"hdr.frag.spv"),Path.Combine(shaders,"shadow.vert.spv"),Path.Combine(shaders,"ui.vert.spv"),Path.Combine(shaders,"ui.frag.spv"),Path.Combine(shaders,"forward.frag.spv.reflection.json"));var settings=new RenderPipelineSettings(ProbeTestSize,ProbeTestSize,ProbeTestSize,ProbeTestSize);
        var effects=new RenderPipelineShaderPaths(Path.Combine(shaders,"effects.comp.spv"));StaticProbeAsset? receiverOriginal=null,receiverLoaded=null;
        foreach(bool shadows in new[]{false,true})
        {
            string mode=shadows?"cascade":"shadow-free",folder=Path.Combine(output,mode);Directory.CreateDirectory(folder);
            using var session=job.CreateSession(paths,settings,effects);
            try
            {
                report.Device=session.DeviceInfo;RenderDirectionalShadow? declaration=shadows?ProbeCaptureMap(true,1):null;
                RenderShaderDefinition? room=null,caster=null;
                var built=job.Build(c=>
                {
                    RenderDirectionalShadow? map=null;
                    if(declaration is not null)map=c.DirectionalCascades(declaration.Id,"world",ProbeCaptureSun,ForwardCamera.Patch,declaration.Cascades,declaration.BlendFraction);
                    room=ProbeCaptureMaterial(map,true);caster=ProbeCaptureMaterial(map,false);c.Material("room",room);c.Material("caster",caster);
                    return c.Forward("scene","world","view").Color;
                },RenderTargetProfile.WindowsLight,session.Capabilities);
                Check("probe-asset-source-build-"+mode,built.Succeeded,built.Diagnostics.FirstOrDefault()?.Code??"Public capture source.");
                var scene=ProbeCaptureScene(report.BuildHash,room!,caster!);var source=scene.ToForwardFrameInput();
                var applied=session.TryApplyAuthoring(session.Revision,built.RequirePlan(),settings,effects,scene,"world",built.MaterialPrograms);
                Check("probe-asset-source-apply-"+mode,applied.Applied,applied.Code??"Applied");if(applied.PreviousTeardown is{} prior)report.Teardowns.Add(prior);
                byte[] packageBytes=job.SaveCurrent(session);File.WriteAllBytes(Path.Combine(folder,"capture-source.dpv"),packageBytes);var package=DevelopmentPipelinePackage.Load(packageBytes);
                var specularOptions=SpecularProbeOptions("room",Vector3.Zero) with{IncludeDeclaredShadows=shadows,BackgroundRadiance=new(.013f,.027f,.041f),ParallaxBox=new(new(-3),new(3))};
                var diffuseOptions=new StaticDiffuseProbeCaptureOptions(specularOptions.Id,specularOptions.Position,specularOptions.InfluenceRadius,specularOptions.CaptureSize,specularOptions.Source)
                {DiffuseSize=specularOptions.DiffuseSize,Samples=specularOptions.Samples,NearPlane=specularOptions.NearPlane,FarPlane=specularOptions.FarPlane,BackgroundRadiance=specularOptions.BackgroundRadiance,IncludeDeclaredShadows=shadows};
                var baked=new StaticSpecularProbeBakeJob().Bake(package,source,specularOptions);report.Teardowns.Add(baked.Teardown);
                Check("probe-asset-real-six-faces-"+mode,baked.CapturedFaces==6&&baked.ExplicitLinearTensorReadbackBytes==6L*ProbeTestSize*ProbeTestSize*16&&baked.Probe.Provenance.Capture.CapturedRadianceSha256==baked.CapturedRadiance.ContentSha256,"Real six-face HDR, captured-radiance provenance and explicit readback count.");
                for(int face=0;face<6;face++)File.WriteAllBytes(Path.Combine(folder,"captured-"+face+".f32"),MemoryMarshal.AsBytes(baked.CapturedRadiance.CopyFace(face).AsSpan()).ToArray());
                var originalSpecular=StaticProbeAsset.Create(baked.Probe,specularOptions);var originalDiffuse=StaticProbeAsset.Create(baked.Probe.DiffuseProbe,diffuseOptions);
                var specular=ProbeAssetRoundtrip(originalSpecular,package,source,Path.Combine(folder,"specular.spb"),mode+"-specular");
                var diffuse=ProbeAssetRoundtrip(originalDiffuse,package,source,Path.Combine(folder,"diffuse.spb"),mode+"-diffuse");
                ProbeAssetWireRejections(originalSpecular,mode);ProbeAssetWireRejections(originalDiffuse,mode+"-diffuse");
                ProbeAssetReject("create-recipe-samples-"+mode,()=>StaticProbeAsset.Create(baked.Probe,specularOptions with{Samples=specularOptions.Samples+1}));
                ProbeAssetReject("create-recipe-position-"+mode,()=>StaticProbeAsset.Create(baked.Probe.DiffuseProbe,diffuseOptions with{Position=new(.125f,0,0)}));
                ProbeAssetReject("create-recipe-signed-zero-"+mode,()=>StaticProbeAsset.Create(baked.Probe.DiffuseProbe,diffuseOptions with{Position=new(BitConverter.Int32BitsToSingle(unchecked((int)0x80000000)),0,0)}));
                specular.RequireCurrentSource(package,source with{Binding=source.Binding with{Tick=source.Binding.Tick+1}});
                const string auditState="{\"auditOnly\":1}";
                specular.RequireCurrentSource(package,source with{Binding=source.Binding with{CanonicalState=auditState,StateSha256=Hash(Encoding.UTF8.GetBytes(auditState))}});
                var raster=source with{Scene=source.Scene with{Camera=source.Scene.Camera with{Eye=new(.2f,0,4)},DirectionalShadowSelectionCamera=source.Scene.Camera}};
                specular.RequireCurrentSource(package,raster);Check("probe-asset-raster-camera-audit-"+mode,true,"Capture recipe and explicit fixed selection do not treat raster Eye or Tick as scene edits.");
                var moved=source with{Scene=source.Scene with{Instances=source.Scene.Instances.Select(i=>i.ObjectId==2?i with{World=Matrix4x4.CreateScale(.7f,.7f,1)*Matrix4x4.CreateTranslation(-.6f,.1f,-1)}:i).ToArray()}};
                TextureCubeAsset? currentRadiance=null;
                foreach(var asset in new[]{diffuse,specular})
                {
                    ProbeAssetReject("transform-stale-"+mode+asset.Kind,()=>asset.RequireCurrentSource(package,moved),"PROBE_CAPTURE_SOURCE_STALE");
                    ProbeAssetReject("caster-stale-"+mode+asset.Kind,()=>asset.RequireCurrentSource(package,ProbeCaptureWithoutCasterShadow(source)),"PROBE_CAPTURE_SOURCE_STALE");
                    byte[] accepted=asset.Save();using var cancelled=new CancellationTokenSource();cancelled.Cancel();
                    try{_=asset.Rebake(package,moved,cancelled.Token);throw new RenderContractException("VERIFY_PROBE_ASSET_CANCEL");}
                    catch(OperationCanceledException){Check("probe-asset-cancel-old-kept-"+mode+asset.Kind,asset.Save().AsSpan().SequenceEqual(accepted),"Pre-cancel preserves the accepted asset bytes.");}
                    ProbeAssetReject("rebake-invalid-input-"+mode+asset.Kind,()=>asset.Rebake(package,source with{Scene=source.Scene with{Camera=source.Scene.Camera with{Ambient=1}}}),"PROBE_CAPTURE_SOURCE_SETTINGS");
                    var fresh=asset.Rebake(package,moved);report.Teardowns.Add(fresh.Teardown);fresh.Asset.RequireCurrentSource(package,moved);
                    Check("probe-asset-explicit-rebake-"+mode+asset.Kind,fresh.Asset.Kind==asset.Kind&&fresh.CapturedFaces==6&&fresh.ExplicitLinearTensorReadbackBytes==baked.ExplicitLinearTensorReadbackBytes&&fresh.Asset.ContentSha256!=asset.ContentSha256&&fresh.CapturedRadiance.ContentSha256!=baked.CapturedRadiance.ContentSha256&&asset.Save().AsSpan().SequenceEqual(accepted),"Current transform changes real HDR pixels and asset hash; old asset stays unchanged.");
                    File.WriteAllBytes(Path.Combine(folder,"rebaked-"+asset.Kind+".spb"),fresh.Asset.Save());
                    if(currentRadiance is null)currentRadiance=fresh.CapturedRadiance;
                    else ProbeAssetCubeExact("rebake-shared-current-raw-"+mode,currentRadiance,fresh.CapturedRadiance);
                    for(int face=0;face<6;face++)File.WriteAllBytes(Path.Combine(folder,"rebaked-"+asset.Kind+"-"+face+".f32"),MemoryMarshal.AsBytes(fresh.CapturedRadiance.CopyFace(face).AsSpan()).ToArray());
                }
                if(declaration is not null)
                {
                    var maps=declaration.Cascades.Select(m=>m with{ViewProjection=m.ViewProjection*Matrix4x4.CreateTranslation(.08f,-.03f,.01f),DepthBias=.002f}).ToArray();
                    var current=declaration.WithCascades(ForwardCamera.Patch,maps,declaration.BlendFraction);var updatedScene=scene.WithDirectionalShadowValues(current);
                    job.SetDirectionalShadowValues(session,session.Revision,current,updatedScene);var currentPackage=DevelopmentPipelinePackage.Load(job.SaveCurrent(session));
                    foreach(var asset in new[]{diffuse,specular})ProbeAssetReject("projection-stale-"+asset.Kind,()=>asset.RequireCurrentSource(currentPackage,updatedScene.ToForwardFrameInput()),"PROBE_CAPTURE_SOURCE_STALE");
                    var renewed=specular.Rebake(currentPackage,updatedScene.ToForwardFrameInput());report.Teardowns.Add(renewed.Teardown);renewed.Asset.RequireCurrentSource(currentPackage,updatedScene.ToForwardFrameInput());
                    Check("probe-asset-current-package-rebake",renewed.Asset.ContentSha256!=specular.ContentSha256&&renewed.Asset.Inspect().Capture.ShadowDeclarationSha256==current.ContentSha256,"Caller supplies a new package and current projection; old package equality is not required for explicit rebake.");
                }
                ProbeAssetInspectChild(Path.Combine(folder,"specular.spb"),Path.Combine(folder,"inspect-child"),specular,folder,mode);
                receiverOriginal=originalSpecular;receiverLoaded=specular;
            }
            finally{session.Dispose();report.Teardowns.Add(session.Resources());}
        }
        ProbeAssetReceiverRoundtrip(job,paths,settings,effects,receiverOriginal!,receiverLoaded!,report,output);
        Check("probe-asset-all-native-reclaimed",report.Teardowns.All(r=>r.Created==r.Destroyed&&r.Live==0&&r.AllocationBytes==0),"Source, capture, explicit rebake, receivers and owned restore reclaim all tracked resources.");
    }

    private static StaticProbeAsset ProbeAssetRoundtrip(StaticProbeAsset asset,DevelopmentPipelinePackage package,ForwardFrameInput source,string file,string tag)
    {
        byte[] bytes=asset.Save();File.WriteAllBytes(file,bytes);var loaded=StaticProbeAsset.Load(bytes);loaded.RequireCurrentSource(package,source);
        Check("probe-asset-header-"+tag,bytes.Length<=StaticProbeAsset.MaximumBytes&&bytes.AsSpan(0,4).SequenceEqual("SPB1"u8)&&BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(4))==1&&BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(12))==bytes.Length-48&&SHA256.HashData(bytes.AsSpan(48)).AsSpan().SequenceEqual(bytes.AsSpan(16,32)),"Bounded version/type/length and exact body digest.");
        Check("probe-asset-deterministic-bytes-"+tag,loaded.ContentSha256==asset.ContentSha256&&loaded.ContentSha256==Hash(bytes)&&loaded.Save().AsSpan().SequenceEqual(bytes)&&asset.Save().AsSpan().SequenceEqual(bytes),"Load performs no capture/convolution and preserves the complete canonical SPB1 bytes.");
        Check("probe-asset-recipe-provenance-"+tag,asset.Kind==loaded.Kind&&asset.DiffuseOptions==loaded.DiffuseOptions&&asset.SpecularOptions==loaded.SpecularOptions&&asset.DiffuseProbe.Provenance==loaded.DiffuseProbe.Provenance&&asset.DiffuseProbe.ContentSha256==loaded.DiffuseProbe.ContentSha256&&asset.SpecularProbe?.Provenance==loaded.SpecularProbe?.Provenance&&asset.SpecularProbe?.ContentSha256==loaded.SpecularProbe?.ContentSha256,"All recipe, source/Shadow provenance and derived hashes survive load.");
        ProbeAssetCubeExact(tag+"-diffuse",asset.DiffuseProbe.DiffuseCube,loaded.DiffuseProbe.DiffuseCube);
        if(asset.SpecularProbe is{} specular)ProbeAssetCubeExact(tag+"-specular",specular.SpecularCube,loaded.SpecularProbe!.SpecularCube);
        var saved=asset.Save();bytes[^1]^=1;var exported=asset.Save();exported[48]^=1;var faceCopy=loaded.DiffuseProbe.DiffuseCube.CopyFace(0);faceCopy[0]=999;
        if(loaded.SpecularProbe is{} reflection){var mipCopy=reflection.SpecularCube.CopyFace(0,reflection.SpecularCube.MipCount-1);mipCopy[0]=999;}
        var inspection=loaded.Inspect();var changed=inspection with{Id="caller-mutation",Recipe=inspection.Recipe with{Samples=inspection.Recipe.Samples+1}};
        Check("probe-asset-public-owned-"+tag,asset.Save().AsSpan().SequenceEqual(saved)&&loaded.Save().AsSpan().SequenceEqual(saved)&&loaded.Inspect()==inspection&&changed!=inspection,"Input bytes, Save arrays, CopyFace and immutable inspection derivatives cannot mutate the asset.");
        string inspect=JsonSerializer.Serialize(inspection,StaticProbeAssetJson.Default.StaticProbeAssetInspection);using var json=JsonDocument.Parse(inspect);
        Check("probe-asset-readable-inspect-"+tag,json.RootElement.GetProperty("position").TryGetProperty("x",out _)&&json.RootElement.GetProperty("recipe").GetProperty("backgroundRadiance").GetProperty("z").GetSingle()==asset.DiffuseOptions.BackgroundRadiance.Z,"Vectors use explicit DTO properties; JSON is readable under CoreCLR and NativeAOT.");
        File.WriteAllText(Path.ChangeExtension(file,".inspect.json"),inspect+"\n");return loaded;
    }

    private static void ProbeAssetCubeExact(string tag,TextureCubeAsset before,TextureCubeAsset after)
    {
        bool exact=before.Size==after.Size&&before.MipCount==after.MipCount&&before.ContentSha256==after.ContentSha256;
        for(int mip=0;mip<before.MipCount&&exact;mip++)for(int face=0;face<6;face++)exact&=MemoryMarshal.AsBytes(before.CopyFace(face,mip).AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(after.CopyFace(face,mip).AsSpan()));
        Check("probe-asset-full-cube-bits-"+tag,exact,"Every mip and face retains exact float bits.");
    }

    private static void ProbeAssetWireRejections(StaticProbeAsset asset,string tag)
    {
        byte[] original=asset.Save();
        void Corrupt(string name,Action<byte[]> patch,string expected,bool repair=true){var bytes=original.ToArray();patch(bytes);if(repair)ProbeAssetRepairBodyHash(bytes);ProbeAssetReject("wire-"+tag+"-"+name,()=>StaticProbeAsset.Load(bytes),expected);}
        int cursor=48;
        int StringField(){int value=cursor+4;cursor+=4+BinaryPrimitives.ReadInt32LittleEndian(original.AsSpan(cursor));return value;}
        int id=StringField(),recipe=cursor;cursor+=53;
        if(asset.Kind==StaticProbeAssetKind.Specular){cursor+=4;bool hasBox=original[cursor++]!=0;if(hasBox)cursor+=24;}
        for(int i=0;i<4;i++)_=StringField();int provenance=cursor;cursor+=32;_=StringField();int provenanceShadows=cursor++;
        _=StringField();_=StringField();int hashOffset=StringField();_=StringField();int cubeLength=cursor;int cube=cursor+4;cursor+=4+BinaryPrimitives.ReadInt32LittleEndian(original.AsSpan(cursor));
        Corrupt("magic",b=>b[0]^=1,"PROBE_ASSET_MAGIC",false);Corrupt("version",b=>BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(4),2),"PROBE_ASSET_VERSION",false);
        Corrupt("kind",b=>BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(8),2),"PROBE_ASSET_KIND",false);Corrupt("body-length",b=>BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(12),uint.MaxValue),"PROBE_ASSET_LENGTH",false);
        Corrupt("body-hash",b=>b[^1]^=1,"PROBE_ASSET_BODY_HASH",false);ProbeAssetReject("wire-"+tag+"-outer-trailing",()=>StaticProbeAsset.Load(original.Concat(new byte[]{0}).ToArray()),"PROBE_ASSET_LENGTH");
        ProbeAssetReject("wire-"+tag+"-truncated",()=>StaticProbeAsset.Load(original.AsSpan(0,original.Length-1)),"PROBE_ASSET_LENGTH");
        var trailing=original.Concat(new byte[]{0}).ToArray();BinaryPrimitives.WriteUInt32LittleEndian(trailing.AsSpan(12),(uint)(trailing.Length-48));ProbeAssetRepairBodyHash(trailing);
        ProbeAssetReject("wire-"+tag+"-inner-trailing",()=>StaticProbeAsset.Load(trailing),"PROBE_ASSET_TRAILING");
        Corrupt("string-length",b=>BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(48),int.MaxValue),"PROBE_ASSET_STRING_LENGTH");
        Corrupt("invalid-utf8",b=>b[id]=0xff,"PROBE_ASSET_STRING");Corrupt("boolean",b=>b[recipe+52]=2,"PROBE_ASSET_BOOLEAN");
        Corrupt("recipe-nan",b=>BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(recipe+28),unchecked((int)0x7fc00000)),"PROBE_CAPTURE_VALUES");
        Corrupt("recipe-provenance",b=>BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(provenance+8),asset.DiffuseOptions.Samples+1),"PROBE_ASSET_RECIPE");
        Corrupt("shadow-provenance",b=>b[provenanceShadows]=(byte)(asset.DiffuseOptions.IncludeDeclaredShadows?0:1),"PROBE_ASSET_PROVENANCE");
        Check("probe-asset-cube-field-"+tag,original.AsSpan(cube,4).SequenceEqual("CUB1"u8),"Length-delimited real nested Cube payload located.");
        Corrupt("cube-length",b=>BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(cubeLength),int.MaxValue),"PROBE_ASSET_CUBE_LENGTH");
        Corrupt("cube-mips",b=>BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(cube+8),32),"CUBE_PAYLOAD");
        Corrupt("cube-nan",b=>BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(cube+16),unchecked((int)0x7fc00000)),"CUBE_VALUE");
        Corrupt("cube-alpha",b=>BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(cube+28),BitConverter.SingleToInt32Bits(.5f)),"CUBE_VALUE");
        Corrupt("metadata-hash",b=>b[hashOffset]=(byte)(b[hashOffset]=='a'?'b':'a'),"PROBE_ASSET_CONTENT_HASH");
        if(asset.SpecularProbe is{} specular)
        {
            _=StringField();cursor+=4;int specularHash=StringField();_=StringField();_=StringField();int environmentSource=StringField(),environmentSamples=cursor;cursor+=4;int specularLength=cursor;
            Corrupt("environment-source",b=>b[environmentSource]=(byte)(b[environmentSource]=='a'?'b':'a'),"PROBE_ASSET_ENVIRONMENT_HASH");
            Corrupt("environment-samples",b=>BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(environmentSamples),specular.Environment.Samples+1),"PROBE_ASSET_ENVIRONMENT_HASH");
            var partialCube=TextureCubeAsset.FromMips(specular.SpecularCube.Size,new[]{Enumerable.Range(0,6).Select(face=>specular.SpecularCube.CopyFace(face)).ToArray()});
            byte[] partialPayload=CubePayload.Encode(partialCube);var incomplete=new byte[specularLength+4+partialPayload.Length];original.AsSpan(0,specularLength).CopyTo(incomplete);
            BinaryPrimitives.WriteInt32LittleEndian(incomplete.AsSpan(specularLength),partialPayload.Length);partialPayload.CopyTo(incomplete.AsSpan(specularLength+4));
            Encoding.UTF8.GetBytes(partialCube.ContentSha256).CopyTo(incomplete.AsSpan(specularHash,64));BinaryPrimitives.WriteUInt32LittleEndian(incomplete.AsSpan(12),(uint)(incomplete.Length-48));ProbeAssetRepairBodyHash(incomplete);
            ProbeAssetReject("wire-"+tag+"-valid-cube-incomplete-specular-mips",()=>StaticProbeAsset.Load(incomplete),"ENVIRONMENT_BAKED_BOUNDS");
        }
    }
    private static void ProbeAssetRepairBodyHash(byte[] bytes)=>SHA256.HashData(bytes.AsSpan(48)).CopyTo(bytes.AsSpan(16,32));
    private static void ProbeAssetReject(string tag,Action action,string? expected=null)
    {
        try{action();}catch(RenderContractException error){Check("probe-asset-reject-"+tag,expected is null||error.Code==expected,"Expected "+(expected??"a concrete SPB1 contract diagnostic")+"; received "+error.Code);return;}
        throw new RenderContractException("VERIFY_PROBE_ASSET_REJECTION_"+tag);
    }

    private static void ProbeAssetReceiverRoundtrip(RenderAuthoringJob job,ForwardShaderPaths paths,RenderPipelineSettings settings,RenderPipelineShaderPaths effects,StaticProbeAsset original,StaticProbeAsset loaded,PipelineReport report,string output)
    {
        foreach(bool deferred in new[]{false,true})
        {
            string mode=deferred?"deferred":"forward";byte[]? expected=null;using var session=job.CreateSession(paths,settings,effects);
            try
            {
                int version=0;
                foreach(var asset in new[]{original,loaded})
                {
                    string tag=mode+"-"+version++;
                    var donors=new[]{asset.SpecularProbe!};var material=deferred?null:StaticSpecularMaterial(donors,true);var lighting=deferred?StaticSpecularLighting(donors,true):null;
                    var scene=StaticSpecularReceiverScene(report.BuildHash,material);
                    var applied=job.TryApply(session,session.Revision,scene,"world",settings,effects,c=>{if(deferred)return c.Deferred("scene","world","view",lighting!,256L*1024*1024).Color;c.Material("receiver",material!);return c.Forward("scene","world","view").Color;},deferred?RenderTargetProfile.WindowsDeferred:RenderTargetProfile.WindowsLight);
                    Check("probe-asset-receiver-apply-"+tag,applied.Applied,applied.Diagnostics.FirstOrDefault()?.Code??"Restored probe uses existing public composition.");if(applied.Application?.PreviousTeardown is{} old)report.Teardowns.Add(old);
                    var color=session.Capture(scene.ToForwardFrameInput()).ColorRgba;
                    if(expected is null)expected=color;else Check("probe-asset-restored-output-exact-"+mode,expected.AsSpan().SequenceEqual(color),"Original and loaded standalone probe render identical Forward/Deferred output.");
                    _=session.Draw(scene.ToForwardFrameInput());Check("probe-asset-receiver-normal-zero-"+tag,session.LastReadbackObservation() is{HostMappedBytes:0,Copies.Length:0},"Normal receiver Draw adds no image readback.");
                    var package=DevelopmentPipelinePackage.Load(job.SaveCurrent(session));using var restored=package.CreateRenderer();
                    try{Check("probe-asset-owned-receiver-cold-"+tag,restored.CaptureComposition(StaticSpecularReceiverScene(report.BuildHash,null),"world").ColorRgba.AsSpan().SequenceEqual(color),"Derived pipeline retains owned Cube products without requiring standalone asset or capture source.");}
                    finally{restored.Dispose();report.Teardowns.Add(restored.Resources());}
                }
                File.WriteAllBytes(Path.Combine(output,"restored-"+mode+".rgba"),expected!);
            }
            finally{session.Dispose();report.Teardowns.Add(session.Resources());}
        }
    }

    private static void ProbeAssetInspectChild(string input,string output,StaticProbeAsset asset,string logDirectory,string tag)
    {
        var start=new ProcessStartInfo(Environment.ProcessPath!){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
        if(RuntimeFeature.IsDynamicCodeSupported)start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory,"Engine.Rendering.PipelineProbe.dll"));
        foreach(string value in new[]{"probe-asset-inspect","--input",input,"--output",output})start.ArgumentList.Add(value);
        using var child=Process.Start(start)??throw new IOException("PROBE_ASSET_INSPECT_CHILD");var stdout=child.StandardOutput.ReadToEndAsync();var stderr=child.StandardError.ReadToEndAsync();
        if(!child.WaitForExit(120_000)){child.Kill(true);throw new TimeoutException("PROBE_ASSET_INSPECT_CHILD");}
        File.WriteAllText(Path.Combine(logDirectory,"inspect-child.stdout.log"),stdout.GetAwaiter().GetResult());File.WriteAllText(Path.Combine(logDirectory,"inspect-child.stderr.log"),stderr.GetAwaiter().GetResult());
        var observed=child.ExitCode==0?JsonSerializer.Deserialize(File.ReadAllBytes(Path.Combine(output,"asset-inspect.json")),StaticProbeAssetJson.Default.StaticProbeAssetInspectReport):null;
        Check("probe-asset-separate-pid-inspect-"+tag,child.ExitCode==0&&observed is{Status:"passed",GpuStatus:"not-requested",SourceCurrentVerified:false}&&observed.ProcessId!=Environment.ProcessId&&observed.Asset==asset.Inspect()&&File.ReadAllBytes(Path.Combine(output,"canonical.spb")).AsSpan().SequenceEqual(asset.Save()),"Separate PID loads and inspects SPB1 without Scene, capture package or GPU; canonical bytes and all metadata match.");
    }
    private static int StaticProbeAssetInspectRun(string[] args)
    {
        var options=new Dictionary<string,string>(StringComparer.Ordinal);
        for(int i=0;i<args.Length;i++)if(i+1>=args.Length||args[i] is not("--input" or "--output")||!options.TryAdd(args[i],args[++i]))return 2;
        if(options.Count!=2)return 2;string output=Path.GetFullPath(options["--output"]);if(Directory.Exists(output)||File.Exists(output))return 2;
        try
        {
            var file=new FileInfo(options["--input"]);if(file.Length is <48 or >StaticProbeAsset.MaximumBytes)throw new RenderContractException("PROBE_ASSET_INSPECT_INPUT_SIZE");
            byte[] bytes=File.ReadAllBytes(file.FullName);var asset=StaticProbeAsset.Load(bytes);Directory.CreateDirectory(output);
            var report=new StaticProbeAssetInspectReport("passed",RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT",Environment.ProcessId,Hash(bytes),false,"not-requested",asset.Inspect());
            File.WriteAllBytes(Path.Combine(output,"canonical.spb"),asset.Save());File.WriteAllText(Path.Combine(output,"asset-inspect.json"),JsonSerializer.Serialize(report,StaticProbeAssetJson.Default.StaticProbeAssetInspectReport)+"\n");
            Console.WriteLine(JsonSerializer.Serialize(report,StaticProbeAssetJson.Default.StaticProbeAssetInspectReport));return 0;
        }
        catch(Exception error){Console.Error.WriteLine(error);return 1;}
    }
}

internal sealed record StaticProbeAssetInspectReport(string Status,string Runtime,int ProcessId,string FileSha256,bool SourceCurrentVerified,string GpuStatus,StaticProbeAssetInspection Asset);
[JsonSourceGenerationOptions(PropertyNamingPolicy=JsonKnownNamingPolicy.CamelCase,WriteIndented=true)]
[JsonSerializable(typeof(StaticProbeAssetInspectReport))]
[JsonSerializable(typeof(StaticProbeAssetInspection))]
internal sealed partial class StaticProbeAssetJson:JsonSerializerContext;
