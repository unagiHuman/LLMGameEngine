using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using THREE = Engine.Three.THREE;
using System.Text.Json;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static void ThreeFrameAllocationChecks()
    {
        var renderer = new THREE.WebGLRenderer();
        var camera = new THREE.PerspectiveCamera(55, 1, .1, 10);
        camera.position.z = 3;
        var scene = new THREE.Scene();
        scene.add(new THREE.Mesh(new THREE.PlaneGeometry(1, 1), new THREE.ShaderMaterial(new()
        {
            fragmentShader = "void main(){ gl_FragColor = vec4(1.0); }"
        })));
        var view = new THREE.WebGLRenderTarget(64, 64);
        renderer.setAnimationLoop(() =>
        {
            renderer.setRenderTarget(view);
            renderer.render(scene, camera);
            renderer.setRenderTarget(null);
            renderer.render(scene, camera);
        });
        renderer.CapturePrograms();
        var builder = new RenderSceneBuilder();
        builder.AddCamera("main", renderer.Setup(builder));
        string hash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData("{}"u8));
        var binding = new ForwardBinding("allocation", hash, "{}", hash, hash, 0, 1, 1);
        var target = new UploadReuseTarget(128);
        var staging = new RenderGpuUploadStaging<UploadReuseTarget>(false);
        long preparation = 0, submission = 0;
        void Frame(int i)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            var current = renderer.Update(builder, i * 16, static (_, _, _) => { });
            var views = renderer.SceneViews()!;
            var frame = builder.BuildRetainedFrame(binding, "main");
            long prepared = GC.GetAllocatedBytesForCurrentThread();
            if (frame.Camera != current) throw new InvalidOperationException("Unexpected camera change");
            Span<System.Numerics.Matrix4x4> matrices = stackalloc System.Numerics.Matrix4x4[2]
                { current.ViewProjection, views.Views[0].Camera.ViewProjection };
            staging.BeginFrame();
            staging.Append(target, 0, 128, MemoryMarshal.AsBytes(matrices));
            ReplayGpuUploadWrites(staging);
            staging.MarkSubmitted();
            staging.CompleteFence();
            submission += GC.GetAllocatedBytesForCurrentThread() - prepared;
            preparation += prepared - before;
        }
        for (int i = 0; i < 32; i++) Frame(i);
        preparation = submission = 0;
        for (int i = 32; i < 160; i++) Frame(i);
        Check("three-steady-frame-cpu", preparation == 0 && submission == 0,
            $"128 retained frames with main and offscreen draws. CPU preparation {preparation} B, upload submission {submission} B.");
        staging.Clear();
    }

    private static int RenderFrameAllocationApiRun()
    {
        var report=new PipelineReport{GpuStatus="not-requested",Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT"};
        try{RenderShaderValueReuseChecks();RenderGpuUploadReuseChecks();ThreeFrameAllocationChecks();report.Status="passed";}
        catch(Exception error){report.Status="failed";report.Failure=error.ToString();}
        report.Checks=Checks.ToArray();Console.WriteLine(JsonSerializer.Serialize(report,PipelineJson.Default.PipelineReport));
        return report.Status=="passed"?0:1;
    }
}
