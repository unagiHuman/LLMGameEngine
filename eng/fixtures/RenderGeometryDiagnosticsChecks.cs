using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

internal static class RenderGeometryDiagnosticsChecks
{
    public static int Main(string[] args)
    {
        if (args.Length is not (1 or 3) || File.Exists(args[0])) return 2;
        var checks = new List<string>(); var failures = new List<RenderGeometryFailureDiagnostic>(); string? error = null;
        void Check(bool value, string name) { if (!value) throw new InvalidOperationException(name); checks.Add(name); }
        try
        {
            Check(!RenderGeometryGuardReceipt.Decode([0, uint.MaxValue, uint.MaxValue, uint.MaxValue], 0, 9).Invalid, "valid legacy receipt");
            var old = RenderGeometryGuardReceipt.Decode([1, 0, 3, uint.MaxValue], 0, 9);
            Check(old.Invalid && !old.HasReasonDetails, "legacy failures explicitly have no reason details");
            var combined = RenderGeometryGuardReceipt.Decode([1, 2, 1, ~7u], 2, 9);
            Check(combined.Reasons == (RenderGeometryFailureReason)7 && combined.FirstInvalidVertex == 1, "union reasons and minimum vertex decoded independently");
            foreach (uint[] words in new uint[][] { [0, 0, uint.MaxValue, uint.MaxValue], [1, 0, 9, uint.MaxValue], [1, 1, 0, uint.MaxValue], [1, 0, 0, ~32u], [0, uint.MaxValue, uint.MaxValue, ~1u] })
            {
                bool refused = false; try { _ = RenderGeometryGuardReceipt.Decode(words, 0, 9); }
                catch (RenderContractException e) { refused = e.Code == "RENDER_GEOMETRY_VALIDATION_RESULT"; }
                Check(refused, "corrupt receipt rejected: " + string.Join(",", words));
            }
            if (args.Length == 3)
            {
                string root = Path.GetFullPath(args[1]), shaders = Path.GetFullPath(args[2]);
                using var cooker = new ShaderDevelopmentCooker(root, Path.Combine(Path.GetDirectoryName(Path.GetFullPath(args[0]))!, Path.GetFileNameWithoutExtension(args[0])+"-cook"));
                var job = new RenderAuthoringJob(cooker);
                var wave = OceanWaveAuthoring.Build(new(3, 3, new(2), Vector3.Zero), [new(Vector2.UnitX, .01f, 4)]);
                var binding = new ForwardBinding("geometry-diagnostics", new('a', 64), "fixed", Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("fixed"))), new('c', 64), 0, 1, 1);
                var camera = ForwardCamera.Create(new(3, 3, 4), Vector3.Zero, new(-3, 8, 3), Vector3.Zero);
                var scene = new RenderSceneBuilder().AddMesh(wave.CreateGeometry("water"))
                    .AddOpaqueMaterial("water", new(.1f, .2f, .3f, 1)).AddInstance("water", "water", "water", Matrix4x4.Identity, 1, false)
                    .AddCamera("view", camera).BuildFrame(binding, "view", shadowEnabled: false, instanced: false);
                var paths = new ForwardShaderPaths(Path.Combine(shaders, "forward.vert.spv"), Path.Combine(shaders, "hdr.frag.spv"),
                    Path.Combine(shaders, "shadow.vert.spv"), Path.Combine(shaders, "ui.vert.spv"), Path.Combine(shaders, "ui.frag.spv"), Path.Combine(shaders, "forward.frag.spv.reflection.json"));
                var settings = new RenderPipelineSettings(64, 64, 64, 64);
                var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv"));
                using var baseline = job.CreateSession(paths, settings, effects);
                FieldGpu(job, baseline.Capabilities, paths, settings, effects, scene, Check);
                ColorPipelinePlan? goodPlan = null, badPlan = null;
                for (int mode = 0; mode <= 4; mode++)
                {
                    var b = new RenderShaderBuilder(RenderShaderKind.Compute); var g = b.Graph;
                    var uv = g.Input<ShaderFloat2>("uv"); var control = b.Uniform("mode", (float)mode);
                    g.RegisterNative(new("testGeometry", ShaderValueType.Float4, ShaderSemantic.None,
                        [new("uv", ShaderValueType.Float2), new("mode", ShaderValueType.Float)],
                        "frac(floor(uv.x*6.0)*0.5)<0.25?float4(mode==2.0?100.0:floor(floor(uv.x*6.0)*0.5)-1.0,0.0,floor(uv.y*3.0)-1.0,0.0):float4(mode==1.0?0.0:1.0,0.0,mode==3.0?sqrt(mode-4.0):floor(floor(uv.x*6.0)*0.5)/2.0+(mode==4.0?0.1:0.0),floor(uv.y*3.0)/2.0)",
                        [ShaderStage.Compute], ["float32"]) { Source = new("<geometry-diagnostics-fixture>", Symbol: "testGeometry") });
                    var shader = b.Build("diagnosticGeometry", g.Call<ShaderFloat4>("testGeometry", null, ShaderValue.From(uv), ShaderValue.From(control.Expression)));
                    var built = job.Build(c =>
                    {
                        var vertices = c.Resources.StorageBuffer("vertices", new(6, 3), RenderBufferUsage.All | RenderBufferUsage.VertexRead);
                        c.Compute("generate", vertices, shader); c.Resources.GeometryVertices("water", vertices, new(new(-2, -1, -2), new(2, 1, 2)));
                        c.Resources.RequireWorldSpaceFixedGrid("water", vertices, 3, 3, 1);
                        return c.Forward("scene", "world", "view").Color;
                    }, RenderTargetProfile.WindowsLight, baseline.Capabilities);
                    Check(built.Succeeded, "GPU fixture composes mode " + mode + ": " + string.Join(";", built.Diagnostics.Select(d => d.Code + ":" + d.Message)));
                    if (mode == 0) goodPlan = built.Plan;
                    if (mode == 2) badPlan = built.Plan;
                    var renderer = new ForwardRenderer(paths, settings, new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv")) { ColorPipeline = built.Plan });
                    try
                    {
                        if (mode == 0)
                        {
                            _ = renderer.DrawPipeline(scene.ToForwardFrameInput());
                            Check(renderer.InspectGeometryFailure() is null && renderer.LastReadbackObservation() is { HostMappedBytes: 0 }, "valid GPU geometry has no failure or image transfer");
                        }
                        else
                        {
                            bool rejected = false;
                            try { _ = renderer.DrawPipeline(scene.ToForwardFrameInput()); }
                            catch (RenderContractException e) { rejected = e.Code.StartsWith("RENDER_GEOMETRY_GPU_INVALID:", StringComparison.Ordinal); }
                            var failure = renderer.InspectGeometryFailure();
                            var expected = mode switch { 1 => RenderGeometryFailureReason.InvalidNormal, 2 => RenderGeometryFailureReason.PositionOutsideBounds,
                                3 => RenderGeometryFailureReason.NonFiniteVertex, _ => RenderGeometryFailureReason.WorldGridUvMismatch };
                            Check(rejected && failure is { HasReasonDetails: true } && failure.StreamReasons.HasFlag(expected)
                                && failure.ProducerPassId == "user-generate" && failure.ResourceId == "user-buffer-vertices"
                                && failure.ProducerOutputNodeIds.Count > 0 && failure.ProducerSources.Count > 0,
                                "real GPU failure reason and producer context mode " + mode + ": " + failure);
                            var diagnostic = failure!.ToAuthoringDiagnostic();
                            Check(diagnostic.NodeId is null && diagnostic.Source is null && diagnostic.ConnectionPath.Length == 4,
                                "failure navigation preserves unresolved intermediate cause mode " + mode);
                            failures.Add(failure);
                        }
                    }
                    finally
                    {
                        renderer.Dispose(); var resources = renderer.Resources();
                        Check(resources.Live == 0 && resources.AllocationBytes == 0, "GPU resources reclaimed mode " + mode);
                    }
                }
                var accepted = baseline.TryApplyComposition(baseline.Revision, goodPlan!, settings, effects, scene, "world");
                Check(accepted.Applied, "valid GPU candidate accepted before failure retention checks");
                long revision = baseline.Revision;
                var refused = baseline.TryApplyComposition(revision, badPlan!, settings, effects, scene, "world");
                Check(!refused.Applied && refused.GeometryFailure is { HasReasonDetails: true }
                    && refused.AuthoringDiagnostics.Any(d => d.ConnectionPath.Contains("pass:user-generate"))
                    && baseline.Revision == revision && refused.CandidateTeardown is { Live: 0, AllocationBytes: 0 },
                    "synchronous GPU candidate retains old owner and diagnostic DTO after cleanup");
                var material = cooker.CookMaterial(MaterialShaderAuthoring.SurfaceFragment(), screenData: true).Package;
                var payload = DevelopmentPipelinePackage.Create(material, null, settings, paths, effects.EffectsCompute, badPlan);
                var package = DevelopmentPipelinePackage.Load(payload);
                using var pending = baseline.PrepareOwned(revision, package, scene);
                Check(pending.Completion.Wait(TimeSpan.FromSeconds(30)), "background GPU rejection completes within bounded fixture timeout");
                var observed = pending.Inspect(); var commitResult = baseline.TryCommitPrepared(pending);
                Check(!commitResult.Applied && commitResult.GeometryFailure is { HasReasonDetails: true }
                    && observed.GeometryFailure is { HasReasonDetails: true } && observed.CandidateTeardown is { Live: 0, AllocationBytes: 0 }
                    && commitResult.AuthoringDiagnostics.Any(d => d.ConnectionPath.Contains("pass:user-generate"))
                    && baseline.Revision == revision && baseline.InspectGeometryFailure() is null,
                    "background GPU failure DTO survives candidate disposal and rejected commit; active inspector stays separate");
                _ = baseline.Draw(scene.ToForwardFrameInput());
                Check(baseline.LastReadbackObservation() is { HostMappedBytes: 0 }, "old active renderer continues drawing without image transfer after both rejected candidates");
                baseline.Dispose();
                Check(baseline.Resources() is { Live: 0, AllocationBytes: 0 }, "retained baseline finally reclaimed");
            }
        }
        catch (Exception e) { error = e.ToString(); Console.Error.WriteLine(error); }
        using var writer = new Utf8JsonWriter(File.Create(args[0]), new() { Indented = true });
        writer.WriteStartObject(); writer.WriteString("status", error is null ? "passed" : "failed"); writer.WriteString("failure", error);
        writer.WriteBoolean("gpuExecuted", args.Length == 3); writer.WriteStartArray("checks"); foreach (string check in checks) writer.WriteStringValue(check); writer.WriteEndArray();
        writer.WriteStartArray("gpuFailures"); foreach (var failure in failures) { writer.WriteStartObject(); writer.WriteString("pass", failure.ProducerPassId); writer.WriteString("resource", failure.ResourceId); writer.WriteNumber("vertex", failure.FirstInvalidVertex); writer.WriteString("reasons", failure.StreamReasons.ToString()); writer.WriteString("scope", failure.ReasonScope); writer.WriteEndObject(); } writer.WriteEndArray(); writer.WriteEndObject();
        return error is null ? 0 : 1;
    }

    private static void FieldGpu(RenderAuthoringJob job, RenderDeviceCapabilities capabilities, ForwardShaderPaths paths,
        RenderPipelineSettings settings, RenderPipelineShaderPaths effects, RenderSceneFrame scene, Action<bool,string> check)
    {
        var coverage = new RenderFieldChannel<ShaderFloat>("coverage",0);
        var flow = new RenderFieldChannel<ShaderFloat2>("velocity",2,3);
        var state = new RenderFieldSlot("state",coverage); var velocity = new RenderFieldSlot("flow",flow);
        var layout = new RenderFieldLayout(new(new RenderFieldAxis(new(-4,0),new(0,1),new(4,4)),RenderFieldAxis.Uniform(-2,2,3)),[state,velocity]);
        var extent = RenderBufferExtent.LayeredRows(5,3,2);
        string outputId = "";
        var built = job.Build(c =>
        {
            var current = c.Resources.StorageBuffer("field",extent);
            var previous = c.Resources.NumericHistory("field",extent);
            var output = c.Resources.StorageBuffer("field-result",extent); outputId=output.ResourceId;
            var seed = new RenderShaderBuilder(RenderShaderKind.Compute); var s=seed.Graph; var uv=s.Input<ShaderFloat2>("uv");
            var point=RenderFieldCoordinates.WorldFromAtlasUv(s,layout,uv);
            var record=s.Select(s.Less(s.Component(uv,1),s.Constant(.5f)),
                s.Vector4(s.Constant(.35f),s.Component(point,0),s.Constant(0f),s.Constant(0f)),s.Constant(new Vector4(.8f,0,1.2f,-.7f)));
            c.Compute("seed",current,seed.Build("fieldSeed",record));
            var consumer = new RenderShaderBuilder(RenderShaderKind.Compute); var g=consumer.Graph; var input=g.Input<ShaderFloat2>("uv");
            var p=g.Subtract(g.Multiply(input,g.Constant(new Vector2(12,8))),g.Constant(new Vector2(6,4)));
            var currentField=RenderFieldBinding.BindCurrent(consumer,layout,current).At(p);
            var sampled=currentField.Sample(state); var u=currentField.Sample(velocity).Read(flow);
            var old=RenderFieldBinding.BindHistory(consumer,layout,previous).At(p).Sample(state).Read(coverage);
            var result=g.Vector4(sampled.Read(coverage),g.Component(u,0),g.Component(u,1),g.Add(g.Component(sampled.Record,1),old));
            c.Compute("consume",output,consumer.Build("fieldConsumer",result));
            c.Resources.StoreHistory(previous,current);
            return c.Forward("scene","world","view").Color;
        },RenderTargetProfile.WindowsLight,capabilities);
        check(built.Succeeded,"typed Field Compute Compose/Cook on real device: "+string.Join(";",built.Diagnostics.Select(d=>d.Code+":"+d.Message)));
        check(built.ShaderInspections.Where(s=>s.Stage==ShaderStage.Compute).All(s=>s.NativeExpressions is {DeclaredFunctions:0}),"typed Field GPU producer/consumer require no Native declarations");
        var renderer=new ForwardRenderer(paths,settings,effects with{ColorPipeline=built.Plan});
        try
        {
            for(int frame=0;frame<2;frame++)
            {
                _=renderer.DrawPipeline(scene.ToForwardFrameInput());
                check(renderer.LastReadbackObservation() is {HostMappedBytes:0},"typed Field regular Draw has no image transfer frame "+frame);
                var actual=renderer.ReadPipelineTensor(outputId);
                bool same=actual.Length==5*6*4;
                for(int y=0;y<6;y++)for(int x=0;x<5;x++)
                {
                    float px=Math.Clamp(((x+.5f)/5)*12-6,-4,4);
                    float[] expected=[.35f,1.2f,-.7f,px+(frame==0?0:.35f)];
                    for(int k=0;k<4;k++)same&=float.IsFinite(actual[(y*5+x)*4+k])&&Math.Abs(actual[(y*5+x)*4+k]-expected[k])<.00003f;
                }
                check(same,"GPU typed current/channel/domain/clamp/completed History versus independent CPU oracle frame "+frame);
            }
        }
        finally{renderer.Dispose();check(renderer.Resources() is {Live:0,AllocationBytes:0},"typed Field GPU resources reclaimed");}
    }
}
