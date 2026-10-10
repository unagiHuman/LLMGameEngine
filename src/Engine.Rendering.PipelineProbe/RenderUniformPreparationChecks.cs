using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private sealed record UniformPreparationFixture(RenderShaderDefinition Definition,
        RenderShaderParameter<ShaderFloat> Clock,RenderShaderParameter<ShaderFloat2> Pair,
        RenderShaderParameter<ShaderFloat3> Triple,RenderShaderParameter<ShaderFloat4> Quad,
        Dictionary<string,ColorSampleBinding> Samples,string[] Clocks);
    private sealed class UniformPreparationTarget { }
    private static readonly Func<ColorSampleBinding,ColorSampleBinding,bool> UniformPreparationNoShadow=static(_,_)=>false;

    private static int RenderUniformPreparationApiRun()
    {
        var report=new PipelineReport{GpuStatus="not-requested",Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT"};
        try{RenderUniformPreparationChecks();report.Status="passed";}
        catch(Exception error){report.Status="failed";report.Failure=error.ToString();}
        report.Checks=Checks.ToArray();Console.WriteLine(JsonSerializer.Serialize(report,PipelineJson.Default.PipelineReport));
        return report.Status=="passed"?0:1;
    }

    private static void RenderUniformPreparationChecks()
    {
        string? policy=Environment.GetEnvironmentVariable("ENGINE_RENDER_LEGACY_SHADER_VALUE_UPDATES");
        try
        {
            Environment.SetEnvironmentVariable("ENGINE_RENDER_LEGACY_SHADER_VALUE_UPDATES","0");
            var fixture=UniformPreparationData(8,extraUniforms:0);
            UniformPreparationPackingChecks(fixture);
            UniformPreparationBindingChecks(fixture);
            UniformPreparationPublicChecks(fixture);
            UniformPreparationAllocationChecks();
        }
        finally{Environment.SetEnvironmentVariable("ENGINE_RENDER_LEGACY_SHADER_VALUE_UPDATES",policy);}
    }

    private static UniformPreparationFixture UniformPreparationData(int additions,int extraUniforms)
    {
        var pipeline=new ColorPipelineBuilder();var buffer=pipeline.StorageBuffer("preparationInput",RenderBufferExtent.Render);
        var builder=new RenderShaderBuilder(RenderShaderKind.Compute);
        var clock=builder.HistoryClockUniform("simulationTime",.125f);
        var pair=builder.Uniform("pairValue",new Vector2(1,2));
        var triple=builder.Uniform("tripleValue",new Vector3(3,4,5));
        var quad=builder.Uniform("quadValue",new Vector4(6,7,8,9));
        for(int i=0;i<extraUniforms;i++)builder.Uniform("extraValue"+i,i+.5f);
        var g=builder.Graph;var sum=clock.Expression;var increment=g.Constant(.0009765625f);
        for(int i=0;i<additions;i++)sum=g.Add(sum,increment);
        var sampled=g.Sample(builder.Buffer("acceptedSource",buffer,TextureFilter.Nearest),g.Constant(Vector2.Zero),g.Constant(0f));
        var output=g.Add(g.Compose(g.Broadcast(sum),g.Constant(1f)),sampled);
        var definition=builder.Build("uniformPreparationFixture",output);
        return new(definition,clock,pair,triple,quad,definition.Samples.ToDictionary(p=>p.Key,p=>p.Value,StringComparer.Ordinal),
            definition.HistoryClockUniforms.ToArray());
    }

    private static RenderShaderDefinition UniformPreparationValues(UniformPreparationFixture fixture,float clock)
        =>fixture.Definition.WithParameter(fixture.Clock,clock).WithParameter(fixture.Pair,new Vector2(clock+1,-clock))
            .WithParameter(fixture.Triple,new Vector3(clock+2,clock+3,-clock))
            .WithParameter(fixture.Quad,new Vector4(clock+4,clock+5,clock+6,-clock));

    private static void UniformPreparationValidate(UniformPreparationFixture fixture,RenderShaderDefinition definition,bool legacy)
    {
        if(legacy)_=RenderUniformPreparationState.ExportLegacyBinding(fixture.Definition.Program,true,fixture.Samples,
            fixture.Clocks,definition,UniformPreparationNoShadow);
        else RenderUniformPreparationState.ValidateBinding(fixture.Definition.Program,true,fixture.Samples,
            fixture.Clocks,definition,UniformPreparationNoShadow);
    }

    private static void UniformPreparationReject(string name,string code,Action action)
    {
        try{action();}
        catch(RenderContractException error)when(error.Code==code){Check(name,true,code);return;}
        throw new RenderContractException("VERIFY_"+name);
    }

    private static bool UniformPreparationBits(ReadOnlySpan<float> a,ReadOnlySpan<float> b)
        =>MemoryMarshal.Cast<float,int>(a).SequenceEqual(MemoryMarshal.Cast<float,int>(b));

    private static void UniformPreparationPackingChecks(UniformPreparationFixture fixture)
    {
        var source=fixture.Definition;var initial=source.Uniforms;
        var state=new RenderUniformPreparationState(source.Program,initial);
        float minusZero=BitConverter.Int32BitsToSingle(unchecked((int)0x80000000));
        var changed=UniformPreparationValues(fixture,minusZero);
        UniformPreparationValidate(fixture,changed,false);
        var reference=ColorPipelineBuilder.ValidateUniforms(source.Program,changed.Uniforms);
        var prepared=state.PrepareDefinition(changed);
        Check("uniform-packed-components-and-order",UniformPreparationBits(prepared,reference.Values),
            "Float1/2/3/4 and signed zero pack in exactly the existing declared Uniform order.");
        Check("uniform-prepare-does-not-accept",state.AcceptedValues[fixture.Clock.Name][0]==.125f
            &&UniformPreparationBits(state.PackedValues,ColorPipelineBuilder.ValidateUniforms(source.Program,initial).Values),
            "Candidate scratch changes neither accepted flat values nor the accepted per-name values.");

        var first=new RenderGpuUploadStaging<UniformPreparationTarget>(false);
        var second=new RenderGpuUploadStaging<UniformPreparationTarget>(false);var target=new UniformPreparationTarget();
        first.BeginFrame();
        UniformPreparationReject("uniform-write-failure-retains-accepted","GPU_BUFFER_BOUNDS",()=>
            first.Append(target,0,0,MemoryMarshal.AsBytes(state.PrepareDefinition(changed).AsSpan())));
        Check("uniform-failed-write-old-values",state.AcceptedValues[fixture.Clock.Name][0]==.125f,
            "A failed immediate snapshot leaves the last accepted values intact; scratch is not committed.");
        first.Append(target,0,(ulong)prepared.Length*4,MemoryMarshal.AsBytes(prepared.AsSpan()));state.CommitDefinition();
        first.Recorded();first.MarkSubmitted();
        Check("uniform-snapshot-success-accepts",UniformPreparationBits(state.PackedValues,reference.Values)
            &&BitConverter.SingleToInt32Bits(state.AcceptedValues[fixture.Clock.Name][0])==unchecked((int)0x80000000),
            "Successful snapshot accepts both views without normalizing signed zero.");

        var later=UniformPreparationValues(fixture,2.25f);second.BeginFrame();
        var candidate=state.PrepareDefinition(later);second.Append(target,0,(ulong)candidate.Length*4,MemoryMarshal.AsBytes(candidate.AsSpan()));
        state.CommitDefinition();second.AbortBeforeSubmit();
        second.BeginFrame();second.Append(target,0,(ulong)state.PackedValues.Length*4,MemoryMarshal.AsBytes(state.PackedValues.AsSpan()));
        second.Recorded();second.MarkSubmitted();
        var laterReference=ColorPipelineBuilder.ValidateUniforms(source.Program,later.Uniforms).Values;
        Check("uniform-unsubmitted-recording-replay",UniformPreparationBits(MemoryMarshal.Cast<byte,float>(second.Read(0)),laterReference)
            &&state.AcceptedValues[fixture.Clock.Name][0]==2.25f,
            "Individually accepted values survive a later unsubmitted Frame abort and are resent by the next recording.");
        Check("uniform-two-pending-snapshot-isolation",first.Inspect().Pending&&second.Inspect().Pending
            &&UniformPreparationBits(MemoryMarshal.Cast<byte,float>(first.Read(0)),reference.Values)
            &&UniformPreparationBits(MemoryMarshal.Cast<byte,float>(second.Read(0)),laterReference)
            &&source.Uniforms[fixture.Clock.Name][0]==.125f&&changed.Uniforms[fixture.Clock.Name][0]==0f,
            "Two CPU slot snapshots and immutable definitions retain their own values while owner scratch/accepted storage advances. This is not a native Fence proof.");
        first.CompleteFence();second.CompleteFence();first.Clear();second.Clear();

        var exported=changed.Uniforms;exported[fixture.Clock.Name][0]=999;((IDictionary<string,float[]>)exported).Clear();
        var samples=changed.Samples;((IDictionary<string,ColorSampleBinding>)samples).Clear();
        var nodes=changed.Program.Nodes;nodes.First(n=>n.Values.Length>0).Values[0]=999;
        state.PrepareDefinition(changed);state.CommitDefinition();
        Check("uniform-private-definition-export-isolation",UniformPreparationBits(state.PackedValues,reference.Values)
            &&changed.Samples.Count==1&&source.Uniforms[fixture.Clock.Name][0]==.125f,
            "Public value, Resource and node exports cannot mutate internal packing or an old definition.");
        Check("uniform-clock-and-ir-retained",ReferenceEquals(changed.Program,source.Program)
            &&changed.Program.CanonicalJson==source.Program.CanonicalJson&&changed.Program.IrSha256==source.Program.IrSha256
            &&changed.HistoryClockUniforms.SequenceEqual(fixture.Clocks)
            &&state.AcceptedValues.ContainsKey(fixture.Clock.Name),
            "Animation clocks retain their declaration and remain in the packed dependency values; IR/save/Cook identity is unchanged.");

        var emptyBuilder=new RenderShaderBuilder(RenderShaderKind.Compute);
        var empty=emptyBuilder.Build("emptyPreparationFixture",emptyBuilder.Graph.Constant(Vector4.Zero));
        var emptyState=new RenderUniformPreparationState(empty.Program,empty.Uniforms);
        emptyState.PrepareDefinition(empty);emptyState.CommitDefinition();
        Check("uniform-empty-layout",emptyState.PackedValues.Length==0&&emptyState.AcceptedValues.Count==0&&emptyState.StorageBytes==0,
            "An accepted Shader with no Uniforms needs no packed payload or synthetic Uniform write.");
    }

    private static void UniformPreparationBindingChecks(UniformPreparationFixture fixture)
    {
        var source=fixture.Definition;
        RenderShaderDefinition Replacement(Dictionary<string,ColorSampleBinding>? samples=null,IEnumerable<string>? clocks=null)
            =>new(fixture.Clock.Owner,source.Kind,source.Program,source.Uniforms,samples??fixture.Samples,
                historyClocks:clocks??fixture.Clocks);
        var foreignPipeline=new ColorPipelineBuilder();var foreign=foreignPipeline.StorageBuffer("preparationInput",RenderBufferExtent.Render);
        var changedProducer=Replacement(new(StringComparer.Ordinal){{"acceptedSource",ColorSampleBinding.Buffer(foreign,TextureFilter.Nearest)}});
        var changedSampler=Replacement(new(StringComparer.Ordinal){{"acceptedSource",ColorSampleBinding.Buffer(fixture.Samples["acceptedSource"].BufferProducer!,TextureFilter.Linear)}});
        var noClock=Replacement(clocks:Array.Empty<string>());
        var otherIr=UniformPreparationData(9,0).Definition;
        var materialBuilder=new RenderShaderBuilder(RenderShaderKind.Material);
        var material=materialBuilder.BuildSurface("wrongPreparationKind",materialBuilder.MaterialSurface());
        foreach(bool legacy in new[]{false,true})
        {
            string prefix="uniform-"+(legacy?"legacy":"packed");
            UniformPreparationValidate(fixture,UniformPreparationValues(fixture,4f),legacy);
            Check(prefix+"-accepted-binding",true,"The production bridge accepts the same immutable Shader/Clock/Resource declaration.");
            UniformPreparationReject(prefix+"-foreign-producer","AUTHORING_PARAMETER_RESOURCES_CHANGED",()=>UniformPreparationValidate(fixture,changedProducer,legacy));
            UniformPreparationReject(prefix+"-changed-sampler","AUTHORING_PARAMETER_RESOURCES_CHANGED",()=>UniformPreparationValidate(fixture,changedSampler,legacy));
            UniformPreparationReject(prefix+"-changed-clock","AUTHORING_PARAMETER_HISTORY_CLOCKS_CHANGED",()=>UniformPreparationValidate(fixture,noClock,legacy));
            UniformPreparationReject(prefix+"-changed-ir","AUTHORING_PARAMETER_PROGRAM",()=>UniformPreparationValidate(fixture,otherIr,legacy));
            UniformPreparationReject(prefix+"-material-kind","AUTHORING_SHADER_KIND",()=>UniformPreparationValidate(fixture,material,legacy));
            UniformPreparationReject(prefix+"-pass-kind","AUTHORING_PARAMETER_PROGRAM",()=>
            {
                if(legacy)_=RenderUniformPreparationState.ExportLegacyBinding(source.Program,false,fixture.Samples,fixture.Clocks,source,UniformPreparationNoShadow);
                else RenderUniformPreparationState.ValidateBinding(source.Program,false,fixture.Samples,fixture.Clocks,source,UniformPreparationNoShadow);
            });
        }
        Check("uniform-foreign-handle-identical-resource-id",foreign.ResourceId==fixture.Samples["acceptedSource"].BufferProducer!.ResourceId,
            "The foreign producer rejection is based on owner/producer identity even when the textual Resource ID matches.");
    }

    private static void UniformPreparationPublicChecks(UniformPreparationFixture fixture)
    {
        var values=fixture.Definition.Uniforms.ToDictionary(p=>p.Key,p=>p.Value,StringComparer.Ordinal);
        var validated=ColorPipelineBuilder.ValidateUniforms(fixture.Definition.Program,values);
        values[fixture.Clock.Name][0]=77;
        Check("uniform-public-full-validation-owns-values",validated.Owned[fixture.Clock.Name][0]==.125f
            &&validated.Values[0]==.125f,"The complete mutable dictionary validator copies caller arrays and its packed result.");
        var missing=fixture.Definition.Uniforms.ToDictionary(p=>p.Key,p=>p.Value,StringComparer.Ordinal);missing.Remove(fixture.Clock.Name);
        UniformPreparationReject("uniform-public-missing","COLOR_PLAN_UNIFORMS",()=>ColorPipelineBuilder.ValidateUniforms(fixture.Definition.Program,missing));
        var width=fixture.Definition.Uniforms.ToDictionary(p=>p.Key,p=>p.Value,StringComparer.Ordinal);width[fixture.Pair.Name]=[1f];
        UniformPreparationReject("uniform-public-width","COLOR_PLAN_UNIFORM_VALUE",()=>ColorPipelineBuilder.ValidateUniforms(fixture.Definition.Program,width));
        var nonfinite=fixture.Definition.Uniforms.ToDictionary(p=>p.Key,p=>p.Value,StringComparer.Ordinal);nonfinite[fixture.Clock.Name]=[float.NaN];
        UniformPreparationReject("uniform-public-nonfinite","COLOR_PLAN_UNIFORM_VALUE",()=>ColorPipelineBuilder.ValidateUniforms(fixture.Definition.Program,nonfinite));
        var nullValue=fixture.Definition.Uniforms.ToDictionary(p=>p.Key,p=>p.Value,StringComparer.Ordinal);nullValue[fixture.Clock.Name]=null!;
        UniformPreparationReject("uniform-public-null-array","COLOR_PLAN_UNIFORM_VALUE",()=>ColorPipelineBuilder.ValidateUniforms(fixture.Definition.Program,nullValue));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long UniformPreparationMeasure(UniformPreparationFixture fixture,RenderUniformPreparationState state,
        RenderShaderDefinition[] definitions,bool legacy,int count)
    {
        long before=GC.GetAllocatedBytesForCurrentThread();
        for(int i=0;i<count;i++)
        {
            var definition=definitions[i%definitions.Length];
            if(legacy)
            {
                var exported=RenderUniformPreparationState.ExportLegacyBinding(fixture.Definition.Program,true,fixture.Samples,
                    fixture.Clocks,definition,UniformPreparationNoShadow);
                var packed=ColorPipelineBuilder.ValidateUniforms(fixture.Definition.Program,exported);
                state.CommitPublic(packed.Values,packed.Owned);
                var replay=ColorPipelineBuilder.ValidateUniforms(fixture.Definition.Program,state.AcceptedValues);
                state.CommitPublic(replay.Values,replay.Owned);
            }
            else
            {
                RenderUniformPreparationState.ValidateBinding(fixture.Definition.Program,true,fixture.Samples,fixture.Clocks,definition,UniformPreparationNoShadow);
                _=state.PrepareDefinition(definition);state.CommitDefinition();
                GC.KeepAlive(state.PackedValues); // Accepted replay uses these bytes directly, without another packing pass.
            }
        }
        long result=GC.GetAllocatedBytesForCurrentThread()-before;GC.KeepAlive(state);return result;
    }

    private static void UniformPreparationAllocationChecks()
    {
        var fixture=UniformPreparationData(1024,extraUniforms:32);
        var definitions=Enumerable.Range(0,64).Select(i=>UniformPreparationValues(fixture,i+.25f)).ToArray();
        var legacy=new RenderUniformPreparationState(fixture.Definition.Program,fixture.Definition.Uniforms);
        var packed=new RenderUniformPreparationState(fixture.Definition.Program,fixture.Definition.Uniforms);
        _=UniformPreparationMeasure(fixture,legacy,definitions,true,16);_=UniformPreparationMeasure(fixture,packed,definitions,false,16);
        const int iterations=512;
        long oldBytes=UniformPreparationMeasure(fixture,legacy,definitions,true,iterations);
        long newBytes=UniformPreparationMeasure(fixture,packed,definitions,false,iterations);
        Check("uniform-warm-packing-identical",UniformPreparationBits(legacy.PackedValues,packed.PackedValues)
            &&ShaderValueBitsEqual(legacy.AcceptedValues,packed.AcceptedValues),
            "The production legacy export/full-validation/replay and private packing/replay finish with the same value bits on a large immutable graph.");
        Check("uniform-warm-packing-allocation-reduced",oldBytes>0&&newBytes>=0&&newBytes<oldBytes/10,
            JsonSerializer.Serialize(new UniformPreparationAllocationObservation(
                "Warmed current-thread production binding/packing plus one accepted replay per update; immutable definitions prebuilt. No GPU, upload copy, Frame, JSON, compiler or whole-process/FPS measurement in the loop.",
                fixture.Definition.Program.Nodes.Length,fixture.Definition.Uniforms.Count,iterations,oldBytes,newBytes,packed.StorageBytes),
                UniformPreparationJson.Default.UniformPreparationAllocationObservation));
    }
}

internal sealed record UniformPreparationAllocationObservation(string Scope,int Nodes,int Uniforms,int Updates,
    long LegacyBytes,long ValidatedPackedBytes,long StoredPayloadBytes);
[System.Text.Json.Serialization.JsonSourceGenerationOptions(PropertyNamingPolicy=System.Text.Json.Serialization.JsonKnownNamingPolicy.CamelCase)]
[System.Text.Json.Serialization.JsonSerializable(typeof(UniformPreparationAllocationObservation))]
internal sealed partial class UniformPreparationJson:System.Text.Json.Serialization.JsonSerializerContext;
