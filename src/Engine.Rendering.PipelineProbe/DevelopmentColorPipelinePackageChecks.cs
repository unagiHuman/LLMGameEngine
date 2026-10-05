using System.Text;
using System.Text.Json.Nodes;
using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static class DevelopmentColorPipelinePackageChecks
{
    public static int Verify(byte[] payload,ColorPipelinePlan? expected=null)
    {
        int count=0;
        void Check(bool value){if(!value)throw new RenderContractException("DEV_COLOR_PACKAGE_VERIFY_"+count);count++;}
        void Reject(byte[] value,string code)
        {
            try{_=DevelopmentPipelinePackage.Load(value);}
            catch(RenderContractException error){Check(error.Code==code);return;}
            throw new RenderContractException("DEV_COLOR_PACKAGE_ACCEPTED_INVALID");
        }
        var package=DevelopmentPipelinePackage.Load(payload);var plan=package.ColorPipeline??throw new RenderContractException("DEV_COLOR_PACKAGE_REQUIRED");
        Check(package.PayloadVersion==2&&payload.AsSpan(0,4).SequenceEqual("DPV2"u8)&&package.PostCacheKey is null);
        Check(package.PayloadSha256==PostShaderPackage.Hash(payload)&&payload.Length<=DevelopmentPipelinePackage.MaximumBytes);
        if(expected is not null)Check(SamePlan(expected,plan));
        byte[] mutable=payload.ToArray();var owned=DevelopmentPipelinePackage.Load(mutable);Array.Fill(mutable,(byte)0);
        Check(owned.PayloadSha256==package.PayloadSha256&&SamePlan(plan,owned.ColorPipeline!));
        var inspected=plan.Inspect();var before=plan.Inspect();
        inspected[0]=inspected[0] with {Input="mutated"};
        foreach(var pass in inspected){foreach(var u in pass.Uniforms.Values)Array.Fill(u,999f);if(pass.Samples.Length>0)pass.Samples[0]=pass.Samples[0] with{Resource="mutated"};}
        Check(plan.Inspect()[0].Input==before[0].Input&&SamePlan(plan,owned.ColorPipeline!));
        var files=ReadFiles(payload,out var settings);var manifest=JsonNode.Parse(files["color/plan.json"])!.AsObject();
        Check(!Encoding.UTF8.GetString(files["color/plan.json"]).Contains(":\\",StringComparison.Ordinal));
        if(plan.InspectHistory().Length>0)
        {
            var declarations=plan.InspectHistory();var saved=manifest["histories"]!.AsArray();
            Check(manifest["schemaVersion"]!.GetValue<int>()==(plan.Composition is null?3:4)&&saved.Count==declarations.Length);
            for(int i=0;i<declarations.Length;i++)
            {
                var h=saved[i]!.AsObject();var initial=h["initial"]!.AsArray();var expectedInitial=declarations[i].Initial;
                Check(h.Count==4&&h["id"]!.GetValue<string>()==declarations[i].Id&&h["space"]!.GetValue<string>()==declarations[i].Space.ToString()&&
                    initial.Select(v=>v!.GetValue<float>()).SequenceEqual(new[]{expectedInitial.X,expectedInitial.Y,expectedInitial.Z,expectedInitial.W}));
            }
            declarations[0]=declarations[0] with{Initial=Vector4.One};Check(SamePlan(plan,owned.ColorPipeline!));
        }
        var shaderPass=manifest["passes"]!.AsArray().FirstOrDefault(p=>p!["kind"]!.GetValue<string>()=="shader");
        if(shaderPass is not null)
        {
            string reference=shaderPass["package"]!.GetValue<string>();Check(reference.StartsWith("color/shader",StringComparison.Ordinal)&&files.ContainsKey(reference));
            string folder=reference[..^"package.json".Length];
            var missing=Clone(files);missing.Remove(folder+"post.comp.spv");Reject(WriteFiles(settings,missing),"DEV_PIPELINE_FILES");
            var corrupt=Clone(files);corrupt[folder+"post.comp.spv"][^1]^=1;Reject(WriteFiles(settings,corrupt),"POST_PACKAGE_HASH");
            shaderPass["package"]="../../unavailable/package.json";var external=Clone(files);external["color/plan.json"]=Encoding.UTF8.GetBytes(manifest.ToJsonString());
            Reject(WriteFiles(settings,external),"DEV_PIPELINE_COLOR_REFERENCE");shaderPass["package"]=reference;
        }
        JsonNode? texture=null;
        foreach(var pass in manifest["passes"]!.AsArray())
        {
            if(pass!["samples"] is not JsonObject samples)continue;
            foreach(var s in samples)if(s.Value!["kind"]!.GetValue<string>()=="texture2D"){texture=s.Value;break;}
            if(texture is not null)break;
        }
        if(texture is not null)
        {
            string reference=texture["path"]!.GetValue<string>();Check(reference.StartsWith("color/texture",StringComparison.Ordinal)&&files.ContainsKey(reference));
            var missing=Clone(files);missing.Remove(reference);Reject(WriteFiles(settings,missing),"DEV_PIPELINE_FILES");
            string hash=texture["hash"]!.GetValue<string>();texture["hash"]=new string('0',64);var changed=Clone(files);changed["color/plan.json"]=Encoding.UTF8.GetBytes(manifest.ToJsonString());
            Reject(WriteFiles(settings,changed),"COLOR_SAMPLE_TEXTURE_HASH");texture["hash"]=hash;
            texture["path"]="../unavailable.ftx2";changed=Clone(files);changed["color/plan.json"]=Encoding.UTF8.GetBytes(manifest.ToJsonString());
            Reject(WriteFiles(settings,changed),"DEV_PIPELINE_COLOR_REFERENCE");texture["path"]=reference;
            string? spare=Enumerable.Range(0,14).Select(i=>"color/texture"+i.ToString("D2",System.Globalization.CultureInfo.InvariantCulture)+".ftx2").FirstOrDefault(n=>!files.ContainsKey(n));
            if(spare is not null){var extra=Clone(files);extra.Add(spare,files[reference].ToArray());Reject(WriteFiles(settings,extra),"DEV_PIPELINE_COLOR_UNUSED_FILE");}
        }
        manifest["schemaVersion"]=3;
        manifest.Remove("composition"); // The independent legacy History fixture has no Target declaration.
        manifest["passes"]=new JsonArray(new JsonObject{{"id","encode"},{"kind","tone"},{"input","scene"}});manifest["output"]="encode";
        manifest["histories"]=new JsonArray(new JsonObject{{"id","probe"},{"space","LinearColor"},{"initial",new JsonArray(.125f,.25f,.5f,.75f)},{"source","scene"}});
        var history=Clone(files);
        foreach(string file in history.Keys.Where(n=>n.StartsWith("color/shader",StringComparison.Ordinal)||n.StartsWith("color/texture",StringComparison.Ordinal)).ToArray())history.Remove(file);
        history["color/plan.json"]=Encoding.UTF8.GetBytes(manifest.ToJsonString());
        var restoredHistory=DevelopmentPipelinePackage.Load(WriteFiles(settings,history)).ColorPipeline!.InspectHistory();
        Check(restoredHistory.Length==1&&restoredHistory[0].Id=="probe"&&restoredHistory[0].Space==ShaderSemantic.LinearColor&&restoredHistory[0].Source=="extracted"&&restoredHistory[0].Initial==new Vector4(.125f,.25f,.5f,.75f));
        return count;
    }
    public static int VerifyGpu(byte[] payload)
    {
        int count=0;
        void Check(bool value){if(!value)throw new RenderContractException("DEV_COLOR_GPU_VERIFY_"+count);count++;}
        var package=DevelopmentPipelinePackage.Load(payload);if(package.ColorPipeline is null)throw new RenderContractException("DEV_COLOR_PACKAGE_REQUIRED");
        if(package.ColorPipeline.InspectHistory().Length>0)return VerifyHistoryGpu(payload);
        var input=PipelineDemoScene.Create(new string('a',64),.4f);
        ForwardFrameCapture first;
        using(var renderer=package.CreateRenderer())
        {
            first=renderer.CapturePipelineDevelopment(input);var next=renderer.CapturePipelineDevelopment(input);
            Check(next.ColorRgba.SequenceEqual(first.ColorRgba)&&next.Depth.SequenceEqual(first.Depth)&&next.ObjectIds.SequenceEqual(first.ObjectIds));
            Check(renderer.InspectColorPipeline().Select(p=>p.ShaderCacheKey).SequenceEqual(package.ColorPipeline.Inspect().Select(p=>p.ShaderCacheKey)));
            renderer.Dispose();Check(renderer.Resources().Live==0&&renderer.Resources().AllocationBytes==0&&!renderer.Resources().Poisoned);
        }
        using(var renderer=DevelopmentPipelinePackage.Load(payload.ToArray()).CreateRenderer())
        {
            var restored=renderer.CapturePipelineDevelopment(input);
            Check(restored.ColorRgba.SequenceEqual(first.ColorRgba)&&restored.Depth.SequenceEqual(first.Depth)&&restored.ObjectIds.SequenceEqual(first.ObjectIds)&&restored.ShadowDepth.SequenceEqual(first.ShadowDepth));
            var preview=renderer.CapturePipelineDevelopmentPreview(input);Check(preview.ColorRgba.SequenceEqual(first.ColorRgba)&&preview.Readback.Copies.Length==1);
            renderer.Dispose();Check(renderer.Resources().Live==0&&renderer.Resources().AllocationBytes==0&&!renderer.Resources().Poisoned);
        }
        return count;
    }
    private static int VerifyHistoryGpu(byte[] payload)
    {
        int count=0;
        void Check(bool value){if(!value)throw new RenderContractException("DEV_COLOR_HISTORY_GPU_VERIFY_"+count);count++;}
        bool Exact(float[] a,float[] b)=>a.Length==b.Length&&a.Select(BitConverter.SingleToInt32Bits).SequenceEqual(b.Select(BitConverter.SingleToInt32Bits));
        var package=DevelopmentPipelinePackage.Load(payload);var declarations=package.ColorPipeline!.InspectHistory();var input=PipelineDemoScene.Create(new string('a',64),.4f);
        void Cold(ForwardRenderer renderer)
        {
            var state=renderer.InspectColorHistory();Check(state.Length==declarations.Length&&state.All(h=>!h.Valid&&h.Frames==0));
            foreach(var h in declarations)
            {
                var actual=renderer.ReadColorHistory(h.Id);float[] pixel=[h.Initial.X,h.Initial.Y,h.Initial.Z,h.Initial.W];
                Check(actual.Length==package.Settings.RenderWidth*package.Settings.RenderHeight*4&&actual.Select((value,index)=>BitConverter.SingleToInt32Bits(value)==BitConverter.SingleToInt32Bits(pixel[index%4])).All(v=>v));
            }
        }
        byte[] first;
        using(var renderer=package.CreateRenderer())
        {
            Cold(renderer);first=renderer.CapturePipeline(input).ColorRgba;
            Check(renderer.InspectColorHistory().All(h=>h.Valid&&h.Frames==1));
            foreach(var h in declarations)Check(Exact(renderer.ReadColorHistory(h.Id),renderer.ReadPipelineTensor(h.Source)));
            _=renderer.CapturePipeline(input);Check(renderer.InspectColorHistory().All(h=>h.Valid&&h.Frames==2));
            Check(SamePlan(package.ColorPipeline!,renderer.ExportColorPipeline()));
            renderer.ResetColorHistory("portable-package-reset");Cold(renderer);Check(renderer.CapturePipeline(input).ColorRgba.SequenceEqual(first));
            renderer.Dispose();Check(renderer.Resources().Live==0&&renderer.Resources().AllocationBytes==0&&!renderer.Resources().Poisoned);
        }
        using(var renderer=DevelopmentPipelinePackage.Load(payload.ToArray()).CreateRenderer())
        {
            Cold(renderer);Check(renderer.CapturePipeline(input).ColorRgba.SequenceEqual(first));
            renderer.Dispose();Check(renderer.Resources().Live==0&&renderer.Resources().AllocationBytes==0&&!renderer.Resources().Poisoned);
        }
        return count;
    }
    public static int VerifyHistoryManifest(ColorPipelinePlan plan,string outputDirectory)
    {
        int count=0;string path=Path.Combine(outputDirectory,"history-plan.json");
        void Check(bool value){if(!value)throw new RenderContractException("DEV_HISTORY_JSON_VERIFY_"+count);count++;}
        void Reject(JsonNode json,string code)
        {
            string bad=Path.Combine(outputDirectory,"invalid-history-plan.json");File.WriteAllText(bad,json.ToJsonString(),new UTF8Encoding(false));
            try{_=ColorPipelineJson.Load(bad);}
            catch(RenderContractException error){Check(error.Code==code);return;}
            throw new RenderContractException("DEV_HISTORY_JSON_ACCEPTED_INVALID");
        }
        if(plan.InspectHistory().Length==0)throw new RenderContractException("DEV_HISTORY_JSON_REQUIRED");
        string text=ColorPipelineJson.Write(plan);File.WriteAllText(path,text,new UTF8Encoding(false));var loaded=ColorPipelineJson.Load(path);
        Check(JsonNode.Parse(text)!["schemaVersion"]!.GetValue<int>()==3&&SamePlan(plan,loaded));
        Check(ColorPipelineJson.Write(loaded)==text);
        var json=JsonNode.Parse(text)!;json["histories"]![0]!["source"]="undefined";Reject(json,"COLOR_PLAN_REFERENCE");
        json=JsonNode.Parse(text)!;json["histories"]![0]!["initial"]=new JsonArray(0,0,0);Reject(json,"COLOR_HISTORY_INITIAL");
        json=JsonNode.Parse(text)!;json["histories"]![0]!["space"]="None";Reject(json,"COLOR_HISTORY_SPACE");
        json=JsonNode.Parse(text)!;json["histories"]!.AsArray().Add(json["histories"]![0]!.DeepClone());
        if(plan.InspectHistory().Length<4)Reject(json,"COLOR_HISTORY_ID");else Reject(json,"COLOR_HISTORY_CAPACITY");
        json=JsonNode.Parse(text)!;json["schemaVersion"]=2;Reject(json,"COLOR_PLAN_JSON_FIELD");
        return count;
    }
    private static bool SamePlan(ColorPipelinePlan a,ColorPipelinePlan b)
    {
        if(a.OutputResource!=b.OutputResource||!a.InspectHistory().SequenceEqual(b.InspectHistory()))return false;var x=a.Inspect();var y=b.Inspect();if(x.Length!=y.Length)return false;
        for(int i=0;i<x.Length;i++)
        {
            var p=x[i];var q=y[i];
            if(p.Id!=q.Id||p.Kind!=q.Kind||p.Input!=q.Input||p.AuxiliaryInput!=q.AuxiliaryInput||p.Output!=q.Output||p.OutputSpace!=q.OutputSpace||p.ShaderCacheKey!=q.ShaderCacheKey||p.ReadsDepth!=q.ReadsDepth||p.Uniforms.Count!=q.Uniforms.Count)return false;
            foreach(var u in p.Uniforms)if(!q.Uniforms.TryGetValue(u.Key,out var values)||!u.Value.SequenceEqual(values))return false;
            if(!p.Samples.OrderBy(s=>s.Name,StringComparer.Ordinal).SequenceEqual(q.Samples.OrderBy(s=>s.Name,StringComparer.Ordinal)))return false;
        }
        return true;
    }
    private static SortedDictionary<string,byte[]> ReadFiles(byte[] payload,out byte[] settings)
    {
        using var stream=new MemoryStream(payload,false);using var reader=new BinaryReader(stream,Encoding.UTF8,true);_=reader.ReadBytes(4);
        settings=reader.ReadBytes(reader.ReadInt32());int count=reader.ReadInt32();var files=new SortedDictionary<string,byte[]>(StringComparer.Ordinal);
        for(int i=0;i<count;i++){string name=Encoding.UTF8.GetString(reader.ReadBytes(reader.ReadUInt16()));files.Add(name,reader.ReadBytes(reader.ReadInt32()));}return files;
    }
    private static SortedDictionary<string,byte[]> Clone(SortedDictionary<string,byte[]> files)=>new(files.ToDictionary(p=>p.Key,p=>p.Value.ToArray(),StringComparer.Ordinal),StringComparer.Ordinal);
    private static byte[] WriteFiles(byte[] settings,SortedDictionary<string,byte[]> files)
    {
        using var stream=new MemoryStream();using var writer=new BinaryWriter(stream,Encoding.UTF8,true);writer.Write("DPV2"u8);writer.Write(settings.Length);writer.Write(settings);writer.Write(files.Count);
        foreach(var item in files){var name=Encoding.UTF8.GetBytes(item.Key);writer.Write((ushort)name.Length);writer.Write(name);writer.Write(item.Value.Length);writer.Write(item.Value);}return stream.ToArray();
    }
}
