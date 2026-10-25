using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Engine.Rendering;

namespace Engine.Rendering.WebGpu.Cook;

/// <summary>Target quality proof for full-size indexed geometry and its optional numerical vertex field.</summary>
public sealed record WebGpuGeometryDistanceLodProof(int SchemaVersion, string Recipe, string ProofSha256,
    int GridWidth, int GridHeight, int Stride, bool Paired, float NearDistance, float TransitionDistance,
    float MaximumDisplacementRadius, int ReferenceNodeId);

internal sealed record WebGpuGeometryDistanceLodResult(string Source, WebGpuGeometryDistanceLodProof? Proof,
    string? ResolveSource = null, string? AnchorSource = null);

/// <summary>Only declared standard geometry is eligible. Fine lanes and compact far anchors are
/// evaluated in separate parallel executors. A light executor reconstructs the remaining vertices
/// in place, without shared-memory barriers, extra storage, or changes to public topology.</summary>
internal static class WebGpuGeometryDistanceLod
{
    internal const string Recipe = "gdlod5";
    internal const string Marker = "engineGeometryDistanceLodRecord";
    private const string Reserved = "_engineGeometryDistanceLod";
    private const string GridExpression = "float2(floor(floor(uv.x*grid.x*2.0)*0.5)/(grid.x-1.0),floor(uv.y*grid.y)/(grid.y-1.0))";
    private const string PackExpression = "frac(floor(invocation.x*width*2.0)*0.5)<0.25?float4(position,normal.x):float4(normal.yz,uv)";

    internal static WebGpuGeometryDistanceLodResult Lower(RenderAuthoringPass pass, ShaderBuildResult generated,
        string source, RenderAuthoringBufferInspection? output, RenderAuthoringBufferInspection? secondOutput = null)
    {
        ArgumentNullException.ThrowIfNull(pass); ArgumentNullException.ThrowIfNull(generated); ArgumentNullException.ThrowIfNull(source);
        var program = pass.Program;
        if (program is null || !program.NativeFunctions.Any(f => f.Name == Marker)) return new(source, null);
        if (!generated.Success || generated.Manifest?.IrSha256 != program.IrSha256 || pass.Kind != "compute"
            || program.Stage != ShaderStage.Compute || program.OutputSemantic != ShaderSemantic.None
            || source.Contains(Reserved, StringComparison.Ordinal)
            || program.Nodes.Any(n => n.Operation.StartsWith("View", StringComparison.Ordinal)
                || n.Operation.StartsWith("PreviousView", StringComparison.Ordinal)))
            throw Fail("ABI", "Declared distance LOD requires its exact numerical generated Compute program and reserved namespace.");
        var nodes = program.Nodes;
        bool paired = program.ComputePairOutputs is not null;
        int firstRoot = paired ? program.ComputePairOutputs!.First.NodeId : program.OutputNodeId;
        var first = nodes[firstRoot];
        if (!Has(program, Marker, "<GeometryDistanceLodDeclaration>", ShaderValueType.Float4, PackExpression,
                new("invocation", ShaderValueType.Float2), new("position", ShaderValueType.Float3),
                new("normal", ShaderValueType.Float3), new("uv", ShaderValueType.Float2), new("width", ShaderValueType.Float),
                new("reference", ShaderValueType.Float3), new("settings", ShaderValueType.Float4))
            || first.Operation != "Native" || first.Name != Marker || first.Arguments.Length != 7
            || first.Type != ShaderValueType.Float4 || first.Semantic != ShaderSemantic.None)
            throw Fail("DECLARATION", "The exact engine distance-quality marker must own the complete geometry root.");
        int referenceId = first.Arguments[5], settingsId = first.Arguments[6];
        var settings = nodes[settingsId];
        if (settings.Operation != "Constant" || settings.Type != ShaderValueType.Float4 || settings.Values.Length != 4
            || settings.Values.Any(v => !float.IsFinite(v)) || settings.Values.Take(3).Any(v => v is <= 0 or > 100000)
            || settings.Values[3] is not (2f or 4f))
            throw Fail("DECLARATION", "Distance quality requires bounded near distance, transition, displacement radius and stride 2 or 4.");
        int stride = (int)settings.Values[3];
        var packed = first;
        if (!Has(program, "oceanAuthoredGridUv", "<OceanGeometryAuthoring>", ShaderValueType.Float2, GridExpression,
                new("uv", ShaderValueType.Float2), new("grid", ShaderValueType.Float2)))
            throw Fail("DECLARATION", "Distance quality requires the standard two-lane position/normal/UV producer.");
        var gridUv = nodes[packed.Arguments[3]];
        if (gridUv.Operation != "Native" || gridUv.Name != "oceanAuthoredGridUv" || gridUv.Arguments.Length != 2)
            throw Fail("DECLARATION", "The geometry must retain exact normalized indexed-grid UV.");
        var grid = nodes[gridUv.Arguments[1]]; var widthLiteral = nodes[packed.Arguments[4]];
        if (grid.Operation != "Constant" || grid.Type != ShaderValueType.Float2 || grid.Values.Length != 2
            || widthLiteral.Operation != "Constant" || widthLiteral.Type != ShaderValueType.Float || widthLiteral.Values.Length != 1
            || grid.Values.Any(v => !float.IsFinite(v) || v != MathF.Truncate(v)))
            throw Fail("LAYOUT", "The geometry grid must have literal fixed dimensions.");
        int width = checked((int)grid.Values[0]), height = checked((int)grid.Values[1]);
        if (width is < 2 or > 256 || height is < 2 or > 512 || (long)width * height > 65536
            || widthLiteral.Values[0] != width || output is null || output.ResourceId != pass.Output
            || output.Extent != new RenderAuthoringBufferExtent(width * 2, height)
            || output.Format != RenderAuthoringBufferFormat.Rgba32Float || output.Lifetime != RenderAuthoringResourceLifetime.Retained
            || paired && (pass.ComputePairOutputs is null || secondOutput is null
                || secondOutput.ResourceId != pass.ComputePairOutputs.SecondResource || secondOutput.Extent != output.Extent
                || secondOutput.Format != RenderAuthoringBufferFormat.Rgba32Float || secondOutput.Lifetime != output.Lifetime))
            throw Fail("LAYOUT", "Declared distance quality preserves complete retained two-lane grid and paired-field dimensions.");
        int invocationId = gridUv.Arguments[0];
        if (nodes[invocationId].Operation != "Input" || nodes[invocationId].Name != "uv"
            || packed.Arguments[0] != invocationId || program.Parameters.Any(p => p.Kind == "input" && p.Name != "uv"))
            throw Fail("DECLARATION", "The standard grid and vertex lanes must use the same original UV invocation.");

        string reference = ReferenceFunction(program, generated, referenceId);
        const string main = "void authoredMain(uint3 tid:SV_DispatchThreadID)";
        int start = source.IndexOf(main, StringComparison.Ordinal);
        if (start < 0 || source.IndexOf(main, start + main.Length, StringComparison.Ordinal) >= 0)
            throw Fail("ABI", "The exact single legacy executor is required.");
        int attributes = source.LastIndexOf("[shader(\"compute\")]", start, StringComparison.Ordinal);
        if (attributes < 0 || source[attributes..start].Replace("\r\n", "\n", StringComparison.Ordinal).Trim() != "[shader(\"compute\")]\n[numthreads(8,8,1)]")
            throw Fail("ABI", "Distance quality keeps the legacy authoredMain 8x8x1 ABI.");
        string suffix = source[start..];
        string resultPrefix = paired ? "_engineComputePair _engineComputeResults=" : "float4 _engineComputeResult=";
        var call = Regex.Match(suffix, Regex.Escape(resultPrefix + program.EntryPoint + "(") + @"([^\r\n]*)\);",
            RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2));
        if (!call.Success || !suffix.Contains("_engineSampleInvalid=false;", StringComparison.Ordinal)
            || !suffix.Contains("!_engineSampleFinite(_engineComputeResult)", StringComparison.Ordinal)
            || paired && !suffix.Contains("!_engineSampleFinite(_engineComputeSecondResult)", StringComparison.Ordinal))
            throw Fail("ABI", "Distance quality must retain complete typed invocation and single/pair finite checks.");
        string arguments = call.Groups[1].Value;
        float near = settings.Values[0], transition = settings.Values[1], radius = settings.Values[2];
        string originalPrefix = source[..attributes];
        string policy = reference + Policy(width, height, stride, radius);
        string guardedPrefix = GuardDirectMarker(originalPrefix) + policy;
        string lowered = guardedPrefix + DirectExecutor(program, arguments, paired);
        string anchors = guardedPrefix + AnchorExecutor(program, arguments, width, height, stride, paired);
        string resolve = originalPrefix + policy + ResolveExecutor(width, height, stride, paired, radius);
        string proofText = string.Join('\n', Recipe, program.IrSha256, N(width), N(height), N(stride), paired ? "pair" : "single",
            Bits(near), Bits(transition), Bits(radius), N(referenceId), WebGpuShaderCooker.Hash(Encoding.UTF8.GetBytes(lowered)),
            WebGpuShaderCooker.Hash(Encoding.UTF8.GetBytes(anchors)), WebGpuShaderCooker.Hash(Encoding.UTF8.GetBytes(resolve)));
        return new(lowered, new(1, Recipe, WebGpuShaderCooker.Hash(Encoding.UTF8.GetBytes(proofText)), width, height,
            stride, paired, near, transition, radius, referenceId), resolve, anchors);
    }

    internal static string ReferenceFunction(ShaderProgram program, ShaderBuildResult generated, int reference)
    {
        var nodes = program.Nodes;
        if (nodes[reference].Type != ShaderValueType.Float3 || nodes[reference].Semantic != ShaderSemantic.None)
            throw Fail("REFERENCE", "The local reference must be a numeric Float3.");
        var dependencies = new SortedSet<int>();
        void Add(int id)
        {
            if (!dependencies.Add(id)) return;
            var n = nodes[id];
            if (n.Operation is not ("Input" or "Constant" or "Native" or "Add" or "Subtract"
                or "Multiply" or "Divide" or "Scale" or "Broadcast" or "Rgb" or "Compose" or "Max" or "Min" or "Dot"
                or "Lerp" or "Saturate" or "Exp" or "Pow" or "Less" or "Select" or "Components")
                || n.Operation == "Input" && (n.Name != "uv" || n.Type != ShaderValueType.Float2)
                || n.Name == Marker)
                throw Fail("REFERENCE", "The bounded reference is camera-independent UV/literal arithmetic; Uniform, resources, View and control regions are unsupported.");
            if (dependencies.Count > 128 || dependencies.Count(i => nodes[i].Operation is not ("Constant" or "Input")) > 64)
                throw Fail("REFERENCE", "The reference exceeds 128 nodes or 64 arithmetic operations in the bounded cheap classifier.");
            foreach (int input in n.Arguments) Add(input);
        }
        Add(reference);
        string[] lines = generated.GeneratedSource.Split('\n');
        var body = new StringBuilder("\nfloat3 " + Reserved + "Reference(float2 uv)\n{\n    _engineSampleInvalid=false;\n");
        if (program.UsesConditionalRegions || program.UsesFoldRanges) body.AppendLine("    _engineWhenInvalid=false;");
        foreach (int id in dependencies)
        {
            string token = " _engineN" + N(id) + " = ";
            var maps = generated.SourceMap.Where(m => m.NodeId == id && m.GeneratedLineStart == m.GeneratedLineEnd
                && lines[m.GeneratedLineStart - 1].Contains(token, StringComparison.Ordinal)).ToArray();
            if (maps.Length != 1) throw Fail("REFERENCE", "Each reference node requires one exact mapped numeric declaration.");
            body.AppendLine(lines[maps[0].GeneratedLineStart - 1]);
        }
        body.Append("    return (_engineSampleInvalid");
        if (program.UsesConditionalRegions || program.UsesFoldRanges) body.Append("||_engineWhenInvalid");
        body.Append("||!_engineSampleFinite(float4(_engineN").Append(reference).Append(",0.0)))?float3(asfloat(2143289344)):_engineN")
            .Append(reference).AppendLine(";\n}\n");
        return body.ToString();
    }

    internal static string GuardDirectMarker(string prefix)
    {
        string signature = "float4 " + Marker + "(float2 invocation, float3 position, float3 normal, float2 uv, float width, float3 reference, float4 settings)";
        string original = signature + " { return (" + PackExpression + "); }";
        if (prefix.Split(original, StringSplitOptions.None).Length != 2
            || Regex.Matches(prefix, @"(?m)^\s*float4\s+" + Regex.Escape(Marker) + @"\s*\(",
                RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2)).Count != 1)
            throw Fail("ABI", "The direct executor requires exactly one unchanged standard distance-marker helper.");
        // Keep one source-map line and a pure helper: both original lanes already evaluate position/reference.
        // Returning NaN lets the existing complete single/pair result guard canonicalize every output lane.
        string guarded = signature + " { float " + Reserved + "Displacement=length(position-reference); return (!_engineSampleFinite(float4(reference,"
            + Reserved + "Displacement))||" + Reserved + "Displacement>settings.z+1e-4*(1.0+settings.z))?float4(asfloat(2143289344)):("
            + PackExpression + "); }";
        return prefix.Replace(original, guarded, StringComparison.Ordinal);
    }

    private static string Policy(int width, int height, int stride, float radius) => $$"""
        // {{Recipe}}: private three-dispatch policy. Anchors remain immutable throughout resolution.
        float2 {{Reserved}}Invocation(uint2 vertex,uint lane)
        { return (float2(vertex.x*2u+lane,vertex.y)+.5)/float2(p.outWidth,p.outHeight); }
        bool {{Reserved}}Anchor(uint2 vertex)
        { return (vertex.x%{{N(stride)}}u==0u||vertex.x=={{N(width - 1)}}u)&&(vertex.y%{{N(stride)}}u==0u||vertex.y=={{N(height - 1)}}u); }
        struct {{Reserved}}Classification { float3 reference; float weight; bool enabled; bool invalidPolicy; bool invalidReference; };
        {{Reserved}}Classification {{Reserved}}Classify(uint2 vertex)
        {
            {{Reserved}}Classification c;
            c.enabled=p.pad2==1.0;
            float protectedNear=p.contrast+{{F(radius)}},farDistance=protectedNear+p.saturation;
            c.invalidPolicy=(p.pad2!=0.0&&p.pad2!=1.0)||(c.enabled&&(!_engineSampleFinite(float4(p.threshold,p.intensity,p.exposure,p.contrast))
                ||!_engineSampleFinite(float4(p.saturation,protectedNear,farDistance,0.0))||p.contrast<=0.0||p.saturation<=0.0||farDistance<=protectedNear));
            c.enabled=c.enabled&&!c.invalidPolicy;
            c.reference={{Reserved}}Reference({{Reserved}}Invocation(vertex,0u));
            c.invalidReference=!_engineSampleFinite(c.reference);
            c.weight=0.0;
            if(c.enabled)
            {
                float distance=length(c.reference-float3(p.threshold,p.intensity,p.exposure));
                c.invalidReference=c.invalidReference||!_engineSampleFinite(distance);
                c.weight=smoothstep(protectedNear,farDistance,distance);
                c.invalidReference=c.invalidReference||!_engineSampleFinite(c.weight);
            }
            return c;
        }

        """;

    private static string DirectExecutor(ShaderProgram program, string arguments, bool paired)
    {
        string evaluate = paired
            ? "_engineComputePair result=" + program.EntryPoint + "(" + arguments + ");\n        float4 value=result.first,field=result.second;\n        bool invalid=_engineSampleInvalid||!_engineSampleFinite(value)||!_engineSampleFinite(field);"
            : "float4 value=" + program.EntryPoint + "(" + arguments + ");\n        bool invalid=_engineSampleInvalid||!_engineSampleFinite(value);";
        string writeField = paired ? """
            uint4 fieldBits=invalid?uint4(0x7fc00000u):asuint(field);
            secondOutputValues[index]=fieldBits.x;secondOutputValues[index+1]=fieldBits.y;
            secondOutputValues[index+2]=fieldBits.z;secondOutputValues[index+3]=fieldBits.w;
            """ : "";
        return $$"""
        // {{Recipe}} fine: original 8x8 texel/lane parallelism and one full call site.
        [shader("compute")]
        [numthreads(8,8,1)]
        void authoredMain(uint3 tid:SV_DispatchThreadID)
        {
            if(tid.x>=p.outWidth||tid.y>=p.outHeight)return;
            uint2 vertex=uint2(tid.x/2u,tid.y);
            {{Reserved}}Classification c={{Reserved}}Classify(vertex);
            if(c.enabled&&!c.invalidReference&&c.weight>=1.0)
            {
                // If independent pipeline optimization moves a classification boundary, stale exact
                // data must cause rejection. Compact anchors or resolution overwrite both sentinel lanes.
                outputValues[(tid.y*p.outWidth+tid.x)*4u]=0x7fc00000u;
                return;
            }
            float2 uv=(float2(tid.xy)+.5)/float2(p.outWidth,p.outHeight);
            _engineSampleInvalid=false;
            {{evaluate}}
            invalid=invalid||c.invalidPolicy||c.invalidReference;
            uint index=(tid.y*p.outWidth+tid.x)*4u;
            uint4 bits=invalid?uint4(0x7fc00000u):asuint(value);
            outputValues[index]=bits.x;outputValues[index+1]=bits.y;
            outputValues[index+2]=bits.z;outputValues[index+3]=bits.w;
            {{writeField}}
        }

        """;
    }

    private static string AnchorExecutor(ShaderProgram program, string arguments, int width, int height, int stride, bool paired)
    {
        string evaluate = paired
            ? "_engineComputePair result=" + program.EntryPoint + "(" + arguments + ");\n        float4 value=result.first,field=result.second;\n        bool invalid=_engineSampleInvalid||!_engineSampleFinite(value)||!_engineSampleFinite(field);"
            : "float4 value=" + program.EntryPoint + "(" + arguments + ");\n        bool invalid=_engineSampleInvalid||!_engineSampleFinite(value);";
        string writeField = paired ? """
            uint4 fieldBits=invalid?uint4(0x7fc00000u):asuint(field);
            secondOutputValues[index]=fieldBits.x;secondOutputValues[index+1]=fieldBits.y;
            secondOutputValues[index+2]=fieldBits.z;secondOutputValues[index+3]=fieldBits.w;
            """ : "";
        int columns = (width - 2) / stride + 2, rows = (height - 2) / stride + 2;
        return $$"""
        // {{Recipe}} compact anchors: stride knots plus one unique clamped endpoint on each axis.
        // Near/transition anchors retain the original fine-pass bits and are never rewritten.
        [shader("compute")]
        [numthreads(8,8,1)]
        void authoredMain(uint3 tid:SV_DispatchThreadID)
        {
            if(tid.x>={{N(columns * 2)}}u||tid.y>={{N(rows)}}u)return;
            uint2 vertex=min(uint2(tid.x/2u,tid.y)*{{N(stride)}}u,uint2({{N(width - 1)}}u,{{N(height - 1)}}u));
            {{Reserved}}Classification c={{Reserved}}Classify(vertex);
            if(!c.enabled||c.invalidReference||c.weight<1.0)return;
            uint2 fineTid=uint2(vertex.x*2u+(tid.x&1u),vertex.y);
            float2 uv=(float2(fineTid)+.5)/float2(p.outWidth,p.outHeight);
            _engineSampleInvalid=false;
            {{evaluate}}
            invalid=invalid||c.invalidPolicy||c.invalidReference;
            uint index=(fineTid.y*p.outWidth+fineTid.x)*4u;
            uint4 bits=invalid?uint4(0x7fc00000u):asuint(value);
            outputValues[index]=bits.x;outputValues[index+1]=bits.y;
            outputValues[index+2]=bits.z;outputValues[index+3]=bits.w;
            {{writeField}}
        }

        """;
    }

    private static string ResolveExecutor(int width, int height, int stride, bool paired, float radius)
    {
        string fields = paired ? "float4 field0; float4 field1;" : "";
        string readFields = paired ? """
            record.field0=asfloat(uint4(secondOutputValues[index],secondOutputValues[index+1u],secondOutputValues[index+2u],secondOutputValues[index+3u]));
            record.field1=asfloat(uint4(secondOutputValues[index+4u],secondOutputValues[index+5u],secondOutputValues[index+6u],secondOutputValues[index+7u]));
            """ : "";
        string readFieldGuard = paired ? "||!_engineSampleFinite(record.field0)||!_engineSampleFinite(record.field1)" : "";
        string blendFields = paired ? "r.field0=lerp(lerp(a.field0,b.field0,f.x),lerp(c.field0,d.field0,f.x),f.y);\n    r.field1=lerp(lerp(a.field1,b.field1,f.x),lerp(c.field1,d.field1,f.x),f.y);" : "";
        string transitionFields = paired ? "coarse.field0=lerp(exact.field0,coarse.field0,weight);coarse.field1=lerp(exact.field1,coarse.field1,weight);" : "";
        string writeFields = paired ? "uint4 f0=invalid?uint4(0x7fc00000u):asuint(r.field0),f1=invalid?uint4(0x7fc00000u):asuint(r.field1);\n    secondOutputValues[index]=f0.x;secondOutputValues[index+1]=f0.y;secondOutputValues[index+2]=f0.z;secondOutputValues[index+3]=f0.w;\n    secondOutputValues[index+4]=f1.x;secondOutputValues[index+5]=f1.y;secondOutputValues[index+6]=f1.z;secondOutputValues[index+7]=f1.w;" : "";
        string validateFields = paired ? "||!_engineSampleFinite(r.field0)||!_engineSampleFinite(r.field1)" : "";
        return $$"""
        // {{Recipe}} resolve: only non-anchor far/transition vertices are written.
        // Separate dispatch completion makes all anchor reads immutable; no workgroup synchronization is needed.
        struct {{Reserved}}Vertex { float4 lane0; float4 lane1; float3 reference; {{fields}} bool invalid; };
        {{Reserved}}Vertex {{Reserved}}Read(uint2 vertex)
        {
            {{Reserved}}Vertex record;
            uint index=(vertex.y*p.outWidth+vertex.x*2u)*4u;
            record.lane0=asfloat(uint4(outputValues[index],outputValues[index+1u],outputValues[index+2u],outputValues[index+3u]));
            record.lane1=asfloat(uint4(outputValues[index+4u],outputValues[index+5u],outputValues[index+6u],outputValues[index+7u]));
            {{readFields}}
            record.reference={{Reserved}}Reference({{Reserved}}Invocation(vertex,0u));
            float displacement=length(record.lane0.xyz-record.reference);
            record.invalid=!_engineSampleFinite(record.lane0)||!_engineSampleFinite(record.lane1){{readFieldGuard}}
                ||!_engineSampleFinite(float4(record.reference,displacement))||displacement>{{F(radius)}}+1e-4*(1.0+{{F(radius)}});
            return record;
        }
        float3 {{Reserved}}Normal({{Reserved}}Vertex r) { return float3(r.lane0.w,r.lane1.xy); }
        void {{Reserved}}SetNormal(inout {{Reserved}}Vertex r,float3 n)
        {
            float squared=dot(n,n);
            r.invalid=r.invalid||!_engineSampleFinite(float4(n,squared))||squared<=1e-12;
            n=squared>1e-12?normalize(n):float3(asfloat(2143289344));
            r.lane0.w=n.x;r.lane1.xy=n.yz;
        }
        {{Reserved}}Vertex {{Reserved}}Coarse({{Reserved}}Vertex a,{{Reserved}}Vertex b,{{Reserved}}Vertex c,{{Reserved}}Vertex d,float2 f,uint2 vertex,float3 reference)
        {
            {{Reserved}}Vertex r;
            r.invalid=a.invalid||b.invalid||c.invalid||d.invalid;
            r.reference=reference;
            float3 displacement=lerp(lerp(a.lane0.xyz-a.reference,b.lane0.xyz-b.reference,f.x),lerp(c.lane0.xyz-c.reference,d.lane0.xyz-d.reference,f.x),f.y);
            r.lane0=float4(r.reference+displacement,0.0);
            r.lane1=float4(0.0,0.0,oceanAuthoredGridUv({{Reserved}}Invocation(vertex,0u),float2({{N(width)}}.0,{{N(height)}}.0)));
            {{Reserved}}SetNormal(r,lerp(lerp({{Reserved}}Normal(a),{{Reserved}}Normal(b),f.x),lerp({{Reserved}}Normal(c),{{Reserved}}Normal(d),f.x),f.y));
            {{blendFields}}
            return r;
        }
        void {{Reserved}}Write(uint2 vertex,{{Reserved}}Vertex r)
        {
            float displacement=length(r.lane0.xyz-r.reference);
            bool invalid=r.invalid||!_engineSampleFinite(float4(r.reference,displacement))||displacement>{{F(radius)}}+1e-4*(1.0+{{F(radius)}})||!_engineSampleFinite(r.lane0)||!_engineSampleFinite(r.lane1){{validateFields}};
            uint4 a=invalid?uint4(0x7fc00000u):asuint(r.lane0),b=invalid?uint4(0x7fc00000u):asuint(r.lane1);
            uint index=(vertex.y*p.outWidth+vertex.x*2u)*4u;
            outputValues[index]=a.x;outputValues[index+1]=a.y;outputValues[index+2]=a.z;outputValues[index+3]=a.w;
            outputValues[index+4]=b.x;outputValues[index+5]=b.y;outputValues[index+6]=b.z;outputValues[index+7]=b.w;
            {{writeFields}}
        }
        [shader("compute")]
        [numthreads(8,8,1)]
        void authoredMain(uint3 tid:SV_DispatchThreadID)
        {
            uint2 vertex=tid.xy,grid=uint2({{N(width)}}u,{{N(height)}}u);
            if(any(vertex>=grid)||{{Reserved}}Anchor(vertex))return;
            {{Reserved}}Classification c={{Reserved}}Classify(vertex);
            // Direct already produced exact near/disabled records and canonical invalid-policy records.
            if(!c.enabled||c.weight<=0.0)return;
            if(c.invalidReference)
            {
                // Direct wrote canonical NaN to both lanes, so do not read stale far records.
                return;
            }
            uint2 begin=(vertex/{{N(stride)}}u)*{{N(stride)}}u,corner=min(begin+{{N(stride)}}u,grid-1u);
            float2 fraction=float2(vertex-begin)/float2(max(corner-begin,uint2(1u)));
            {{Reserved}}Vertex r={{Reserved}}Coarse({{Reserved}}Read(begin),{{Reserved}}Read(uint2(corner.x,begin.y)),
                {{Reserved}}Read(uint2(begin.x,corner.y)),{{Reserved}}Read(corner),fraction,vertex,c.reference);
            if(c.weight<1.0)
            {
                {{Reserved}}Vertex exact={{Reserved}}Read(vertex),coarse=r;
                float weight=c.weight;
                coarse.invalid=coarse.invalid||exact.invalid;
                coarse.lane0.xyz=lerp(exact.lane0.xyz,coarse.lane0.xyz,weight);
                {{Reserved}}SetNormal(coarse,lerp({{Reserved}}Normal(exact),{{Reserved}}Normal(coarse),weight));
                {{transitionFields}}
                r=coarse;
            }
            r.invalid=r.invalid||c.invalidReference||c.invalidPolicy;
            {{Reserved}}Write(vertex,r);
        }

        """;
    }

    private static bool Has(ShaderProgram p, string name, string origin, ShaderValueType type, string expression,
        params ShaderNativeParameter[] parameters)
        => p.NativeFunctions.SingleOrDefault(f => f.Name == name) is { } f && f.ReturnType == type
            && f.ReturnSemantic == ShaderSemantic.None && f.Expression == expression && f.Parameters.SequenceEqual(parameters)
            && f.Stages.SequenceEqual(new[] { ShaderStage.Compute }) && f.RequiredCapabilities.SequenceEqual(new[] { "float32" })
            && (f.Source is null || f.Source.File == origin && f.Source.Symbol == name);
    private static string N(int value) => value.ToString(CultureInfo.InvariantCulture);
    private static string F(float value) => value.ToString("R", CultureInfo.InvariantCulture) + (value == MathF.Truncate(value) ? ".0" : "");
    private static string Bits(float value) => BitConverter.SingleToUInt32Bits(value).ToString("x8", CultureInfo.InvariantCulture);
    private static WebGpuShaderCookException Fail(string kind, string message) => new("WEBGPU_GEOMETRY_DISTANCE_LOD_" + kind, message);
}
