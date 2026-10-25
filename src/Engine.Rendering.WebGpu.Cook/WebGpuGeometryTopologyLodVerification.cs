using System.Text.Json;
using Engine.Rendering;

namespace Engine.Rendering.WebGpu.Cook;

/// <summary>Actual factory IR is loaded from the existing GeometryLod.Probe fixtures; no Windows backend is loaded.</summary>
internal static class WebGpuGeometryTopologyLodVerification
{
    internal static async Task RunAsync(string outputDirectory,string fixturesDirectory,string? compiler,string? nativeBridge)
    {
        string output=Path.GetFullPath(outputDirectory),input=Path.GetFullPath(fixturesDirectory);
        if(Directory.Exists(output)||File.Exists(output))throw new ArgumentException("Verification output must be new.");
        string[] files=Directory.GetFiles(input,"geometry-distance-*.plan.json").Order(StringComparer.Ordinal).ToArray();
        if(files.Length==0)throw new ArgumentException("Actual GeometryLod.Probe factory declarations are required.");
        Directory.CreateDirectory(output);
        using var cooker=compiler is null?null:new WebGpuShaderCooker(compiler,Path.Combine(output,"cache"),nativeBridge);
        var checks=new List<(string Name,bool Passed)>();
        void Check(string name,bool condition){checks.Add((name,condition));if(!condition)throw new InvalidOperationException("Geometry topology verification failed: "+name);}
        var fixtures=new List<string>();
        async Task SaveReport(string status,string? error=null)
        {
            using var stream=new MemoryStream();
            using(var writer=new Utf8JsonWriter(stream,new(){Indented=true}))
            {
                writer.WriteStartObject();writer.WriteNumber("schemaVersion",1);writer.WriteString("status",status);
                writer.WriteNumber("checkCount",checks.Count);writer.WriteNumber("passedCount",checks.Count(c=>c.Passed));
                writer.WriteStartArray("fixtures");foreach(string fixture in fixtures)writer.WriteStringValue(fixture);writer.WriteEndArray();
                writer.WriteStartArray("checks");foreach(var check in checks){writer.WriteStartObject();writer.WriteString("name",check.Name);writer.WriteBoolean("passed",check.Passed);writer.WriteEndObject();}writer.WriteEndArray();
                if(error is null)writer.WriteNull("error");else writer.WriteString("error",error);
                writer.WriteString("scope","Actual typed factory IR; selected stable-slot and immutable reference products; standard previous Motion and current surface position/normal triangle readers. Browser numeric/correctness/performance remains a separate test.");
                writer.WriteEndObject();
            }
            await File.WriteAllBytesAsync(Path.Combine(output,"report.json"),stream.ToArray());
        }
        try
        {
        foreach(string file in files)
        {
            string name=Path.GetFileNameWithoutExtension(Path.GetFileNameWithoutExtension(file));
            var plan=RenderAuthoringPlanJson.Parse(await File.ReadAllTextAsync(file));
            var pass=plan.InspectPasses().Single(p=>p.Program?.NativeFunctions.Any(f=>f.Name==WebGpuGeometryDistanceLod.Marker)==true);
            var outputBuffer=plan.InspectBuffers().Single(b=>b.ResourceId==pass.Output);
            var second=pass.ComputePairOutputs is {} pair?plan.InspectBuffers().Single(b=>b.ResourceId==pair.SecondResource):null;
            var program=pass.Program!;var generated=ComputeShaderAuthoring.Generate(program);
            string windows=ComputeShaderAuthoring.Wrap(program,generated),source=WebGpuAuthoringWrapper.Lower(windows,generated,WebGpuRenderResourceLayout.Create(pass));
            var old=WebGpuGeometryDistanceLod.Lower(pass,generated,source,outputBuffer,second);
            var lowered=WebGpuGeometryTopologyLod.Lower(pass,generated,source,outputBuffer,second)??throw new InvalidOperationException("Missing topology factory proof.");
            Check(name+"/immutable-factory-ir-windows-source-map",ComputeShaderAuthoring.Generate(program).GeneratedSource==generated.GeneratedSource
                &&ComputeShaderAuthoring.Wrap(program,generated)==windows&&WebGpuGeometryDistanceLod.Lower(pass,generated,source,outputBuffer,second)==old);
            Check(name+"/stable-proof-and-sources",WebGpuGeometryTopologyLod.Lower(pass,generated,source,outputBuffer,second)==lowered
                &&lowered.Proof.SourceDistanceProofSha256==old.Proof!.ProofSha256&&lowered.Proof.SourceIrSha256==program.IrSha256
                &&lowered.Proof.SelectedSourceSha256==WebGpuGeometryTopologyLod.Hash(lowered.SelectedSource)
                &&lowered.Proof.ReferenceSourceSha256==WebGpuGeometryTopologyLod.Hash(lowered.ReferenceSource));
            string selected=lowered.SelectedSource,reference=lowered.ReferenceSource;
            Check(name+"/selected-two-lane-original-uv-stable-slot",selected.Contains("uint laneSlot=groupId.x*64u+groupIndex;",StringComparison.Ordinal)
                &&selected.Contains("uint selected=laneSlot/2u;if(selected>=count)return;",StringComparison.Ordinal)
                &&selected.Contains("vertex.x*2u+(laneSlot&1u)",StringComparison.Ordinal)
                &&selected.Contains("float2 uv=(float2(tid.xy)+.5)/float2(p.outWidth,p.outHeight);",StringComparison.Ordinal)
                &&selected.Contains("uint index=(tid.y*p.outWidth+tid.x)*4u;",StringComparison.Ordinal));
            Check(name+"/selected-map-bounds-and-mandatory-runtime-receipt",selected.Contains("GetDimensions(words,elementStride)",StringComparison.Ordinal)
                &&selected.Contains("words!=4u+count",StringComparison.Ordinal)&&selected.Contains("owner receipt",StringComparison.Ordinal)
                &&selected.Contains("SelectedIds[3]!=0u",StringComparison.Ordinal));
            Check(name+"/exact-radius-and-single-pair-finite-guards",selected.Contains("Displacement>settings.z+1e-4*(1.0+settings.z)",StringComparison.Ordinal)
                &&selected.Contains("!_engineSampleFinite(value)",StringComparison.Ordinal)
                &&(!lowered.Proof.Paired||selected.Contains("!_engineSampleFinite(field)",StringComparison.Ordinal)&&selected.Contains("secondOutputValues[index+3u]",StringComparison.Ordinal)));
            Check(name+"/reference-fine-invocation-and-once-prepare-domain",reference.Contains("float2(tid.x*2u,tid.y)+.5",StringComparison.Ordinal)
                &&reference.Contains("ReferencePositions",StringComparison.Ordinal)&&reference.Contains("float4(reference,1.0)",StringComparison.Ordinal)
                &&!reference.Contains("_engineGeometryTopologySelectedIds",StringComparison.Ordinal));
            string directory=Path.Combine(output,name);Directory.CreateDirectory(directory);fixtures.Add(name);
            await File.WriteAllTextAsync(Path.Combine(directory,"plan.json"),plan.CanonicalJson);
            await File.WriteAllTextAsync(Path.Combine(directory,"selected.slang"),selected);await File.WriteAllTextAsync(Path.Combine(directory,"reference.slang"),reference);
            await File.WriteAllTextAsync(Path.Combine(directory,"proof.json"),JsonSerializer.Serialize(lowered.Proof,WebGpuShaderJson.Default.WebGpuGeometryTopologyLodProof));
            var geometry=plan.InspectGeometryInputs().Single(g=>g.ResourceId==pass.Output);
            foreach(var consumer in plan.InspectPasses().Where(p=>p.Program is not null&&p.Samples.Values.Any(s=>s.ResourceId==pass.Output||plan.InspectHistories().Any(h=>h.ResourceId==s.ResourceId&&h.SourceResourceId==pass.Output))))
            {
                string resource=consumer.Samples.Values.Single(s=>s.ResourceId==pass.Output||plan.InspectHistories().Any(h=>h.ResourceId==s.ResourceId&&h.SourceResourceId==pass.Output)).ResourceId;
                string role=resource==pass.Output?"current":"previous";
                var cg=ComputeShaderAuthoring.Generate(consumer.Program!);string cs=WebGpuAuthoringWrapper.Lower(ComputeShaderAuthoring.Wrap(consumer.Program!,cg),cg,WebGpuRenderResourceLayout.Create(consumer));
                await File.WriteAllTextAsync(Path.Combine(directory,role+"-original.slang"),cs);
                await File.WriteAllTextAsync(Path.Combine(directory,role+"-source-map.json"),JsonSerializer.Serialize(cg.SourceMap,WebGpuShaderJson.Default.ShaderSourceMapEntryArray));
                var reader=WebGpuGeometryTopologyLod.LowerReader(consumer,cg,cs,lowered.Proof,role,resource)??throw new InvalidOperationException(name+"/missing-standard-"+role+"-reader");
                string[] oldLines=cs.Split('\n'),newLines=reader.Source.Split('\n');
                Check(name+"/"+role+"-wrapper-source-map-unchanged",cg.SourceMap.Where(m=>m.NodeId!=reader.Proof.PositionNodeId&&m.NodeId!=reader.Proof.NormalNodeId)
                    .All(m=>Enumerable.Range(m.GeneratedLineStart-1,m.GeneratedLineEnd-m.GeneratedLineStart+1).All(i=>newLines[i]==oldLines[i]))
                    &&newLines.Length>oldLines.Length&&reader.Proof.SourceIrSha256==consumer.Program!.IrSha256);
                Check(name+"/"+role+"-fine-return-canonical-csr-bary-guards",reader.Source.Contains("if(r.fine)return original;",StringComparison.Ordinal)
                    &&reader.Source.Contains("end-first>16u",StringComparison.Ordinal)&&reader.Source.Contains("weights>=-1e-5",StringComparison.Ordinal)
                    &&reader.Source.Contains("_engineSampleInvalid=true",StringComparison.Ordinal));
                Check(name+"/"+role+"-role-and-normal-policy",reader.Proof.Role==role&&reader.Proof.NormalNodeId==(role=="previous"?-1:consumer.Program!.Nodes.Single(n=>n.Name=="oceanRenderedNormalBlend").Id));
                Check(name+"/"+role+"-inactive-motion-only-preserves-original",reader.Source.Contains("if(!_engineSampleFinite(parameter)||any(parameter<0.0)||any(parameter>1.0))return original;",StringComparison.Ordinal)==(role=="previous"));
                Check(name+"/"+role+"-bounded-neighbor-minimum-triangle-ties",reader.Source.Contains("for(uint yy=0u;yy<2u;yy++)",StringComparison.Ordinal)
                    &&reader.Source.Contains("for(uint xx=0u;xx<2u;xx++)",StringComparison.Ordinal)
                    &&reader.Source.Contains("if(triangle>=best)continue;",StringComparison.Ordinal)
                    &&reader.Source.Contains("determinant=(b.y-c.y)*(a.x-c.x)+(c.x-b.x)*(a.y-c.y)",StringComparison.Ordinal));
                await File.WriteAllTextAsync(Path.Combine(directory,role+"-reader.slang"),reader.Source);
                await File.WriteAllTextAsync(Path.Combine(directory,role+"-reader-proof.json"),JsonSerializer.Serialize(reader.Proof,WebGpuShaderJson.Default.WebGpuGeometryTopologyReaderProof));
                if(cooker is not null)
                {
                    var originalReader=await cooker.CookAuthoringProgramAsync(consumer);
                    Check(name+"/"+role+"-original-reader-source-map-and-no-private-group",originalReader.Manifest.GeometryTopologyReader is null
                        &&originalReader.Manifest.Bindings.All(b=>b.Group==0)&&originalReader.Manifest.SourceMap.SequenceEqual(cg.SourceMap));
                    WebGpuShaderArtifacts.Write(originalReader,directory,role+"-original");
                    var cookedReader=await cooker.CookGeometryTopologyReaderAsync(consumer,lowered.Proof,geometry.MeshId,role,resource)
                        ??throw new InvalidOperationException("Missing production reader.");
                    var cached=await cooker.CookGeometryTopologyReaderAsync(consumer,lowered.Proof,geometry.MeshId,role,resource);
                    Check(name+"/"+role+"-reader-real-cook-cache-and-private-bindings",cached!.Artifact.Telemetry.CacheHit
                        &&cookedReader.Artifact.Manifest.GeometryTopologyReader is {} compiledReaderProof
                        &&compiledReaderProof.SourceTopologyProofSha256==lowered.Proof.ProofSha256
                        &&compiledReaderProof.SourceIrSha256==consumer.Program!.IrSha256
                        &&compiledReaderProof.LoweredSourceSha256==cookedReader.Artifact.Manifest.SourceSha256
                        &&cached.Artifact.Manifest.GeometryTopologyReader==compiledReaderProof
                        &&cookedReader.Artifact.Manifest.Bindings.Count(b=>b.Group==1)==2
                        &&cookedReader.Artifact.Manifest.SourceMap.SequenceEqual(cg.SourceMap));
                    WebGpuShaderArtifacts.Write(cookedReader.Artifact,directory,role+"-reader");
                }
            }
            if(cooker is not null)
            {
                var before=await cooker.CookAuthoringProgramAsync(pass,false,default,outputBuffer,second);
                var products=await cooker.CookGeometryTopologyLodAsync(pass,false,default,outputBuffer,second)??throw new InvalidOperationException("Missing production selected/reference.");
                var cached=await cooker.CookGeometryTopologyLodAsync(pass,false,default,outputBuffer,second);
                var after=await cooker.CookAuthoringProgramAsync(pass,false,default,outputBuffer,second);
                Check(name+"/main-product-byte-cache-source-map-unchanged",before.Wgsl==after.Wgsl&&before.Manifest.CacheKey==after.Manifest.CacheKey
                    &&after.Telemetry.CacheHit&&after.Manifest.SourceMap.SequenceEqual(generated.SourceMap));
                Check(name+"/selected-reference-real-cook-proof-cache",products.Proof.SourceIrSha256==program.IrSha256
                    &&products.Proof.SourceDistanceProofSha256==before.Manifest.GeometryDistanceLod!.ProofSha256
                    &&products.Proof.SelectedSourceSha256==products.Selected.Manifest.SourceSha256
                    &&products.Proof.ReferenceSourceSha256==products.Reference.Manifest.SourceSha256
                    &&cached!.Proof==products.Proof&&cached.Selected.Telemetry.CacheHit&&cached.Reference.Telemetry.CacheHit
                    &&products.Selected.Manifest.GeometryTopologyLod==products.Proof&&products.Reference.Manifest.GeometryTopologyLod==products.Proof
                    &&products.Selected.Manifest.SourceMap.SequenceEqual(generated.SourceMap)&&products.Reference.Manifest.SourceMap.SequenceEqual(generated.SourceMap));
                WebGpuShaderArtifacts.Write(before,directory,"main");WebGpuShaderArtifacts.Write(products.Selected,directory,"selected");WebGpuShaderArtifacts.Write(products.Reference,directory,"reference");
            }
        }
        }
        catch(Exception error){await SaveReport("failed",error.ToString());throw;}
        await SaveReport("passed");
        Console.WriteLine("Geometry topology verification: "+checks.Count+" passed.");
    }
}
