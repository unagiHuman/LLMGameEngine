using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Engine.Rendering;

namespace Engine.Rendering.WebGpu.Cook;

/// <summary>Explicit target approximation. Logical storage and completed History stay at their authored extent.
/// Each represented fine-grid centre owns a nearest-replicated block; this is not conservative flux integration.</summary>
public sealed record WebGpuFixedFieldLodProof(int SchemaVersion, string Recipe, string ProofSha256,
    string Family, int Stride, int LogicalWidth, int LogicalHeight, int AtlasColumns, int Channels, bool Paired);

internal sealed record WebGpuFixedFieldLodResult(string Source, WebGpuFixedFieldLodProof? Proof);

/// <summary>Lower only the executor of declared engine field families. No game or Pass name selects the policy.
/// The typed function, callback ownership, input sampling, guard flags and source map remain unchanged.</summary>
internal static class WebGpuFixedFieldLod
{
    public const string Recipe = "fflod1";
    public const int ProofSchemaVersion = 1;
    private const string Reserved = "_engineFixedFieldLod";
    private const string Invalid = "asfloat(2143289344)";

    public static WebGpuFixedFieldLodResult Lower(RenderAuthoringPass pass, ShaderBuildResult generated,
        string source, int stride, RenderAuthoringBufferInspection? output,
        RenderAuthoringBufferInspection? secondOutput = null)
    {
        ArgumentNullException.ThrowIfNull(pass); ArgumentNullException.ThrowIfNull(generated);
        ArgumentNullException.ThrowIfNull(source);
        if (stride is not (1 or 2 or 4)) throw Fail("POLICY", "Fixed-field evaluation stride must be 1, 2 or 4.");
        // Default policy retains the byte-identical legacy executor, even for unrelated shaders.
        if (stride == 1) return new(source, null);
        var program = pass.Program;
        if (program is null || !generated.Success || generated.Manifest?.IrSha256 != program.IrSha256)
            throw Fail("ABI", "The exact validated generated program is required.");
        string? family = Family(pass);
        if (family is null || output is null) return new(source, null);
        int columns = family == "coast-material" ? 2 : 1;
        int width = output.Extent.Width, height = output.Extent.Height;
        bool paired = program.ComputePairOutputs is not null;
        if (output.ResourceId != pass.Output || output.Extent.RelativeLevel != 0
            || width is < 8 or > 512 || height is < 8 or > 256 || width % stride != 0 || height % stride != 0
            || width % columns != 0 || width / columns % stride != 0
            || family != "grid-splat-density" && width != columns * height
            || family == "grid-splat-density" && (width > 256 || output.Format is not (RenderAuthoringBufferFormat.R32Float or RenderAuthoringBufferFormat.Rgba32Float))
            || family != "grid-splat-density" && output.Format != RenderAuthoringBufferFormat.Rgba32Float
            || !DimensionsMatch(program, family, width, height)
            || paired && (pass.ComputePairOutputs is null || secondOutput is null
                || secondOutput.ResourceId != pass.ComputePairOutputs.SecondResource
                || secondOutput.Extent != output.Extent || secondOutput.Format != RenderAuthoringBufferFormat.Rgba32Float))
            throw Fail("LAYOUT", "A qualified fixed field requires compatible logical dimensions, full atlas seams and output channels.");
        if (source.Contains(Reserved, StringComparison.Ordinal))
            throw Fail("ABI", "The fixed-field executor namespace is reserved.");
        const string main = "void authoredMain(uint3 tid:SV_DispatchThreadID)";
        const string bounds = "if(tid.x>=p.outWidth||tid.y>=p.outHeight)return;";
        const string uv = "float2 uv=(float2(tid.xy)+.5)/float2(p.outWidth,p.outHeight);";
        const string index = "uint index=(tid.y*p.outWidth+tid.x)*4;";
        const string packedIndex = "uint channels=p.pad0==0?4:p.pad0; uint index=(tid.y*p.outWidth+tid.x)*channels;";
        const string write = "outputValues[index]=_engineComputeBits.x;outputValues[index+1]=_engineComputeBits.y;outputValues[index+2]=_engineComputeBits.z;outputValues[index+3]=_engineComputeBits.w;";
        const string packedWrite = "outputValues[index]=_engineComputeBits.x;if(channels>1)outputValues[index+1]=_engineComputeBits.y;if(channels>2)outputValues[index+2]=_engineComputeBits.z;if(channels>3)outputValues[index+3]=_engineComputeBits.w;";
        const string pairWrite = "secondOutputValues[index]=_engineComputeSecondBits.x;secondOutputValues[index+1]=_engineComputeSecondBits.y;secondOutputValues[index+2]=_engineComputeSecondBits.z;secondOutputValues[index+3]=_engineComputeSecondBits.w;";
        int start = source.IndexOf(main, StringComparison.Ordinal);
        if (start < 0 || Count(source, main) != 1)
            throw Fail("ABI", "The exact single authoring executor suffix is required.");
        string prefix = source[..start], suffix = source[start..];
        bool packed = Count(suffix, packedIndex) == 1;
        if (!packed && output.Format != RenderAuthoringBufferFormat.Rgba32Float)
            throw Fail("LAYOUT", "Narrow fixed-field storage requires the existing packed-channel executor.");
        if (Count(suffix, bounds) != 1 || Count(suffix, uv) != 1
            || Count(suffix, packed ? packedIndex : index) != 1 || Count(suffix, packed ? packedWrite : write) != 1
            || paired && (packed || Count(suffix, pairWrite) != 1)
            || !suffix.Contains("_engineSampleInvalid", StringComparison.Ordinal)
            || !suffix.Contains("!_engineSampleFinite(_engineComputeResult)", StringComparison.Ordinal)
            || paired && !suffix.Contains("!_engineSampleFinite(_engineComputeSecondResult)", StringComparison.Ordinal))
            throw Fail("ABI", "Fixed-field execution requires the complete scalar/pair result and existing finite guards.");
        string n = N(stride), channels = packed ? "channels" : "4u";
        suffix = suffix.Replace(bounds, "uint2 " + Reserved + "Pixel=tid.xy*" + n + "u;\n"
            + "    if(" + Reserved + "Pixel.x>=p.outWidth||" + Reserved + "Pixel.y>=p.outHeight)return;", StringComparison.Ordinal)
            .Replace(uv, "float2 uv=(float2(" + Reserved + "Pixel)+.5)/float2(p.outWidth,p.outHeight);", StringComparison.Ordinal)
            .Replace(packed ? packedIndex : index, packed ? "uint channels=p.pad0==0?4:p.pad0;" : "", StringComparison.Ordinal);
        string copy = $$"""
        // {{Recipe}}: represent an original fine-grid centre and copy its guarded bits; no repeated-clock filtering.
        for(uint {{Reserved}}Y=0u;{{Reserved}}Y<{{n}}u;{{Reserved}}Y++)
        for(uint {{Reserved}}X=0u;{{Reserved}}X<{{n}}u;{{Reserved}}X++)
        {
            uint2 {{Reserved}}Destination={{Reserved}}Pixel+uint2({{Reserved}}X,{{Reserved}}Y);
            uint index=({{Reserved}}Destination.y*p.outWidth+{{Reserved}}Destination.x)*{{channels}};
            {{(packed ? packedWrite : write)}}
            {{(paired ? pairWrite : "")}}
        }
        """;
        suffix = suffix.Replace(packed ? packedWrite : write, copy, StringComparison.Ordinal);
        if (paired)
        {
            // Remove only the original write; the loop owns the other identical occurrence.
            int original = suffix.LastIndexOf(pairWrite, StringComparison.Ordinal);
            if (original < 0 || Count(suffix, pairWrite) != 2)
                throw Fail("ABI", "A paired fixed-field executor must write both buffers once per represented destination.");
            suffix = suffix.Remove(original, pairWrite.Length);
        }
        string lowered = prefix + suffix;
        int outputChannels = (int)output.Format;
        string proofText = string.Join('\n', Recipe, program.IrSha256, family, N(stride), N(width), N(height), N(columns),
            N(outputChannels), paired ? "pair" : "single", Hash(Encoding.UTF8.GetBytes(lowered)));
        return new(lowered, new(ProofSchemaVersion, Recipe, Hash(Encoding.UTF8.GetBytes(proofText)),
            family, stride, width, height, columns, outputChannels, paired));
    }

    private static string? Family(RenderAuthoringPass pass)
    {
        var p = pass.Program!;
        if (pass.Kind != "compute" || p.Stage != ShaderStage.Compute || p.OutputSemantic != ShaderSemantic.None
            || p.SurfaceOutputs is not null || pass.AuxiliaryInput is not null
            || p.Parameters.Any(parameter => parameter.Kind == "input"
                && (parameter.Name != "uv" || parameter.Type != ShaderValueType.Float2 || parameter.Semantic != ShaderSemantic.None))
            || p.Resources.Any(resource => resource.Kind is "depth2D" or "motion2D" or "normal2D" or "roughness2D")
            || p.Nodes.Any(node => node.Operation.StartsWith("View", StringComparison.Ordinal)
                || node.Operation.StartsWith("PreviousView", StringComparison.Ordinal) || node.Operation == "SampleSurfaceIdentity")) return null;
        var first = p.Nodes[p.ComputePairOutputs?.First.NodeId ?? p.OutputNodeId];
        bool Root(string name) => first.Operation == "Native" && first.Name == name;
        if (p.EntryPoint == "gridSplatDensityMain" && p.ComputePairOutputs is null && Root("gridSplatDensityRecord")
            && Has(p, "gridSplatDensityRecord", "<GridSplatAuthoring>", ShaderValueType.Float4, "float4(density,0.0,0.0,0.0)", F("density"))
            && (HasContribution(p, false) || HasContribution(p, true))) return "grid-splat-density";
        if (p.EntryPoint is not ("waterFoamFieldMain" or "waterCoastFieldMain" or "waterCoastMaterialFieldMain")) return null;
        if (!pass.HistoryClockUniforms.Contains("waterFoamTime", StringComparer.Ordinal)
            || !p.Parameters.Any(parameter => parameter.Name == "waterFoamTime" && parameter.Kind == "uniform"
                && parameter.Type == ShaderValueType.Float && parameter.Semantic == ShaderSemantic.None)
            || !pass.Samples.Values.Any(sample => sample.ResourceId.StartsWith("user-history-read-", StringComparison.Ordinal)
                && sample.Kind == "storageBuffer" && sample.Filter == TextureFilter.Nearest && sample.Address == TextureAddress.Clamp)) return null;
        if (p.ComputePairOutputs is { } pair)
        {
            var second = p.Nodes[pair.Second.NodeId];
            if (pair.First.Name != "coast" || pair.Second.Name != "flow" || second.Operation != "Native" || second.Name != "waterCoastFlowRecord"
                || !Has(p, "waterCoastFlowRecord", "<WaterFoamAuthoring>", ShaderValueType.Float4,
                    "(" + Finite("flow") + "&&all(abs(flow)<=maximumFlow)?float4(flow,0.0,1.0):float4(" + Invalid + "))", P("flow", ShaderValueType.Float2), F("maximumFlow"))) return null;
        }
        if (p.EntryPoint == "waterCoastMaterialFieldMain" && Root("waterCoastMaterialAdvance")
            && Has(p, "waterCoastMaterialAdvance", "<WaterCoastMaterialAuthoring>", ShaderValueType.Float4, MaterialAdvance(),
                V("current"), V("currentMoments"), V("donor"), V("donorMoments"), V("mass"), F("time"), F("dt"), P("atlasUv", ShaderValueType.Float2), P("birth", ShaderValueType.Float2), V("bounds"))
            && Has(p, "waterCoastMaterialLocalUv", "<WaterCoastMaterialAuthoring>", ShaderValueType.Float2,
                "(" + Finite("uv") + "&&all(uv>=0.0)&&all(uv<=1.0)?float2(frac(uv.x*2.0),uv.y):float2(" + Invalid + "))", P("uv", ShaderValueType.Float2))
            && Has(p, "waterCoastMaterialAtlasUv", "<WaterCoastMaterialAuthoring>", ShaderValueType.Float2,
                "(" + Finite("uv") + "?float2(clamp(repeat==1.0?frac(uv.x):uv.x,0.5/n,1.0-0.5/n)*0.5+slot*0.5,"
                + "clamp(repeat==1.0?frac(uv.y):uv.y,0.5/n,1.0-0.5/n)):float2(" + Invalid + "))",
                P("uv", ShaderValueType.Float2), F("n"), F("slot"), F("repeat"))) return "coast-material";
        bool wet = p.EntryPoint == "waterCoastFieldMain";
        if (Root(wet ? "waterCoastAdvance" : "waterFoamAdvance")
            && Has(p, "waterFoamAdvance", "<WaterFoamAuthoring>", ShaderValueType.Float4, FoamAdvance(wet),
                V("current"), V("donor"), P("uv", ShaderValueType.Float2), F("time"), F("dt"), F("source"), F("production"), F("decay"), F("maximum"), F("repeat"))
            && (!wet || Has(p, "waterCoastAdvance", "<WaterFoamAuthoring>", ShaderValueType.Float4, CoastAdvance(),
                V("current"), V("foam"), F("wet"), F("time"), F("dt"), F("maximum"), F("wetting"), F("drying")))) return wet ? "coast" : "foam";
        return null;
    }

    private static bool DimensionsMatch(ShaderProgram program, string family, int width, int height)
    {
        var nodes = program.Nodes;
        bool Constant(int id, params float[] values) => nodes[id].Operation == "Constant" && nodes[id].Values.SequenceEqual(values);
        if (family == "grid-splat-density")
        {
            var calls = nodes.Where(node => node.Operation == "Native" && node.Name is "gridSplatContribution" or "gridSplatQuadraticContribution").ToArray();
            return calls.Length > 0 && calls.All(node => node.Arguments.Length == 7 && Constant(node.Arguments[3], width, height));
        }
        if (family == "coast-material")
        {
            var calls = nodes.Where(node => node.Operation == "Native" && node.Name == "waterCoastMaterialAtlasUv").ToArray();
            return calls.Length >= 4 && calls.All(node => node.Arguments.Length == 4 && Constant(node.Arguments[1], height));
        }
        return true;
    }

    private static bool Has(ShaderProgram p, string name, string origin, ShaderValueType type, string expression, params ShaderNativeParameter[] parameters)
    {
        var functions = p.NativeFunctions.Where(f => f.Name == name).ToArray();
        return functions.Length == 1 && functions[0] is { } f && f.ReturnType == type && f.ReturnSemantic == ShaderSemantic.None
            // Portable canonical IR deliberately omits diagnostic Source. Its complete
            // expression/signature is the contract; a live diagnostic origin, when present,
            // must still be the expected engine helper rather than a same-named author call.
            && (f.Source is null || f.Source.File == origin && f.Source.Symbol == name)
            && f.Expression == expression && f.Parameters.SequenceEqual(parameters)
            && f.Stages.Contains(ShaderStage.Compute) && f.RequiredCapabilities.SequenceEqual(new[] { "float32" });
    }
    private static bool HasContribution(ShaderProgram p, bool quadratic)
    {
        string Weight(string axis)
        {
            string d = "abs((record." + axis + "-uv." + axis + ")*dimensions." + axis + ")";
            string a = "pow(max(0.0,1.0-" + d + "),2.0)", r = "pow(min(1.0," + d + "),2.0)";
            return "(" + a + "/(" + a + "+" + r + "))";
        }
        string guard = "(" + Finite("record") + "&&record.z>=0.0&&record.z<=maximumMass&&(record.w==0.0||record.w==1.0)"
            + "&&all(abs((record.xy-(index+float2(0.5))/dimensions-offset)*dimensions)<=bound+0.0001)?";
        string body = quadratic ? "(record.w==0.0||!all(abs((record.xy-uv)*dimensions)<1.0)?0.0:record.z*" + Weight("x") + "*" + Weight("y") + ")"
            : "record.z*record.w*max(0.0,1.0-abs((record.x-uv.x)*dimensions.x))*max(0.0,1.0-abs((record.y-uv.y)*dimensions.y))";
        return Has(p, quadratic ? "gridSplatQuadraticContribution" : "gridSplatContribution", "<GridSplatAuthoring>", ShaderValueType.Float,
            guard + body + ":" + Invalid + ")", V("record"), P("index", ShaderValueType.Float2), P("uv", ShaderValueType.Float2),
            P("dimensions", ShaderValueType.Float2), P("offset", ShaderValueType.Float2), F("bound"), F("maximumMass"));
    }
    private static string FoamAdvance(bool wet)
    {
        string Valid(string v) => Record(v, wet);
        return "(" + Valid("current") + "&&" + Valid("donor") + "&&" + Finite("uv") + "&&" + Finite("time") + "&&abs(time)<=86400.0&&"
            + Finite("dt") + "&&dt>=0.0&&dt<=maximum&&" + Finite("source") + "&&source>=0.0&&source<=1.0?float4("
            + "(current.w==1.0&&time==current.y?current.x:(current.w==1.0&&(time<current.y||time-current.y>maximum)?0.0:"
            + "1.0-(1.0-((repeat==1.0||all(uv>=0.0)&&all(uv<1.0))&&donor.w==1.0?donor.x:0.0)*exp(-decay*dt))*exp(-source*production*dt))),time,0.0,1.0):float4(" + Invalid + "))";
    }
    private static string CoastAdvance() => "(" + Record("current", true) + "&&" + Record("foam", false) + "&&" + Finite("wet")
        + "&&wet>=0.0&&wet<=1.0?float4(foam.xy,(current.w==1.0&&time==current.y?current.z:(current.w==1.0&&(time<current.y||time-current.y>maximum)?0.0:"
        + "1.0-(1.0-current.z*exp(-drying*dt))*exp(-wet*wetting*dt))),1.0):float4(" + Invalid + "))";
    private static string MaterialAdvance()
    {
        string Moments(string meta, string moment) => Record(meta, true) + "&&" + Finite(moment) + "&&" + moment + ".w==0.0&&" + moment + ".x>=0.0&&"
            + moment + ".x<=" + meta + ".x*(bounds.x+max(bounds.x,1.0)*0.00001)&&all(abs(" + moment + ".yz)<=" + meta + ".x*(bounds.y+max(bounds.y,1.0)*0.00001))";
        string denominator = "(donor.x>bounds.z?donor.x:1.0)";
        string moments = "float4(mass.x*min(donorMoments.x/" + denominator + "+dt,bounds.x),mass.x*clamp(donorMoments.yz/" + denominator + ",-bounds.y,bounds.y)+mass.y*birth,0.0)";
        return "(" + Moments("current", "currentMoments") + "&&" + Moments("donor", "donorMoments") + "&&" + Finite("mass")
            + "&&mass.x>=0.0&&mass.y>=0.0&&mass.z>=0.0&&mass.z<=1.0&&mass.w>=0.0&&mass.w<=1.0&&" + Finite("birth") + "&&all(abs(birth)<=bounds.y)?"
            + "((current.w==1.0&&time==current.y)?(atlasUv.x<0.5?current:currentMoments):((current.w==1.0&&(time<current.y||time-current.y>bounds.w))?"
            + "(atlasUv.x<0.5?float4(0.0,time,0.0,1.0):float4(0.0)):(atlasUv.x<0.5?float4(mass.z>bounds.z?mass.z:0.0,time,mass.w,1.0):(mass.z>bounds.z?" + moments + ":float4(0.0))))):float4(" + Invalid + "))";
    }
    private static string Record(string v, bool wet) => Finite(v) + "&&" + v + ".x>=0.0&&" + v + ".x<=1.0&&abs(" + v + ".y)<=86400.0&&"
        + (wet ? v + ".z>=0.0&&" + v + ".z<=1.0&&" : v + ".z==0.0&&") + "(" + v + ".w==0.0||" + v + ".w==1.0)";
    private static string Finite(string v) => "all((asuint(" + v + ")&2139095040)!=2139095040)";
    private static ShaderNativeParameter P(string name, ShaderValueType type) => new(name, type);
    private static ShaderNativeParameter F(string name) => P(name, ShaderValueType.Float);
    private static ShaderNativeParameter V(string name) => P(name, ShaderValueType.Float4);
    private static int Count(string source, string token) => source.Split(token, StringSplitOptions.None).Length - 1;
    private static string N(int number) => number.ToString(CultureInfo.InvariantCulture);
    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    private static WebGpuShaderCookException Fail(string suffix, string message) => new("WEBGPU_FIXED_FIELD_LOD_" + suffix, message);
}
