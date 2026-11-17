using System.Numerics;
using System.Runtime.InteropServices;
using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed record RenderGeometryValidationObservation(string MeshId,string ResourceId,string SafeResourceId,
    long CompletedSubmission,long Frames,long HostMappedBytes,ulong SourceBuffer,ulong VertexBuffer,
    ulong LogicalBytes,string ShaderSha256)
{public string ProducerPassId{get;init;}="";public string ProducerShaderSha256{get;init;}="";[System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]public RenderGeometryWorldGrid? WorldGrid{get;init;}}

public sealed unsafe partial class ForwardRenderer
{
    private sealed record GeometryStream(RenderGeometryBufferInput Input,int Index,NativeBuffer Safe,
        NativeBuffer Flag,NativeBuffer Readback,DescriptorSet Set);
    private readonly Dictionary<string,GeometryStream> _geometryStreams=new(StringComparer.Ordinal);
    private readonly Dictionary<string,(CompiledRenderGraph Original,CompiledRenderGraph Augmented)> _geometrySourceGraphs=new(StringComparer.Ordinal);
    private DescriptorSetLayout _geometryValidationDescriptorLayout;
    private PipelineLayout _geometryValidationLayout;
    private DescriptorPool _geometryValidationPool;
    private Pipeline _geometryValidationPipeline;
    private string _geometryValidationShaderHash="";
    private long _geometryValidationFrames,_geometryValidationMappedBytes;
    private int _geometryVisibleCount;
    private bool HasGeneratedGeometry=>_pipelinePaths?.ColorPipeline?.GeometryInputs.Count>0;
    // The explicit multi-Geometry profile shares receipt scheduling only. Each stream retains
    // its own guard, 16-byte flag/readback, completed Fence validation and failure identity.
    private bool BatchedGeometryReceipts=>_pipelinePaths?.ColorPipeline is
        {ResourceProfile:RenderResourceProfile.ExtendedGeometry or RenderResourceProfile.ComposedGeometry,GeometryInputs.Count:>1};
    private int ForwardGeometryVisibleCount=>HasGeneratedGeometry?_geometryVisibleCount:_prepared.VisibleCount;
    private (int Visible,int Culled) PipelineGeometryVisibility(ForwardScene scene)
    {
        if(!HasGeneratedGeometry)return(_prepared.VisibleCount,_prepared.CulledCount);
        int visible=IsDeferred?GBuffer(_deferredGeometry!).VisibleCount:_geometryVisibleCount;
        return(visible,scene.Instances.Length-visible);
    }
    private static string GeometrySafeResource(int index)=>"geometry-safe-vertices-"+index;
    private static string GeometryFlagResource(int index)=>"geometry-validation-flag-"+index;
    private static string GeometryReadbackResource(int index)=>"geometry-validation-readback-"+index;
    private static string GeometryGuardPass(int index)=>"geometry-guard-"+index;
    private static string GeometryCopyPass(int index)=>"geometry-validation-copy-"+index;
    private static string GeometryHostPass(int index)=>"geometry-validation-host-"+index;

    public RenderGeometryValidationObservation[] InspectGeometryValidation()
    {
        Own();return _geometryStreams.Values.Select(s=>
        {
            var producer=_pipelinePaths!.ColorPipeline!.Passes.Single(p=>p.Writes(s.Input.ResourceId));
            return new RenderGeometryValidationObservation(s.Input.MeshId,s.Input.ResourceId,GeometrySafeResource(s.Index),
                _completed,_geometryValidationFrames,_geometryValidationMappedBytes,_pipelineBuffers[s.Input.ResourceId].Handle.Handle,
                s.Safe.Handle.Handle,s.Safe.Bytes+32,_geometryValidationShaderHash)
                {ProducerPassId=producer.Id,ProducerShaderSha256=producer.Shader?.Manifest.BinarySha256??"",WorldGrid=s.Input.WorldGrid};
        }).ToArray();
    }
    private void ConfigureGeometryCompute()
    {
        if(!HasGeneratedGeometry)return;
        var plan=_pipelinePaths!.ColorPipeline!;
        if(IsDeferred&&!FusedDeferredFrame)throw new RenderContractException("RENDER_GEOMETRY_FUSED_SUBMISSION_REQUIRED");
        ulong added=0;
        foreach(var input in plan.GeometryInputs)added+=_pipelineBuffers[input.ResourceId].Bytes+32;
        if(plan.UsesGeometryPreviousWorld)added+=plan.GeometryInputs.Where(g=>g.PreviousWorld is not null).Max(g=>_pipelineBuffers[g.PreviousWorld!.ResourceId].Bytes);
        ulong declared=0;foreach(var buffer in plan.Buffers)
        {var e=buffer.Extent.Resolve((int)_renderWidth,(int)_renderHeight);declared+=(ulong)e.Width*(uint)e.Height*(uint)buffer.Format*4;}
        if(declared+added>(ulong)plan.StorageBufferBudget)throw new RenderContractException("RENDER_GEOMETRY_MEMORY_BUDGET");
        var asset=_pipelinePaths.OwnedGeometryValidation??SpirvAsset.Read(_pipelinePaths.GeometryValidationCompute
            ??Path.Combine(Path.GetDirectoryName(_pipelinePaths.EffectsCompute)!,"geometry-validate.comp.spv"),5);
        ValidateGeometryValidationMetadata(asset,plan.UsesGeometryWorldGrid);
        _vk.GetPhysicalDeviceProperties(_physical,out var properties);var limits=properties.Limits;
        if(limits.MaxPushConstantsSize<sizeof(GeometryValidationParameters)||limits.MaxPerStageDescriptorStorageBuffers<3
            ||limits.MaxDescriptorSetStorageBuffers<3||limits.MaxComputeWorkGroupInvocations<64||limits.MaxComputeWorkGroupSize[0]<64)
            throw new RenderContractException("RENDER_GEOMETRY_DEVICE_LIMIT");
        var bindings=stackalloc DescriptorSetLayoutBinding[3];
        for(uint i=0;i<3;i++)bindings[i]=new(i,DescriptorType.StorageBuffer,1,ShaderStageFlags.ComputeBit);
        var dl=new DescriptorSetLayoutCreateInfo{SType=StructureType.DescriptorSetLayoutCreateInfo,BindingCount=3,PBindings=bindings};
        Check(CreateBudgetDescriptorSetLayout(_device,in dl,null,out _geometryValidationDescriptorLayout),"CreateGeometryValidationDescriptorLayout");Created();
        DescriptorSetLayout descriptor=_geometryValidationDescriptorLayout;
        var range=new PushConstantRange(ShaderStageFlags.ComputeBit,0,(uint)sizeof(GeometryValidationParameters));
        var layout=new PipelineLayoutCreateInfo{SType=StructureType.PipelineLayoutCreateInfo,SetLayoutCount=1,PSetLayouts=&descriptor,PushConstantRangeCount=1,PPushConstantRanges=&range};
        Check(CreateBudgetPipelineLayout(_device,in layout,null,out _geometryValidationLayout),"CreateGeometryValidationLayout");Created();
        var size=new DescriptorPoolSize(DescriptorType.StorageBuffer,(uint)plan.GeometryInputs.Count*3);
        var pool=new DescriptorPoolCreateInfo{SType=StructureType.DescriptorPoolCreateInfo,MaxSets=(uint)plan.GeometryInputs.Count,PoolSizeCount=1,PPoolSizes=&size};
        Check(CreateBudgetDescriptorPool(_device,in pool,null,out _geometryValidationPool),"CreateGeometryValidationPool");Created();
        DescriptorBufferInfo* infos=stackalloc DescriptorBufferInfo[3];WriteDescriptorSet* writes=stackalloc WriteDescriptorSet[3];
        for(int i=0;i<plan.GeometryInputs.Count;i++)
        {
            var input=plan.GeometryInputs[i];var source=_pipelineBuffers[input.ResourceId];
            if(source.Bytes/32>limits.MaxComputeWorkGroupCount[0]*64ul)throw new RenderContractException("RENDER_GEOMETRY_DEVICE_LIMIT");
            var safe=Buffer(source.Bytes,BufferUsageFlags.StorageBufferBit|BufferUsageFlags.VertexBufferBit,BufferMemoryRole.GpuStorage);
            var flag=CreateFiniteValidationFlag();var readback=Buffer(16,BufferUsageFlags.TransferDstBit);
            _pipelineBuffers.Add(GeometrySafeResource(i),safe);_pipelineBuffers.Add(GeometryFlagResource(i),flag);_pipelineBuffers.Add(GeometryReadbackResource(i),readback);
            var allocate=new DescriptorSetAllocateInfo{SType=StructureType.DescriptorSetAllocateInfo,DescriptorPool=_geometryValidationPool,DescriptorSetCount=1,PSetLayouts=&descriptor};
            Check(_vk.AllocateDescriptorSets(_device,in allocate,out DescriptorSet set),"AllocateGeometryValidationSet");Created();
            _geometryStreams.Add(input.MeshId,new(input,i,safe,flag,readback,set));
            infos[0]=new(source.Handle,0,source.Bytes);infos[1]=new(safe.Handle,0,safe.Bytes);infos[2]=new(flag.Handle,0,16);
            for(uint b=0;b<3;b++)writes[b]=new(){SType=StructureType.WriteDescriptorSet,DstSet=set,DstBinding=b,DescriptorCount=1,DescriptorType=DescriptorType.StorageBuffer,PBufferInfo=&infos[b]};
            _vk.UpdateDescriptorSets(_device,3,writes,0,null);
        }
        _geometryValidationPipeline=ComputePipeline(asset,_geometryValidationLayout);_geometryValidationShaderHash=asset.Sha256;
        ConfigureGeometryPreviousWorld();
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct GeometryValidationParameters
    {public uint Count,StreamIndex,GridWidth,GridHeight;public Vector4 Minimum,Maximum;}

    private void AddGeometryGraph(List<GraphResource> resources,List<GraphPass> passes)
    {
        if(!HasGeneratedGeometry)return;
        var plan=_pipelinePaths!.ColorPipeline!;
        if(plan.UsesGeometryPreviousWorld)
        {
            resources.RemoveAll(r=>r.Id==GeometryPreviousWorldInvalidResource);
            resources.Add(new(GeometryPreviousWorldInvalidResource,"buffer","float32",true,null){InitialAccess="transfer-write"});
        }
        for(int i=0;i<plan.GeometryInputs.Count;i++)
        {
            string safe=GeometrySafeResource(i),flag=GeometryFlagResource(i),readback=GeometryReadbackResource(i);
            resources.RemoveAll(r=>r.Id==safe||r.Id==flag||r.Id==readback);
            resources.Add(new(safe,"buffer","float32",false,null));
            resources.Add(new(flag,"buffer","uint32",true,null){InitialAccess="transfer-write"});
            resources.Add(new(readback,"buffer","uint32",false,null));
            passes.Add(new(GeometryGuardPass(i),"Validate and guard generated local vertices",[new(plan.GeometryInputs[i].ResourceId,"compute-read"),new(safe,"compute-write"),new(flag,"compute-write")],[],"ForwardRenderer.GuardGeneratedGeometry",_geometryValidationShaderHash));
            if(!BatchedGeometryReceipts)
            {
                passes.Add(new(GeometryCopyPass(i),"Generated geometry 16-byte validation receipt",[new(flag,"transfer-read"),new(readback,"transfer-write")],[],"ForwardRenderer.CopyGeometryValidation",""));
                passes.Add(new(GeometryHostPass(i),"Completed generated geometry receipt",[new(readback,"host-read")],[],"ForwardRenderer.ValidateGeometryResult",""));
            }
        }
        if(BatchedGeometryReceipts)
        {
            var receipts=Enumerable.Range(0,plan.GeometryInputs.Count).ToArray();
            passes.Add(new(GeometryCopyPass(0),"All generated geometry 16-byte validation receipts",
                receipts.SelectMany(i=>new GraphAccess[]{new(GeometryFlagResource(i),"transfer-read"),new(GeometryReadbackResource(i),"transfer-write")}).ToArray(),
                [],"ForwardRenderer.CopyGeometryValidation",""));
            passes.Add(new(GeometryHostPass(0),"All completed generated geometry receipts",
                receipts.Select(i=>new GraphAccess(GeometryReadbackResource(i),"host-read")).ToArray(),
                [],"ForwardRenderer.ValidateGeometryResult",""));
        }
        for(int p=0;p<passes.Count;p++)if(passes[p].Id is "shadow-pass" or "forward-pass"||passes[p].SourceSymbol=="ForwardRenderer.RecordDirectionalShadow")
            passes[p]=passes[p] with{Accesses=passes[p].Accesses.Concat(GeometryRasterResources().Select(id=>new GraphAccess(id,"vertex-input-read"))).ToArray()};
        var prepasses=passes.Where(p=>plan.GeometryPrepassIds.Contains(p.Id)).ToArray();
        var guards=passes.Where(p=>Enumerable.Range(0,plan.GeometryInputs.Count).Any(i=>p.Id==GeometryGuardPass(i))).ToArray();
        passes.RemoveAll(p=>plan.GeometryPrepassIds.Contains(p.Id)||guards.Any(g=>g.Id==p.Id));
        passes.InsertRange(0,prepasses.Concat(guards));
    }
    private CompiledRenderGraph AddGeometrySourceGraphInputs(CompiledRenderGraph graph)
    {
        if(!HasGeneratedGeometry)return graph;
        string cacheId=graph.Passes[0].Id;
        if(!_legacyFrameMetadata&&_geometrySourceGraphs.TryGetValue(cacheId,out var cached)&&ReferenceEquals(cached.Original,graph))return cached.Augmented;
        var vertexResources=GeometryRasterResources();
        var passes=graph.Passes.Select(p=>p.Accesses.Any(a=>a.Access is "depth-write" or "color-write")
            &&vertexResources.Any(id=>!p.Accesses.Any(a=>a.ResourceId==id))
            ?p with{Accesses=p.Accesses.Concat(vertexResources.Where(id=>!p.Accesses.Any(a=>a.ResourceId==id))
                .Select(id=>new GraphAccess(id,"vertex-input-read"))).ToArray()}:p).ToArray();
        if(!passes.Where((p,i)=>!ReferenceEquals(p,graph.Passes[i])).Any())return graph;
        var resources=graph.Resources.Concat(vertexResources.Where(id=>!graph.Resources.Any(r=>r.Id==id))
            .Select(id=>new GraphResource(id,"buffer","float32",true,null){InitialAccess=id==GeometryPreviousWorldInvalidResource?"transfer-write":"compute-write"})).ToArray();
        var augmented=RenderGraphCompiler.Compile(new(resources,passes),PipelineGraphCapacity,_pipelinePaths?.ColorPipeline?.BudgetPolicy.InputBytes??RenderBudgetPolicy.DefaultInputBytes);
        if(!_legacyFrameMetadata)_geometrySourceGraphs[cacheId]=(graph,augmented);
        return augmented;
    }
    private bool IsGeometryPrepass(string passId)=>HasGeneratedGeometry&&(_pipelinePaths!.ColorPipeline!.GeometryPrepassIds.Contains(passId)
        ||_geometryStreams.Values.Any(s=>GeometryGuardPass(s.Index)==passId));

    private string[] GeometryRasterResources()
    {
        var inputs=_pipelinePaths!.ColorPipeline!.GeometryInputs;
        return Enumerable.Range(0,inputs.Count).Select(GeometrySafeResource)
            .Concat(inputs.Where(g=>g.PreviousWorld is not null).Select(g=>g.PreviousWorld!.ResourceId))
            .Concat(inputs.Any(g=>g.PreviousWorld is not null)?[GeometryPreviousWorldInvalidResource]:Array.Empty<string>()).Distinct(StringComparer.Ordinal).ToArray();
    }

    private void BeginGeometryValidation()
    {
        BeginGeometryPreviousWorld();
        foreach(var s in _geometryStreams.Values)
        {
            FiniteValidationBarrier(s.Flag,PipelineStageFlags.AllCommandsBit,PipelineStageFlags.TransferBit,AccessFlags.MemoryReadBit|AccessFlags.MemoryWriteBit,AccessFlags.TransferWriteBit);
            _vk.CmdFillBuffer(_command,s.Flag.Handle,4,12,uint.MaxValue);_vk.CmdFillBuffer(_command,s.Flag.Handle,0,4,0);
            FiniteValidationBarrier(s.Flag,PipelineStageFlags.TransferBit,PipelineStageFlags.ComputeShaderBit,
                AccessFlags.TransferWriteBit,AccessFlags.ShaderReadBit|AccessFlags.ShaderWriteBit);
        }
    }
    private bool RecordGeometryPass(string passId)
    {
        bool batched=BatchedGeometryReceipts;
        if(batched&&passId==GeometryCopyPass(0))
        {
            foreach(var s in _geometryStreams.Values)RecordGeometryReceipt(s);
            return true;
        }
        if(batched&&passId==GeometryHostPass(0))return true;
        foreach(var s in _geometryStreams.Values)
        {
            if(passId==GeometryGuardPass(s.Index))
            {
                var p=new GeometryValidationParameters{Count=(uint)(s.Safe.Bytes/32),StreamIndex=(uint)s.Index,
                    GridWidth=(uint)(s.Input.WorldGrid?.Width??0),GridHeight=(uint)(s.Input.WorldGrid?.Height??0),
                    Minimum=new(s.Input.Bounds.Minimum,0),Maximum=new(s.Input.Bounds.Maximum,0)};
                _vk.CmdBindPipeline(_command,PipelineBindPoint.Compute,_geometryValidationPipeline);DescriptorSet set=s.Set;
                _vk.CmdBindDescriptorSets(_command,PipelineBindPoint.Compute,_geometryValidationLayout,0,1,in set,0,null);
                _vk.CmdPushConstants(_command,_geometryValidationLayout,ShaderStageFlags.ComputeBit,0,(uint)sizeof(GeometryValidationParameters),&p);
                BudgetDispatch(_command,(p.Count+63)/64,1,1);return true;
            }
            if(!batched&&passId==GeometryCopyPass(s.Index))
            {
                RecordGeometryReceipt(s);
                return true;
            }
            if(!batched&&passId==GeometryHostPass(s.Index))return true;
        }
        return false;
    }
    private void RecordGeometryReceipt(GeometryStream s)
    {
        var target=_recordingGpuFrame?.GeometryReceipts.GetValueOrDefault(s.Input.MeshId)??s.Readback;
        var copy=new BufferCopy(0,0,16);_vk.CmdCopyBuffer(_command,s.Flag.Handle,target.Handle,1,in copy);
        if(_recordingGpuFrame is not null)FiniteValidationBarrier(target,PipelineStageFlags.TransferBit,PipelineStageFlags.HostBit,AccessFlags.TransferWriteBit,AccessFlags.HostReadBit);
    }
    private void RecordGeometrySourceBarrier(PreparedDeferredFrame frame)
    {
        foreach(var resource in GeometryRasterResources())
        {
            var graph=frame.Geometry.Graph;
            // A Surface Material may consume a freshly generated caster's Shadow map.
            // Its depth producer is then the first vertex reader, before Surface raster.
            var barrier=graph.Barriers.First(b=>b.ResourceId==resource&&b.NextAccess=="vertex-input-read");
            ApplyPipelineBarrier(barrier,_shadows[128]);
        }
    }
    private void ValidateGeometryResult(GpuFrameSlot? frame=null)
    {
        if(_geometryStreams.Count==0)return;
        foreach(var s in _geometryStreams.Values)
        {
            var readback=frame?.GeometryReceipts.GetValueOrDefault(s.Input.MeshId)??s.Readback;
            void* pointer=null;Check(_vk.MapMemory(_device,readback.Memory,0,16,0,ref pointer),"MapGeometryValidation");_geometryValidationMappedBytes+=16;
            try
            {
                uint* flag=(uint*)pointer;
                var receipt=RenderGeometryGuardReceipt.Decode(new ReadOnlySpan<uint>(flag,4),(uint)s.Index,s.Safe.Bytes/32);
                if(receipt.Invalid)throw GeometryFailure(s,receipt);
            }
            finally{_vk.UnmapMemory(_device,readback.Memory);}
        }
        _geometryValidationFrames++;
    }
    private void ValidateGeneratedGeometryFrame(ForwardFrameInput input)
    {
        if(!HasGeneratedGeometry)return;
        foreach(var s in _geometryStreams.Values)
        {
            var mesh=input.Scene.Meshes.SingleOrDefault(m=>m.Id==s.Input.MeshId)??throw new RenderContractException("RENDER_GEOMETRY_MESH_REQUIRED: "+s.Input.MeshId);
            if((ulong)mesh.Vertices.Length*32!=s.Safe.Bytes)throw new RenderContractException("RENDER_GEOMETRY_VERTEX_COUNT: "+mesh.Id);
            if(s.Input.WorldGrid is {} grid)ValidateWorldGridFrame(input,mesh,grid);
            if(s.Input.PreviousWorld is {} previous)ValidateGeometryPreviousWorldFrame(input,mesh,previous);
        }
        foreach(var instance in input.Scene.Instances)
        {
            var mesh=input.Scene.Meshes[instance.MeshIndex];if(!_geometryStreams.TryGetValue(mesh.Id,out var s))continue;
            var material=input.Scene.Materials[instance.MaterialIndex];var binding=ResolveMaterialProgram(material);
            var package=binding is null?_defaultMaterialPackage:_materialProgramLibrary!.Package(binding.ProgramId);
            bool late=UsesLateTransparentLayer&&IsLateMaterial(material)&&LateTransparentSelection.ObjectIds.Contains(instance.ObjectId);
            var geometry=!late&&_pipelinePaths!.ColorPipeline!.Deferred is {} d?(binding is null?d.DefaultGeometry:d.GeometryPrograms[binding.ProgramId]):null;
            var vertex=geometry?.Vertex??package?.Vertex;
            if(vertex is not null&&!IsIdentityGeometryVertex(vertex))throw new RenderContractException("RENDER_GEOMETRY_IDENTITY_VERTEX_REQUIRED: "+material.Id,
                vertex.HasGlslVertex?"A Compute-generated mesh already declares and validates its output bounds and requires an identity vertex stage. Use the GLSL vertex program on a CPU-built Forward mesh.":null);
            var fragment=geometry?.Fragment??package?.Fragment;
            if(fragment?.Parameters.Any(p=>p.Name is "worldTangent" or "worldBitangent")==true)throw new RenderContractException("RENDER_GEOMETRY_TANGENT_UNSUPPORTED: "+material.Id);
            var projections=new List<Matrix4x4>();
            foreach(var target in _directionalShadows.Values)
            {var shadow=CurrentDirectionalShadow(target.Definition);if(shadow.IsCascaded)projections.Add(shadow.SelectionView);for(int i=0;i<ShadowMapCount(shadow);i++)projections.Add(ShadowMapProjection(shadow,i));}
            if(_deferredLighting is not null)foreach(var definition in GBufferLighting(_deferredLighting).Binding.Shadows.Values)
            {var shadow=CurrentDirectionalShadow(definition);if(shadow.IsCascaded)projections.Add(shadow.SelectionView);for(int i=0;i<ShadowMapCount(shadow);i++)projections.Add(ShadowMapProjection(shadow,i));}
            foreach(var layer in _deferredLayers.Values)foreach(var definition in GBufferLighting(layer.Lighting).Binding.Shadows.Values)
            {var shadow=CurrentDirectionalShadow(definition);if(shadow.IsCascaded)projections.Add(shadow.SelectionView);for(int i=0;i<ShadowMapCount(shadow);i++)projections.Add(ShadowMapProjection(shadow,i));}
            var lightPositions=new List<Vector3>();
            void LightingPositions(RenderLighting? lighting)
            {if(lighting is not null)foreach(var light in lighting.Lights)if(light.Type is RenderLightType.Point or RenderLightType.Spot)lightPositions.Add(light.Position);}
            LightingPositions(binding?.Lighting);
            if(_deferredLighting is not null)LightingPositions(GBufferLighting(_deferredLighting).Binding.Lighting);
            if(_deferredGuides is not null)LightingPositions(GBufferLighting(_deferredGuides).Binding.Lighting);
            foreach(var output in _deferredOutputs.Values)LightingPositions(GBufferLighting(output).Binding.Lighting);
            foreach(var layer in _deferredLayers.Values)LightingPositions(GBufferLighting(layer.Lighting).Binding.Lighting);
            ValidateGeometryEnvelope(instance.World,input.Scene.Camera,s.Input.Bounds,projections,lightPositions);
        }
    }
    private static void ValidateWorldGridFrame(ForwardFrameInput input,ForwardMesh mesh,RenderGeometryWorldGrid grid)
    {
        grid.Validate(input.Scene.DeviceBudget);
        if(mesh.Vertices.Length!=grid.Width*grid.Height||mesh.Indices.Length!=6*(grid.Width-1)*(grid.Height-1))throw new RenderContractException("GEOMETRY_WORLD_GRID_TOPOLOGY: "+mesh.Id);
        for(int z=0;z<grid.Height;z++)for(int x=0;x<grid.Width;x++)
            if(mesh.Vertices[z*grid.Width+x].Uv!=new Vector2((float)x/(grid.Width-1),(float)z/(grid.Height-1)))throw new RenderContractException("GEOMETRY_WORLD_GRID_UV: "+mesh.Id);
        int offset=0;
        for(int z=0;z<grid.Height-1;z++)for(int x=0;x<grid.Width-1;x++)
        {
            uint a=(uint)(z*grid.Width+x),b=a+(uint)grid.Width;
            if(mesh.Indices[offset]!=a||mesh.Indices[offset+1]!=b||mesh.Indices[offset+2]!=a+1||mesh.Indices[offset+3]!=a+1||mesh.Indices[offset+4]!=b||mesh.Indices[offset+5]!=b+1)
                throw new RenderContractException("GEOMETRY_WORLD_GRID_TOPOLOGY: "+mesh.Id);
            offset+=6;
        }
        var instances=input.Scene.Instances.Where(i=>input.Scene.Meshes[i.MeshIndex].Id==mesh.Id).ToArray();
        if(instances.Length!=1||instances[0].ObjectId!=grid.ObjectId||instances[0].World!=Matrix4x4.Identity)
            throw new RenderContractException("GEOMETRY_WORLD_GRID_IDENTITY_INSTANCE: "+mesh.Id);
    }
    private static bool IsIdentityGeometryVertex(ShaderProgram program)
    {
        var nodes=program.NodeData;if(nodes.Length!=3)return false;var root=nodes[program.OutputNodeId];
        if(root.Operation!=ShaderOperation.Compose||root.Arguments.Length!=2)return false;
        var a=nodes[root.Arguments[0]];var b=nodes[root.Arguments[1]];
        return a.Operation==ShaderOperation.Input&&a.Name=="position"&&a.Type==ShaderValueType.Float3
            &&b.Operation==ShaderOperation.Constant&&b.Values.Length==1&&b.Values[0]==1;
    }
    private static void ValidateGeometryEnvelope(Matrix4x4 world,ForwardCamera camera,RenderGeometryBounds bounds,
        IEnumerable<Matrix4x4> shadowProjections,IEnumerable<Vector3> lightPositions)
    {
        // The GPU guard normalizes valid input lengths only in the fixed vertex wrapper. Restrict
        // this first bridge to rigid transforms, whose normal transform is well-conditioned.
        var x=new Vector3(world.M11,world.M12,world.M13);var y=new Vector3(world.M21,world.M22,world.M23);var z=new Vector3(world.M31,world.M32,world.M33);
        if(world.M14!=0||world.M24!=0||world.M34!=0||world.M44!=1||MathF.Abs(x.LengthSquared()-1)>.00001f
            ||MathF.Abs(y.LengthSquared()-1)>.00001f||MathF.Abs(z.LengthSquared()-1)>.00001f
            ||MathF.Abs(Vector3.Dot(x,y))>.00001f||MathF.Abs(Vector3.Dot(x,z))>.00001f||MathF.Abs(Vector3.Dot(y,z))>.00001f)
            throw new RenderContractException("RENDER_GEOMETRY_RIGID_WORLD_REQUIRED");
        static double[] Transform(double[] p,Matrix4x4 m)
        {
            var result=new double[4];double[,] a={{m.M11,m.M12,m.M13,m.M14},{m.M21,m.M22,m.M23,m.M24},{m.M31,m.M32,m.M33,m.M34},{m.M41,m.M42,m.M43,m.M44}};
            // Propagate absolute component envelopes through every stage. A signed
            // world result could cancel exactly in double while float roundoff is
            // amplified by the next Camera/Shadow matrix.
            for(int j=0;j<4;j++){double sum=0;for(int i=0;i<4;i++)sum+=Math.Abs(p[i]*a[i,j]);if(!double.IsFinite(sum)||sum>float.MaxValue/64d)throw new RenderContractException("RENDER_GEOMETRY_TRANSFORM_ENVELOPE");result[j]=sum;}return result;
        }
        static void SquaredDistanceEnvelope(double[] worldEnvelope,Vector3 origin)
        {
            double dx=Math.Abs((double)origin.X)+worldEnvelope[0],dy=Math.Abs((double)origin.Y)+worldEnvelope[1],dz=Math.Abs((double)origin.Z)+worldEnvelope[2];
            double squared=dx*dx+dy*dy+dz*dz;
            if(!double.IsFinite(squared)||squared>float.MaxValue/64d)throw new RenderContractException("RENDER_GEOMETRY_TRANSFORM_ENVELOPE");
        }
        for(int i=0;i<8;i++)
        {
            double[] p=[(i&1)==0?bounds.Minimum.X:bounds.Maximum.X,(i&2)==0?bounds.Minimum.Y:bounds.Maximum.Y,(i&4)==0?bounds.Minimum.Z:bounds.Maximum.Z,1];
            var w=Transform(p,world);_=Transform(w,camera.ViewProjection);_=Transform(w,camera.LightViewProjection);
            foreach(var projection in shadowProjections)_=Transform(w,projection);
            // Same upper contract as static vertex validation, extended over the
            // complete generated bound. Deferred view/light wrappers evaluate dot
            // products even when the individual subtraction components are finite.
            SquaredDistanceEnvelope(w,camera.Eye);
            foreach(var position in lightPositions)SquaredDistanceEnvelope(w,position);
        }
    }
    private void PrepareGeometryInstances(ForwardFrameInput input,List<ForwardInstance> instances,HashSet<uint> used,ReadOnlySpan<float> displacementBounds)
    {
        foreach(var instance in input.Scene.Instances)if(_geometryStreams.ContainsKey(input.Scene.Meshes[instance.MeshIndex].Id)
            ||PreparedRenderWorld.IsVisible(input.Scene,instance,0,displacementBounds.IsEmpty?0:displacementBounds[instance.MaterialIndex]))instances.Add(instance);
        instances.Sort((a,b)=>{int c=a.MaterialIndex.CompareTo(b.MaterialIndex);if(c==0)c=a.MeshIndex.CompareTo(b.MeshIndex);return c==0?a.ObjectId.CompareTo(b.ObjectId):c;});
        _geometryVisibleCount=instances.Count;foreach(var instance in instances)used.Add(instance.ObjectId);
        foreach(var instance in input.Scene.Instances)if(!used.Contains(instance.ObjectId))instances.Add(instance);
    }
    private static void ValidateGeometryValidationMetadata(SpirvAsset asset,bool requireWorldGrid)
    {
        bool local=false;int entries=0,pushes=0;var bindings=new Dictionary<uint,uint>();var sets=new Dictionary<uint,uint>();var storage=new Dictionary<uint,uint>();
        uint pushPointer=0;var pointers=new Dictionary<uint,uint>();var members=new Dictionary<uint,uint[]>();var uint32=new HashSet<uint>();
        var memberNames=new Dictionary<(uint Type,uint Member),string>();var memberOffsets=new Dictionary<(uint Type,uint Member),uint>();
        for(int i=5;i<asset.Words.Length;)
        {
            uint op=asset.Words[i]&0xffff;int count=(int)(asset.Words[i]>>16);
            if(op==15){entries++;if(asset.Words[i+1]!=5)throw new RenderContractException("RENDER_GEOMETRY_VALIDATION_ABI");}
            if(op==16&&count==6&&asset.Words[i+2]==17)local=asset.Words[i+3]==64&&asset.Words[i+4]==1&&asset.Words[i+5]==1;
            if(op==71&&count==4){if(asset.Words[i+2]==33)bindings.Add(asset.Words[i+1],asset.Words[i+3]);if(asset.Words[i+2]==34)sets.Add(asset.Words[i+1],asset.Words[i+3]);}
            if(op==59&&count>=4){storage.Add(asset.Words[i+2],asset.Words[i+3]);if(asset.Words[i+3]==9){pushes++;pushPointer=asset.Words[i+1];}}
            if(requireWorldGrid)
            {
                if(op==6&&count>=4)
                {
                    var bytes=new List<byte>();bool terminated=false;
                    for(int word=i+3;word<i+count&&!terminated;word++)for(int shift=0;shift<32;shift+=8)
                    {byte value=(byte)(asset.Words[word]>>shift);if(value==0){terminated=true;break;}bytes.Add(value);}
                    if(terminated)memberNames.Add((asset.Words[i+1],asset.Words[i+2]),System.Text.Encoding.UTF8.GetString(bytes.ToArray()));
                }
                if(op==21&&count==4&&asset.Words[i+2]==32&&asset.Words[i+3]==0)uint32.Add(asset.Words[i+1]);
                if(op==30&&count>=2)members.Add(asset.Words[i+1],asset.Words.AsSpan(i+2,count-2).ToArray());
                if(op==32&&count==4&&asset.Words[i+2]==9)pointers.Add(asset.Words[i+1],asset.Words[i+3]);
                if(op==72&&count==5&&asset.Words[i+3]==35)memberOffsets.Add((asset.Words[i+1],asset.Words[i+2]),asset.Words[i+4]);
            }
            i+=count;
        }
        if(entries!=1||!local||pushes!=1||bindings.Count!=3||sets.Count!=3||!bindings.Values.Order().SequenceEqual(new uint[]{0,1,2})
            ||bindings.Any(b=>!sets.TryGetValue(b.Key,out uint set)||set!=0||!storage.TryGetValue(b.Key,out uint s)||s is not(2 or 12)))throw new RenderContractException("RENDER_GEOMETRY_VALIDATION_ABI");
        // The legacy 48-byte guard used padding in these slots. The compiler-owned names and exact
        // unsigned members identify the new UV-guard product while retaining legacy non-grid owners.
        if(requireWorldGrid&&(!pointers.TryGetValue(pushPointer,out uint pushType)||!members.TryGetValue(pushType,out var fields)||fields.Length!=6
            ||!uint32.Contains(fields[2])||!uint32.Contains(fields[3])
            ||!memberNames.TryGetValue((pushType,2),out string? widthName)||widthName!="gridWidth"
            ||!memberNames.TryGetValue((pushType,3),out string? heightName)||heightName!="gridHeight"
            ||!memberOffsets.TryGetValue((pushType,2),out uint widthOffset)||widthOffset!=8
            ||!memberOffsets.TryGetValue((pushType,3),out uint heightOffset)||heightOffset!=12))
            throw new RenderContractException("RENDER_GEOMETRY_WORLD_GRID_GUARD_PRODUCT_REQUIRED");
    }
    private void DestroyGeometryCompute()
    {
        if(_geometryValidationPipeline.Handle!=0){_vk.DestroyPipeline(_device,_geometryValidationPipeline,null);Destroyed();_geometryValidationPipeline=default;}
        if(_geometryValidationPool.Handle!=0){_vk.DestroyDescriptorPool(_device,_geometryValidationPool,null);Destroyed();foreach(var stream in _geometryStreams.Values)if(stream.Set.Handle!=0)Destroyed();_geometryValidationPool=default;}
        if(_geometryValidationLayout.Handle!=0){_vk.DestroyPipelineLayout(_device,_geometryValidationLayout,null);Destroyed();_geometryValidationLayout=default;}
        if(_geometryValidationDescriptorLayout.Handle!=0){_vk.DestroyDescriptorSetLayout(_device,_geometryValidationDescriptorLayout,null);Destroyed();_geometryValidationDescriptorLayout=default;}
        // All NativeBuffers belong to the common terminal buffer ledger, including partial constructor failure.
        _geometryStreams.Clear();
        _geometrySourceGraphs.Clear();
        _geometryPreviousWorldVertices.Clear();_geometryPreviousWorldObservation=null;
    }
}
