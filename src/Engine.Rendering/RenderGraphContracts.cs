namespace Engine.Rendering;

public sealed record GraphResource(string Id,string Kind,string Format,bool Imported,string? ReleaseAfterPass)
{public string InitialAccess{get;init;}="undefined";}
public sealed record GraphAccess(string ResourceId,string Access);
public sealed record GraphPass(string Id,string Label,GraphAccess[] Accesses,string[] After,string SourceSymbol,string ShaderSha256);
public sealed record RenderGraphDefinition(GraphResource[] Resources,GraphPass[] Passes);
public sealed record GraphBarrier(string BeforePass,string ResourceId,string PreviousAccess,string NextAccess,string OldLayout,string NewLayout,string SourceStage,string DestinationStage,string SourceMask,string DestinationMask);
public sealed record GraphLifetime(string ResourceId,int FirstPass,int LastPass,string? LastWriter);
public sealed record CompiledRenderGraph(GraphResource[] Resources,GraphPass[] Passes,GraphBarrier[] Barriers,GraphLifetime[] Lifetimes,string Scope);
public enum RenderGraphCapacity { Standard, Extended, ExtendedGeometry, DeviceBudget }

public static class RenderGraphCompiler
{
    public static int ResourceLimit(RenderGraphCapacity capacity)=>capacity switch{RenderGraphCapacity.Standard=>64,RenderGraphCapacity.Extended=>96,RenderGraphCapacity.ExtendedGeometry=>128,RenderGraphCapacity.DeviceBudget=>int.MaxValue,_=>throw new RenderContractException("GRAPH_BOUNDS")};
    public static int PassLimit(RenderGraphCapacity capacity)=>capacity switch{RenderGraphCapacity.Standard=>32,RenderGraphCapacity.Extended=>48,RenderGraphCapacity.ExtendedGeometry=>64,RenderGraphCapacity.DeviceBudget=>int.MaxValue,_=>throw new RenderContractException("GRAPH_BOUNDS")};
    private static readonly HashSet<string> Reads=["color-read-write","sampled-read","transfer-read","host-read","compute-read","compute-sampled-read","vertex-input-read","fragment-read","vertex-shader-read","vertex-fragment-read"];
    private static readonly HashSet<string> Writes=["color-read-write","depth-write","color-write","transfer-write","compute-write","compute-image-write","host-write"];
    public static CompiledRenderGraph Compile(RenderGraphDefinition definition,RenderGraphCapacity capacity=RenderGraphCapacity.Standard)
        =>Compile(definition,capacity,RenderBudgetPolicy.DefaultInputBytes);
    public static CompiledRenderGraph Compile(RenderGraphDefinition definition,RenderGraphCapacity capacity,long inputBudgetBytes)
        => Compile(definition, capacity, inputBudgetBytes, allowForwardReads:false);

    // Declaration order is irrelevant when the caller exports the sorted prepass declarations.
    internal static CompiledRenderGraph Compile(RenderGraphDefinition definition,RenderGraphCapacity capacity,long inputBudgetBytes,bool allowForwardReads)
    {
        if(!Enum.IsDefined(capacity)||definition.Resources is null||definition.Passes is null||definition.Resources.Length<1||definition.Passes.Length<1||definition.Resources.Length>ResourceLimit(capacity)||definition.Passes.Length>PassLimit(capacity))throw new RenderContractException("GRAPH_BOUNDS");
        if(capacity==RenderGraphCapacity.DeviceBudget)
        {
            long bytes=0;
            checked
            {
                foreach(var r in definition.Resources)bytes+=128+RenderDeclarationBudget.TextBytes(r.Id)+RenderDeclarationBudget.TextBytes(r.Kind)+RenderDeclarationBudget.TextBytes(r.Format)+RenderDeclarationBudget.TextBytes(r.InitialAccess)+RenderDeclarationBudget.TextBytes(r.ReleaseAfterPass);
                foreach(var p in definition.Passes)
                {
                    bytes+=192+RenderDeclarationBudget.TextBytes(p.Id)+RenderDeclarationBudget.TextBytes(p.Label)+RenderDeclarationBudget.TextBytes(p.SourceSymbol)+RenderDeclarationBudget.TextBytes(p.ShaderSha256);
                    foreach(var a in p.Accesses)bytes+=64+RenderDeclarationBudget.TextBytes(a.ResourceId)+RenderDeclarationBudget.TextBytes(a.Access);
                    foreach(var a in p.After)bytes+=32+RenderDeclarationBudget.TextBytes(a);
                }
            }
            RenderDeclarationBudget.Check(bytes,inputBudgetBytes);
        }
        // Compilation owns the declaration arrays. A caller editing authoring arrays
        // after compilation cannot change the validated dependency/access plan.
        definition=new(definition.Resources.ToArray(),definition.Passes.Select(p=>p with{Accesses=p.Accesses.ToArray(),After=p.After.ToArray()}).ToArray());
        var resources=new Dictionary<string,GraphResource>(StringComparer.Ordinal);foreach(var resource in definition.Resources)
        {
            if(string.IsNullOrEmpty(resource.Id)||!resources.TryAdd(resource.Id,resource))throw new RenderContractException("GRAPH_RESOURCE_ID");
            if(resource.Kind switch{"color"=>resource.Format is not("RGBA8_UNORM" or "RGBA8_SRGB" or "RGBA32_SFLOAT" or "RGBA16_SFLOAT" or "RG32_SFLOAT" or "R32_SFLOAT" or "R32_UINT"),"depth"=>resource.Format is not("D32_SFLOAT" or "D16_UNORM"),"buffer"=>resource.Format is not("packed" or "float32" or "uint32"),_=>true})throw new RenderContractException("GRAPH_RESOURCE_FORMAT");
            if(resource.Imported?(resource.InitialAccess=="undefined"||!ValidAccess(resource,resource.InitialAccess)):resource.InitialAccess!="undefined")throw new RenderContractException("GRAPH_IMPORT_INITIAL_ACCESS");
        }
        var passes=new Dictionary<string,GraphPass>(StringComparer.Ordinal);foreach(var pass in definition.Passes)if(string.IsNullOrEmpty(pass.Id)||!passes.TryAdd(pass.Id,pass))throw new RenderContractException("GRAPH_PASS_ID");
        var writers=new Dictionary<string,string>(StringComparer.Ordinal);var dependencies=new Dictionary<string,HashSet<string>>(StringComparer.Ordinal);
        foreach(var pass in definition.Passes)
        {
            var after=new HashSet<string>(pass.After,StringComparer.Ordinal);if(after.Any(id=>!passes.ContainsKey(id)))throw new RenderContractException("GRAPH_UNDEFINED_PASS");dependencies.Add(pass.Id,after);
            var seen=new HashSet<string>(StringComparer.Ordinal);
            foreach(var access in pass.Accesses)
            {
                if(!resources.TryGetValue(access.ResourceId,out var resource))throw new RenderContractException("GRAPH_UNDEFINED_RESOURCE");
                if(!seen.Add(access.ResourceId))throw new RenderContractException("GRAPH_FEEDBACK_UNSUPPORTED");
                if(!ValidAccess(resource,access.Access))throw new RenderContractException("GRAPH_ACCESS_MISMATCH");
                if(Writes.Contains(access.Access)&&!writers.TryAdd(access.ResourceId,pass.Id))throw new RenderContractException("GRAPH_DUPLICATE_WRITER");
            }
        }
        foreach(var pass in definition.Passes)foreach(var access in pass.Accesses)if(Reads.Contains(access.Access)&&writers.TryGetValue(access.ResourceId,out string? writer)&&writer!=pass.Id)dependencies[pass.Id].Add(writer);
        var ordered=new List<GraphPass>();var done=new HashSet<string>(StringComparer.Ordinal);
        while(ordered.Count<passes.Count)
        {
            var next=definition.Passes.FirstOrDefault(pass=>!done.Contains(pass.Id)&&dependencies[pass.Id].All(done.Contains));if(next is null)throw new RenderContractException("GRAPH_CYCLE");ordered.Add(next);done.Add(next.Id);
        }
        var declared=definition.Passes.Select((pass,index)=>(pass.Id,index)).ToDictionary(pair=>pair.Id,pair=>pair.index,StringComparer.Ordinal);
        foreach(var pass in definition.Passes)foreach(var access in pass.Accesses)if(Reads.Contains(access.Access)&&!resources[access.ResourceId].Imported&&(!writers.TryGetValue(access.ResourceId,out string? writer)||!allowForwardReads&&declared[writer]>declared[pass.Id]))throw new RenderContractException("GRAPH_READ_BEFORE_WRITE");
        var barriers=new List<GraphBarrier>();var lifetimes=new List<GraphLifetime>();var last=new Dictionary<string,string>(StringComparer.Ordinal);
        var lastVertexFieldWrite=new Dictionary<string,string>(StringComparer.Ordinal);
        var vertexFields=definition.Passes.SelectMany(p=>p.Accesses).Where(a=>a.Access is "vertex-shader-read" or "vertex-fragment-read")
            .Select(a=>a.ResourceId).ToHashSet(StringComparer.Ordinal);
        var actual=ordered.Select((pass,index)=>(pass.Id,index)).ToDictionary(pair=>pair.Id,pair=>pair.index,StringComparer.Ordinal);
        for(int index=0;index<ordered.Count;index++)foreach(var access in ordered[index].Accesses)
        {
            GraphResource resource=resources[access.ResourceId];if(resource.ReleaseAfterPass is not null&&(!actual.TryGetValue(resource.ReleaseAfterPass,out int released)||index>released))throw new RenderContractException("GRAPH_USE_AFTER_RELEASE");
            string before=last.GetValueOrDefault(access.ResourceId,resource.InitialAccess);
            if(before!=access.Access)
            {
                // A prior read can have a narrower scope than the next shader stage.
                // Publish the actual writer's values to each new scope for vertex fields.
                var source=vertexFields.Contains(resource.Id)&&Reads.Contains(access.Access)
                    ?lastVertexFieldWrite.GetValueOrDefault(resource.Id,resource.InitialAccess):before;
                var prior=Map(source,resource.Kind);var next=Map(access.Access,resource.Kind);
                barriers.Add(new(ordered[index].Id,resource.Id,source,access.Access,prior.Layout,next.Layout,prior.Stage,next.Stage,prior.Mask,next.Mask));
            }
            if(vertexFields.Contains(resource.Id)&&Writes.Contains(access.Access))lastVertexFieldWrite[resource.Id]=access.Access;
            last[access.ResourceId]=access.Access;
        }
        foreach(var resource in definition.Resources)
        {
            int first=ordered.FindIndex(pass=>pass.Accesses.Any(access=>access.ResourceId==resource.Id)),final=ordered.FindLastIndex(pass=>pass.Accesses.Any(access=>access.ResourceId==resource.Id));lifetimes.Add(new(resource.Id,first,final,writers.GetValueOrDefault(resource.Id)));
        }
        return new(definition.Resources,ordered.ToArray(),barriers.ToArray(),lifetimes.ToArray(),"Single graphics queue / synchronous frame; public explicit resource access/lifetime plan, no aliasing or async compute.");
    }
    private static (string Layout,string Stage,string Mask) Map(string access,string kind)=>access switch
    {
        "color-read-write"=>("color-attachment","color-output","color-read-write"),"depth-write"=>("depth-attachment","early-late-fragment-tests","depth-write"),"color-write"=>("color-attachment","color-output","color-write"),
        "sampled-read"=>(kind=="depth"?"depth-read-only":"shader-read-only","fragment","shader-read"),"transfer-read"=>(kind=="buffer"?"buffer":"transfer-source","transfer","transfer-read"),
        "compute-read"=>("buffer","compute","shader-read"),"compute-write"=>("buffer","compute","shader-write"),
        "compute-image-write"=>("general","compute","shader-write"),
        "fragment-read"=>("buffer","fragment","shader-read"),
        "vertex-shader-read"=>("buffer","vertex-shader","shader-read"),
        "vertex-fragment-read"=>("buffer","vertex-fragment-shader","shader-read"),
        "vertex-input-read"=>("buffer","vertex-input","vertex-attribute-read"),
        "compute-sampled-read"=>(kind=="depth"?"depth-read-only":"shader-read-only","compute","shader-read"),
        "host-write"=>("buffer","host","host-write"),
        "transfer-write"=>(kind=="buffer"?"buffer":"transfer-destination","transfer","transfer-write"),"host-read"=>("buffer","host","host-read"),_=>(kind=="buffer"?"buffer":"undefined","top","none")
    };
    private static bool ValidAccess(GraphResource resource,string access)=>access switch
    {"depth-write"=>resource.Kind=="depth","color-write" or "color-read-write" or "compute-image-write"=>resource.Kind=="color","host-read" or "host-write" or "compute-read" or "compute-write" or "vertex-input-read" or "fragment-read" or "vertex-shader-read" or "vertex-fragment-read"=>resource.Kind=="buffer","compute-sampled-read"=>resource.Kind is "color" or "depth","sampled-read"=>resource.Kind is "color" or "depth","transfer-read" or "transfer-write"=>true,_=>false};
    public static CompiledRenderGraph Forward(string shadowShader,string forwardShader)=>Compile(new(
        [new("shadow","depth","D32_SFLOAT",false,null),new("color","color","RGBA8_UNORM",false,null),new("depth","depth","D32_SFLOAT",false,null),new("objectId","color","R32_UINT",false,null),new("readback","buffer","packed",false,null)],
        [new("shadow-pass","Directional shadow depth",[new("shadow","depth-write")],[],"ForwardRenderer.RecordShadow",shadowShader),
         new("forward-pass","GGX forward / instances / UI",[new("shadow","sampled-read"),new("color","color-write"),new("depth","depth-write"),new("objectId","color-write")],["shadow-pass"],"ForwardRenderer.RecordForward",forwardShader),
         new("readback-pass","Color / Depth / ObjectId / Shadow copy",[new("color","transfer-read"),new("depth","transfer-read"),new("objectId","transfer-read"),new("shadow","transfer-read"),new("readback","transfer-write")],["forward-pass"],"ForwardRenderer.RecordReadback",""),
         new("host-pass","Fence / host readback",[new("readback","host-read")],["readback-pass"],"ForwardRenderer.Capture","")]));
    /// <summary>Identical Forward attachments and shadow sampling, with only the color image exported to the host.</summary>
    public static CompiledRenderGraph ForwardPreview(string shadowShader,string forwardShader)=>Compile(new(
        [new("shadow","depth","D32_SFLOAT",false,null),new("color","color","RGBA8_UNORM",false,null),new("depth","depth","D32_SFLOAT",false,null),new("objectId","color","R32_UINT",false,null),new("readback","buffer","packed",false,null)],
        [new("shadow-pass","Directional shadow depth",[new("shadow","depth-write")],[],"ForwardRenderer.RecordShadow",shadowShader),
         new("forward-pass","GGX forward / instances / UI",[new("shadow","sampled-read"),new("color","color-write"),new("depth","depth-write"),new("objectId","color-write")],["shadow-pass"],"ForwardRenderer.RecordForward",forwardShader),
         new("readback-pass","Color preview copy",[new("color","transfer-read"),new("readback","transfer-write")],["forward-pass"],"ForwardRenderer.RecordReadback",""),
         new("host-pass","Fence / color host readback",[new("readback","host-read")],["readback-pass"],"ForwardRenderer.CaptureDevelopmentPreview","")]));
}
