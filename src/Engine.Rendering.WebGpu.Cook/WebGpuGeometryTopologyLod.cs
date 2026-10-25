using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Engine.Rendering;

namespace Engine.Rendering.WebGpu.Cook;

/// <summary>Private selected-domain products preserve the authored fine-grid slots and original typed function.</summary>
public sealed record WebGpuGeometryTopologyLodProof(int SchemaVersion, string Recipe, string ProofSha256,
    string SourceDistanceProofSha256, string SourceIrSha256, string SelectedSourceSha256, string ReferenceSourceSha256,
    int GridWidth, int GridHeight, bool Paired,
    float NearDistance, float TransitionDistance, float MaximumDisplacementRadius, int ReferenceNodeId);

public sealed record WebGpuGeometryTopologyReaderProof(int SchemaVersion, string Recipe, string ProofSha256,
    string SourceTopologyProofSha256, string SourceIrSha256, string LoweredSourceSha256, int GridWidth, int GridHeight,
    string Role, int PositionNodeId, int NormalNodeId, int ParameterNodeId);

public sealed record WebGpuGeometryTopologyLodProducts(WebGpuGeometryTopologyLodProof Proof,
    WebGpuShaderResult Selected, WebGpuShaderResult Reference);
public sealed record WebGpuGeometryTopologyReaderProduct(string Role, string Resource,
    string SourceGeometryMeshId, WebGpuGeometryTopologyReaderProof Proof, WebGpuShaderResult Artifact);

internal sealed record WebGpuGeometryTopologyLodLowering(WebGpuGeometryTopologyLodProof Proof,
    string SelectedSource, string ReferenceSource);
internal sealed record WebGpuGeometryTopologyReaderLowering(WebGpuGeometryTopologyReaderProof Proof, string Source);

/// <summary>Optional target products. The unchanged gdlod5 product remains the default executor.
/// Selected maps are validated sorted/unique immutable owner uploads; selected records retain
/// complete finite/radius checks and their stable 32-byte fine vertex slot.</summary>
internal static class WebGpuGeometryTopologyLod
{
    internal const string Recipe = "gtlod1";
    internal const string ReaderRecipe = "gtreader1";
    internal const string Reserved = "_engineGeometryTopology";
    private const string Main = "void authoredMain(uint3 tid:SV_DispatchThreadID)";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(2);

    internal static WebGpuGeometryTopologyLodLowering? Lower(RenderAuthoringPass pass,
        ShaderBuildResult generated, string source, RenderAuthoringBufferInspection? output,
        RenderAuthoringBufferInspection? secondOutput = null)
    {
        var distance = WebGpuGeometryDistanceLod.Lower(pass, generated, source, output, secondOutput).Proof;
        if (distance is null) return null;
        if (source.Contains(Reserved, StringComparison.Ordinal)) throw Fail("ABI", "Reserved topology namespace is already present.");
        var program = pass.Program!;
        int start = source.IndexOf(Main, StringComparison.Ordinal);
        int attributes = source.LastIndexOf("[shader(\"compute\")]", start, StringComparison.Ordinal);
        string suffix = source[start..];
        string resultPrefix = distance.Paired ? "_engineComputePair _engineComputeResults=" : "float4 _engineComputeResult=";
        var call = Regex.Match(suffix, Regex.Escape(resultPrefix + program.EntryPoint + "(") + @"([^\r\n]*)\);",
            RegexOptions.CultureInvariant, Timeout);
        if (!call.Success) throw Fail("ABI", "The exact original typed invocation is required.");
        string prefix = source[..attributes];
        string selected = WebGpuGeometryDistanceLod.GuardDirectMarker(prefix) + SelectedExecutor(program,
            call.Groups[1].Value, distance.GridWidth, distance.GridHeight, distance.Paired);
        string reference = prefix + WebGpuGeometryDistanceLod.ReferenceFunction(program, generated, distance.ReferenceNodeId)
            + ReferenceExecutor(distance.GridWidth, distance.GridHeight);
        string proofText = string.Join('\n', Recipe, distance.ProofSha256, program.IrSha256,
            Hash(selected), Hash(reference), "selected-index-header4-sorted-unique-immutable-runtime-validation", "csr16-stable-fine-slots");
        var proof = new WebGpuGeometryTopologyLodProof(1, Recipe, Hash(proofText), distance.ProofSha256,
            program.IrSha256, Hash(selected), Hash(reference), distance.GridWidth, distance.GridHeight, distance.Paired, distance.NearDistance,
            distance.TransitionDistance, distance.MaximumDisplacementRadius, distance.ReferenceNodeId);
        return new(proof, selected, reference);
    }

    private static string SelectedExecutor(ShaderProgram program, string arguments, int width, int height, bool paired)
    {
        string evaluate = paired
            ? "_engineComputePair result=" + program.EntryPoint + "(" + arguments + ");\n    float4 value=result.first,field=result.second;\n    bool invalid=_engineSampleInvalid||!_engineSampleFinite(value)||!_engineSampleFinite(field);"
            : "float4 value=" + program.EntryPoint + "(" + arguments + ");\n    bool invalid=_engineSampleInvalid||!_engineSampleFinite(value);";
        string writeField = paired ? """
            uint4 fieldBits=invalid?uint4(0x7fc00000u):asuint(field);
            secondOutputValues[index]=fieldBits.x;secondOutputValues[index+1u]=fieldBits.y;
            secondOutputValues[index+2u]=fieldBits.z;secondOutputValues[index+3u]=fieldBits.w;
            """ : "";
        return $$"""
            [[vk::binding(0,1)]] StructuredBuffer<uint> {{Reserved}}SelectedIds;
            [shader("compute")]
            [numthreads(8,8,1)]
            void authoredMain(uint3 dispatchTid:SV_DispatchThreadID,uint groupIndex:SV_GroupIndex,uint3 groupId:SV_GroupID)
            {
                uint laneSlot=groupId.x*64u+groupIndex;
                uint words,elementStride;{{Reserved}}SelectedIds.GetDimensions(words,elementStride);
                if(words<4u)return;
                uint count={{Reserved}}SelectedIds[0];
                if(count==0u||count>{{N(width*height)}}u||words!=4u+count
                    ||{{Reserved}}SelectedIds[1]!={{N(width)}}u||{{Reserved}}SelectedIds[2]!={{N(height)}}u
                    ||{{Reserved}}SelectedIds[3]!=0u||p.outWidth!={{N(width*2)}}u||p.outHeight!={{N(height)}}u)
                return;
                // The owner verifies the complete sorted unique list before this immutable upload.
                // The runtime integer-validation dispatch must OR malformed maps into the existing
                // owner receipt before this executor. Returning here only prevents out-of-bounds IO;
                // it is never a replacement for that mandatory rejection guard/readback.
                if({{Reserved}}SelectedIds[4u+count-1u]>={{N(width*height)}}u)
                return;
                uint selected=laneSlot/2u;if(selected>=count)return;
                uint id={{Reserved}}SelectedIds[4u+selected];
                if(id>={{N(width*height)}}u)return;
                uint2 vertex=uint2(id%{{N(width)}}u,id/{{N(width)}}u);
                uint3 tid=uint3(vertex.x*2u+(laneSlot&1u),vertex.y,0u);
                float2 uv=(float2(tid.xy)+.5)/float2(p.outWidth,p.outHeight);
                _engineSampleInvalid=false;
                {{evaluate}}
                uint index=(tid.y*p.outWidth+tid.x)*4u;
                uint4 bits=invalid?uint4(0x7fc00000u):asuint(value);
                outputValues[index]=bits.x;outputValues[index+1u]=bits.y;
                outputValues[index+2u]=bits.z;outputValues[index+3u]=bits.w;
                {{writeField}}
            }

            """;
    }

    private static string ReferenceExecutor(int width, int height) => $$"""
        [[vk::binding(0,1)]] RWStructuredBuffer<float4> {{Reserved}}ReferencePositions;
        [shader("compute")]
        [numthreads(8,8,1)]
        void authoredMain(uint3 tid:SV_DispatchThreadID)
        {
            if(tid.x>={{N(width)}}u||tid.y>={{N(height)}}u)return;
            float2 uv=(float2(tid.x*2u,tid.y)+.5)/float2({{N(width*2)}}.0,{{N(height)}}.0);
            float3 reference=_engineGeometryDistanceLodReference(uv);
            {{Reserved}}ReferencePositions[tid.y*{{N(width)}}u+tid.x]=_engineSampleFinite(reference)?float4(reference,1.0):float4(asfloat(2143289344));
        }

        """;

    internal static WebGpuGeometryTopologyReaderLowering? LowerReader(RenderAuthoringPass pass,
        ShaderBuildResult generated, string source, WebGpuGeometryTopologyLodProof producer, string role, string resource)
    {
        var program=pass.Program;
        if(program is null || pass.Kind!="compute" || program.Stage!=ShaderStage.Compute
            || role is not ("previous" or "current") || !generated.Success || generated.Manifest?.IrSha256!=program.IrSha256
            || source.Contains(Reserved,StringComparison.Ordinal) || !source.Contains(Main,StringComparison.Ordinal))return null;
        var names=pass.Samples.Where(s=>s.Value.ResourceId==resource).Select(s=>s.Key).ToArray();
        if(names.Length!=1)return null;
        var nodes=program.Nodes;
        int position,normal=-1,parameter;
        var reads=new HashSet<int>();
        if(role=="previous")
        {
            var positions=nodes.Where(n=>n.Operation=="Native"&&n.Name=="geometryMotionPreviousWorld").ToArray();
            if(positions.Length!=1||!MotionNatives(program))return null;
            var p=positions[0];if(p.Arguments.Length!=4)return null;
            var weights=nodes[p.Arguments[3]];
            if(weights.Operation!="Native"||weights.Name!="geometryMotionWeights"||weights.Arguments.Length!=1)return null;
            var fraction=nodes[weights.Arguments[0]];
            if(fraction.Operation!="Native"||fraction.Name!="geometryMotionFraction"||fraction.Arguments.Length!=3)return null;
            var cell=nodes[fraction.Arguments[2]];
            if(cell.Operation!="Native"||cell.Name!="geometryMotionCell"||cell.Arguments.Length!=2
                ||cell.Arguments[0]!=fraction.Arguments[0]||cell.Arguments[1]!=fraction.Arguments[1]
                ||!GridCells(nodes[cell.Arguments[1]],producer))return null;
            for(int corner=0;corner<3;corner++)
            {
                var read=nodes[p.Arguments[corner]];
                if(!Load(read,names[0]))return null;
                var texel=nodes[read.Arguments[0]];
                if(texel.Operation!="Native"||texel.Name!="geometryMotionTexel"||texel.Arguments.Length!=3
                    ||texel.Arguments[0]!=cell.Id||texel.Arguments[1]!=fraction.Id||!Constant(nodes[texel.Arguments[2]],corner))return null;
                reads.Add(read.Id);
            }
            position=p.Id;parameter=cell.Arguments[0];
        }
        else
        {
            var positions=nodes.Where(n=>n.Operation=="Native"&&(n.Name is "oceanRenderedPosition" or "oceanRenderedPositionWorld")).ToArray();
            var normals=nodes.Where(n=>n.Operation=="Native"&&n.Name=="oceanRenderedNormalBlend").ToArray();
            if(positions.Length!=1||normals.Length!=1||!SurfaceNatives(program,positions[0].Name!))return null;
            var p=positions[0];var n=normals[0];
            if(p.Arguments.Length!=5||n.Arguments.Length!=7||p.Arguments[3]!=n.Arguments[6])return null;
            var cell=nodes[p.Arguments[3]];
            if(cell.Operation!="Native"||cell.Name!="oceanRenderedCell"||cell.Arguments.Length!=2
                ||cell.Arguments[0]!=p.Arguments[4]||!GridCells(nodes[cell.Arguments[1]],producer))return null;
            for(int corner=0;corner<3;corner++)for(int lane=0;lane<2;lane++)
            {
                var read=nodes[n.Arguments[corner*2+lane]];
                if(!Load(read,names[0])||lane==0&&read.Id!=p.Arguments[corner])return null;
                var texel=nodes[read.Arguments[0]];
                if(texel.Operation!="Native"||texel.Name!="oceanRenderedTexel"||texel.Arguments.Length!=3
                    ||texel.Arguments[0]!=cell.Id||!Constant(nodes[texel.Arguments[1]],corner)||!Constant(nodes[texel.Arguments[2]],lane))return null;
                reads.Add(read.Id);
            }
            string finalName=p.Name=="oceanRenderedPositionWorld"?"oceanRenderedNormalWorld":"oceanRenderedNormal";
            var finalNormals=nodes.Where(node=>node.Operation=="Native"&&node.Name==finalName).ToArray();
            if(finalNormals.Length!=1||finalNormals[0].Arguments.Length!=2||finalNormals[0].Arguments[0]!=n.Id||finalNormals[0].Arguments[1]!=p.Arguments[4])return null;
            position=p.Id;normal=n.Id;parameter=p.Arguments[4];
        }
        // A companion covers every read of this selected geometry resource. Partial substitution
        // must never leave an arbitrary fine-grid lookup claiming to follow the rendered topology.
        if(nodes.Where(n=>(n.Operation is "SampleBufferTexel" or "Sample2D")&&n.Name==names[0]).Any(n=>!reads.Contains(n.Id)))return null;
        if(nodes[parameter].Type!=ShaderValueType.Float2||nodes[parameter].Semantic!=ShaderSemantic.None)return null;
        string lowered=ReplaceMappedValue(source,generated,position,Reserved+"Position","_engineN"+N(parameter));
        if(normal>=0)lowered=ReplaceMappedValue(lowered,generated,normal,Reserved+"Normal","_engineN"+N(parameter));
        lowered+="\n"+ReaderHelpers(producer.GridWidth,producer.GridHeight,role=="previous");
        string sourceSha=Hash(lowered);
        string text=string.Join('\n',ReaderRecipe,producer.ProofSha256,program.IrSha256,role,N(producer.GridWidth),N(producer.GridHeight),N(position),N(normal),N(parameter),sourceSha);
        var proof=new WebGpuGeometryTopologyReaderProof(1,ReaderRecipe,Hash(text),producer.ProofSha256,program.IrSha256,
            sourceSha,producer.GridWidth,producer.GridHeight,role,position,normal,parameter);
        return new(proof,lowered);
    }

    private static bool Load(ShaderNodeInspection node,string name)=>node.Operation=="SampleBufferTexel"&&node.Name==name
        &&node.Type==ShaderValueType.Float4&&node.Arguments.Length==1;
    private static bool Constant(ShaderNodeInspection node,float value)=>node.Operation=="Constant"&&node.Type==ShaderValueType.Float
        &&node.Values.Length==1&&node.Values[0]==value;
    private static bool GridCells(ShaderNodeInspection node,WebGpuGeometryTopologyLodProof producer)=>node.Operation=="Constant"
        &&node.Type==ShaderValueType.Float2&&node.Values.SequenceEqual(new[]{(float)(producer.GridWidth-1),(float)(producer.GridHeight-1)});
    private static string ReplaceMappedValue(string source,ShaderBuildResult generated,int id,string helper,string parameter)
    {
        string[] lines=source.Split('\n');
        string token=" _engineN"+N(id)+" = ";
        // A Native node also owns its helper-definition source-map row. Only the exact
        // caller's typed value declaration is eligible; helper/prototype rows stay unchanged.
        var maps=generated.SourceMap.Where(m=>m.NodeId==id&&m.GeneratedLineStart==m.GeneratedLineEnd
            &&lines[m.GeneratedLineStart-1].TrimStart().StartsWith("float3"+token,StringComparison.Ordinal)).ToArray();
        if(maps.Length!=1)throw Fail("READER_MAP","The standard consumer must have one exact mapped numeric declaration.");
        int index=maps[0].GeneratedLineStart-1;
        int start=lines[index].IndexOf(token,StringComparison.Ordinal);
        if(start<0||lines[index].IndexOf(token,start+token.Length,StringComparison.Ordinal)>=0)throw Fail("READER_MAP","The original mapped declaration is missing.");
        start+=token.Length;int end=lines[index].LastIndexOf(';');
        if(end<start)throw Fail("READER_MAP","The original declaration has no expression terminator.");
        lines[index]=lines[index][..start]+helper+"("+lines[index][start..end]+","+parameter+")"+lines[index][end..];
        return string.Join('\n',lines);
    }

    private static bool Native(ShaderProgram p,string name,ShaderValueType type,ShaderSemantic semantic,string origin,string expression,params ShaderNativeParameter[] parameters)
        =>p.NativeFunctions.SingleOrDefault(f=>f.Name==name) is {} f&&f.ReturnType==type&&f.ReturnSemantic==semantic
            &&f.Expression==expression&&f.Parameters.SequenceEqual(parameters)&&f.Stages.SequenceEqual(new[]{ShaderStage.Compute})
            &&f.RequiredCapabilities.SequenceEqual(new[]{"float32"})
            // Portable IR intentionally omits diagnostic source spans. Its exact factory definition,
            // complete typed resource/DAG and canonical IR SHA establish provenance instead.
            &&(f.Source is null||f.Source.File==origin&&f.Source.Symbol==name);
    private static bool MotionNatives(ShaderProgram p)
    {
        const string origin="<RenderAuthoringGeometryMotion>";
        return Native(p,"geometryMotionCell",ShaderValueType.Float2,ShaderSemantic.None,origin,"floor(clamp(uv*cells,float2(0.0),cells-1.0))",new("uv",ShaderValueType.Float2),new("cells",ShaderValueType.Float2))
            &&Native(p,"geometryMotionFraction",ShaderValueType.Float2,ShaderSemantic.None,origin,"clamp(uv*cells-cell,float2(0.0),float2(1.0))",new("uv",ShaderValueType.Float2),new("cells",ShaderValueType.Float2),new("cell",ShaderValueType.Float2))
            &&Native(p,"geometryMotionTexel",ShaderValueType.Float2,ShaderSemantic.None,origin,"(cell+(corner==1.0?float2(0.0,1.0):(f.x+f.y<=1.0?(corner==0.0?float2(0.0):float2(1.0,0.0)):(corner==0.0?float2(1.0,0.0):float2(1.0)))))*float2(2.0,1.0)",new("cell",ShaderValueType.Float2),new("f",ShaderValueType.Float2),new("corner",ShaderValueType.Float))
            &&Native(p,"geometryMotionWeights",ShaderValueType.Float3,ShaderSemantic.None,origin,"f.x+f.y<=1.0?float3(1.0-f.x-f.y,f.y,f.x):float3(1.0-f.y,1.0-f.x,f.x+f.y-1.0)",new ShaderNativeParameter("f",ShaderValueType.Float2))
            &&Native(p,"geometryMotionPreviousWorld",ShaderValueType.Float3,ShaderSemantic.WorldPosition,origin,"a.xyz*weights.x+b.xyz*weights.y+c.xyz*weights.z",new("a",ShaderValueType.Float4),new("b",ShaderValueType.Float4),new("c",ShaderValueType.Float4),new("weights",ShaderValueType.Float3));
    }
    private static bool SurfaceNatives(ShaderProgram p,string positionName)
    {
        const string origin="<OceanGeometrySurfaceSampling>";
        const string valid="all((asuint(uv)&2139095040)!=2139095040)&&all(uv>=0.0)&&all(uv<=1.0)";
        const string mix="(cell.z+cell.w<=1.0?float3(a.w,aa.xy)*(1.0-cell.z-cell.w)+float3(b.w,bb.xy)*cell.w+float3(c.w,cc.xy)*cell.z:float3(a.w,aa.xy)*(1.0-cell.w)+float3(b.w,bb.xy)*(1.0-cell.z)+float3(c.w,cc.xy)*(cell.z+cell.w-1.0))";
        string normalName=positionName=="oceanRenderedPositionWorld"?"oceanRenderedNormalWorld":"oceanRenderedNormal";
        return Native(p,"oceanRenderedCell",ShaderValueType.Float4,ShaderSemantic.None,origin,valid+"?float4(floor(clamp(uv*cells,float2(0.0),cells-1.0)),clamp(uv*cells-floor(clamp(uv*cells,float2(0.0),cells-1.0)),float2(0.0),float2(1.0))):float4(0.0)",new("uv",ShaderValueType.Float2),new("cells",ShaderValueType.Float2))
            &&Native(p,"oceanRenderedTexel",ShaderValueType.Float2,ShaderSemantic.None,origin,"(cell.xy+(corner==1.0?float2(0.0,1.0):(cell.z+cell.w<=1.0?(corner==0.0?float2(0.0):float2(1.0,0.0)):(corner==0.0?float2(1.0,0.0):float2(1.0)))))*float2(2.0,1.0)+float2(lane,0.0)",new("cell",ShaderValueType.Float4),new("corner",ShaderValueType.Float),new("lane",ShaderValueType.Float))
            &&Native(p,positionName,ShaderValueType.Float3,positionName=="oceanRenderedPositionWorld"?ShaderSemantic.WorldPosition:ShaderSemantic.None,origin,valid+"?(cell.z+cell.w<=1.0?a.xyz*(1.0-cell.z-cell.w)+b.xyz*cell.w+c.xyz*cell.z:a.xyz*(1.0-cell.w)+b.xyz*(1.0-cell.z)+c.xyz*(cell.z+cell.w-1.0)):float3(asfloat(2143289344))",new("a",ShaderValueType.Float4),new("b",ShaderValueType.Float4),new("c",ShaderValueType.Float4),new("cell",ShaderValueType.Float4),new("uv",ShaderValueType.Float2))
            &&Native(p,"oceanRenderedNormalBlend",ShaderValueType.Float3,ShaderSemantic.None,origin,mix,new("a",ShaderValueType.Float4),new("aa",ShaderValueType.Float4),new("b",ShaderValueType.Float4),new("bb",ShaderValueType.Float4),new("c",ShaderValueType.Float4),new("cc",ShaderValueType.Float4),new("cell",ShaderValueType.Float4))
            &&Native(p,normalName,ShaderValueType.Float3,normalName=="oceanRenderedNormalWorld"?ShaderSemantic.WorldNormal:ShaderSemantic.None,origin,valid+"&&all((asuint(n)&2139095040)!=2139095040)&&(asuint(dot(n,n))&2139095040)!=2139095040&&dot(n,n)>1e-12?normalize(n):float3(asfloat(2143289344))",new("n",ShaderValueType.Float3),new("uv",ShaderValueType.Float2));
    }

    private static string ReaderHelpers(int width,int height,bool previous)
    {
        string source=$$"""
        [[vk::binding(0,1)]] StructuredBuffer<uint> {{Reserved}}Cells;
        [[vk::binding(1,1)]] StructuredBuffer<float4> {{Reserved}}Vertices;
        float3 {{Reserved}}Invalid()
        { _engineSampleInvalid=true;return float3(asfloat(2143289344)); }
        struct {{Reserved}}Triangle { uint3 ids;float3 weights;bool fine;bool invalid; };
        {{Reserved}}Triangle {{Reserved}}Lookup(float2 parameter)
        {
            {{Reserved}}Triangle r;r.ids=uint3(0u);r.weights=float3(0.0);r.fine=false;r.invalid=true;
            uint words,elementStride;{{Reserved}}Cells.GetDimensions(words,elementStride);
            uint vertices,vertexStride;{{Reserved}}Vertices.GetDimensions(vertices,vertexStride);
            if(words<16u||vertices!={{N(width*height*2)}}u||!_engineSampleFinite(parameter)||any(parameter<0.0)||any(parameter>1.0))return r;
            uint cells={{N((width-1)*(height-1))}}u;
            if({{Reserved}}Cells[0]!={{N(width)}}u||{{Reserved}}Cells[1]!={{N(height)}}u||{{Reserved}}Cells[4]!=cells
                ||{{Reserved}}Cells[2]==0u||{{Reserved}}Cells[2]>{{N(width*height)}}u||{{Reserved}}Cells[3]==0u||{{Reserved}}Cells[3]>{{N(2*(width-1)*(height-1))}}u
                ||{{Reserved}}Cells[5]!=16u||{{Reserved}}Cells[6]!=16u+cells+1u||{{Reserved}}Cells[7]!={{Reserved}}Cells[6]+cells
                ||{{Reserved}}Cells[8]<{{Reserved}}Cells[7]||{{Reserved}}Cells[8]>words
                ||{{Reserved}}Cells[3]>(words-{{Reserved}}Cells[8])/3u||{{Reserved}}Cells[8]+{{Reserved}}Cells[3]*3u!=words
                ||{{Reserved}}Cells[9]!=words||{{Reserved}}Cells[10]!=1u)return r;
            for(uint i=11u;i<16u;i++)if({{Reserved}}Cells[i]!=0u)return r;
            float2 point=parameter*float2({{N(width-1)}}.0,{{N(height-1)}}.0);
            uint2 cell=uint2(floor(clamp(point,float2(0.0),float2({{N(width-2)}}.0,{{N(height-2)}}.0))));
            uint cellId=cell.y*{{N(width-1)}}u+cell.x,flag={{Reserved}}Cells[{{Reserved}}Cells[6]+cellId];
            if(flag>1u)return r;
            if(flag==1u){r.fine=true;r.invalid=false;return r;}
            uint refs={{Reserved}}Cells[8]-{{Reserved}}Cells[7],best=0xffffffffu;
            // Match the bounded runtime resampler's edge tie policy and f32 operation order.
            // Fine cells returned above retain their exact original primitive mathematics.
            for(uint yy=0u;yy<2u;yy++)
            {
                uint y=cell.y;
                if(yy==1u)
                {
                    if(abs(point.y-round(point.y))>1e-5||uint(round(point.y))==0u)continue;
                    y=uint(round(point.y))-1u;if(y==cell.y||y>={{N(height-1)}}u)continue;
                }
                for(uint xx=0u;xx<2u;xx++)
                {
                    uint x=cell.x;
                    if(xx==1u)
                    {
                        if(abs(point.x-round(point.x))>1e-5||uint(round(point.x))==0u)continue;
                        x=uint(round(point.x))-1u;if(x==cell.x||x>={{N(width-1)}}u)continue;
                    }
                    uint currentCell=y*{{N(width-1)}}u+x;
                    uint first={{Reserved}}Cells[16u+currentCell],end={{Reserved}}Cells[16u+currentCell+1u];
                    if(first>end||end>refs||end-first>16u){r.invalid=true;return r;}
                    for(uint slot=first;slot<end;slot++)
                    {
                        uint triangle={{Reserved}}Cells[{{Reserved}}Cells[7]+slot];
                        if(triangle>={{Reserved}}Cells[3]){r.invalid=true;return r;}
                        if(triangle>=best)continue;
                        uint at={{Reserved}}Cells[8]+triangle*3u;
                        uint3 ids=uint3({{Reserved}}Cells[at],{{Reserved}}Cells[at+1u],{{Reserved}}Cells[at+2u]);
                        if(any(ids>={{N(width*height)}}u)||ids.x==ids.y||ids.x==ids.z||ids.y==ids.z){r.invalid=true;return r;}
                        float2 a=float2(ids.x%{{N(width)}}u,ids.x/{{N(width)}}u),b=float2(ids.y%{{N(width)}}u,ids.y/{{N(width)}}u),c=float2(ids.z%{{N(width)}}u,ids.z/{{N(width)}}u);
                        float determinant=(b.y-c.y)*(a.x-c.x)+(c.x-b.x)*(a.y-c.y);
                        if(!_engineSampleFinite(determinant)||determinant>=0.0){r.invalid=true;return r;}
                        float wb=((c.y-a.y)*(point.x-c.x)+(a.x-c.x)*(point.y-c.y))/determinant;
                        float wc=1.0-((b.y-c.y)*(point.x-c.x)+(c.x-b.x)*(point.y-c.y))/determinant-wb;
                        float3 weights=float3(1.0-wb-wc,wb,wc);
                        if(!_engineSampleFinite(weights)){r.invalid=true;return r;}
                        if(all(weights>=-1e-5)&&all(weights<=1.0+1e-5)){best=triangle;r.ids=ids;r.weights=weights;r.invalid=false;}
                    }
                }
            }
            return r;
        }
        float3 {{Reserved}}Position(float3 original,float2 parameter)
        {
            {{Reserved}}Triangle r={{Reserved}}Lookup(parameter);
            if(r.invalid)return {{Reserved}}Invalid();if(r.fine)return original;
            float3 a={{Reserved}}Vertices[r.ids.x*2u].xyz,b={{Reserved}}Vertices[r.ids.y*2u].xyz,c={{Reserved}}Vertices[r.ids.z*2u].xyz;
            float3 value=a*r.weights.x+b*r.weights.y+c*r.weights.z;
            return _engineSampleFinite(a)&&_engineSampleFinite(b)&&_engineSampleFinite(c)&&_engineSampleFinite(value)?value:{{Reserved}}Invalid();
        }
        float3 {{Reserved}}Normal(float3 original,float2 parameter)
        {
            {{Reserved}}Triangle r={{Reserved}}Lookup(parameter);
            if(r.invalid)return {{Reserved}}Invalid();if(r.fine)return original;
            float4 a0={{Reserved}}Vertices[r.ids.x*2u],a1={{Reserved}}Vertices[r.ids.x*2u+1u];
            float4 b0={{Reserved}}Vertices[r.ids.y*2u],b1={{Reserved}}Vertices[r.ids.y*2u+1u];
            float4 c0={{Reserved}}Vertices[r.ids.z*2u],c1={{Reserved}}Vertices[r.ids.z*2u+1u];
            float3 a=float3(a0.w,a1.xy),b=float3(b0.w,b1.xy),c=float3(c0.w,c1.xy);
            float3 value=a*r.weights.x+b*r.weights.y+c*r.weights.z;
            return _engineSampleFinite(a)&&_engineSampleFinite(b)&&_engineSampleFinite(c)&&_engineSampleFinite(value)&&dot(value,value)>1e-12?value:{{Reserved}}Invalid();
        }

        """;
        if(previous)
        {
            string signature="float3 "+Reserved+"Position(float3 original,float2 parameter)\n{\n";
            // The exact standard Motion record uses a clear/outside SurfaceUv to select rigid
            // Motion after eagerly computing this value. Keep that original value and all its
            // existing invalid flags; a target-owned lookup must not invalidate masked objects.
            // Current surface sampling has a strict UV contract and does not get this bypass.
            string guard="    if(!_engineSampleFinite(parameter)||any(parameter<0.0)||any(parameter>1.0))return original;\n";
            if(source.Split(signature,StringSplitOptions.None).Length!=2)throw Fail("READER_ABI","The exact previous position helper is required.");
            source=source.Replace(signature,signature+guard,StringComparison.Ordinal);
        }
        return source;
    }

    private static string N(int value) => value.ToString(CultureInfo.InvariantCulture);
    internal static string Hash(string value) => WebGpuShaderCooker.Hash(Encoding.UTF8.GetBytes(value));
    private static WebGpuShaderCookException Fail(string kind, string message) => new("WEBGPU_GEOMETRY_TOPOLOGY_LOD_"+kind,message);
}
