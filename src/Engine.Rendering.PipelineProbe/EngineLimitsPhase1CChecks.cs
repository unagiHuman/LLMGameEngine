using System.Buffers.Binary;
using System.Diagnostics;
using System.IO.Compression;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static readonly PipelineArchiveBudget PhaseCArchive=PipelineArchiveBudget.FromInputBytes(64L<<20);
    private static readonly ShaderCookCacheBudget PhaseCCache=new(2<<20,32L<<20,128L<<20,256L<<20,40,64);
    internal static int PipelineArchiveRun(string[] args)
    {
        try
        {
            var options=new Dictionary<string,string>();for(int i=0;i<args.Length;i+=2)options.Add(args[i],args[i+1]);
            long bytes=long.Parse(options["--input-bytes"],System.Globalization.CultureInfo.InvariantCulture);
            var budget=PipelineArchiveBudget.FromInputBytes(bytes);string path=options["--input"];
            if(Path.GetExtension(path)==".tpb")
            {
                using var stream=File.OpenRead(path);if(stream.Length>budget.SavedBytes)throw new RenderContractException("PROBE_PIPELINE_SIZE");
                var payload=new byte[checked((int)stream.Length)];stream.ReadExactly(payload);
                var asset=StaticProbePipelineAsset.Load(payload,budget);Console.WriteLine(asset.ContentSha256);return 0;
            }
            var package=DevelopmentPipelinePackage.ReadFile(path,budget);
            if(options.TryGetValue("--expected",out var expected)&&package.PayloadSha256!=expected)throw new RenderContractException("ARCHIVE_HASH_MISMATCH");
            Console.WriteLine(package.PayloadSha256);return 0;
        }
        catch(Exception e){Console.Error.WriteLine(e);return 1;}
    }
    private static int EngineLimitsPhase1CRun(string[] args)
    {
        var options=new Dictionary<string,string>();bool gpu=false;
        for(int i=0;i<args.Length;i++){if(args[i]=="--gpu"){gpu=true;continue;}options.Add(args[i],args[++i]);}
        string output=Path.GetFullPath(options["--output"]),root=Path.GetFullPath(options["--engine-root"]),shaders=Path.GetFullPath(options["--shaders"]);
        if(Directory.Exists(output))return 2;Directory.CreateDirectory(output);
        var report=new PipelineReport{Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT",ProcessId=Environment.ProcessId,BuildHash=Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,RuntimeFeature.IsDynamicCodeSupported?"Engine.Rendering.PipelineProbe.dll":"Engine.Rendering.PipelineProbe.exe")))};
        try
        {
            var timer=Stopwatch.StartNew();
            using var cooker=new ShaderDevelopmentCooker(root,Path.Combine(output,"cook"),Path.Combine(output,"disk"),ShaderCookReflectionEncoding.CompilerJson,PhaseCCache);
            var packages=new List<PostShaderPackage>();
            for(int i=0;i<25;i++)
            {
                var program=PhaseCProgram(i, i==0?4500:1000,ShaderCapacity.DeviceBudget);
                var package=cooker.Cook(program,RenderShaderKind.Compute).Package;packages.Add(package);
            }
            Check("phase1c-cook-25",packages.Select(p=>p.Manifest.CacheKey).Distinct().Count()==25,"25種類の有効製品を実Cook。");
            string first=Path.GetDirectoryName(packages[0].PackagePath)!;
            long sourceBytes=new FileInfo(Path.Combine(first,"post.slang")).Length;
            Check("phase1c-source-over-1MiB",sourceBytes>1048576,"生成Source="+sourceBytes+"byte、Cook="+timer.Elapsed.TotalMilliseconds+"ms。");
            EngineLimitsReject("phase1c-legacy-source-budget",()=>ShaderDevelopmentCooker.CookPostToDirectory(PhaseCProgram(0,4050,ShaderCapacity.Standard,false),RenderShaderKind.Compute,root,Path.Combine(output,"legacy-denied")));
            packages[0]=PhaseCPaddedSpirv(packages[0],output);
            var paths=new ForwardShaderPaths(Path.Combine(shaders,"forward.vert.spv"),Path.Combine(shaders,"hdr.frag.spv"),Path.Combine(shaders,"shadow.vert.spv"),Path.Combine(shaders,"ui.vert.spv"),Path.Combine(shaders,"ui.frag.spv"),Path.Combine(shaders,"forward.frag.spv.reflection.json"));
            var material=cooker.CookMaterial(MaterialShaderAuthoring.Fragment()).Package;
            var settings=new RenderPipelineSettings(16,16,16,16);var effects=new RenderPipelineShaderPaths(Path.Combine(shaders,"effects.comp.spv"));
            PhaseCLegacy(material,settings,paths,effects,cooker,output,gpu);
            var b=new ColorPipelineBuilder(RenderResourceProfile.DeviceBudget);b.UseDeviceBudget(new(128L<<20,64L<<20));
            for(int i=0;i<packages.Count;i++)b.Compute("c"+i,packages[i],b.StorageBuffer("b"+i,new(2,2)));
            var plan=b.Build(b.ToneMap("tone",b.SceneColor));
            byte[] payload=DevelopmentPipelinePackage.Create(material,null,settings,paths,effects.EffectsCompute,plan);
            string saved=Path.Combine(output,"large.dpv");File.WriteAllBytes(saved,payload);
            int expanded=BinaryPrimitives.ReadInt32LittleEndian(payload.AsSpan(8));
            Check("phase1c-expanded-over-8MiB",expanded>8*1048576,"DPV7保存="+payload.Length+"、展開="+expanded+"byte。");
            var restored=DevelopmentPipelinePackage.Load(payload,PhaseCArchive);
            Check("phase1c-new-roundtrip",restored.PayloadSha256==Hash(payload)&&restored.ColorPipeline!.Passes.Count(p=>p.Shader is not null)==25&&ColorPipelineJson.Write(plan,p=>p.Manifest.CacheKey,s=>s.ContentSha256??string.Empty)==ColorPipelineJson.Write(restored.ColorPipeline,p=>p.Manifest.CacheKey,s=>s.ContentSha256??string.Empty),"25番目まで全IR・参照・hashを維持。");
            EngineLimitsReject("phase1c-explicit-load-required",()=>DevelopmentPipelinePackage.Load(payload));
            PhaseCCorruptions(payload);
            PipelineArchiveBudget.ValidateCheckpoint(payload.Length,1024,64L<<20);
            EngineLimitsReject("phase1c-parent-budget",()=>PipelineArchiveBudget.ValidateCheckpoint(49L<<20,1024,64L<<20));
            PhaseCChild(saved,Hash(payload));
            if(options.TryGetValue("--legacy-tpb",out var legacyTpb))PhaseCTpb(legacyTpb,plan,material,settings,paths,effects,output);
            using(var hit=new ShaderDevelopmentCooker(root,Path.Combine(output,"disk-hit"),Path.Combine(output,"disk"),ShaderCookReflectionEncoding.CompilerJson,PhaseCCache))
            {
                var result=hit.Cook(packages[1].Program,RenderShaderKind.Compute);
                Check("phase1c-persistent-hit",result.CacheHit&&hit.PersistentCacheHits==1&&hit.CompilerStarts==0,"別Cookerで予算・ABI・compiler一致の製品を復元。");
            }
            using(var small=new ShaderDevelopmentCooker(root,Path.Combine(output,"eviction"),Path.Combine(output,"retire-disk"),ShaderCookReflectionEncoding.CompilerJson,new(2<<20,32L<<20,32L<<20,40L<<20,1,1)))
            {
                var old=small.Cook(packages[1].Program,RenderShaderKind.Compute).Package;
                _=small.Cook(packages[2].Program,RenderShaderKind.Compute);
                Check("phase1c-cache-retirement",small.CacheRetirements==1&&Directory.EnumerateDirectories(Path.Combine(output,"retire-disk"),"post-*",SearchOption.AllDirectories).Count()==1&&old.Manifest.CacheKey==packages[1].Manifest.CacheKey,"memory/diskの古いentryを退役、返却済み製品は保持。");
            }
            if(gpu)
            {
                var input=Input(report.BuildHash);var prepare=Stopwatch.StartNew();using var renderer=restored.CreateRenderer();prepare.Stop();
                try
                {
                    var frame=renderer.CapturePipeline(input);
                    report.Device=renderer.DeviceInfo;
                    Check("phase1c-runtime-observation",true,$"16x16、準備{prepare.Elapsed.TotalMilliseconds:F3}ms、GPU stage合計{frame.PassTimings.Sum(t=>t.GpuMilliseconds??0):F3}ms、native現在量{renderer.Resources().AllocationBytes}byte。全frame時間・速度比・ピークheapの認定ではない。");
                    Check("phase1c-large-gpu",renderer.ReadPipelineTensor("user-buffer-b0").All(v=>Math.Abs(v-.25f)<1e-6f)&&frame.ColorRgba.Length==1024,"1.2MiB SPIR-Vと1MiB超Sourceを含むowned製品をGPU実行。");
                }
                finally{renderer.Dispose();report.Teardowns.Add(renderer.Resources());}
                PhaseCDriverCache(paths with{MaterialPackage=material},settings,effects with{ColorPipeline=restored.ColorPipeline},input,output,report);
                EngineLimitsBudgetFailure([cooker.Cook(EngineLimitsScalar(),RenderShaderKind.Compute).Package,
                    cooker.Cook(EngineLimitsNative(ShaderCapacity.DeviceBudget),RenderShaderKind.Compute).Package,
                    cooker.Cook(EngineLimitsNodes(ShaderCapacity.DeviceBudget),RenderShaderKind.Compute).Package,
                    cooker.Cook(EngineLimitsSamples(ShaderCapacity.DeviceBudget,9),RenderShaderKind.Compute).Package],paths,settings,effects,input,report,"phase1c");
                report.GpuStatus="passed";
            }
            Check("phase1c-all-reclaimed",report.Teardowns.All(t=>t.Live==0&&t.AllocationBytes==0),"失敗候補と正常終了の全GPU資源を回収。");
            report.Status="passed";
        }
        catch(Exception e){report.Status="failed";report.Failure=e.ToString();Console.Error.WriteLine(e);}
        report.Checks=Checks.ToArray();File.WriteAllText(Path.Combine(output,"report.json"),JsonSerializer.Serialize(report,PipelineJson.Default.PipelineReport));
        Console.WriteLine(report.Status+" "+Path.Combine(output,"report.json"));return report.Status=="passed"?0:1;
    }
    private static ShaderProgram PhaseCProgram(int seed,int calls,ShaderCapacity capacity,bool noise=true)
    {
        var g=new ShaderGraphBuilder(capacity);g.ReuseComputeConstantProofs();g.OutlineComputeValidation();
        var parameters=Enumerable.Range(0,16).Select(i=>new ShaderNativeParameter("p"+i,ShaderValueType.Float,ShaderSemantic.None)).ToArray();
        string name="phaseC"+seed+new string('x',45);
        g.RegisterNative(new(name,ShaderValueType.Float,ShaderSemantic.None,parameters,"p0",[ShaderStage.Compute],["float32"]));
        g.OutlineComputeNativeFunctions(name);var value=g.Constant(.25f,source:new("phaseC",1));var arguments=Enumerable.Repeat(ShaderValue.From(value),16).ToArray();
        for(int i=0;i<calls;i++)value=g.Call<ShaderFloat>(name,new("phaseC",1),arguments);
        uint state=(uint)seed+1;
        float Random(){state^=state<<13;state^=state>>17;state^=state<<5;return (state&0xffffff)/16777216f;}
        for(int i=0;i<(noise?1000:0);i++)g.Constant(new Vector4(Random(),Random(),Random(),Random()),source:new("phaseC",1));
        return g.Build("phaseC"+seed,g.Compose(g.Broadcast(value),value));
    }
    private static void PhaseCLegacy(MaterialShaderPackage material,RenderPipelineSettings settings,ForwardShaderPaths paths,RenderPipelineShaderPaths effects,ShaderDevelopmentCooker cooker,string output,bool gpu)
    {
        string folder=Path.Combine(output,"legacy");Directory.CreateDirectory(folder);
        byte[] plain=DevelopmentPipelinePackage.Create(material,null,settings,paths,effects.EffectsCompute);
        File.WriteAllBytes(Path.Combine(folder,"pipeline.dpv1"),plain);
        Check("phase1c-legacy-dpv1",DevelopmentPipelinePackageChecks.Verify(plain)>0,"既存のDPV1保存検査を実行。");
        var b=new ColorPipelineBuilder();var plan=b.Build(b.ToneMap("tone",b.SceneColor));
        byte[] color=DevelopmentPipelinePackage.Create(material,null,settings,paths,effects.EffectsCompute,plan);
        File.WriteAllBytes(Path.Combine(folder,"pipeline.dpv2"),color);
        Check("phase1c-legacy-dpv2",DevelopmentColorPipelinePackageChecks.Verify(color,plan)>0,"既存のDPV2保存検査を実行。");
        var library=new MaterialProgramLibrary(new Dictionary<string,MaterialShaderPackage>{{"sample",material}});
        byte[] programs=DevelopmentPipelinePackage.Create(material,null,settings,paths,effects.EffectsCompute,materialPrograms:library);
        File.WriteAllBytes(Path.Combine(folder,"pipeline.dpv3"),programs);
        int length=BinaryPrimitives.ReadInt32LittleEndian(programs.AsSpan(4));var data=new byte[length];
        if(!BrotliDecoder.TryDecompress(programs.AsSpan(12),data,out int written)||written!=length)throw new InvalidDataException();
        using(var stream=new MemoryStream(data,true))using(var reader=new BinaryReader(stream,Encoding.UTF8,true))
        {
            stream.Position=4+BinaryPrimitives.ReadInt32LittleEndian(data);int files=reader.ReadInt32();
            for(int i=0;i<files;i++){int names=reader.ReadUInt16();string name=Encoding.UTF8.GetString(reader.ReadBytes(names));int bytes=reader.ReadInt32();int position=checked((int)stream.Position);byte[] value=reader.ReadBytes(bytes);if(name.EndsWith(".spv",StringComparison.Ordinal))PipelineSpirvPacking.Pack(value).CopyTo(data,position);}
        }
        var packed=new byte[BrotliEncoder.GetMaxCompressedLength(data.Length)];if(!BrotliEncoder.TryCompress(data,packed,out int count,5,22))throw new InvalidDataException();
        var dpv4=new byte[count+12];"DPV4"u8.CopyTo(dpv4);BinaryPrimitives.WriteInt32LittleEndian(dpv4.AsSpan(4),length);BinaryPrimitives.WriteInt32LittleEndian(dpv4.AsSpan(8),count);packed.AsSpan(0,count).CopyTo(dpv4.AsSpan(12));
        File.WriteAllBytes(Path.Combine(folder,"pipeline.dpv4"),dpv4);_=DevelopmentPipelinePackage.Load(dpv4);
        var c=new ColorPipelineBuilder(RenderResourceProfile.Extended);c.Compute("compute",cooker.Cook(EngineLimitsScalar(),RenderShaderKind.Compute).Package,c.StorageBuffer("buffer",new(2,2)),uniforms:new Dictionary<string,float[]>{{"gain",[.25f]}});
        byte[] dpv6=DevelopmentPipelinePackage.Create(material,null,settings,paths,effects.EffectsCompute,c.Build(c.ToneMap("tone",c.SceneColor)));
        File.WriteAllBytes(Path.Combine(folder,"pipeline.dpv6"),dpv6);
        Check("phase1c-legacy-formats",programs.AsSpan(0,4).SequenceEqual("DPV3"u8)&&dpv6.AsSpan(0,4).SequenceEqual("DPV6"u8),"旧writerのDPV3/6と、旧byte-plane符号化DPV4を保持。");
        if(gpu)Check("phase1c-legacy-gpu",DevelopmentPipelinePackageChecks.VerifyGpu(plain)>0&&DevelopmentColorPipelinePackageChecks.VerifyGpu(color)>0,"既存の代表2例をGPU実行・往復・全回収。");
    }
    private static int EngineLimitsPhase1CStorageRun(string[] args)
    {
        var options=new Dictionary<string,string>();for(int i=0;i<args.Length;i++){if(args[i]=="--gpu")continue;options.Add(args[i],args[++i]);}
        string output=Path.GetFullPath(options["--output"]);Directory.CreateDirectory(output);
        var report=new PipelineReport{Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT",ProcessId=Environment.ProcessId,BuildHash=new string('a',64)};
        try
        {
            using var cooker=new ShaderDevelopmentCooker(options["--engine-root"],Path.Combine(output,"cook"));
            // Catalog全体のサイズ検査は別工程。既存の保存・GPU・原子的更新の代表本体をそのまま実行する。
            StaticProbePipelineGpu(new(cooker),cooker,options["--shaders"],output,report);
            if(options.TryGetValue("--probe-inputs",out var inputs))
            {
                var original=StaticProbeAsset.Load(File.ReadAllBytes(Path.Combine(inputs,"warmRoom.spb")));
                var visibility=StaticProbeVisibilityAsset.Load(File.ReadAllBytes(Path.Combine(inputs,"warmRoom.spv")));
                var update=StaticProbeAsset.Load(File.ReadAllBytes(Path.Combine(inputs,"updated.spb")));
                var updatedVisibility=StaticProbeVisibilityAsset.Load(File.ReadAllBytes(Path.Combine(inputs,"updated.spv")));
                string linked=Path.Combine(output,"visibility");Directory.CreateDirectory(linked);
                using var visibilityCooker=new ShaderDevelopmentCooker(options["--engine-root"],Path.Combine(linked,"cook"));
                foreach(bool deferred in new[]{false,true})VisibilityPipelineGpu(new(visibilityCooker),visibilityCooker,options["--shaders"],linked,report,original,visibility,update,updatedVisibility,deferred);
                File.WriteAllBytes(Path.Combine(linked,"baseline.spv"),visibility.Save());
            }
            report.Status="passed";report.GpuStatus="passed";
        }
        catch(Exception error){report.Status="failed";report.Failure=error.ToString();Console.Error.WriteLine(error);}
        report.Checks=Checks.ToArray();File.WriteAllText(Path.Combine(output,"report.json"),JsonSerializer.Serialize(report,PipelineJson.Default.PipelineReport));
        return report.Status=="passed"?0:1;
    }
    private static void PhaseCDriverCache(ForwardShaderPaths paths,RenderPipelineSettings settings,RenderPipelineShaderPaths effects,ForwardFrameInput input,string output,PipelineReport report)
    {
        string cache=Path.Combine(output,"driver");
        int attempt=0;
        foreach(int bytes in new[]{8<<20,4<<20,4<<20})
        {
            var renderer=new ForwardRenderer(paths with{PipelineCacheBudget=new(bytes,16L<<20,1)},settings,effects,pipelineCacheDirectory:cache);
            try{renderer.CapturePipeline(input);if(attempt++==2)Check("phase1c-driver-hit",renderer.DriverPipelineCacheObservation().LoadedBytes>0,"同じ予算の3回目でdriver cacheの読込byte数を確認。");if(Directory.Exists(cache)&&Directory.EnumerateFiles(cache,"*.vpc").Any()&&bytes==(4<<20))
                Check("phase1c-driver-load-"+Checks.Count,!renderer.DriverPipelineCacheObservation().Rejected,"deviceと予算・ABI・compilerの一致を検査。");}
            finally{renderer.Dispose();report.Teardowns.Add(renderer.Resources());}
            Check("phase1c-driver-retention-"+Checks.Count,Directory.EnumerateFiles(cache,"*.vpc").Count()==1,"明示した1entryのdisk退役予算を保持。");
        }
    }
    private static void PhaseCTpb(string legacyPath,ColorPipelinePlan additions,MaterialShaderPackage material,RenderPipelineSettings settings,ForwardShaderPaths paths,RenderPipelineShaderPaths effects,string output)
    {
        byte[] original=File.ReadAllBytes(legacyPath);var old=StaticProbePipelineAsset.Load(original);var current=old.Package.ColorPipeline!;
        var plan=new ColorPipelinePlan([..current.Passes,..additions.Passes.Where(p=>p.Shader is not null)],current.OutputResource,current.Histories,
            [..current.Buffers,..additions.Buffers],128L<<20,current.Images,RenderResourceProfile.DeviceBudget,current.GeometryInputs,current.MaterialInputs,new(256L<<20,64L<<20)){Deferred=current.Deferred};
        var pipeline=DevelopmentPipelinePackage.Create(material,null,settings,paths,effects.EffectsCompute,plan,old.Package.MaterialPrograms);
        var asset=StaticProbePipelineAsset.Create(pipeline,old.Probes,old.Visibilities,old.Bindings,PhaseCArchive);
        byte[] saved=asset.Save();File.WriteAllBytes(Path.Combine(output,"large.tpb"),saved);
        var restored=StaticProbePipelineAsset.Load(saved,PhaseCArchive);
        Check("phase1c-tpb3-roundtrip",saved.AsSpan(0,4).SequenceEqual("TPB3"u8)&&saved.AsSpan().SequenceEqual(restored.Save())&&restored.Probes.Select(p=>p.ContentSha256).SequenceEqual(old.Probes.Select(p=>p.ContentSha256))&&restored.OwnedPipelineBytes.AsSpan().SequenceEqual(pipeline),"TPB3が大きいDPV7と旧SPB/SPVの意味・hashを維持。");
        EngineLimitsReject("phase1c-tpb3-explicit-budget",()=>StaticProbePipelineAsset.Load(saved));
        EngineLimitsReject("phase1c-tpb3-trailing",()=>StaticProbePipelineAsset.Load([..saved,0],PhaseCArchive));
        EngineLimitsReject("phase1c-tpb3-truncated",()=>StaticProbePipelineAsset.Load(saved.AsSpan(0,saved.Length-1),PhaseCArchive));
        var bad=saved.ToArray();BinaryPrimitives.WriteInt32LittleEndian(bad.AsSpan(48),int.MaxValue);System.Security.Cryptography.SHA256.HashData(bad.AsSpan(48)).CopyTo(bad.AsSpan(16,32));
        EngineLimitsReject("phase1c-tpb3-block-length",()=>StaticProbePipelineAsset.Load(bad,PhaseCArchive));
    }
    private static PostShaderPackage PhaseCPaddedSpirv(PostShaderPackage original,string output)
    {
        string folder=Path.Combine(output,"synthetic");Directory.CreateDirectory(folder);
        foreach(string name in new[]{"package.json","program.ir.json","post.slang","post.comp.spv","post.comp.spv.reflection.json"})File.Copy(Path.Combine(Path.GetDirectoryName(original.PackagePath)!,name),Path.Combine(folder,name));
        byte[] binary=File.ReadAllBytes(Path.Combine(folder,"post.comp.spv"));int insert=20;
        while(insert<binary.Length){uint instruction=BinaryPrimitives.ReadUInt32LittleEndian(binary.AsSpan(insert));insert+=checked((int)(instruction>>16)*4);if((instruction&65535)==248)break;}
        int padding=1200000-binary.Length;if(padding<4)throw new InvalidOperationException("fixtureのSPIR-Vが想定以上です。");padding=(padding+3)/4*4;
        var padded=new byte[binary.Length+padding];binary.AsSpan(0,insert).CopyTo(padded);binary.AsSpan(insert).CopyTo(padded.AsSpan(insert+padding));
        for(int i=0;i<padding;i+=4)BinaryPrimitives.WriteUInt32LittleEndian(padded.AsSpan(insert+i),0x00010000); // function内のOpNop
        File.WriteAllBytes(Path.Combine(folder,"post.comp.spv"),padded);
        var m=original.Manifest with{BinarySha256=Hash(padded)};m=m with{CacheKey=PostShaderPackage.ComputeKey(m)};
        File.WriteAllText(Path.Combine(folder,"package.json"),JsonSerializer.Serialize(m,PostPackageJson.Default.PostShaderManifest));
        var package=PostShaderPackage.Load(Path.Combine(folder,"package.json"));
        Check("phase1c-spirv-over-1MiB",padded.Length>1048576,"Cook製品のfunctionに意味を変えないOpNopを加えた合成SPIR-V="+padded.Length+"byte。");
        return package;
    }
    private static void PhaseCCorruptions(byte[] payload)
    {
        void RejectBytes(string name,byte[] data)=>EngineLimitsReject(name,()=>DevelopmentPipelinePackage.Load(data,PhaseCArchive));
        RejectBytes("phase1c-truncated",payload[..^1]);RejectBytes("phase1c-trailing",[..payload,0]);
        var length=payload.ToArray();BinaryPrimitives.WriteInt32LittleEndian(length.AsSpan(8),int.MaxValue);RejectBytes("phase1c-bomb-length",length);
        var broken=payload.ToArray();broken[^1]^=255;RejectBytes("phase1c-corrupt-compression",broken);
        var hash=payload.ToArray();hash[48]^=1;RejectBytes("phase1c-hash",hash);
        var budget=payload.ToArray();BinaryPrimitives.WriteInt64LittleEndian(budget.AsSpan(24),long.MaxValue);RejectBytes("phase1c-budget-overflow",budget);
        EngineLimitsReject("phase1c-reader-budget",()=>DevelopmentPipelinePackage.Load(payload,PipelineArchiveBudget.FromInputBytes(1<<20)));
        byte[] raw=new byte[BinaryPrimitives.ReadInt32LittleEndian(payload.AsSpan(8))];
        if(!BrotliDecoder.TryDecompress(payload.AsSpan(80),raw,out int written)||written!=raw.Length)throw new InvalidDataException();
        int settingsLength=BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(4)),countOffset=8+settingsLength,nameOffset=countOffset+4;
        int nameBytes=BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(nameOffset)),fileOffset=nameOffset+2+nameBytes;
        byte[] Repack(byte[] value)
        {
            var compressed=new byte[BrotliEncoder.GetMaxCompressedLength(value.Length)];
            if(!BrotliEncoder.TryCompress(value,compressed,out int count,5,22))throw new InvalidDataException();
            var result=new byte[count+80];payload.AsSpan(0,80).CopyTo(result);
            BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(8),value.Length);BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(12),count);
            System.Security.Cryptography.SHA256.HashData(value).CopyTo(result.AsSpan(48,32));compressed.AsSpan(0,count).CopyTo(result.AsSpan(80));return result;
        }
        var badCount=raw.ToArray();BinaryPrimitives.WriteInt32LittleEndian(badCount.AsSpan(countOffset),int.MaxValue);RejectBytes("phase1c-file-count-overflow",Repack(badCount));
        var path=raw.ToArray();path[nameOffset+2]=(byte)'.';path[nameOffset+3]=(byte)'.';RejectBytes("phase1c-path",Repack(path));
        var badFile=raw.ToArray();BinaryPrimitives.WriteInt32LittleEndian(badFile.AsSpan(fileOffset),int.MaxValue);RejectBytes("phase1c-file-length",Repack(badFile));
        RejectBytes("phase1c-expanded-trailing",Repack([..raw,0]));
        var productHash=raw.ToArray();productHash[fileOffset+4]^=1;RejectBytes("phase1c-inner-product-hash",Repack(productHash));
        var extraCompressed=new byte[payload.Length+1];payload.CopyTo(extraCompressed,0);BinaryPrimitives.WriteInt32LittleEndian(extraCompressed.AsSpan(12),payload.Length-79);RejectBytes("phase1c-compressed-trailing",extraCompressed);
        var bomb=Repack(new byte[16<<20]);BinaryPrimitives.WriteInt32LittleEndian(bomb.AsSpan(8),1024);RejectBytes("phase1c-compression-bomb",bomb);
    }
    private static void PhaseCChild(string path,string hash)
    {
        bool dynamic=RuntimeFeature.IsDynamicCodeSupported;
        var start=new ProcessStartInfo(Environment.ProcessPath!){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
        if(dynamic)start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory,"Engine.Rendering.PipelineProbe.dll"));
        foreach(string arg in new[]{"pipeline-archive","--input",path,"--input-bytes",(64L<<20).ToString(System.Globalization.CultureInfo.InvariantCulture),"--expected",hash})start.ArgumentList.Add(arg);
        using var process=Process.Start(start)!;var stdout=process.StandardOutput.ReadToEndAsync();var stderr=process.StandardError.ReadToEndAsync();
        if(!process.WaitForExit(60000)){process.Kill(true);throw new InvalidOperationException("別processの復元がtimeoutしました。");}
        File.WriteAllText(path+".child.log",stdout.GetAwaiter().GetResult()+stderr.GetAwaiter().GetResult());
        Check("phase1c-separate-process",process.ExitCode==0&&stdout.Result.Trim()==hash,"別processの復元で同じphysical hashを確認。");
    }
}
