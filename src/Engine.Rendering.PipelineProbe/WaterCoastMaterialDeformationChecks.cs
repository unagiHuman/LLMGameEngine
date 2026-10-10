using System.Globalization;
using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

/// <summary>Focused quotient-map/SVD and appearance checks. Does not rerun the accepted B2 transport suite.</summary>
public static class WaterCoastMaterialDeformationChecks
{
    private const int N = 8;
    private sealed record Result(string Name, bool Passed, string Detail);
    private sealed class Receipt
    {
        internal readonly List<Result> Checks = [];
        internal readonly List<ForwardNativeResources> Teardowns = [];
        internal readonly Dictionary<string, double> Measurements = new(StringComparer.Ordinal);
        internal void Check(string name, bool ok, string detail)
        { Checks.Add(new(name, ok, detail)); if (!ok) throw new RenderContractException("VERIFY_FOAM_DEFORMATION_" + name); }
        internal void Reject(string name, Action action, string code)
        {
            try { action(); }
            catch (RenderContractException e) { Check(name, e.Code == code, e.Code + "; expected=" + code); return; }
            catch (ShaderBuildException e) { Check(name, e.Diagnostic.Code == code, e.Diagnostic.Code + "; expected=" + code); return; }
            Check(name, false, "Invalid input was accepted.");
        }
        internal void Applied(RenderAuthoringApplyResult a)
        { if (a.Application?.CandidateTeardown is {} c) Teardowns.Add(c); if (a.Application?.PreviousTeardown is {} p) Teardowns.Add(p); }
    }
    public static int Run(string root, string shaders, string output, bool gpu)
        => RunCore(root, shaders, output, gpu, false);
    /// <summary>Only the changed near-isotropic SVD and its representative map/detail contracts; no old live transport sequence.</summary>
    public static int RunFocusedIsotropic(string root, string shaders, string output, bool gpu)
        => RunCore(root, shaders, output, gpu, true);
    private static int RunCore(string root, string shaders, string output, bool gpu, bool isotropicOnly)
    {
        output = Path.GetFullPath(output); if (Directory.Exists(output) || File.Exists(output)) return 2;
        Directory.CreateDirectory(output); var r = new Receipt(); string? failure = null;
        try { if (isotropicOnly) CpuIsotropic(r); else Cpu(r); if (gpu) Gpu(root, shaders, output, r, isotropicOnly); } catch (Exception e) { failure = e.ToString(); Console.Error.WriteLine(e); }
        using var stream = File.Create(Path.Combine(output, "report.json")); using var w = new Utf8JsonWriter(stream, new() { Indented = true });
        w.WriteStartObject(); w.WriteNumber("schemaVersion", 1); w.WriteString("status", failure is null ? "passed" : "failed");
        w.WriteString("scope", isotropicOnly
            ? "Changed stable near-isotropic float32 SVD only, with eight representative synthetic material-map/detail fields, strict singular-value order, one invalid appearance candidate and reclamation. No old live transport time/stop/reverse sequence; no reference quality, simulation strain or stable60 certification."
            : "Explicit Clear-plane premultiplied material map quotient derivatives/SVD and age/elongation appearance. Synthetic finite fields and one minimal live History. Tiny Windows CoreCLR GPU1; no old 104 suite, reference quality, individual particle identity, simulation strain or stable60 certification.");
        w.WriteString("gpuStatus", gpu ? failure is null ? "passed" : "failed" : "not-requested"); w.WriteString("failure", failure); w.WriteNumber("checkCount", r.Checks.Count);
        w.WriteStartArray("checks"); foreach (var c in r.Checks) { w.WriteStartObject(); w.WriteString("name", c.Name); w.WriteBoolean("passed", c.Passed); w.WriteString("detail", c.Detail); w.WriteEndObject(); } w.WriteEndArray();
        w.WriteStartObject("measurements"); foreach (var p in r.Measurements) w.WriteNumber(p.Key, p.Value); w.WriteEndObject();
        w.WriteStartArray("teardowns"); foreach (var t in r.Teardowns) { w.WriteStartObject(); w.WriteNumber("created", t.Created); w.WriteNumber("destroyed", t.Destroyed); w.WriteNumber("live", t.Live); w.WriteNumber("allocationBytes", t.AllocationBytes); w.WriteEndObject(); } w.WriteEndArray(); w.WriteEndObject();
        Console.WriteLine((failure is null ? "passed " : "failed ") + Path.Combine(output, "report.json")); return failure is null ? 0 : 1;
    }
    private static readonly WaterCoastMaterialOptions MaterialOptions = new()
    { Coast = new() { ExportFlowField = true, Foam = new() { Resolution = N, Origin = new(-2, 0, -2), Size = new(4), Boundary = WaterFoamBoundary.Clear, MaximumFlowSpeed = 4 } }, MaximumMaterialCoordinateMagnitude = 64 };
    private static readonly WaterCoastMaterialDeformationOptions DeformationOptions = new();
    private static readonly WaterFoamMaterialDeformationDetailOptions DetailOptions = new()
    { Detail = new() { PatchWorldSize = 1, BubbleWorldSize = .5f, AgeErosionStartSeconds = 10, AgeErosionEndSeconds = 20 } };
    private static readonly FoamDetailTexture FineTexture = FoamDetailTexture.Create(32);
    private static readonly FoamDetailTexture ConstantTexture = ConstantDetail();
    private static FoamDetailTexture ConstantDetail()
    {
        var pixels = new byte[32 * 32 * 4]; for (int i = 0; i < pixels.Length; i += 4) { pixels[i] = 153; pixels[i + 1] = 204; pixels[i + 3] = 255; }
        return FoamDetailTexture.Load(ForwardTexturePayload.Encode(new(32, 32, pixels, TextureColorSpace.Data, TextureFilter.Linear, TextureAddress.Repeat, generateMips: true)));
    }
    private sealed record Case(string Name, Vector4 Matrix, Vector4 Mass, Vector4 Control, bool CompareNearMip = true);
    // Matrix=(dU/dx,dU/dy,dV/dx,dV/dy); Mass=(q0,dq/dx,dq/dy,mode); Control=(age,shiftU,shiftV,reserved).
    private static readonly Case[] Cases = [
        new("identity",new(1,0,0,1),new(.5f,0,0,0),new(.5f,0,0,0)),
        new("stretch",new(.5f,0,0,1),new(.5f,0,0,0),new(.5f,0,0,0)),
        new("compression",new(2,0,0,1),new(.5f,0,0,0),new(.5f,0,0,0)),
        new("shear",new(1,.5f,0,1),new(.5f,0,0,0),new(.5f,0,0,0),false),
        new("rotation",new(0,-1,1,0),new(.5f,0,0,0),new(.5f,0,0,0)),
        new("variable-coverage",new(1,.5f,-.25f,1),new(.3f,.04f,.03f,0),new(.5f,0,0,0),false),
        new("missing-support",new(1,0,0,1),new(.5f,0,0,1),new(.5f,0,0,0),false),
        new("thin-support-transition",new(.5f,0,0,1),new(.0015f,0,0,0),new(4,0,0,0),false),
        new("empty",new(1,0,0,1),new(0,0,0,0),new(.5f,0,0,0)),
        new("uncompleted-finite-mass",new(1,0,0,1),new(.5f,0,0,4),new(.5f,0,0,0)),
        new("mixed-completed-clocks",new(1,0,0,1),new(.5f,0,0,5),new(.5f,0,0,0)),
        new("fold",new(-1,0,0,1),new(.5f,0,0,0),new(.5f,0,0,0)),
        new("singular",new(0,0,0,1),new(.5f,0,0,0),new(.5f,0,0,0)),
        new("gradient-bound",new(9,0,0,1),new(.5f,0,0,0),new(.5f,0,0,0)),
        new("operator-gradient-bound",new(6,6,0,6),new(.5f,0,0,0),new(.5f,0,0,0)),
        new("stretch-bound",new(.1f,0,0,1),new(.5f,0,0,0),new(.5f,0,0,0),false),
        new("young-long-patch",new(.25f,0,0,1),new(.5f,0,0,0),new(.5f,0,0,0)),
        new("old-long-patch",new(.25f,0,0,1),new(.5f,0,0,0),new(4,0,0,0)),
        new("old-identity-patch",new(1,0,0,1),new(.5f,0,0,0),new(4,0,0,0)),
        new("near-isotropic-decimal",new(.999944746f,-.000007053f,-.000038023f,1.000008106f),new(.5f,0,0,0),new(.5f,0,0,0),false),
        new("isotropic-decimal",new(.7076600194f,0,0,.7076600194f),new(.5f,0,0,0),new(.5f,0,0,0),false)];
    private static readonly string[] IsotropicCaseNames = ["near-isotropic-decimal", "isotropic-decimal", "stretch", "shear", "variable-coverage", "thin-support-transition", "operator-gradient-bound", "fold"];
    // All interpolated interior fractions are binary exact, so hardware filtering precision cannot excuse gradient errors.
    private static readonly Vector2[] ReadUvs = [new(3.125f / N,3.25f / N),new(4.125f / N,4.375f / N),new(.5f/N,.5f/N),new(0,.25f),new(1,.5f),new(1.1f,.2f),new(.95f,.6875f)];
    private readonly record struct Knot(double Q, double AgeMoment, double UMoment, double VMoment, double Clock = 0, double Wet = 0, double Valid = 1, double Reserved = 0);
    private sealed record Expected(double[] Material, double[] Gradient, double[] Metrics);
    private static Knot[] Knots(Case c)
    {
        var field = new Knot[N * N]; for (int y = 0; y < N; y++) for (int x = 0; x < N; x++)
        {
            double px = (x + .5) * .5, py = (y + .5) * .5;
            double q = c.Mass.X + c.Mass.Y * px + c.Mass.Z * py; if (c.Mass.W == 1 && x == 2 && y == 2) q = 0;
            double u = c.Matrix.X * px + c.Matrix.Y * py + c.Control.Y, v = c.Matrix.Z * px + c.Matrix.W * py + c.Control.Z;
            field[y * N + x] = new(q, q * c.Control.X, q * u, q * v, Clock:c.Mass.W==5&&x==2&&y==2?.25:0,
                Valid:c.Mass.W==4?0:1,Reserved:c.Mass.W == 3 ? 1 : 0);
        }
        return field;
    }
    private static Expected Oracle(Knot[] knots, Vector2 uv)
    {
        double rawX = uv.X * N - .5, rawY = uv.Y * N - .5, sx = Math.Clamp(rawX, 0, N - 1), sy = Math.Clamp(rawY, 0, N - 1);
        int x = (int)Math.Floor(sx), y = (int)Math.Floor(sy); double fx = sx - x, fy = sy - y;
        Knot[] p = [knots[y*N+x],knots[y*N+Math.Min(x+1,N-1)],knots[Math.Min(y+1,N-1)*N+x],knots[Math.Min(y+1,N-1)*N+Math.Min(x+1,N-1)]];
        for(int i=0;i<p.Length;i++)if(p[i].Valid!=1)p[i]=p[i] with{Q=0,AgeMoment=0,UMoment=0,VMoment=0};
        double Mix(Func<Knot,double> f) => (f(p[0])*(1-fx)+f(p[1])*fx)*(1-fy)+(f(p[2])*(1-fx)+f(p[3])*fx)*fy;
        double Dx(Func<Knot,double> f) => ((f(p[1])-f(p[0]))*(1-fy)+(f(p[3])-f(p[2]))*fy)*2;
        double Dy(Func<Knot,double> f) => ((f(p[2])-f(p[0]))*(1-fx)+(f(p[3])-f(p[1]))*fx)*2;
        double q=Mix(k=>k.Q), a=Mix(k=>k.AgeMoment), u=Mix(k=>k.UMoment), v=Mix(k=>k.VMoment);
        bool inside=uv.X>=0&&uv.Y>=0&&uv.X<1&&uv.Y<1;
        double[] material=inside&&q>MaterialOptions.MinimumLiveCoverage?[q,a/q,u/q,v/q]:[0,0,0,0];
        double[] gradient=[1,0,0,1], metrics=[1,1,1,0];
        double support=p.Min(k=>k.Q);
        if (rawX<=0||rawY<=0||rawX>=N-1||rawY>=N-1||support<=DeformationOptions.MinimumSupportCoverage||p.Any(k=>k.Clock!=p[0].Clock)) return new(material,gradient,metrics);
        double qx=Dx(k=>k.Q),qy=Dy(k=>k.Q); double[] g=[(Dx(k=>k.UMoment)*q-u*qx)/(q*q),(Dy(k=>k.UMoment)*q-u*qy)/(q*q),(Dx(k=>k.VMoment)*q-v*qx)/(q*q),(Dy(k=>k.VMoment)*q-v*qy)/(q*q)];
        double det=g[0]*g[3]-g[1]*g[2], trace=g.Sum(z=>z*z);
        if (!(det>0)) return new(material,gradient,metrics);
        double hi=Math.Sqrt((trace+Math.Sqrt(Math.Max(0,trace*trace-4*det*det)))*.5),lo=det/hi,stretch=1/lo;
        if (!(lo>0)||hi>DeformationOptions.MaximumGradient||stretch>DeformationOptions.MaximumStretch) return new(material,gradient,metrics);
        double confidence=Smooth(DeformationOptions.MinimumSupportCoverage,2*DeformationOptions.MinimumSupportCoverage,support);
        return new(material,g,[hi,lo,stretch,confidence]);
    }
    private static void Cpu(Receipt r)
    {
        DeformationOptions.Validate();
        r.Reject("negative-support",()=> (DeformationOptions with{MinimumSupportCoverage=-1}).Validate(),"WATER_COAST_MATERIAL_DEFORMATION_OPTIONS");
        r.Reject("zero-support",()=> (DeformationOptions with{MinimumSupportCoverage=0}).Validate(),"WATER_COAST_MATERIAL_DEFORMATION_OPTIONS");
        r.Reject("over-support-envelope",()=> (DeformationOptions with{MinimumSupportCoverage=.51f}).Validate(),"WATER_COAST_MATERIAL_DEFORMATION_OPTIONS");
        r.Reject("nonfinite-gradient",()=> (DeformationOptions with{MaximumGradient=float.NaN}).Validate(),"WATER_COAST_MATERIAL_DEFORMATION_OPTIONS");
        r.Reject("invalid-stretch",()=> (DeformationOptions with{MaximumStretch=.5f}).Validate(),"WATER_COAST_MATERIAL_DEFORMATION_OPTIONS");
        r.Reject("over-public-gradient-envelope",()=> (DeformationOptions with{MaximumGradient=17}).Validate(),"WATER_COAST_MATERIAL_DEFORMATION_OPTIONS");
        r.Reject("over-public-stretch-envelope",()=> (DeformationOptions with{MaximumStretch=17}).Validate(),"WATER_COAST_MATERIAL_DEFORMATION_OPTIONS");
        var identity=Oracle(Knots(Cases[0]),ReadUvs[0]); var stretch=Oracle(Knots(Cases[1]),ReadUvs[0]); var rotation=Oracle(Knots(Cases[4]),ReadUvs[0]);
        r.Check("independent-affine-svd-identities", Error(identity.Gradient,[1,0,0,1])<1e-12&&Error(stretch.Metrics,[1,.5,2,1])<1e-12&&Error(rotation.Metrics,[1,1,1,1])<1e-12,"Independent quotient/SVD oracle reproduces identity, twofold physical elongation and rigid map rotation.");
        var variable=Knots(Cases[5]); var e=Oracle(variable,ReadUvs[0]); const float h=1f/65536;
        var xp=Oracle(variable,ReadUvs[0]+new Vector2(h,0)).Material; var xm=Oracle(variable,ReadUvs[0]-new Vector2(h,0)).Material;
        var yp=Oracle(variable,ReadUvs[0]+new Vector2(0,h)).Material; var ym=Oracle(variable,ReadUvs[0]-new Vector2(0,h)).Material;
        double[] difference=[(xp[2]-xm[2])/(8*h),(yp[2]-ym[2])/(8*h),(xp[3]-xm[3])/(8*h),(yp[3]-ym[3])/(8*h)];
        r.Check("independent-variable-mass-quotient-difference",Error(e.Gradient,difference)<1e-8&&Error(e.Gradient,[1,.5,-.25,1])>.0001,"Differentiate decoded bilinear moments, not an independently interpolated affine coordinate slope.");
        var thin=Oracle(Knots(Cases.Single(c=>c.Name=="thin-support-transition")),ReadUvs[0]);
        r.Check("independent-soft-support-confidence",Math.Abs(thin.Metrics[3]-.5)<1e-6&&Math.Abs(thin.Gradient[0]-.5)<1e-12,
            "A supported thin cohort retains its quotient map with continuous confidence; uncertainty is not interpreted as a binary state.");
        var resources=new ColorPipelineBuilder(); var field=resources.StorageBuffer("synthetic",new(2*N,N));
        var b=new RenderShaderBuilder(RenderShaderKind.Compute); var world=b.Graph.Constant(new Vector3(-.4375f,0,-.375f),ShaderSemantic.WorldPosition);
        var d=WaterFoamAuthoring.SampleMaterialDeformation(b,field,world,MaterialOptions,DeformationOptions);
        _=WaterFoamAuthoring.SampleMaterialDeformation(b,field,world,MaterialOptions,DeformationOptions);
        var program=b.BuildComputePair("deformationCpu",new("gradient",d.Gradient),new("metrics",d.Metrics)).Program;
        var generatedReader=ComputeShaderAuthoring.Generate(program);Budget(r,"cpuRepeatedReader",program,generatedReader);
        r.Check("public-reader-native-and-binding-budget",generatedReader.Success&&program.NativeFunctions.Length<=ShaderGraphBuilder.MaximumNativeFunctions&&program.Resources.Length==1,"Repeated same-field binding shares the public retained numerical resource without adding History or a new IR schema.");
        r.Check("reader-owned-ir-roundtrip",ShaderProgram.ParseJson(program.CanonicalJson).CanonicalJson==program.CanonicalJson,"The public four-tap quotient reader retains the existing owned IR.");
        var integrated=AppearanceShader(field).Program;var generatedIntegrated=ComputeShaderAuthoring.Generate(integrated);Budget(r,"cpuIntegratedAppearance",integrated,generatedIntegrated);
        r.Check("integrated-appearance-generation-budget",generatedIntegrated.Success&&integrated.NativeFunctions.Length<=ShaderGraphBuilder.MaximumNativeFunctions&&integrated.Nodes.Length<=ShaderGraphBuilder.MaximumNodes,
            "The actual GPU appearance pair is generated on CPU, including quotient/SVD and three detail responses; no GPU or Cook is needed to inspect its code budget.");
        r.Reject("wrong-field-extent",()=>Read(new ColorPipelineBuilder().StorageBuffer("wrong",new(N,N))),"WATER_COAST_MATERIAL_FIELD");
        r.Reject("wrong-world-semantic",()=>{var q=new RenderShaderBuilder(RenderShaderKind.Compute); WaterFoamAuthoring.SampleMaterialDeformation(q,field,q.Graph.Constant(Vector3.Zero),MaterialOptions);},"WATER_COAST_MATERIAL_WORLD");
        r.Reject("foreign-world-owner",()=>{var q=new RenderShaderBuilder(RenderShaderKind.Compute);var other=new RenderShaderBuilder(RenderShaderKind.Compute);WaterFoamAuthoring.SampleMaterialDeformation(q,field,other.Graph.Constant(Vector3.Zero,ShaderSemantic.WorldPosition),MaterialOptions);},"WATER_COAST_MATERIAL_WORLD");
        r.Reject("same-prefix-field-conflict",()=>{var q=new RenderShaderBuilder(RenderShaderKind.Compute);var w=q.Graph.Constant(Vector3.Zero,ShaderSemantic.WorldPosition);WaterFoamAuthoring.SampleMaterialDeformation(q,field,w,MaterialOptions);WaterFoamAuthoring.SampleMaterialDeformation(q,resources.StorageBuffer("second",new(2*N,N)),w,MaterialOptions);},"WATER_COAST_MATERIAL_BINDING_CONFLICT");
        void Read(RenderStorageBuffer f){var q=new RenderShaderBuilder(RenderShaderKind.Compute);WaterFoamAuthoring.SampleMaterialDeformation(q,f,q.Graph.Constant(Vector3.Zero,ShaderSemantic.WorldPosition),MaterialOptions);}
        DetailCpu(r);
    }
    private static void CpuIsotropic(Receipt r)
    {
        var near=Oracle(Knots(Cases.Single(c=>c.Name=="near-isotropic-decimal")),ReadUvs[0]);
        var equal=Oracle(Knots(Cases.Single(c=>c.Name=="isotropic-decimal")),ReadUvs[0]);
        r.Check("independent-near-isotropic-ordered-svd",near.Metrics[0]>=near.Metrics[1]&&equal.Metrics[0]>=equal.Metrics[1]
            &&Math.Abs(near.Metrics[1]*near.Metrics[2]-1)<1e-12&&Math.Abs(equal.Metrics[0]-.7076600194f)<1e-10,
            "Independent double quotient/SVD uses real decimal nearly equal singular values; exact ordering is an API contract, not an error tolerance.");
        r.Reject("isotropic-invalid-support",()=> (DeformationOptions with{MinimumSupportCoverage=0}).Validate(),"WATER_COAST_MATERIAL_DEFORMATION_OPTIONS");
        var resources=new ColorPipelineBuilder();var field=resources.StorageBuffer("synthetic",new(2*N,N));
        var integrated=AppearanceShader(field).Program;var generated=ComputeShaderAuthoring.Generate(integrated);Budget(r,"cpuIntegratedAppearance",integrated,generated);
        r.Check("isotropic-integrated-generation-budget",generated.Success&&integrated.NativeFunctions.Length<=ShaderGraphBuilder.MaximumNativeFunctions&&integrated.Nodes.Length<=ShaderGraphBuilder.MaximumNodes,
            "The actual raw sampler plus three detail responses fit the unchanged Native32/node budgets.");
        r.Reject("isotropic-foreign-world-owner",()=>{var q=new RenderShaderBuilder(RenderShaderKind.Compute);var other=new RenderShaderBuilder(RenderShaderKind.Compute);WaterFoamAuthoring.SampleMaterialDeformation(q,field,other.Graph.Constant(Vector3.Zero,ShaderSemantic.WorldPosition),MaterialOptions);},"WATER_COAST_MATERIAL_WORLD");
        r.Reject("isotropic-detail-bound-input",()=>{var q=new RenderShaderBuilder(RenderShaderKind.Compute);WaterFoamDetailAuthoring.Bind(q,ConstantTexture).SampleDeformedMaterialCoverage(Literal(q.Graph,new(1,0,0,1),new(17,1,1,1)),q.Graph.Constant(.01f),DetailOptions);},"WATER_FOAM_DEFORMATION_DETAIL_INPUT");
    }
    private static void DetailCpu(Receipt r)
    {
        DetailOptions.Validate();
        r.Reject("invalid-split-stretch-range",()=> (DetailOptions with{SplitStretchEnd=DetailOptions.SplitStretchStart}).Validate(),"WATER_FOAM_DEFORMATION_DETAIL_OPTIONS");
        r.Reject("invalid-split-age-range",()=> (DetailOptions with{SplitAgeStartSeconds=-1}).Validate(),"WATER_FOAM_DEFORMATION_DETAIL_OPTIONS");
        r.Reject("invalid-split-loss",()=> (DetailOptions with{MaximumSplitCoverageLoss=1.1f}).Validate(),"WATER_FOAM_DEFORMATION_DETAIL_OPTIONS");
        var b=new RenderShaderBuilder(RenderShaderKind.Compute);var g=b.Graph;var d=Literal(g,new(1,0,0,1),new(1,1,1,1));
        var v=WaterFoamDetailAuthoring.Bind(b,ConstantTexture).SampleDeformedMaterialCoverage(d,g.Constant(.01f),DetailOptions);
        var p=b.Build("deformedDetailCpu",g.Compose(g.Constant(Vector3.Zero),v)).Program;
        var generatedDetail=ComputeShaderAuthoring.Generate(p);Budget(r,"cpuStandaloneDetail",p,generatedDetail);
        r.Check("deformed-detail-two-taps-and-owned-ir",generatedDetail.Success&&p.Nodes.Count(n=>n.Operation=="Sample2D")==2&&p.NativeFunctions.Length<=ShaderGraphBuilder.MaximumNativeFunctions&&ShaderProgram.ParseJson(p.CanonicalJson).CanonicalJson==p.CanonicalJson,"Material metres are retained; the map changes explicit footprint and splitting only, with two owned texture taps.");
        Invalid("constant-metric-envelope",new(1,0,0,1),new(17,1,1,1),"WATER_FOAM_DEFORMATION_DETAIL_INPUT");
        Invalid("constant-gradient-envelope",new(17,0,0,1),new(1,1,1,0),"WATER_FOAM_DEFORMATION_DETAIL_INPUT");
        r.Reject("detail-foreign-metrics",()=>{var q=new RenderShaderBuilder(RenderShaderKind.Compute);var other=new RenderShaderBuilder(RenderShaderKind.Compute);var a=Literal(q.Graph,new(1,0,0,1),new(1,1,1,1)) with{Metrics=other.Graph.Constant(new Vector4(1,1,1,1))};WaterFoamDetailAuthoring.Bind(q,ConstantTexture).SampleDeformedMaterialCoverage(a,q.Graph.Constant(.01f),DetailOptions);},"SHADER_GRAPH_OWNER");
        void Invalid(string name,Vector4 gradient,Vector4 metrics,string code)=>r.Reject(name,()=>{var q=new RenderShaderBuilder(RenderShaderKind.Compute);WaterFoamDetailAuthoring.Bind(q,ConstantTexture).SampleDeformedMaterialCoverage(Literal(q.Graph,gradient,metrics),q.Graph.Constant(.01f),DetailOptions);},code);
    }
    private static ShaderWaterFoamMaterialDeformationSample Literal(ShaderGraphBuilder g,Vector4 gradient,Vector4 metrics)
        =>new(new(g.Constant(.6f),g.Constant(4f),g.Constant(new Vector2(1.5625f,1.625f))),g.Constant(gradient),g.Constant(metrics));
    private static double Error(IReadOnlyList<double> a,IReadOnlyList<double> b)=>a.Zip(b,(x,y)=>Math.Abs(x-y)).DefaultIfEmpty(0).Max();
    private static void Budget(Receipt r,string prefix,ShaderProgram p,ShaderBuildResult generated)
    {
        r.Measurements[prefix+"NativeFunctions"]=p.NativeFunctions.Length;
        r.Measurements[prefix+"Nodes"]=p.Nodes.Length;
        r.Measurements[prefix+"MaximumNativeParentheses"]=p.NativeFunctions.Select(n=>n.Expression.Count(c=>c=='(')).DefaultIfEmpty(0).Max();
        r.Measurements[prefix+"MaximumNativeExpressionCharacters"]=p.NativeFunctions.Select(n=>n.Expression.Length).DefaultIfEmpty(0).Max();
        r.Measurements[prefix+"GeneratedHlslCharacters"]=generated.GeneratedSource.Length;
    }
    private static double Error(float[] a,int offset,IReadOnlyList<double> b)=>Enumerable.Range(0,b.Count).Max(i=>Math.Abs(a[offset+i]-b[i]));
    private static string F(double v)=>v.ToString("R",CultureInfo.InvariantCulture);
    private static string Hash(string s)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s))).ToLowerInvariant();
    private static double Smooth(double a,double b,double x){double t=Math.Clamp((x-a)/(b-a),0,1);return t*t*(3-2*t);}
    private static double Appearance(Expected e,FoamDetailTexture texture,double footprint)
    {
        var o=DetailOptions;var d=o.Detail;double q=e.Material[0],age=e.Material[1],effective=footprint*(1+(e.Metrics[0]-1)*e.Metrics[3]);
        double split=e.Metrics[3]*Smooth(o.SplitStretchStart,o.SplitStretchEnd,e.Metrics[2])*Smooth(o.SplitAgeStartSeconds,o.SplitAgeEndSeconds,age);
        double lod(float scale)=>Math.Clamp(Math.Log2(Math.Max(effective*texture.Texture.Width/scale,1)),0,Math.Log2(texture.Texture.Width));
        var patch=texture.Texture.Sample(new((float)(e.Material[2]/d.PatchWorldSize),(float)(e.Material[3]/d.PatchWorldSize)),(float)lod(d.PatchWorldSize));
        var bubble=texture.Texture.Sample(new((float)(e.Material[2]/d.BubbleWorldSize),(float)(e.Material[3]/d.BubbleWorldSize)),(float)lod(d.BubbleWorldSize));
        double threshold=Math.Min(.95,(1-q)*d.CoverageErosion+split*o.SplitErosion);
        double L(double a,double b,double t)=>a*(1-t)+b*t;
        double patchResponse=L(Smooth(threshold,threshold+.25,patch.X),patch.X,Smooth(d.PatchWorldSize*.125,d.PatchWorldSize*.5,effective));
        double bubbleResponse=L(bubble.Y,texture.BubbleMean,Smooth(d.BubbleWorldSize*.25,d.BubbleWorldSize,effective));
        return q*(1-Smooth(d.AgeErosionStartSeconds,d.AgeErosionEndSeconds,age)*d.MaximumAgeCoverageLoss)*(1-split*o.MaximumSplitCoverageLoss)
            *L(1,patchResponse,d.BreakupStrength)*L(1,bubbleResponse,d.BubbleStrength);
    }
    private static ShaderExpr<ShaderFloat3> ReaderWorld(RenderShaderBuilder b)
    {
        string V(Vector2 p)=>"float3("+F(-2+4d*p.X)+",0.0,"+F(-2+4d*p.Y)+")";
        string expression=V(ReadUvs[^1]);for(int i=ReadUvs.Length-2;i>=0;i--)expression="(uv.x<"+F((i+1d)/ReadUvs.Length)+"?"+V(ReadUvs[i])+":"+expression+")";
        var g=b.Graph;g.EnsureNative(new("deformationFixtureWorld",ShaderValueType.Float3,ShaderSemantic.WorldPosition,[new("uv",ShaderValueType.Float2)],expression,[ShaderStage.Compute],["float32"]));
        return g.Call<ShaderFloat3>("deformationFixtureWorld",null,ShaderValue.From(g.Input<ShaderFloat2>("uv")));
    }
    private static RenderShaderDefinition Synthetic(RenderShaderBuilder b,Case c,out RenderShaderParameter<ShaderFloat4> matrix,out RenderShaderParameter<ShaderFloat4> mass,out RenderShaderParameter<ShaderFloat4> control)
    {
        var g=b.Graph;matrix=b.Uniform("fixtureMatrix",c.Matrix);mass=b.Uniform("fixtureMass",c.Mass);control=b.Uniform("fixtureControl",c.Control);
        g.EnsureNative(new("deformationSynthetic",ShaderValueType.Float4,ShaderSemantic.None,
            [new("uv",ShaderValueType.Float2),new("a",ShaderValueType.Float4),new("q",ShaderValueType.Float4),new("c",ShaderValueType.Float4)],
            "float4((q.w==1.0&&floor(frac(uv.x*2.0)*8.0)==2.0&&floor(uv.y*8.0)==2.0)?0.0:q.x+q.y*frac(uv.x*2.0)*4.0+q.z*uv.y*4.0,c.x,a.x*frac(uv.x*2.0)*4.0+a.y*uv.y*4.0+c.y,a.z*frac(uv.x*2.0)*4.0+a.w*uv.y*4.0+c.z)",[ShaderStage.Compute],["float32"]));
        g.EnsureNative(new("deformationSyntheticRecord",ShaderValueType.Float4,ShaderSemantic.None,[new("uv",ShaderValueType.Float2),new("v",ShaderValueType.Float4),new("mode",ShaderValueType.Float)],
            "uv.x<0.5?float4(v.x,(mode==5.0&&floor(frac(uv.x*2.0)*8.0)==2.0&&floor(uv.y*8.0)==2.0)?0.25:0.0,0.0,mode==4.0?0.0:1.0):float4(v.x*v.yzw,mode==3.0?1.0:0.0)",[ShaderStage.Compute],["float32"]));
        var uv=g.Input<ShaderFloat2>("uv");var value=g.Call<ShaderFloat4>("deformationSynthetic",null,ShaderValue.From(uv),ShaderValue.From(matrix.Expression),ShaderValue.From(mass.Expression),ShaderValue.From(control.Expression));
        return b.Build("deformationSyntheticMain",g.Call<ShaderFloat4>("deformationSyntheticRecord",null,ShaderValue.From(uv),ShaderValue.From(value),ShaderValue.From(g.Component(mass.Expression,3))));
    }
    private static RenderShaderDefinition AppearanceShader(RenderStorageBuffer field)
    {
        var b=new RenderShaderBuilder(RenderShaderKind.Compute);var g=b.Graph;var d=WaterFoamAuthoring.SampleMaterialDeformation(b,field,ReaderWorld(b),MaterialOptions,DeformationOptions);
        var constant=WaterFoamDetailAuthoring.Bind(b,ConstantTexture,"constantDetail");var fine=WaterFoamDetailAuthoring.Bind(b,FineTexture,"fineDetail");
        var near=constant.SampleDeformedMaterialCoverage(d,g.Constant(.01f),DetailOptions);
        var far=fine.SampleDeformedMaterialCoverage(d,g.Constant(10f),DetailOptions);
        var mip=fine.SampleDeformedMaterialCoverage(d,g.Constant(1f/32),DetailOptions);
        g.EnsureNative(new("deformationMaterialRecord",ShaderValueType.Float4,ShaderSemantic.None,[new("q",ShaderValueType.Float),new("age",ShaderValueType.Float),new("coordinate",ShaderValueType.Float2)],"float4(q,age,coordinate)",[ShaderStage.Compute],["float32"]));
        g.EnsureNative(new("deformationDetailRecord",ShaderValueType.Float4,ShaderSemantic.None,[new("near",ShaderValueType.Float),new("far",ShaderValueType.Float),new("mip",ShaderValueType.Float)],"float4(near,far,mip,0.0)",[ShaderStage.Compute],["float32"]));
        return b.BuildComputePair("deformationAppearanceMain",new("material",g.Call<ShaderFloat4>("deformationMaterialRecord",null,ShaderValue.From(d.Material.Coverage),ShaderValue.From(d.Material.Age),ShaderValue.From(d.Material.MaterialCoordinate))),new("detail",g.Call<ShaderFloat4>("deformationDetailRecord",null,ShaderValue.From(near),ShaderValue.From(far),ShaderValue.From(mip))));
    }
    private static void Gpu(string root,string shaders,string output,Receipt r,bool isotropicOnly)
    {
        using var cooker=new ShaderDevelopmentCooker(root,Path.Combine(output,"cook"));var job=new RenderAuthoringJob(cooker);
        var paths=new ForwardShaderPaths(Path.Combine(shaders,"forward.vert.spv"),Path.Combine(shaders,"hdr.frag.spv"),Path.Combine(shaders,"shadow.vert.spv"),Path.Combine(shaders,"ui.vert.spv"),Path.Combine(shaders,"ui.frag.spv"),Path.Combine(shaders,"forward.frag.spv.reflection.json"));
        var settings=new RenderPipelineSettings(16,16,16,16);var effects=new RenderPipelineShaderPaths(Path.Combine(shaders,"effects.comp.spv"));
        var binding=new ForwardBinding("foam-deformation",Hash("deformation-build"),"deformation-state",Hash("deformation-state"),Hash("deformation-assets"),0,1,1);
        var scene=new RenderSceneBuilder().AddMesh(ForwardGeometry.Quad()).AddOpaqueMaterial("surface",new(.2f,.4f,.6f,1),0,.3f).AddInstance("fixture","quad","surface",Matrix4x4.Identity,1,false).AddCamera("view",ForwardCamera.Patch).BuildFrame(binding,"view",shadowEnabled:false);
        var input=scene.ToForwardFrameInput();var session=job.CreateSession(paths,settings,effects);
        RenderStorageBuffer? field=null,gradients=null,metrics=null,materials=null,details=null,stateGradients=null,stateMetrics=null;
        RenderShaderParameter<ShaderFloat4>? matrix=null,mass=null,control=null;RenderShaderDefinition? writer=null;
        WaterCoastMaterialComposition? coast=null;RenderShaderParameter<ShaderFloat>? flowSign=null;
        RenderColor Compose(RenderAuthoringComposer c,bool corrupt=false)
        {
            c.Resources.UseResourceProfile(RenderResourceProfile.Extended);field=c.Resources.StorageBuffer("synthetic",new(2*N,N));
            var first=corrupt?Cases[0] with{Mass=new(.6f,0,0,3)}:Cases[0];writer=Synthetic(new(RenderShaderKind.Compute),first,out var a,out var q,out var t);matrix=a;mass=q;control=t;c.Compute("synthetic",field,writer);
            gradients=c.Resources.StorageBuffer("map-gradients",new(ReadUvs.Length,1));metrics=c.Resources.StorageBuffer("map-metrics",new(ReadUvs.Length,1));
            var b=new RenderShaderBuilder(RenderShaderKind.Compute);var d=WaterFoamAuthoring.SampleMaterialDeformation(b,field,ReaderWorld(b),MaterialOptions,DeformationOptions);
            var pair=b.BuildComputePair("deformationReaderMain",new("gradient",d.Gradient),new("metrics",d.Metrics));
            r.Check("reader-native-budget"+(corrupt?"-candidate":""),pair.Program.NativeFunctions.Length<=ShaderGraphBuilder.MaximumNativeFunctions&&pair.Program.Resources.Length==1,"The eight-record four-knot reader uses one public retained atlas and the existing Native32 budget.");
            c.ComputePair("map-reader",pair,new("gradient",gradients),new("metrics",metrics));
            materials=c.Resources.StorageBuffer("map-materials",new(ReadUvs.Length,1));details=c.Resources.StorageBuffer("map-details",new(ReadUvs.Length,1));
            var appearance=AppearanceShader(field);
            r.Check("appearance-native-budget"+(corrupt?"-candidate":""),appearance.Program.NativeFunctions.Length<=ShaderGraphBuilder.MaximumNativeFunctions,"The sampler and three two-tap detail evaluations reuse Native declarations within Native32.");
            c.ComputePair("map-appearance",appearance,new("material",materials),new("detail",details));
            coast=WaterFoamAuthoring.BuildCoastMaterial(c,"live",(s,uv,w)=>s.Graph.Constant(1f),(s,uv,w)=>s.Graph.Constant(0f),MaterialOptions,0,(s,uv,w)=>
            {
                flowSign=s.NumericHistoryInputUniform("fixtureFlowSign",1f);var sg=s.Graph;
                sg.EnsureNative(new("deformationLiveFlow",ShaderValueType.Float2,ShaderSemantic.None,[new("uv",ShaderValueType.Float2),new("sign",ShaderValueType.Float)],"float2(sign*uv.y*2.0,0.0)",[ShaderStage.Compute],["float32"]));
                return sg.Call<ShaderFloat2>("deformationLiveFlow",null,ShaderValue.From(uv),ShaderValue.From(flowSign.Expression));
            });
            stateGradients=c.Resources.StorageBuffer("live-gradient",new(ReadUvs.Length,1));stateMetrics=c.Resources.StorageBuffer("live-metrics",new(ReadUvs.Length,1));
            var sb=new RenderShaderBuilder(RenderShaderKind.Compute);var sd=coast.SampleDeformation(sb,ReaderWorld(sb),DeformationOptions);
            var state=sb.BuildComputePair("liveDeformationMain",new("gradient",sd.Gradient),new("metrics",sd.Metrics));c.ComputePair("live-reader",state,new("gradient",stateGradients),new("metrics",stateMetrics));
            var view=c.Forward("scene","world","view");var display=new RenderShaderBuilder();var dg=display.Graph;
            var pixel=dg.Sample(display.Buffer("map",details,TextureFilter.Nearest),dg.Input<ShaderFloat2>("uv"),dg.Constant(0f));
            dg.EnsureNative(new("deformationDisplay",ShaderValueType.Float4,ShaderSemantic.LinearColor,[new("p",ShaderValueType.Float4)],"float4(0.1+p.xyz,1.0)",[ShaderStage.Compute],["float32"]));
            return c.Color("deformation-display",view.Color,display.Build("deformationDisplayMain",dg.Call<ShaderFloat4>("deformationDisplay",null,ShaderValue.From(pixel))));
        }
        try
        {
            var applied=job.TryApply(session,session.Revision,scene,"world",settings,effects,c=>Compose(c),RenderTargetProfile.WindowsLight);r.Applied(applied);
            r.Check("gpu-apply",applied.Applied,string.Join(';',applied.Diagnostics.Select(x=>x.Code+":"+x.Message)));
            var acceptedField=field!;var acceptedGrad=gradients!;var acceptedMetrics=metrics!;var acceptedMaterial=materials!;var acceptedDetail=details!;
            var acceptedWriter=writer!;var acceptedA=matrix!;var acceptedQ=mass!;var acceptedControl=control!;var acceptedCoast=coast!;var acceptedSign=flowSign!;
            var acceptedStateGrad=stateGradients!;var acceptedStateMetrics=stateMetrics!;var plan=session.ExportColorPipeline();
            r.Check("original-resource-and-history-budgets",plan.InspectHistory().Length==1&&plan.InspectBuffers().Length<=24&&plan.Inspect().Length<=24,"Synthetic fields add no History; one small live transport remains inside the existing Extended24/History4/Native32 contracts.");
            int cooks=cooker.CookCount;long created=session.Resources().Created;double maxGradient=0,maxMetrics=0,maxMaterial=0,maxDetail=0,maxOrderViolation=0;var appearances=new Dictionary<string,double>();
            var selectedCases=isotropicOnly?IsotropicCaseNames.Select(name=>Cases.Single(c=>c.Name==name)).ToArray():Cases;
            foreach(var c in selectedCases)
            {
                job.SetParameters(session,session.Revision,"user-synthetic",acceptedWriter.WithParameter(acceptedA,c.Matrix).WithParameter(acceptedQ,c.Mass).WithParameter(acceptedControl,c.Control));
                var draw=session.Draw(input);r.Check("normal-transfer-zero-"+c.Name,draw.ColorRgba.Length==0&&session.LastReadbackObservation() is{HostMappedBytes:0,Copies.Length:0},"Only the subsequent explicit tiny witness reads map GPU data.");
                var g=session.ReadPipelineTensor(acceptedGrad.ResourceId);var m=session.ReadPipelineTensor(acceptedMetrics.ResourceId);var material=session.ReadPipelineTensor(acceptedMaterial.ResourceId);var detail=session.ReadPipelineTensor(acceptedDetail.ResourceId);
                var knots=Knots(c);double ge=0,me=0,ce=0,de=0;
                for(int i=0;i<ReadUvs.Length;i++)
                {
                    var e=Oracle(knots,ReadUvs[i]);ge=Math.Max(ge,Error(g,i*4,e.Gradient));me=Math.Max(me,Error(m,i*4,e.Metrics));ce=Math.Max(ce,Error(material,i*4,e.Material));
                    double ne=Appearance(e,ConstantTexture,.01),fe=Appearance(e,FineTexture,10);de=Math.Max(de,Math.Max(Math.Abs(detail[i*4]-ne),Math.Abs(detail[i*4+1]-fe)));
                    if(c.CompareNearMip)de=Math.Max(de,Math.Abs(detail[i*4+2]-Appearance(e,FineTexture,1d/32)));
                    de=Math.Max(de,Math.Abs(detail[i*4+3]));
                }
                maxGradient=Math.Max(maxGradient,ge);maxMetrics=Math.Max(maxMetrics,me);maxMaterial=Math.Max(maxMaterial,ce);maxDetail=Math.Max(maxDetail,de);appearances[c.Name]=detail[0];
                for(int i=0;i<ReadUvs.Length;i++)maxOrderViolation=Math.Max(maxOrderViolation,m[i*4+1]-m[i*4]);
                r.Check("independent-quotient-svd-"+c.Name,g.All(float.IsFinite)&&m.All(float.IsFinite)&&material.All(float.IsFinite)&&ge<.0002&&me<.0002&&ce<.00002,"Four owned knots, mass quotient derivative and independent double SVD/soft support confidence match every witness; finite unsupported maps return exact identity confidence0. gradient="+F(ge)+"; metrics="+F(me));
                r.Check("strict-metric-order-and-fallback-"+c.Name,Enumerable.Range(0,ReadUvs.Length).All(i=>m[i*4]>=m[i*4+1]&&m[i*4+1]>0&&m[i*4+2]>0&&m[i*4+3]>=0&&m[i*4+3]<=1
                    &&(m[i*4+3]!=0||Enumerable.Range(0,4).All(k=>m[i*4+k]==new float[]{1,1,1,0}[k]&&g[i*4+k]==new float[]{1,0,0,1}[k]))),
                    "Every finite metric record is ordered with no tolerance; unsupported maps have exact identity differential and confidence zero.");
                r.Check("independent-age-stretch-appearance-"+c.Name,detail.All(float.IsFinite)&&de<.00003,"Constant near texture isolates split response; procedural far means and selected binary affine/integer-LOD texture samples verify filtering. max="+F(de));
            }
            r.Measurements["gpuQuotientGradientMaximumError"]=maxGradient;r.Measurements["gpuSvdMetricsMaximumError"]=maxMetrics;r.Measurements["gpuMaterialMaximumError"]=maxMaterial;r.Measurements["gpuDeformedAppearanceMaximumError"]=maxDetail;
            r.Measurements["gpuMetricOrderMaximumViolation"]=maxOrderViolation;r.Measurements["gpuNormalDrawWitnessCount"]=selectedCases.Length+(isotropicOnly?0:5);
            if(!isotropicOnly)
            {
            r.Check("age-and-elongation-create-different-split-response",appearances["young-long-patch"]-appearances["old-long-patch"]>.05&&appearances["old-identity-patch"]-appearances["old-long-patch"]>.05,"Age only enables splitting when physical elongation is present; an old rigid identity map retains the unsplit response.");
            long generation=session.InspectColorHistory().Single().Generation;float[]? held=null;
            foreach(var step in new[]{(Name:"birth",Time:.0625f,Sign:1f),(Name:"shear-forward",Time:.125f,Sign:1f),(Name:"same-time-stop",Time:.125f,Sign:0f),(Name:"same-time-reverse",Time:.125f,Sign:-1f),(Name:"shear-reverse",Time:.1875f,Sign:-1f)})
            {
                job.SetParameters(session,session.Revision,acceptedCoast.PassId,acceptedCoast.WithTime(step.Time).WithParameter(acceptedSign,step.Sign));
                var draw=session.Draw(input);bool normalTransfer=draw.ColorRgba.Length==0&&session.LastReadbackObservation() is{HostMappedBytes:0,Copies.Length:0};
                var atlas=session.ReadPipelineTensor(acceptedCoast.Field.ResourceId);var sg=session.ReadPipelineTensor(acceptedStateGrad.ResourceId);var sm=session.ReadPipelineTensor(acceptedStateMetrics.ResourceId);var knots=Decode(atlas);double error=0;
                for(int i=0;i<ReadUvs.Length;i++){var e=Oracle(knots,ReadUvs[i]);error=Math.Max(error,Math.Max(Error(sg,i*4,e.Gradient),Error(sm,i*4,e.Metrics)));}
                r.Check("live-map-quotient-"+step.Name,normalTransfer&&error<.0002&&session.InspectColorHistory().Single().Generation==generation,"Normal transfer is zero and the new reader follows actual transported moments without treating source phase as velocity; max="+F(error));
                if(step.Name is "same-time-stop" or "same-time-reverse")r.Check("live-state-bit-hold-"+step.Name,held!.SequenceEqual(atlas),"Changing instantaneous flow at a repeated completed clock holds both material-state tiles exactly.");
                held=atlas;
            }
            }
            r.Check("ordinary-cook-and-owner-reuse",cooker.CookCount==cooks&&session.Resources().Created==created,"Synthetic declaration inputs and limited live flow/time updates retain accepted Cook products and native resources.");
            var old=session.ReadPipelineTensor(acceptedDetail.ResourceId);long revision=session.Revision;
            if(!isotropicOnly)
            {
            var bad=job.TryApply(session,revision,scene,"world",settings,effects,c=>Compose(c,true),RenderTargetProfile.WindowsLight);r.Applied(bad);
            r.Check("corrupt-material-record-refused",!bad.Applied&&session.Revision==revision&&bad.Diagnostics.Any(x=>x.Code=="COLOR_PASS_NONFINITE_RESULT"),string.Join(';',bad.Diagnostics.Select(x=>x.Code)));
            session.Draw(input);r.Check("corrupt-record-keeps-old-output",old.SequenceEqual(session.ReadPipelineTensor(acceptedDetail.ResourceId)),"A finite record with nonzero moment padding is rejected and preserves the prior exact appearance.");
            }
            var invalidDetailCases=new[]{(Name:"inconsistent-svd",Gradient:new Vector4(1,0,0,1),Metrics:new Vector4(2,1,1,1)),(Name:"nonidentity-fallback",Gradient:new Vector4(.5f,0,0,1),Metrics:new Vector4(1,1,1,0))};
            foreach(var badDetail in isotropicOnly?invalidDetailCases.Take(1):invalidDetailCases)
            {
                revision=session.Revision;var rejected=job.TryApply(session,revision,scene,"world",settings,effects,c=>
                {
                    var v=c.Forward("scene","world","view");var f=c.Resources.StorageBuffer("bad-deformed-detail",new(1,1));var b=new RenderShaderBuilder(RenderShaderKind.Compute);var g=b.Graph;
                    var value=WaterFoamDetailAuthoring.Bind(b,ConstantTexture).SampleDeformedMaterialCoverage(Literal(g,badDetail.Gradient,badDetail.Metrics),g.Constant(.01f),DetailOptions);
                    c.Compute("bad-deformed-detail",f,b.Build("badDeformedDetailMain",g.Compose(g.Constant(Vector3.Zero),value)));return v.Color;
                },RenderTargetProfile.WindowsLight);r.Applied(rejected);
                r.Check("runtime-detail-guard-"+badDetail.Name,!rejected.Applied&&session.Revision==revision&&rejected.Diagnostics.Any(x=>x.Code=="COLOR_PASS_NONFINITE_RESULT"),string.Join(';',rejected.Diagnostics.Select(x=>x.Code)));
                session.Draw(input);r.Check("runtime-detail-keeps-old-"+badDetail.Name,old.SequenceEqual(session.ReadPipelineTensor(acceptedDetail.ResourceId)),"Inconsistent SVD/identity fallback data cannot replace the old state or appearance.");
            }
        }
        finally{session.Dispose();r.Teardowns.Add(session.Resources());}
        r.Check("all-observed-owners-reclaimed",r.Teardowns.All(t=>t.Created==t.Destroyed&&t.Live==0&&t.AllocationBytes==0),"Each observed initial/accepted/rejected owner reclaims every tracked resource; overlapping observations are not summed.");
    }
    private static Knot[] Decode(float[] atlas)
    {
        var result=new Knot[N*N];for(int y=0;y<N;y++)for(int x=0;x<N;x++){int a=(y*2*N+x)*4,b=a+N*4;result[y*N+x]=new(atlas[a],atlas[b],atlas[b+1],atlas[b+2],atlas[a+1],atlas[a+2],atlas[a+3],atlas[b+3]);}return result;
    }
}
