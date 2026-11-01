using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

/// <summary>Public convenience API boundary fixture; call only while holding the GPU lock.</summary>
public static class WaterAuthoringBudgetChecks
{
    public static int Run(string root, string shaders, string output)
    {
        if (Directory.Exists(output)) return 2;
        Directory.CreateDirectory(output);
        var evidence = new List<string>();
        void Check(string name, bool passed, string detail)
        { evidence.Add($"{name}: {(passed ? "passed" : "FAILED")} {detail}"); if (!passed) throw new InvalidOperationException(name); }
        try
        {
            using var cooker = new ShaderDevelopmentCooker(root, Path.Combine(output, "cook"));
            var job = new RenderAuthoringJob(cooker);
            string P(string file) => Path.Combine(shaders, file);
            var paths = new ForwardShaderPaths(P("forward.vert.spv"), P("hdr.frag.spv"), P("shadow.vert.spv"), P("ui.vert.spv"), P("ui.frag.spv"), P("forward.frag.spv.reflection.json"));
            var effects = new RenderPipelineShaderPaths(P("effects.comp.spv"));
            var settings = new RenderPipelineSettings(16, 16, 16, 16);
            static string Hash(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
            var binding = new ForwardBinding("water-budget", Hash("water-budget-build"), "water-budget-state", Hash("water-budget-state"), Hash("water-budget-assets"), 0, 1, 1);
            var scene = new RenderSceneBuilder().AddMesh(ForwardGeometry.Quad()).AddOpaqueMaterial("surface", new(.2f,.4f,.6f,1), 0, .3f)
                .AddInstance("fixture", "quad", "surface", Matrix4x4.Identity, 1, false).AddCamera("view", ForwardCamera.Patch)
                .BuildFrame(binding, "view", shadowEnabled:false);
            var session = job.CreateSession(paths, settings, effects);
            try
            {
                WaterCoastMaterialComposition? water = null;
                RenderColor Compose(RenderAuthoringComposer c, bool device, int natives, int additions)
                {
                    if (device) c.Resources.UseDeviceBudget(new RenderBudgetPolicy(nativeBytes: 256L << 20, inputBytes: 8L << 20));
                    water = WaterFoamAuthoring.BuildCoastMaterial(c, "fixture", (b, uv, world) =>
                    {
                        var g = b.Graph; g.OutlineComputeValidation(); g.ReuseComputeConstantProofs(); var value = g.Constant(.01f);
                        for (int i = 0; i < natives; i++)
                        {
                            string name = "waterBudgetNative" + i;
                            g.RegisterNative(new(name, ShaderValueType.Float, ShaderSemantic.None,
                                [new("x", ShaderValueType.Float)], "x+0.000001", [ShaderStage.Compute], ["float32"]));
                            value = g.Call<ShaderFloat>(name, null, ShaderValue.From(value));
                        }
                        var terms = new List<ShaderExpr<ShaderFloat>>(additions);
                        for (int i = 0; i < additions; i++) terms.Add(g.Constant(.000001f));
                        while (terms.Count > 1)
                        {
                            var next = new List<ShaderExpr<ShaderFloat>>((terms.Count + 1) / 2);
                            for (int i = 0; i < terms.Count; i += 2)
                                next.Add(i + 1 < terms.Count ? g.Add(terms[i], terms[i + 1]) : terms[i]);
                            terms = next;
                        }
                        if (terms.Count != 0) value = g.Add(value, terms[0]);
                        return value;
                    }, (b, uv, world) => b.Graph.Constant(0f),
                    new WaterCoastMaterialOptions { Coast = new() { Foam = new() { Resolution = 8, Boundary = WaterFoamBoundary.Clear } } });
                    var view = c.Forward("scene", "world", "view");
                    return view.Color;
                }
                var native = job.Build(c => Compose(c, false, 40, 0), RenderTargetProfile.WindowsLight, session.Capabilities);
                Check("legacy-native", !native.Succeeded && native.Diagnostics.Any(d => d.Code == "SHADER_NATIVE_BOUNDS" && d.Subject == "pass:user-fixture-field"), string.Join(';', native.Diagnostics.Select(x => x.Code + ":" + x.Subject)));
                var nodes = job.Build(c => Compose(c, false, 0, 2200), RenderTargetProfile.WindowsLight, session.Capabilities);
                Check("legacy-nodes", !nodes.Succeeded && nodes.Diagnostics.Any(d => d.Code == "SHADER_NODE_BOUNDS" && d.Subject == "pass:user-fixture-field"), string.Join(';', nodes.Diagnostics.Select(x => x.Code + ":" + x.Subject)));
                var excess = job.Build(c => Compose(c, true, 0, 18000), RenderTargetProfile.WindowsLight, session.Capabilities);
                Check("device-input-budget", !excess.Succeeded && excess.Diagnostics.Any(d => d.Code == "DEVICE_BUDGET_INPUT" && d.Subject == "pass:user-fixture-field" && d.Message.Contains("2097152") && d.Message.Contains("scene-device-budget:default-shader-input")), string.Join(';', excess.Diagnostics.Select(x => x.Code + ":" + x.Message)));
                var accepted = job.TryApply(session, session.Revision, scene, "world", settings, effects,
                    c => Compose(c, true, 40, 2200), RenderTargetProfile.WindowsLight);
                Check("device-apply", accepted.Applied, string.Join(';', accepted.Diagnostics.Select(x => x.Code + ":" + x.Message)));
                var receipt = accepted.Build!.ShaderInspections.Single(x => x.Subject == "pass:user-fixture-field");
                Check("inspect", receipt.Capacity == ShaderCapacity.DeviceBudget && receipt.InputBudgetBytes == 2097152 && receipt.BudgetSource == "scene-device-budget:default-shader-input" && water!.Shader.Program.NativeFunctions.Length >= 40 && water.Shader.Program.Nodes.Length > 4096,
                    $"capacity={receipt.Capacity}, bytes={receipt.InputBudgetBytes}, source={receipt.BudgetSource}, native={water!.Shader.Program.NativeFunctions.Length}, nodes={water.Shader.Program.Nodes.Length}");
                session.Draw(scene.ToForwardFrameInput());
                Check("gpu-draw", session.ReadPipelineTensor(water.Field.ResourceId).All(float.IsFinite), "finite coast field");
            }
            finally { session.Dispose(); }
            var teardown = session.Resources();
            Check("teardown", teardown.Created == teardown.Destroyed && teardown.Live == 0 && teardown.AllocationBytes == 0,
                $"{teardown.Created}/{teardown.Destroyed} live={teardown.Live} allocation={teardown.AllocationBytes}");
            var grid = new OceanGridDefinition(5, 5, new(2, 2), Vector3.Zero);
            var wave = OceanWaveAuthoring.Build(grid, [new(Vector2.UnitX, .1f, 2f)]);
            var different = OceanWaveAuthoring.Build(grid, [new(Vector2.UnitX, .2f, 2f)]);
            var waveScene = new RenderSceneBuilder().AddMesh(wave.CreateGeometry("wave-mesh")).AddOpaqueMaterial("wave-surface", new(.2f,.4f,.6f,1),0,.3f)
                .AddInstance("wave", "wave-mesh", "wave-surface", Matrix4x4.Identity,1,false).AddCamera("view",ForwardCamera.Patch)
                .BuildFrame(binding,"view",shadowEnabled:false);
            var waveSession = job.CreateSession(paths,settings,effects);
            try
            {
                var applied = job.TryApply(waveSession, waveSession.Revision, waveScene, "world", settings, effects, c =>
                {
                    c.Resources.UseDeviceBudget(new RenderBudgetPolicy(nativeBytes:256L<<20,inputBytes:8L<<20));
                    wave.Compose(c,"wave-pass","wave-mesh","wave-buffer");
                    return c.Forward("scene","world","view").Color;
                }, RenderTargetProfile.WindowsLight);
                Check("wave-device-apply",applied.Applied,string.Join(';',applied.Diagnostics.Select(d=>d.Code+":"+d.Message)));
                var waveReceipt=applied.Build!.ShaderInspections.Single(x=>x.Subject=="pass:user-wave-pass");
                Check("wave-device-inspect",waveReceipt.Capacity==ShaderCapacity.DeviceBudget && wave.Shader.Program.Capacity==ShaderCapacity.Standard,
                    $"scene={waveReceipt.Capacity}, original={wave.Shader.Program.Capacity}");
                waveSession.SetParameters(waveSession.Revision,"user-wave-pass",wave.WithTime(.1f));
                waveSession.Draw(waveScene.ToForwardFrameInput());
                bool rejected=false;
                try { waveSession.SetParameters(waveSession.Revision,"user-wave-pass",different.WithTime(.1f)); }
                catch(RenderContractException e) { rejected=e.Code=="AUTHORING_PARAMETER_PROGRAM"; }
                Check("wave-time-and-foreign-rejection",rejected,"Prebuilt recipe time update accepted; a different shader is rejected.");
            }
            finally { waveSession.Dispose(); }
            var waveTeardown=waveSession.Resources();
            Check("wave-teardown",waveTeardown.Created==waveTeardown.Destroyed && waveTeardown.Live==0 && waveTeardown.AllocationBytes==0,
                $"{waveTeardown.Created}/{waveTeardown.Destroyed} live={waveTeardown.Live} allocation={waveTeardown.AllocationBytes}");
            var fft = OceanFftAuthoring.Build(new OceanFftSettings { Resolution=8, Choppiness=.1f });
            OceanFftFieldComposition? field = null;
            var fftSession = job.CreateSession(paths,settings,effects);
            try
            {
                var applied = job.TryApply(fftSession,fftSession.Revision,scene,"world",settings,effects,c =>
                {
                    c.Resources.UseDeviceBudget(new RenderBudgetPolicy(nativeBytes:256L<<20,inputBytes:8L<<20));
                    field=fft.ComposeFields(c,"fft");
                    return c.Forward("scene","world","view").Color;
                },RenderTargetProfile.WindowsLight);
                Check("fft-device-apply",applied.Applied,string.Join(';',applied.Diagnostics.Select(d=>d.Code+":"+d.Message)));
                Check("fft-device-inspect",field!.Stages.All(s=>s.Shader.Program.Capacity==ShaderCapacity.DeviceBudget) && fft.Shader.Program.Capacity==ShaderCapacity.Standard,
                    $"stages={field!.Stages.Count}, original={fft.Shader.Program.Capacity}");
                fftSession.SetParameters(fftSession.Revision,"user-"+field.TimePassId,field.WithTime(.1f));
                fftSession.Draw(scene.ToForwardFrameInput());
                Check("fft-time-draw",fftSession.ReadPipelineTensor(field.SpatialBuffer.ResourceId).All(float.IsFinite),"Finite FFT field after a time update.");
            }
            finally { fftSession.Dispose(); }
            var fftTeardown=fftSession.Resources();
            Check("fft-teardown",fftTeardown.Created==fftTeardown.Destroyed && fftTeardown.Live==0 && fftTeardown.AllocationBytes==0,
                $"{fftTeardown.Created}/{fftTeardown.Destroyed} live={fftTeardown.Live} allocation={fftTeardown.AllocationBytes}");
            File.WriteAllLines(Path.Combine(output,"report.txt"), evidence); return 0;
        }
        catch (Exception error)
        { evidence.Add(error.ToString()); File.WriteAllLines(Path.Combine(output,"report.txt"), evidence); Console.Error.WriteLine(error); return 1; }
    }
}
