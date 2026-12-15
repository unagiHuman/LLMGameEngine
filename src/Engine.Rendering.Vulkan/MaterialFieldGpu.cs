using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

/// <summary>Same-owner current numeric fields sampled by an authored Material program.</summary>
public sealed record RenderMaterialFieldObservation(string ProgramId,string SampleName,string ResourceId,
    int Width,int Height,string Filter,string Address,ulong Buffer,ulong LogicalBytes,long CompletedSubmission)
{
    /// <summary>Explicit row-atlas slice count; zero preserves the ordinary fixed extent contract.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int LayerRows {get;init;}
    /// <summary>Height of each contiguous row-atlas slice.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int SliceHeight {get;init;}
    /// <summary>Native image used by a Three sampler. Buffer fields report the buffer handle.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public ulong Image {get;init;}
}

public sealed unsafe partial class ForwardRenderer
{
    private readonly Dictionary<string,(CompiledRenderGraph Original,CompiledRenderGraph Augmented)> _materialSourceGraphs=new(StringComparer.Ordinal);
    private bool HasMaterialFields=>_pipelinePaths?.ColorPipeline?.MaterialInputs.Count>0;
    private bool HasPreSourceCompute=>HasGeneratedGeometry||HasMaterialFields;
    private bool IsSourcePrepass(string passId)=>IsGeometryPrepass(passId)
        ||_pipelinePaths?.ColorPipeline?.GlslPrepassIds.Contains(passId)==true
        ||HasMaterialFields&&_pipelinePaths!.ColorPipeline!.MaterialPrepassIds.Contains(passId);

    private void ValidateMaterialFieldDeclarations()
    {
        if(!HasMaterialFields&&!LibraryUsesMaterialFields)return;
        var plan=_pipelinePaths?.ColorPipeline??throw new RenderContractException("MATERIAL_FIELD_PIPELINE_REQUIRED");
        ValidateMaterialFieldSubmission();
        if(_materialProgramLibrary is null)throw new RenderContractException("MATERIAL_FIELD_PROGRAM_LIBRARY_REQUIRED");
        foreach(var input in plan.MaterialInputs)
        {
            if(!_materialProgramLibrary.Programs.TryGetValue(input.ProgramId,out var package)
                ||MaterialShaderAuthoring.FieldResources(package.Fragment,package.Vertex).SingleOrDefault(resource=>resource.Name==input.SampleName) is not {} sampler)
                throw new RenderContractException("MATERIAL_FIELD_PROGRAM_DECLARATION: "+input.ProgramId+"/"+input.SampleName);
            plan.ValidateThreeMaterialFieldProgram(input, package.Fragment);
            var data = plan.Buffers.Single(buffer => buffer.Resource == input.ResourceId);
            if (sampler.NumericTexture != NumericTextureStorage.Layout(data.Format, data.MipFilter))
                throw new RenderContractException("SHADER_NUMERIC_TEXTURE_BINDING", $"Material sampler '{input.SampleName}' must match its bound resource format and mip filter.");
            if(VertexReadsField(package,input.SampleName))
            {
                if(IsDeferred)
                    throw new RenderContractException("MATERIAL_GLSL_VERTEX_FIELD_FORWARD_REQUIRED","Vertex data textures and GLSL targets require Forward GPU1.");
                if(!plan.IsGlslVertexFieldSource(input.ResourceId))
                    throw new RenderContractException("MATERIAL_GLSL_VERTEX_FIELD_SOURCE","Bind vertex sampler '"+input.SampleName+"' to a CPU data texture or a GLSL target in the current plan.");
            }
        }
        foreach(var program in _materialProgramLibrary.Programs)
            foreach(var resource in MaterialShaderAuthoring.FieldResources(program.Value.Fragment,program.Value.Vertex))
                if(!plan.MaterialInputs.Any(input=>input.ProgramId==program.Key&&input.SampleName==resource.Name))
                    throw new RenderContractException("MATERIAL_FIELD_DECLARATION_REQUIRED: "+program.Key+"/"+resource.Name);
    }

    public RenderMaterialFieldObservation[] InspectMaterialFields()
    {
        Own();if(_pipelinePaths?.ColorPipeline is not {} plan)return [];
        return plan.MaterialInputs.Select(input=>
        {
            var package=_materialProgramLibrary!.Package(input.ProgramId);
            var field=MaterialShaderAuthoring.FieldResources(package.Fragment,package.Vertex).Single(resource=>resource.Name==input.SampleName);
            var buffer=field.ThreeSampler is null ? _pipelineBuffers[input.ResourceId] : null;
            var image=field.ThreeSampler is { } sampler ? _threeDataImages[(input.ResourceId,sampler)].Storage.Image : null;
            var size = _resizedTargets?.GetValueOrDefault(input.ResourceId, (input.Width, input.Height)) ?? (input.Width, input.Height);
            var bytes=buffer?.Bytes ?? checked((ulong)plan.Buffers.Single(b=>b.Resource==input.ResourceId).Bytes(input.Width,input.Height));
            return new RenderMaterialFieldObservation(input.ProgramId,input.SampleName,input.ResourceId,size.Width,size.Height,
                input.Filter.ToString(),input.Address.ToString(),buffer?.Handle.Handle??0,bytes,_completed)
                {LayerRows=input.LayerRows,SliceHeight=input.SliceHeight,Image=image?.Handle.Handle??0};
        }).ToArray();
    }

    private void ValidateMaterialFieldOwner(MaterialShaderPackage package,MaterialProgramBinding binding)
    {
        var resources=MaterialShaderAuthoring.FieldResources(package.Fragment,package.Vertex);if(resources.Length==0)return;
        var plan=_pipelinePaths?.ColorPipeline??throw new RenderContractException("MATERIAL_FIELD_PIPELINE_REQUIRED");
        ValidateMaterialFieldSubmission();
        foreach(var resource in resources)
        {
            if(!binding.Fields.TryGetValue(resource.Name,out var field))throw new RenderContractException("MATERIAL_FIELD_BINDINGS: "+binding.ProgramId+"/"+resource.Name);
            var declared=plan.MaterialInputs.SingleOrDefault(input=>input.ProgramId==binding.ProgramId&&input.SampleName==resource.Name)
                ??throw new RenderContractException("MATERIAL_FIELD_DECLARATION_REQUIRED: "+binding.ProgramId+"/"+resource.Name);
            if(field.ResourceId!=declared.ResourceId||field.Width!=declared.Width||field.Height!=declared.Height
                ||field.Filter!=declared.Filter||field.Address!=declared.Address
                ||field.LayerRows!=declared.LayerRows||field.SliceHeight!=declared.SliceHeight)
                throw new RenderContractException("MATERIAL_FIELD_DECLARATION_MISMATCH: "+binding.ProgramId+"/"+resource.Name);
            var data=plan.Buffers.Single(b=>b.Resource==field.ResourceId);
            var extent = TargetSize(data, _resizedTargets);
            bool matches = resource.ThreeSampler is { } sampler
                ? HasThreeDataImage(field.ResourceId, sampler, extent.Width, extent.Height, sampler.IsTarget ? sampler.Sampler.MipFilter : data.MipFilter)
                : _pipelineBuffers.TryGetValue(field.ResourceId,out var buffer) && buffer.Bytes==TargetBytes(data, _resizedTargets);
            if(!matches)
                throw new RenderContractException("MATERIAL_FIELD_OWNER_LAYOUT: "+field.ResourceId);
        }
    }

    private void ValidateMaterialFieldSubmission()
    {
        // The local Forward path orders field writes before all readers on the same
        // graphics queue. The explicit Forward render-thread presenter keeps its guard.
        if(IsDeferred&&!FusedDeferredFrame)throw new RenderContractException("MATERIAL_FIELD_FUSED_SUBMISSION_REQUIRED");
        if(!IsDeferred&&_gpuFrames.Count>1&&!HasLocalSlots)throw new RenderContractException("MATERIAL_FIELD_FORWARD_GPU1_REQUIRED",
            "Forward material fields require one GPU frame in flight. Use GPU1 for materials that sample a DataTexture or GlslTarget field.");
        string capability=IsDeferred?MaterialShaderAuthoring.FieldCapability:ColorPipelinePlan.ForwardMaterialFieldCapability;
        if(!Capabilities.Supports(capability))throw new RenderContractException("MATERIAL_FIELD_DEVICE_UNSUPPORTED: "+capability);
    }

    private static bool VertexReadsField(MaterialShaderPackage package,string name)
        => MaterialShaderAuthoring.FieldResources(package.Vertex).Any(r=>r.Name==name);

    private bool LibraryUsesMaterialFields=>_materialProgramLibrary?.Programs.Values.Any(package=>
        MaterialShaderAuthoring.FieldResources(package.Fragment,package.Vertex).Length>0)==true;
    private bool LegacyLibraryUsesMaterialFields=>_materialProgramLibrary?.Programs.Values.Any(package=>MaterialShaderAuthoring.FieldResources(package.Fragment).Length>0)==true;
    private void AddMaterialFieldLayoutBindings(DescriptorSetLayoutBinding* bindings,ref uint count)
    {
        if(!LegacyLibraryUsesMaterialFields)return;
        _vk.GetPhysicalDeviceProperties(_physical,out var properties);var limits=properties.Limits;
        if(limits.MaxPerStageDescriptorStorageBuffers<4||limits.MaxDescriptorSetStorageBuffers<4
            ||limits.MaxUniformBufferRange<MaterialShaderAuthoring.UniformByteCount(_materialProgramLibrary!.Programs.Values.First(p=>MaterialShaderAuthoring.FieldResources(p.Fragment).Length>0).Fragment))
            throw new RenderContractException("MATERIAL_FIELD_GPU_LIMIT");
        for(uint index=0;index<4;index++)bindings[count++]=new(12+index,DescriptorType.StorageBuffer,1,ShaderStageFlags.FragmentBit);
    }

    private uint WriteMaterialFieldDescriptors(MaterialTarget target,ProgramTarget targetProgram,MaterialProgramBinding binding,
        DescriptorBufferInfo* buffers, DescriptorImageInfo* images, WriteDescriptorSet* writes,uint writeCount)
    {
        var program=targetProgram.Package.Fragment;
        bool dedicated=targetProgram.InputLayout.Handle!=0;
        if(!dedicated&&!LegacyLibraryUsesMaterialFields)return writeCount;
        var resources=MaterialShaderAuthoring.FieldResources(program,targetProgram.Package.Vertex);
        for(uint index=0;index<(dedicated?resources.Length:4);index++)
        {
            if (index < resources.Length && resources[index].ThreeSampler is { } sampler)
            {
                images[index] = ThreeImageDescriptor(binding.Fields[resources[index].Name].ResourceId, sampler);
                writes[writeCount++] = new() { SType = StructureType.WriteDescriptorSet, DstSet = target.ProgramSet,
                    DstBinding = (uint)MaterialShaderAuthoring.FieldBinding(program, (int)index), DescriptorCount = 1,
                    DescriptorType = DescriptorType.CombinedImageSampler, PImageInfo = &images[index] };
                continue;
            }
            var buffer=index<resources.Length?_pipelineBuffers[binding.Fields[resources[index].Name].ResourceId]:_pipelineBuffers["dummy"];
            buffers[index]=new(buffer.Handle,0,buffer.Bytes);
            writes[writeCount++]=new(){SType=StructureType.WriteDescriptorSet,DstSet=target.ProgramSet,DstBinding=(uint)MaterialShaderAuthoring.FieldBinding(program,(int)index),
                DescriptorCount=1,DescriptorType=DescriptorType.StorageBuffer,PBufferInfo=&buffers[index]};
        }
        return writeCount;
    }

    private void AddMaterialFieldGraph(List<GraphResource> resources,List<GraphPass> passes)
    {
        if(!HasMaterialFields&&_pipelinePaths?.ColorPipeline?.UsesGlslPasses!=true)return;
        var fields=_pipelinePaths!.ColorPipeline!.MaterialInputs.GroupBy(input=>input.ResourceId,StringComparer.Ordinal)
            .Select(group=>new
            {
                Id=group.Key,
                Vertex=group.Any(input=>VertexReadsField(_materialProgramLibrary!.Package(input.ProgramId),input.SampleName)),
                Fragment=group.Any(input=>FragmentReadsField(_materialProgramLibrary!.Package(input.ProgramId),input.SampleName)),
                ShadowFragment=group.Any(input=>
                {
                    var package=_materialProgramLibrary!.Package(input.ProgramId);
                    return package.Manifest.MaskedShadowVersion==1&&FragmentReadsField(package,input.SampleName);
                })
            }).ToArray();
        for(int index=0;index<passes.Count;index++)
        {
            var pass=passes[index];
            if(pass.Id is not("forward-pass" or "shadow-pass"))continue;
            // A field produced by Compute must be visible before the first shadow raster.
            // Later directional maps depend on shadow-pass and use the same field binding.
            var reads=fields.Where(field=>(pass.Id=="forward-pass"||field.Vertex||field.ShadowFragment)&&!pass.Accesses.Any(a=>a.ResourceId==field.Id))
                .Select(field=>new GraphAccess(field.Id,field.Vertex?(field.Fragment?"vertex-fragment-read":"vertex-shader-read"):"fragment-read"));
            var accesses=pass.Accesses.Concat(reads).ToArray();
            if(accesses.Length!=pass.Accesses.Length)passes[index]=pass with{Accesses=accesses};
        }
        var prepasses=passes.Where(pass=>IsSourcePrepass(pass.Id)).ToArray();
        passes.RemoveAll(pass=>IsSourcePrepass(pass.Id));
        var deferredFields = _pipelinePaths.ColorPipeline.ViewDependentResources;
        if (deferredFields.Count == 0)
        {
            passes.InsertRange(0, prepasses);
            return;
        }

        // These dispatches consume offscreen Forward draws. Keep them in dependency
        // order, after shadow publication and before the main camera reads their fields.
        int forward = passes.FindIndex(pass => pass.Id == "forward-pass");
        if (forward < 0) throw new RenderContractException("RENDER_VIEW_POST_ORDER", "View inputs require Forward.");
        bool NeedsView(GraphPass pass) => pass.Accesses.Any(a => a.Access == "compute-write" && deferredFields.Contains(a.ResourceId));
        var pending = prepasses.Where(NeedsView).ToArray();
        var shadow = passes.First(pass => pass.Id == "shadow-pass");
        // The library lists every potential caster, including materials on
        // non-casting objects. RecordShadow checks the actual caster before use.
        passes[passes.IndexOf(shadow)] = shadow with
        {
            Accesses = shadow.Accesses.Where(a => !deferredFields.Contains(a.ResourceId)).ToArray()
        };
        for (int i = 0; i < pending.Length; i++)
            if (_pipelinePaths.ColorPipeline.ViewReaderPasses.Contains(pending[i].Id))
                pending[i] = pending[i] with { Accesses = [..pending[i].Accesses, new("shadow", "sampled-read")] };
        passes.InsertRange(forward, pending);
        passes.InsertRange(0, prepasses.Where(pass => !NeedsView(pass)));
    }

    private static bool FragmentReadsField(MaterialShaderPackage package,string name)
        =>MaterialShaderAuthoring.FieldResources(package.Fragment).Any(resource=>resource.Name==name);

    private CompiledRenderGraph AddMaterialSourceGraphInputs(CompiledRenderGraph graph)
    {
        if(!HasMaterialFields)return graph;
        string cacheId=graph.Passes[0].Id;
        if(!_legacyFrameMetadata&&_materialSourceGraphs.TryGetValue(cacheId,out var cached)&&ReferenceEquals(cached.Original,graph))return cached.Augmented;
        var fields=_pipelinePaths!.ColorPipeline!.MaterialInputs.Select(input=>input.ResourceId).Distinct(StringComparer.Ordinal).ToArray();
        var passes=graph.Passes.Select(pass=>pass.SourceSymbol=="ForwardRenderer.DrawGBuffer"
            ?pass with{Accesses=pass.Accesses.Concat(fields.Where(id=>!pass.Accesses.Any(a=>a.ResourceId==id))
                .Select(id=>new GraphAccess(id,"fragment-read"))).ToArray()}:pass).ToArray();
        if(!passes.Where((pass,index)=>!ReferenceEquals(pass,graph.Passes[index])).Any())return graph;
        var resources=graph.Resources.Concat(fields.Where(id=>!graph.Resources.Any(r=>r.Id==id))
            .Select(id=>new GraphResource(id,"buffer","float32",true,null){InitialAccess="compute-write"})).ToArray();
        var augmented=RenderGraphCompiler.Compile(new(resources,passes),PipelineGraphCapacity,_pipelinePaths?.ColorPipeline?.BudgetPolicy.InputBytes??RenderBudgetPolicy.DefaultInputBytes);
        if(!_legacyFrameMetadata)_materialSourceGraphs[cacheId]=(graph,augmented);
        return augmented;
    }

    private void RecordMaterialSourceBarrier(PreparedDeferredFrame frame)
    {
        if(!HasMaterialFields)return;
        string raster="gbuffer-"+frame.GeometryTarget.Handle.Id+"-raster";
        foreach(var resource in _pipelinePaths!.ColorPipeline!.MaterialInputs.Select(input=>input.ResourceId).Distinct(StringComparer.Ordinal))
        {
            // The one pre-source field generation remains visible to every later main/layer raster.
            var barrier=frame.Geometry.Graph.Barriers.Single(b=>b.BeforePass==raster&&b.ResourceId==resource&&b.NextAccess=="fragment-read");
            ApplyPipelineBarrier(barrier,_shadows[128]);
        }
    }
}
