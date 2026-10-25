using System.Numerics;
using System.Runtime.CompilerServices;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Samples.TidalCove;

/// <summary>Remap the existing body shells into low closed rectangular cells of one
/// density/thickness field. The indexed 72-vertex shell remains fixed; positions
/// follow the current rendered water, not an ellipsoid or a CPU wave recipe.</summary>
internal static class CoastalFoamLayerGeometry
{
    internal const int Columns=48,Rows=9;
    internal const float MinimumLiveDensity=.0001f;
    private const string AddressName="coastalFoamLayerAddress";
    private const string RestName="coastalFoamLayerRest";
    private const string ProbeName="coastalFoamLayerProbe";
    private const string UnitName="coastalFoamLayerUnit";
    private const string WaterCellName="coastalFoamLayerWaterCell";
    private const string WaterPositionName="coastalFoamLayerWaterPosition";
    private const string MaterialCellName="coastalFoamMaterialWaterCell";
    private const string MaterialTapName="coastalFoamMaterialWaterTap";
    private const string MaterialPositionName="coastalFoamMaterialPosition";
    private const string MaterialNormalName="coastalFoamMaterialNormal";
    private const string DisplayLevelName="coastalFoamLayerDisplayLevel";
    private const string MaterialJacobianName="coastalFoamMaterialUvJacobian";
    private const string MaterialFaceName="coastalFoamMaterialFaceSupport";
    private const string MicroSiteName="coastalFoamMicroSite";
    private const string MicroReduceName="coastalFoamMicroReduce";
    private const string MicroFrameName="coastalFoamMicroFrame";
    internal const float MicroCellMetres=.028f,MaximumMicroHeight=.0009f;
    // Eight float epsilons of normalized Frobenius energy. This is a rank
    // roundoff tolerance, not a normal-Y, projected-area or view-angle cutoff.
    private const float MaterialJacobianTolerance=9.5367431640625e-7f;
    private sealed record MaterialWaterBinding(OceanGridDefinition Grid,RenderStorageBuffer Vertices,ShaderSampled2D Sample);
    private static readonly ConditionalWeakTable<RenderShaderBuilder,MaterialWaterBinding> materialWaterBindings=new();

    private static void Ensure(RenderShaderBuilder b)
    {
        var g=b.Graph;
        void Native(string name,ShaderValueType type,ShaderNativeParameter[] parameters,string expression)
            =>g.EnsureNative(new(name,type,ShaderSemantic.None,parameters,expression,
                [ShaderStage.Compute],["float32"])
                {Source=new("<CoastalFoamLayerGeometry>",Symbol:name)});
        const string slot="(floor(i/72.0)-floor(i/4176.0)*58.0)";
        const string local="(i-floor(i/72.0)*72.0)";
        const string side="("+local+"-floor("+local+"/12.0)*12.0)";
        Native(AddressName,ShaderValueType.Float4,[new("i",ShaderValueType.Float)],
            "((asuint(i)&2139095040)!=2139095040&&i>=0.0&&i<33408.0&&floor(i)==i&&"+slot+"<54.0?"
            +"float4(floor("+local+"/12.0)/5.0,0.5+0.5*cos("+side+"*0.5235987755982988),"
            +side+",floor(i/4176.0)*54.0+"+slot+"):float4(asfloat(2143289344)))");
        Native(RestName,ShaderValueType.Float3,
            [new("a",ShaderValueType.Float4),new("x",ShaderValueType.Float),new("z",ShaderValueType.Float)],
            "float3(-11.0+(a.w-floor(a.w/48.0)*48.0+x)*(16.0/48.0),0.0,"
            +"-1.0+(floor(a.w/48.0)+z)*(6.0/9.0))");
        Native(ProbeName,ShaderValueType.Float4,[new("i",ShaderValueType.Float)],
            "float4((i-floor(i/3.0)*3.0)*0.5,floor(i/3.0)*0.5,0.0,0.0)");
        Native(UnitName,ShaderValueType.Float3,
            [new("v",ShaderValueType.Float3),new("fallback",ShaderValueType.Float3)],
            "(all((asuint(v)&2139095040)!=2139095040)&&all((asuint(fallback)&2139095040)!=2139095040)"
            +"&&(asuint(dot(v,v))&2139095040)!=2139095040?"
            +"(dot(v,v)>1e-12?v*rsqrt(max(dot(v,v),1e-12)):fallback):float3(asfloat(2143289344)))");
    }

    private static ShaderExpr<ShaderFloat4> Address(RenderShaderBuilder b,ShaderExpr<ShaderFloat> index)
        =>b.Graph.Call<ShaderFloat4>(AddressName,null,ShaderValue.From(index));

    private static ShaderExpr<ShaderFloat3> Rest(RenderShaderBuilder b,ShaderExpr<ShaderFloat4> address,
        ShaderExpr<ShaderFloat> x,ShaderExpr<ShaderFloat> z)
        =>b.Graph.Call<ShaderFloat3>(RestName,null,ShaderValue.From(address),ShaderValue.From(x),ShaderValue.From(z));

    // Only layer vertices use x in [4,5]. Legacy closed bubbles use x below 2.
    // Interpolation therefore retains an exact REST chart on each layer triangle,
    // including its underside; holes use this same chart in every visible face.
    internal static ShaderExpr<ShaderFloat2> MaterialUv(RenderShaderBuilder b,ShaderExpr<ShaderFloat> index)
    {
        Ensure(b);var g=b.Graph;var a=Address(b,index);
        var rest=Rest(b,a,g.Component(a,0),g.Component(a,1));
        var x=g.Add(g.Constant(4f),g.Scale(g.Add(g.Dot(rest,g.Constant(Vector3.UnitX)),g.Constant(11f)),g.Constant(1f/16)));
        var z=g.Scale(g.Add(g.Dot(rest,g.Constant(Vector3.UnitZ)),g.Constant(1f)),g.Constant(1f/6));
        return g.Add(g.Scale(g.Constant(Vector2.UnitX),x),g.Scale(g.Constant(Vector2.UnitY),z));
    }

    private static string FiniteSurface(string value)
        =>"all((asuint("+value+")&2139095040)!=2139095040)";

    private static void SurfaceNative(RenderShaderBuilder b,string name,ShaderValueType type,
        ShaderNativeParameter[] parameters,string expression,ShaderStage[] stages)
    {
        int depth=0,openings=0;
        foreach(char value in expression)
        {
            if(value=='('){depth++;openings++;}
            else if(value==')'&&--depth<0)throw new InvalidOperationException("COASTAL_FOAM_LAYER_SURFACE_NATIVE_PARENTHESES:"+name);
        }
        if(depth!=0||openings>64||expression.Length>4096)
            throw new InvalidOperationException("COASTAL_FOAM_LAYER_SURFACE_NATIVE_BOUNDS:"+name);
        b.Graph.EnsureNative(new(name,type,ShaderSemantic.None,parameters,expression,stages,["float32"])
            {Source=new("<CoastalFoamLayerGeometry>",Symbol:name)});
    }

    /// <summary>Display-only wet skirt derived from the unchanged density,
    /// thickness and common optical opacity. Both current vertices and the
    /// Fragment desired surface use this signed level in [-.004,.030001] metres;
    /// the upper limit includes the reader's 1 micrometre roundoff allowance.
    /// It adds no thickness floor or new support and retains the old low-density
    /// 4mm descent. The closed bottom remains water minus 6mm.</summary>
    internal static ShaderExpr<ShaderFloat> DisplayLevel(RenderShaderBuilder b,
        CoastalFoamLayerField field,ShaderExpr<ShaderFloat4> record)
    {
        ArgumentNullException.ThrowIfNull(b);ArgumentNullException.ThrowIfNull(field);
        if(b.Kind is not(RenderShaderKind.Compute or RenderShaderKind.Material)||record.Semantic!=ShaderSemantic.None)
            throw new InvalidOperationException("COASTAL_FOAM_LAYER_DISPLAY_LEVEL_STAGE");
        const string optical="saturate((opacity-0.60)/0.30)";
        const string density="saturate(v.x*50.0)";
        string c1Optical="("+optical+"*"+optical+"*(3.0-2.0*"+optical+"))";
        string c1Density="("+density+"*"+density+"*(3.0-2.0*"+density+"))";
        SurfaceNative(b,DisplayLevelName,ShaderValueType.Float,
            [new("v",ShaderValueType.Float4),new("opacity",ShaderValueType.Float)],
            FiniteSurface("v")+"&&"+FiniteSurface("opacity")
            +"&&all(v.xzw>=0.0)&&all(v.xzw<=1.0)&&v.y>=0.0&&v.y<=0.030001"
            +"&&(v.x!=0.0||(v.y==0.0&&v.w==0.0))&&opacity>=0.0&&opacity<=1.0?"
            +"v.y*"+c1Optical+"-0.004*(1.0-"+c1Density+"):asfloat(2143289344)",
            [ShaderStage.Compute,ShaderStage.Fragment]);
        return b.Graph.Call<ShaderFloat>(DisplayLevelName,null,ShaderValue.From(record),
            ShaderValue.From(field.OpticalOpacity(b,record)));
    }

    /// <summary>Fragment cutout support for the two-dimensional REST chart.
    /// Fixed closed end fans have rank-one UV even when the current water and H
    /// curve their World positions. Reject those optical faces rather than
    /// exposing duplicate internal caps. Vertices, indices, density, H, nine
    /// activity probes and Motion remain unchanged; this is not topology repair.
    /// Normalize derivative scale before testing |det J|/||J||F squared. Full-rank
    /// grazing/aspect-distorted charts remain supported until float rank is
    /// unresolved. Nonfinite UV/derivatives reject with NaN, never hidden zero.</summary>
    internal static ShaderExpr<ShaderFloat> MaterialFaceSupport(RenderShaderBuilder b,
        ShaderExpr<ShaderFloat2> uv)
    {
        ArgumentNullException.ThrowIfNull(b);
        if(b.Kind!=RenderShaderKind.Material||uv.Semantic!=ShaderSemantic.None)
            throw new InvalidOperationException("COASTAL_FOAM_LAYER_FRAGMENT_FACE_REQUIRED");
        const string scale="max(max(abs(ddx(uv).x),abs(ddx(uv).y)),max(abs(ddy(uv).x),abs(ddy(uv).y)))";
        SurfaceNative(b,MaterialJacobianName,ShaderValueType.Float4,
            [new("uv",ShaderValueType.Float2)],
            FiniteSurface("uv")+"&&"+FiniteSurface("ddx(uv)")+"&&"+FiniteSurface("ddy(uv)")+"?"
            +"float4(ddx(uv)/max("+scale+",1e-20),ddy(uv)/max("+scale+",1e-20)):float4(asfloat(2143289344))",
            [ShaderStage.Fragment]);
        const string determinant="(j.x*j.w-j.y*j.z)";
        string tolerance=MaterialJacobianTolerance.ToString("R",System.Globalization.CultureInfo.InvariantCulture);
        SurfaceNative(b,MaterialFaceName,ShaderValueType.Float,
            [new("j",ShaderValueType.Float4)],
            FiniteSurface("j")+"&&"+FiniteSurface("dot(j,j)")+"&&"+FiniteSurface(determinant)+"?"
            +"(abs("+determinant+")>"+tolerance+"*dot(j,j)?1.0:0.0):asfloat(2143289344)",
            [ShaderStage.Fragment]);
        var jacobian=b.Graph.Call<ShaderFloat4>(MaterialJacobianName,null,ShaderValue.From(uv));
        return b.Graph.Call<ShaderFloat>(MaterialFaceName,null,ShaderValue.From(jacobian));
    }

    /// <summary>Lighting-only round contact detail in the caller's transported
    /// material chart, in metres. The 3x3 nonperiodic sites have unequal centres
    /// and radii; a compact C1 profile and smooth nearest-distance reduction
    /// avoid hard Voronoi amplitude changes. Height is [0,.0009] metres and
    /// Cavity is [0,1]. Both fade with pixel footprint and the same Field.H.
    /// They never change density, optical opacity, mask, vertices, Depth or
    /// Motion, and own no texture, buffer, clock or inferred flow velocity.</summary>
    internal static (ShaderExpr<ShaderFloat> Height,ShaderExpr<ShaderFloat> Cavity,ShaderExpr<ShaderFloat> RawHeight,ShaderExpr<ShaderFloat> Weight) MicroPorosity(
        RenderShaderBuilder b,ShaderExpr<ShaderFloat2> materialCoordinate,ShaderExpr<ShaderFloat4> record)
    {
        ArgumentNullException.ThrowIfNull(b);
        if(b.Kind!=RenderShaderKind.Material||materialCoordinate.Semantic!=ShaderSemantic.None||record.Semantic!=ShaderSemantic.None)
            throw new InvalidOperationException("COASTAL_FOAM_MICRO_FRAGMENT_CHART_REQUIRED");
        const string cell="(floor(p)+offset)";
        string Hash(string coefficients,string phase)
            =>"frac(sin(dot("+cell+",float2("+coefficients+"))+"+phase+")*43758.5453)";
        SurfaceNative(b,MicroSiteName,ShaderValueType.Float4,
            [new("p",ShaderValueType.Float2),new("offset",ShaderValueType.Float2)],
            FiniteSurface("p")+"&&"+FiniteSurface("offset")+"?float4("
            +"p.x-"+cell+".x-(0.18+0.64*"+Hash("127.1,311.7","7.31")+"),"
            +"p.y-"+cell+".y-(0.18+0.64*"+Hash("269.5,183.3","19.17")+"),"
            +"0.35+0.15*"+Hash("419.2,371.9","43.71")+",0.0):float4(asfloat(2143289344))",
            [ShaderStage.Fragment]);
        SurfaceNative(b,MicroReduceName,ShaderValueType.Float,
            [new("a",ShaderValueType.Float),new("c",ShaderValueType.Float)],
            FiniteSurface("a")+"&&"+FiniteSurface("c")+"?"
            +"min(a,c)-max(0.10-abs(a-c),0.0)*max(0.10-abs(a-c),0.0)*2.5:asfloat(2143289344)",
            [ShaderStage.Fragment]);
        const string footprint="max(length(ddx(coordinate)),length(ddy(coordinate)))";
        SurfaceNative(b,MicroFrameName,ShaderValueType.Float4,
            [new("coordinate",ShaderValueType.Float2),new("v",ShaderValueType.Float4)],
            FiniteSurface("coordinate")+"&&"+FiniteSurface("ddx(coordinate)")+"&&"+FiniteSurface("ddy(coordinate)")
            +"&&"+FiniteSurface(footprint)+"&&"+FiniteSurface("v")
            +"&&all(v.xzw>=0.0)&&all(v.xzw<=1.0)&&v.y>=0.0&&v.y<=0.030001"
            +"&&(v.x!=0.0||(v.y==0.0&&v.w==0.0))?"
            +"float4(saturate((0.014-"+footprint+")/0.011),saturate((v.y-0.0015)/0.0045),0.0,0.0):float4(asfloat(2143289344))",
            [ShaderStage.Fragment]);
        var g=b.Graph;
        ShaderExpr<ShaderFloat> F(float value)=>g.Constant(value);
        ShaderExpr<ShaderFloat> Channel(ShaderExpr<ShaderFloat4> value,Vector3 axis)
            =>g.Dot(g.Rgb(value),g.Constant(axis));
        ShaderExpr<ShaderFloat> C1(ShaderExpr<ShaderFloat> value)
            =>g.Multiply(g.Multiply(value,value),g.Subtract(F(3),g.Scale(value,F(2))));
        var p=g.Scale(materialCoordinate,F(1/MicroCellMetres));
        ShaderExpr<ShaderFloat>? nearest=null;
        // Fragment has no Fold. Nine bounded C# authoring queries share the
        // same three Native definitions; cells beyond this neighbourhood
        // cannot enter the compact <=.50-cell radius profile.
        for(int z=-1;z<=1;z++)
        for(int x=-1;x<=1;x++)
        {
            var site=g.Call<ShaderFloat4>(MicroSiteName,null,ShaderValue.From(p),ShaderValue.From(g.Constant(new Vector2(x,z))));
            var dx=Channel(site,Vector3.UnitX);var dz=Channel(site,Vector3.UnitY);var radius=Channel(site,Vector3.UnitZ);
            var squared=g.Divide(g.Add(g.Multiply(dx,dx),g.Multiply(dz,dz)),g.Multiply(radius,radius));
            nearest=nearest is {} closest?g.Call<ShaderFloat>(MicroReduceName,null,ShaderValue.From(closest),ShaderValue.From(squared)):squared;
        }
        var frame=g.Call<ShaderFloat4>(MicroFrameName,null,ShaderValue.From(materialCoordinate),ShaderValue.From(record));
        var fade=g.Multiply(C1(Channel(frame,Vector3.UnitX)),C1(Channel(frame,Vector3.UnitY)));
        var profile=C1(g.Saturate(g.Subtract(F(1),g.Max(nearest??throw new InvalidOperationException("COASTAL_FOAM_MICRO_NEIGHBOURS_REQUIRED"),F(0)))));
        var raw=g.Scale(profile,F(MaximumMicroHeight));
        return(g.Multiply(raw,fade),g.Multiply(g.Subtract(F(1),profile),fade),raw,fade);
    }

    /// <summary>Lighting normal of the current identity-world water triangle plus
    /// the same signed display level used by the layer. Replace the body normal;
    /// adding this slope to its existing field slope would count H twice. This
    /// optical surface does not displace vertices or alter depth/shadow coverage.
    /// Optional bounded microHeight alters this desired lighting surface only.
    /// The caller supplies a finite safe REST chart for legacy material faces.</summary>
    internal static ShaderExpr<ShaderFloat3> SheetMaterialNormal(RenderShaderBuilder b,
        ShaderExpr<ShaderFloat3> fallback,ShaderExpr<ShaderFloat> rawMicroHeight,ShaderExpr<ShaderFloat> weight)
    {
        if(b.Kind!=RenderShaderKind.Material||fallback.Semantic!=ShaderSemantic.WorldNormal
            ||rawMicroHeight.Semantic!=ShaderSemantic.None||weight.Semantic!=ShaderSemantic.None)
            throw new InvalidOperationException("COASTAL_FOAM_SHEET_MATERIAL_NORMAL_STAGE");
        var g=b.Graph;
        var world=g.Input<ShaderFloat3>("worldPosition",ShaderSemantic.WorldPosition);
        void Native(string name,ShaderValueType type,ShaderSemantic semantic,ShaderNativeParameter[] parameters,string expression)
            =>g.EnsureNative(new(name,type,semantic,parameters,expression,[ShaderStage.Fragment],["float32"])
                {Source=new("<CoastalFoamLayerGeometry.SheetMaterialNormal>",Symbol:name)});
        // The real raster triangle is the lighting seat. Do not reconstruct a
        // second 31mm Field.H surface over the 16cm geometry triangles.
        Native("coastalFoamSheetDx",ShaderValueType.Float3,ShaderSemantic.None,
            [new("p",ShaderValueType.Float3,ShaderSemantic.WorldPosition)],"ddx(p)");
        Native("coastalFoamSheetDy",ShaderValueType.Float3,ShaderSemantic.None,
            [new("p",ShaderValueType.Float3,ShaderSemantic.WorldPosition)],"ddy(p)");
        var dx=g.Call<ShaderFloat3>("coastalFoamSheetDx",null,ShaderValue.From(world));
        var dy=g.Call<ShaderFloat3>("coastalFoamSheetDy",null,ShaderValue.From(world));
        Native("coastalFoamSheetMicroSlope",ShaderValueType.Float2,ShaderSemantic.None,
            [new("dx",ShaderValueType.Float3),new("dy",ShaderValueType.Float3),new("h",ShaderValueType.Float),new("weight",ShaderValueType.Float)],
            FiniteSurface("dx")+"&&"+FiniteSurface("dy")+"&&"+FiniteSurface("h")+"&&"+FiniteSurface("weight")
            +"&&h>=0.0&&h<=0.0009001&&weight>=0.0&&weight<=1.0?"
            +"float2(clamp(weight*ddx(h),-0.20*length(dx),0.20*length(dx)),"
            +"clamp(weight*ddy(h),-0.20*length(dy),0.20*length(dy))):float2(asfloat(2143289344))");
        var slope=g.Call<ShaderFloat2>("coastalFoamSheetMicroSlope",null,ShaderValue.From(dx),ShaderValue.From(dy),
            ShaderValue.From(rawMicroHeight),ShaderValue.From(weight));
        const string cross="cross(dx+float3(0.0,slope.x,0.0),dy+float3(0.0,slope.y,0.0))";
        Native("coastalFoamSheetCross",ShaderValueType.Float3,ShaderSemantic.None,
            [new("dx",ShaderValueType.Float3),new("dy",ShaderValueType.Float3),new("slope",ShaderValueType.Float2)],cross);
        var crossed=g.Call<ShaderFloat3>("coastalFoamSheetCross",null,ShaderValue.From(dx),ShaderValue.From(dy),ShaderValue.From(slope));
        var face=g.Call<ShaderFloat3>("coastalFoamSheetCross",null,ShaderValue.From(dx),ShaderValue.From(dy),ShaderValue.From(g.Constant(Vector2.Zero)));
        // Smooth generated normals carry the filtered H gradient. Retain that
        // interpolation and add only the micro perturbation of the raster frame;
        // replacing it with the triangle face would expose grid facets again.
        Native("coastalFoamSheetDeltaNormal",ShaderValueType.Float3,ShaderSemantic.None,
            [new("v",ShaderValueType.Float3),new("face",ShaderValueType.Float3),new("fallback",ShaderValueType.Float3,ShaderSemantic.WorldNormal)],
            FiniteSurface("v")+"&&"+FiniteSurface("face")+"&&"+FiniteSurface("fallback")+"?"
            +"(dot(v,v)>1e-18&&dot(face,face)>1e-18&&dot(fallback,fallback)>1e-12?"
            +"normalize(fallback)+normalize(v)*(dot(v,fallback)<0.0?-1.0:1.0)-normalize(face)*(dot(face,fallback)<0.0?-1.0:1.0):fallback):float3(asfloat(2143289344))");
        var smoothed=g.Call<ShaderFloat3>("coastalFoamSheetDeltaNormal",null,ShaderValue.From(crossed),ShaderValue.From(face),ShaderValue.From(fallback));
        Native("coastalFoamSheetNormal",ShaderValueType.Float3,ShaderSemantic.WorldNormal,
            [new("v",ShaderValueType.Float3),new("fallback",ShaderValueType.Float3,ShaderSemantic.WorldNormal)],
            FiniteSurface("v")+"&&"+FiniteSurface("fallback")+"?"
            +"(dot(v,v)>1e-18?normalize(v)*(dot(v,fallback)<0.0?-1.0:1.0):"
            +"normalize(dot(fallback,fallback)>1e-12?fallback:float3(0.0,1.0,0.0))):float3(asfloat(2143289344))");
        return g.Call<ShaderFloat3>("coastalFoamSheetNormal",null,ShaderValue.From(smoothed),ShaderValue.From(fallback));
    }

    internal static ShaderExpr<ShaderFloat3> MaterialNormal(RenderShaderBuilder b,
        ShaderExpr<ShaderFloat3> rest,CoastalFoamLayerField field,
        ShaderExpr<ShaderFloat3> fallbackWorldNormal,OceanGeometryComposition water,
        ShaderExpr<ShaderFloat>? microHeight=null)
    {
        ArgumentNullException.ThrowIfNull(b);ArgumentNullException.ThrowIfNull(field);ArgumentNullException.ThrowIfNull(water);
        if(b.Kind!=RenderShaderKind.Material||rest.Semantic is not(ShaderSemantic.None or ShaderSemantic.WorldPosition)
            ||fallbackWorldNormal.Semantic!=ShaderSemantic.WorldNormal
            ||microHeight.HasValue&&microHeight.Value.Semantic!=ShaderSemantic.None)
            throw new InvalidOperationException("COASTAL_FOAM_LAYER_FRAGMENT_NORMAL_REQUIRED");
        var grid=water.Grid;
        if(grid.Width is <2 or >256||grid.Height is <2 or >512||(long)grid.Width*grid.Height>65536
            ||6L*(grid.Width-1)*(grid.Height-1)>196608||grid.Size!=ContinuousCrestRecipe.Grid.Size
            ||grid.Origin!=ContinuousCrestRecipe.Grid.Origin||water.Vertices.Extent!=grid.BufferExtent
            ||water.Vertices.Format!=RenderBufferFormat.Rgba32Float||water.Vertices.Lifetime!=RenderResourceLifetime.Retained)
            throw new InvalidOperationException("COASTAL_FOAM_LAYER_FRAGMENT_WATER_LAYOUT");
        var g=b.Graph;
        void Native(string name,ShaderValueType type,ShaderSemantic semantic,
            ShaderNativeParameter[] parameters,string expression)
        {
            int depth=0,openings=0;
            foreach(char c in expression)
            {
                if(c=='('){depth++;openings++;}
                else if(c==')'&&--depth<0)throw new InvalidOperationException("COASTAL_FOAM_LAYER_FRAGMENT_NATIVE_PARENTHESES:"+name);
            }
            if(depth!=0||openings>64||expression.Length>4096)
                throw new InvalidOperationException("COASTAL_FOAM_LAYER_FRAGMENT_NATIVE_BOUNDS:"+name);
            g.EnsureNative(new(name,type,semantic,parameters,expression,[ShaderStage.Fragment],["float32"])
                {Source=new("<CoastalFoamLayerGeometry.MaterialNormal>",Symbol:name)});
        }
        static string Finite(string value)=>"all((asuint("+value+")&2139095040)!=2139095040)";
        const string validUv="all((asuint(uv)&2139095040)!=2139095040)&&all(uv>=0.0)&&all(uv<=1.0)";
        // Invalid original UV receives finite safe addresses; the final desired
        // position still rejects it. Sampling at texel centres is nearest/clamp.
        Native(MaterialCellName,ShaderValueType.Float4,ShaderSemantic.None,
            [new("uv",ShaderValueType.Float2),new("cells",ShaderValueType.Float2)],
            validUv+"?float4(floor(clamp(uv*cells,float2(0.0),cells-1.0)),"
            +"clamp(uv*cells-floor(clamp(uv*cells,float2(0.0),cells-1.0)),float2(0.0),float2(1.0))):float4(0.0)");
        Native(MaterialTapName,ShaderValueType.Float2,ShaderSemantic.None,
            [new("cell",ShaderValueType.Float4),new("corner",ShaderValueType.Float),new("extent",ShaderValueType.Float2)],
            "((cell.xy+(corner==1.0?float2(0.0,1.0):(cell.z+cell.w<=1.0?"
            +"(corner==0.0?float2(0.0):float2(1.0,0.0)):(corner==0.0?float2(1.0,0.0):float2(1.0)))))*float2(2.0,1.0)+float2(0.5))/extent");
        Native(MaterialPositionName,ShaderValueType.Float3,ShaderSemantic.WorldPosition,
            [new("a",ShaderValueType.Float4),new("b",ShaderValueType.Float4),new("c",ShaderValueType.Float4),
                new("cell",ShaderValueType.Float4),new("uv",ShaderValueType.Float2),new("level",ShaderValueType.Float),new("micro",ShaderValueType.Float)],
            validUv+"&&"+Finite("a")+"&&"+Finite("b")+"&&"+Finite("c")+"&&"+Finite("cell")+"&&"+Finite("level")+"&&"+Finite("micro")
            +"&&level>=-0.004001&&level<=0.030001&&micro>=0.0&&micro<=0.0009001?"
            +"(cell.z+cell.w<=1.0?a.xyz*(1.0-cell.z-cell.w)+b.xyz*cell.w+c.xyz*cell.z:"
            +"a.xyz*(1.0-cell.w)+b.xyz*(1.0-cell.z)+c.xyz*(cell.z+cell.w-1.0))+float3(0.0,level+micro,0.0):float3(asfloat(2143289344))");
        const string cross="cross(ddx(p),ddy(p))";
        const string lengthSquared="dot("+cross+","+cross+")";
        Native(MaterialNormalName,ShaderValueType.Float3,ShaderSemantic.WorldNormal,
            [new("p",ShaderValueType.Float3,ShaderSemantic.WorldPosition),new("fallback",ShaderValueType.Float3,ShaderSemantic.WorldNormal)],
            Finite("p")+"&&"+Finite("fallback")+"&&"+Finite(cross)
            +"&&(asuint("+lengthSquared+")&2139095040)!=2139095040"
            +"&&(asuint(dot(fallback,fallback))&2139095040)!=2139095040?"
            +"("+lengthSquared+">1e-18?normalize("+cross+")*(dot("+cross+","
            +"(dot(fallback,fallback)>1e-12?fallback:float3(0.0,1.0,0.0)))<0.0?-1.0:1.0):"
            +"(dot(fallback,fallback)>1e-12?normalize(fallback):float3(0.0,1.0,0.0))):float3(asfloat(2143289344))");
        // One binding per material builder, including repeated helper calls.
        // Current generated coordinates are explicitly asserted to be World;
        // this helper is valid only for the identity water instance.
        var binding=materialWaterBindings.GetValue(b,_=>new(grid,water.Vertices,
            b.Buffer("coastalFoamCurrentWater",water.Vertices,TextureFilter.Nearest,TextureAddress.Clamp)));
        if(binding.Grid!=grid||!ReferenceEquals(binding.Vertices,water.Vertices))
            throw new InvalidOperationException("COASTAL_FOAM_LAYER_FRAGMENT_WATER_BINDING_CHANGED");
        var uv=ContinuousCrestRecipe.Parameter(b,rest);
        var cell=g.Call<ShaderFloat4>(MaterialCellName,null,ShaderValue.From(uv),
            ShaderValue.From(g.Constant(new Vector2(grid.Width-1,grid.Height-1))));
        var extent=g.Constant(new Vector2(water.Vertices.Extent.Width,water.Vertices.Extent.Height));
        ShaderExpr<ShaderFloat4> Read(int corner)=>g.Sample(binding.Sample,
            g.Call<ShaderFloat2>(MaterialTapName,null,ShaderValue.From(cell),
                ShaderValue.From(g.Constant((float)corner)),ShaderValue.From(extent)),g.Constant(0f));
        var desired=g.Call<ShaderFloat3>(MaterialPositionName,null,ShaderValue.From(Read(0)),ShaderValue.From(Read(1)),
            ShaderValue.From(Read(2)),ShaderValue.From(cell),ShaderValue.From(uv),ShaderValue.From(DisplayLevel(b,field,field.Read(b,rest))),ShaderValue.From(microHeight??g.Constant(0f)));
        return g.Call<ShaderFloat3>(MaterialNormalName,null,ShaderValue.From(desired),ShaderValue.From(fallbackWorldNormal));
    }

    private static ShaderExpr<ShaderFloat> Support(RenderShaderBuilder b,ShaderExpr<ShaderFloat4> address,
        CoastalFoamLayerField field)
    {
        var g=b.Graph;
        // This independent flat Fold is the deliberately coarse whole-cell test.
        // It does not certify that nine probes find every subcell fine fragment.
        return g.FoldRange(9,g.Constant(0f),(index,current)=>
        {
            var probe=g.Call<ShaderFloat4>(ProbeName,null,ShaderValue.From(index));
            var rest=Rest(b,address,g.Component(probe,0),g.Component(probe,1));
            return g.Max(current,g.Component(field.Read(b,rest),0));
        });
    }

    /// <summary>Same cell activity for the Motion birth/retirement gate. A new
    /// activity after an underground record must reject that previous World.</summary>
    internal static ShaderExpr<ShaderFloat> CellSupport(RenderShaderBuilder b,
        ShaderExpr<ShaderFloat> vertexIndex,CoastalFoamLayerField field)
    {
        Validate(b,vertexIndex,field);
        Ensure(b);
        return Support(b,Address(b,vertexIndex),field);
    }

    private static void Validate(RenderShaderBuilder b,ShaderExpr<ShaderFloat> index,CoastalFoamLayerField field)
    {
        ArgumentNullException.ThrowIfNull(b);ArgumentNullException.ThrowIfNull(field);
        if(b.Kind!=RenderShaderKind.Compute||index.Semantic!=ShaderSemantic.None)
            throw new InvalidOperationException("COASTAL_FOAM_LAYER_NUMERICAL_COMPUTE_REQUIRED");
        if(CoastalFoamLayerField.Origin!=new Vector2(-11,-1)||CoastalFoamLayerField.Size!=new Vector2(16,6)
            ||BreakerFoamGeometry.GroupCount!=8||BreakerFoamGeometry.AttachedShells!=54
            ||BreakerFoamGeometry.GroupCount*BreakerFoamGeometry.AttachedShells!=Columns*Rows
            ||BreakerFoamGeometry.VerticesPerPart!=72||BreakerFoamGeometry.PartsPerGroup!=58)
            throw new InvalidOperationException("COASTAL_FOAM_LAYER_FIXED_LAYOUT_REQUIRED");
    }

    internal static (ShaderExpr<ShaderFloat3> Position,ShaderExpr<ShaderFloat3> Normal) Shape(
        RenderShaderBuilder b,ShaderExpr<ShaderFloat> vertexIndex,OceanGeometryComposition water,
        CoastalFoamLayerField field)
    {
        Validate(b,vertexIndex,field);ArgumentNullException.ThrowIfNull(water);Ensure(b);
        var g=b.Graph;
        ShaderExpr<ShaderFloat> F(float x)=>g.Constant(x);
        var up=g.Constant(Vector3.UnitY);var xAxis=g.Constant(Vector3.UnitX);var zAxis=g.Constant(Vector3.UnitZ);
        ShaderExpr<ShaderFloat3> Unit(ShaderExpr<ShaderFloat3> value,ShaderExpr<ShaderFloat3> fallback)
            =>g.Call<ShaderFloat3>(UnitName,null,ShaderValue.From(value),ShaderValue.From(fallback));
        ShaderExpr<ShaderFloat3> Cross(ShaderExpr<ShaderFloat3> a,ShaderExpr<ShaderFloat3> c)
        {
            var ax=g.Dot(a,xAxis);var ay=g.Dot(a,up);var az=g.Dot(a,zAxis);
            var cx=g.Dot(c,xAxis);var cy=g.Dot(c,up);var cz=g.Dot(c,zAxis);
            return g.Add(g.Add(g.Scale(xAxis,g.Subtract(g.Multiply(ay,cz),g.Multiply(az,cy))),
                g.Scale(up,g.Subtract(g.Multiply(az,cx),g.Multiply(ax,cz)))),
                g.Scale(zAxis,g.Subtract(g.Multiply(ax,cy),g.Multiply(ay,cx))));
        }
        ShaderExpr<ShaderFloat> Level(ShaderExpr<ShaderFloat4> record)
            =>DisplayLevel(b,field,record);
        if(water.Grid.Width<2||water.Grid.Height<2||water.Vertices.Extent!=water.Grid.BufferExtent)
            throw new InvalidOperationException("COASTAL_FOAM_LAYER_WATER_LAYOUT_REQUIRED");
        if(water.Vertices.Format!=RenderBufferFormat.Rgba32Float
            ||water.Vertices.Extent!=water.Grid.BufferExtent
            ||water.Vertices.Lifetime!=RenderResourceLifetime.Retained)
            throw new InvalidOperationException("COASTAL_FOAM_LAYER_CURRENT_WATER_LAYOUT");
        // SampleRenderedSurface registers a new named Buffer on every invocation.
        // Own exactly one binding here and share it across all five point reads.
        var waterBuffer=b.Buffer("coastalLayerWater",water.Vertices,TextureFilter.Nearest,TextureAddress.Clamp);
        void WaterNative(string name,ShaderValueType type,ShaderNativeParameter[] parameters,string expression)
            =>g.EnsureNative(new(name,type,ShaderSemantic.None,parameters,expression,[ShaderStage.Compute],["float32"])
                {Source=new("<CoastalFoamLayerGeometry>",Symbol:name)});
        const string validUv="all((asuint(uv)&2139095040)!=2139095040)&&all(uv>=0.0)&&all(uv<=1.0)";
        WaterNative(WaterCellName,ShaderValueType.Float4,
            [new("uv",ShaderValueType.Float2),new("cells",ShaderValueType.Float2)],
            validUv+"?float4(floor(clamp(uv*cells,float2(0.0),cells-1.0)),"
            +"clamp(uv*cells-floor(clamp(uv*cells,float2(0.0),cells-1.0)),float2(0.0),float2(1.0))):float4(0.0)");
        WaterNative(WaterPositionName,ShaderValueType.Float3,
            [new("a",ShaderValueType.Float4),new("b",ShaderValueType.Float4),new("c",ShaderValueType.Float4),
                new("cell",ShaderValueType.Float4),new("uv",ShaderValueType.Float2)],
            validUv+"&&all((asuint(a)&2139095040)!=2139095040)&&all((asuint(b)&2139095040)!=2139095040)"
            +"&&all((asuint(c)&2139095040)!=2139095040)&&all((asuint(cell)&2139095040)!=2139095040)?"
            +"(cell.z+cell.w<=1.0?a.xyz*(1.0-cell.z-cell.w)+b.xyz*cell.w+c.xyz*cell.z:"
            +"a.xyz*(1.0-cell.w)+b.xyz*(1.0-cell.z)+c.xyz*(cell.z+cell.w-1.0)):float3(asfloat(2143289344))");
        var waterCells=g.Constant(new Vector2(water.Grid.Width-1,water.Grid.Height-1));
        ShaderExpr<ShaderFloat2> Pair(ShaderExpr<ShaderFloat> x,ShaderExpr<ShaderFloat> z)
            =>g.Add(g.Scale(g.Constant(Vector2.UnitX),x),g.Scale(g.Constant(Vector2.UnitY),z));
        ShaderExpr<ShaderFloat3> Water(ShaderExpr<ShaderFloat3> restPoint)
        {
            var uv=ContinuousCrestRecipe.Parameter(b,restPoint);
            var cell=g.Call<ShaderFloat4>(WaterCellName,null,ShaderValue.From(uv),ShaderValue.From(waterCells));
            var cx=g.Component(cell,0);var cz=g.Component(cell,1);
            var upper=g.Less(F(1),g.Add(g.Component(cell,2),g.Component(cell,3)));
            ShaderExpr<ShaderFloat4> Read(int corner)
            {
                var ox=corner==1?F(0):corner==2?F(1):g.Select(upper,F(1),F(0));
                var oz=corner==1?F(1):corner==0?F(0):g.Select(upper,F(1),F(0));
                // Safe Cell returns zero for invalid UV before any integer load.
                // The final Position Native still rejects that original invalid UV.
                var texel=Pair(g.Scale(g.Add(cx,ox),F(2)),g.Add(cz,oz));
                return g.LoadBufferTexel(waterBuffer,texel);
            }
            return g.Call<ShaderFloat3>(WaterPositionName,null,ShaderValue.From(Read(0)),ShaderValue.From(Read(1)),
                ShaderValue.From(Read(2)),ShaderValue.From(cell),ShaderValue.From(uv));
        }

        var address=Address(b,vertexIndex);
        var u=g.Component(address,0);var across=g.Component(address,1);var side=g.Component(address,2);
        var active=g.Less(F(MinimumLiveDensity),Support(b,address,field));
        var rest=Rest(b,address,u,across);
        float dx=CoastalFoamLayerField.Size.X/(CoastalFoamLayerField.Extent.Width-1);
        float dz=CoastalFoamLayerField.Size.Y/(CoastalFoamLayerField.Extent.Height-1);
        var xp=g.Add(rest,g.Scale(xAxis,F(dx)));var xm=g.Subtract(rest,g.Scale(xAxis,F(dx)));
        var zp=g.Add(rest,g.Scale(zAxis,F(dz)));var zm=g.Subtract(rest,g.Scale(zAxis,F(dz)));
        var record=field.Read(b,rest);
        var hx=g.Scale(g.Subtract(Level(field.Read(b,xp)),Level(field.Read(b,xm))),F(.5f/dx));
        var hz=g.Scale(g.Subtract(Level(field.Read(b,zp)),Level(field.Read(b,zm))),F(.5f/dz));
        var surface=Water(rest);
        var tx=g.Add(g.Scale(g.Subtract(Water(xp),Water(xm)),F(.5f/dx)),g.Scale(up,hx));
        var tz=g.Add(g.Scale(g.Subtract(Water(zp),Water(zm)),F(.5f/dz)),g.Scale(up,hz));
        var topNormal=Unit(Cross(tz,tx),up);
        var transverse=Unit(tz,zAxis);var longitudinal=Unit(tx,xAxis);
        var bottomNormal=Unit(g.Add(g.Scale(topNormal,F(-1)),
            g.Scale(transverse,g.Scale(g.Subtract(g.Scale(across,F(2)),F(1)),F(.35f)))),g.Scale(topNormal,F(-1)));
        var top=g.Less(side,F(6.5f));
        var livePosition=g.Add(surface,g.Scale(up,g.Select(top,Level(record),F(-.006f))));
        // Keep the same field-derived normal on the entire upper surface, also
        // at shared cell ends. Only lower/fan vertices use longitudinal fallback.
        var lowerNormal=g.Select(g.Less(u,F(.001f)),g.Scale(longitudinal,F(-1)),
            g.Select(g.Less(F(.999f),u),longitudinal,bottomNormal));
        var liveNormal=g.Select(top,topNormal,lowerNormal);
        var radialCos=g.Subtract(g.Scale(across,F(2)),F(1));
        var radialSin=g.Multiply(g.Select(top,F(1),F(-1)),
            g.Pow(g.Max(g.Subtract(F(1),g.Multiply(radialCos,radialCos)),F(0)),F(.5f)));
        var retired=g.Add(Rest(b,address,F(.5f),F(.5f)),
            g.Add(g.Add(g.Scale(xAxis,g.Scale(g.Subtract(u,F(.5f)),F(.0012f))),
                g.Scale(up,g.Add(F(-5),g.Scale(radialSin,F(.0003f))))),g.Scale(zAxis,g.Scale(radialCos,F(.0003f)))));
        // Whole-cell retirement is an absolute tiny closed shell. Individual pore
        // vertices never travel to -5m and therefore cannot produce tall white walls.
        return(g.Select(active,livePosition,retired),g.Select(active,liveNormal,up));
    }
}
