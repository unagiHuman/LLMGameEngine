using System.Globalization;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    /// <summary>A small displaced near grid and its far rings on the GPU: ring 0 must copy the near boundary bit for
    /// bit, outer rings must match the CPU blend of the copied edge and the far plane, and normals stay unit length.</summary>
    private static int OceanFarFieldGpuRun(string[] args)
    {
        var options = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 0; i < args.Length; i++)
            if (i + 1 >= args.Length || args[i] is not ("--output" or "--engine-root" or "--shaders") || !options.TryAdd(args[i], args[++i])) return 2;
        if (options.Count != 3) return 2;
        string output = Path.GetFullPath(options["--output"]);
        if (Directory.Exists(output) || File.Exists(output)) return 2;
        Directory.CreateDirectory(output);
        var report = new PipelineReport
        {
            Runtime = RuntimeFeature.IsDynamicCodeSupported ? "CoreCLR" : "NativeAOT",
            ProcessId = Environment.ProcessId, HostPath = Environment.ProcessPath!
        };
        report.HostSha256 = Hash(File.ReadAllBytes(report.HostPath));
        report.BuildHash = Hash(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory,
            RuntimeFeature.IsDynamicCodeSupported ? "Engine.Rendering.PipelineProbe.dll" : "Engine.Rendering.PipelineProbe.exe")));
        try
        {
            var grid = new OceanGridDefinition(9, 7, new(16, 12), new(2, .5f, -3));
            var far = new OceanFarFieldDefinition { Grid = grid, Rings = 5, FirstDistance = 1, OuterDistance = 200, BlendDistance = 30 };
            Check("far-field-definition", far.PerimeterVertexCount == 28 && far.VertexCount == 168 && far.Distance(0) == 0 && far.Distance(1) == 1
                && MathF.Abs(far.Distance(5) - 200) < 1e-3f && far.Distance(2) < far.Distance(3) && far.RestPosition(0, 0) == new Vector3(-6, .5f, -9)
                && far.RestPosition(3, 0).X < -6 && far.FarWeight(0) == 0 && far.FarWeight(5) == 1,
                "Perimeter, geometric ring distances, rest corners and blend weights follow the declared definition.");
            var mesh = OceanFarFieldAuthoring.CreateGeometry(far, "far-water");
            Check("far-field-topology", mesh.Vertices.Length == 168 && mesh.Indices.Length == 5 * 28 * 6 && mesh.Indices.Max() < 168,
                "The ring mesh closes around the perimeter with two triangles per ring cell.");
            void Reject(string name, string code, Action action)
            {
                try { action(); }
                catch (RenderContractException error) { Check("far-field-reject-" + name, error.Code == code, error.Message); return; }
                Check("far-field-reject-" + name, false, "Accepted an invalid far field.");
            }
            Reject("rings", "OCEAN_FAR_FIELD_DEFINITION", () => (far with { Rings = 0 }).Validate());
            Reject("outer", "OCEAN_FAR_FIELD_DEFINITION", () => (far with { OuterDistance = .5f }).Validate());
            Reject("vertex", "OCEAN_FAR_FIELD_VERTEX", () => far.RestPosition(6, 0));

            using var cooker = new ShaderDevelopmentCooker(options["--engine-root"], Path.Combine(output, "cook"));
            var job = new RenderAuthoringJob(cooker); string shaders = options["--shaders"];
            var paths = new ForwardShaderPaths(Path.Combine(shaders, "forward.vert.spv"), Path.Combine(shaders, "hdr.frag.spv"),
                Path.Combine(shaders, "shadow.vert.spv"), Path.Combine(shaders, "ui.vert.spv"), Path.Combine(shaders, "ui.frag.spv"),
                Path.Combine(shaders, "forward.frag.spv.reflection.json"));
            var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv"));
            var settings = new RenderPipelineSettings(16, 16, 16, 16);
            var inputScene = Input(report.BuildHash).Scene; var material = inputScene.Materials[0];
            var scene = new RenderSceneBuilder().AddMesh(OceanGeometryAuthoring.CreateGeometry(grid, "near-water")).AddMesh(mesh).AddMaterial(material)
                .AddInstance("near", "near-water", material.Id, Matrix4x4.Identity, 1, false)
                .AddInstance("far", "far-water", material.Id, Matrix4x4.Identity, 2, false)
                .AddCamera("view", ForwardCamera.Patch).BuildFrame(Input(report.BuildHash).Binding, "view", shadowEnabled: false);
            var input = scene.ToForwardFrameInput();
            OceanGeometryComposition? nearComposition = null; OceanFarFieldComposition? farComposition = null;
            RenderColor Compose(RenderAuthoringComposer c)
            {
                var view = c.Forward("scene", "world", "view");
                nearComposition = OceanGeometryAuthoring.Build(c, grid, "near-water", "near-water", new(new(-7, -1, -10), new(11, 2, 4)), (b, uv) =>
                {
                    var g = b.Graph;
                    g.RegisterNative(new("farTestNear", ShaderValueType.Float3, ShaderSemantic.None, [new("uv", ShaderValueType.Float2)],
                        "float3(-6.0+16.0*uv.x,0.5+0.3*sin(uv.x*7.0)*cos(uv.y*5.0),-9.0+12.0*uv.y)", [ShaderStage.Compute], ["float32"]));
                    g.RegisterNative(new("farTestTx", ShaderValueType.Float3, ShaderSemantic.None, [new("uv", ShaderValueType.Float2)],
                        "float3(16.0,2.1*cos(uv.x*7.0)*cos(uv.y*5.0),0.0)", [ShaderStage.Compute], ["float32"]));
                    g.RegisterNative(new("farTestTz", ShaderValueType.Float3, ShaderSemantic.None, [new("uv", ShaderValueType.Float2)],
                        "float3(0.0,-1.5*sin(uv.x*7.0)*sin(uv.y*5.0),12.0)", [ShaderStage.Compute], ["float32"]));
                    return new(g.Call<ShaderFloat3>("farTestNear", null, ShaderValue.From(uv)), g.Call<ShaderFloat3>("farTestTx", null, ShaderValue.From(uv)),
                        g.Call<ShaderFloat3>("farTestTz", null, ShaderValue.From(uv)));
                });
                farComposition = OceanFarFieldAuthoring.Build(c, nearComposition, far, "far-water", "far-water", new(new(-210, -1, -215), new(215, 2, 205)));
                return view.Color;
            }
            using var session = job.CreateSession(paths, settings, effects);
            try
            {
                report.Device = session.DeviceInfo;
                var apply = job.TryApply(session, session.Revision, scene, "world", settings, effects, Compose, RenderTargetProfile.WindowsLight);
                AtmosphereTeardowns(apply, report);
                Check("far-field-apply", apply.Applied, string.Join(';', apply.Diagnostics.Select(d => d.Code + ":" + d.Message)));
                session.Draw(input);
                var nearValues = session.ReadPipelineTensor(nearComposition!.Vertices.ResourceId);
                var farValues = session.ReadPipelineTensor(farComposition!.Vertices.ResourceId);
                Check("far-field-finite", farValues.Length == far.VertexCount * 8 && farValues.All(float.IsFinite), "Every far vertex channel is finite.");
                int n = far.PerimeterVertexCount; bool seam = true; double maximum = 0, normalError = 0; var rows = new List<string>();
                Vector3 NearPosition(int x, int z) { int t = (z * grid.Width + x) * 8; return new(nearValues[t], nearValues[t + 1], nearValues[t + 2]); }
                Vector3 NearNormal(int x, int z) { int t = (z * grid.Width + x) * 8; return new(nearValues[t + 3], nearValues[t + 4], nearValues[t + 5]); }
                for (int r = 0; r <= far.Rings; r++) for (int k = 0; k < n; k++)
                {
                    int t = (r * n + k) * 8; var (x, z) = far.BoundaryVertex(k);
                    var position = new Vector3(farValues[t], farValues[t + 1], farValues[t + 2]);
                    var normal = new Vector3(farValues[t + 3], farValues[t + 4], farValues[t + 5]);
                    normalError = Math.Max(normalError, Math.Abs(normal.Length() - 1));
                    if (r == 0)
                    {
                        for (int lane = 0; lane < 8; lane++) seam &= BitConverter.SingleToInt32Bits(farValues[t + lane]) == BitConverter.SingleToInt32Bits(nearValues[(z * grid.Width + x) * 8 + lane]);
                        continue;
                    }
                    float w = far.FarWeight(r); var rest = far.RestPosition(r, k); var edge = far.RestPosition(0, k);
                    var expected = Vector3.Lerp(NearPosition(x, z) + new Vector3(rest.X - edge.X, 0, rest.Z - edge.Z), rest, w);
                    var expectedNormal = Vector3.Normalize(Vector3.Lerp(NearNormal(x, z), Vector3.UnitY, w));
                    double error = Math.Max(Vector3.Distance(position, expected) / Math.Max(1, expected.Length()), Vector3.Distance(normal, expectedNormal));
                    maximum = Math.Max(maximum, error);
                    if (k % 7 == 0) rows.Add(string.Join(',', new float[] { r, k, expected.X, expected.Y, expected.Z, position.X, position.Y, position.Z }
                        .Select(v => v.ToString("R", CultureInfo.InvariantCulture))));
                }
                File.WriteAllLines(Path.Combine(output, "far-samples.csv"), ["ring,k,cpuX,cpuY,cpuZ,gpuX,gpuY,gpuZ", .. rows]);
                Check("far-field-seam-exact", seam, "Ring 0 copies every near boundary vertex lane bit for bit, so the meshes share their edge.");
                Check("far-field-cpu-reference", maximum < 2e-5,
                    "Outer rings match the CPU blend of the copied edge and the flat far plane: max relative=" + maximum.ToString("R", CultureInfo.InvariantCulture));
                Check("far-field-unit-normals", normalError < 1e-5, "Blended normals stay unit length: max=" + normalError.ToString("R", CultureInfo.InvariantCulture));
            }
            finally { session.Dispose(); report.Teardowns.Add(session.Resources()); }
            Check("far-field-native-reclaimed", report.Teardowns.Count > 0
                && report.Teardowns.All(t => t.Created == t.Destroyed && t.Live == 0 && t.AllocationBytes == 0),
                "Every tracked native resource and allocation is reclaimed.");
            report.Status = "passed"; report.GpuStatus = "passed";
        }
        catch (Exception error) { report.Status = "failed"; report.Failure = error.ToString(); Console.Error.WriteLine(error); }
        report.Checks = Checks.ToArray();
        File.WriteAllText(Path.Combine(output, "report.json"), JsonSerializer.Serialize(report, PipelineJson.Default.PipelineReport));
        Console.WriteLine(report.Status + " " + Path.Combine(output, "report.json")); return report.Status == "passed" ? 0 : 1;
    }
}
