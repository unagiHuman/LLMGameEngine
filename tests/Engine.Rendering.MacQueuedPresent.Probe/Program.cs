using System.Numerics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Engine.Gameplay;
using Engine.Platform.Windows;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

// Overlapped local frames must show the same pixels as Present, with the built-in finish, without one,
// and with a declared color pipeline, for value inputs and for authoring frames. args: folder of the compiled standard shaders.
string S(string name) => Path.Combine(args[0], name);
int failed = 0;
void Check(string name, bool ok, string detail = "") { if (!ok) failed++; Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {name} {detail}"); }
string Hash(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
var binding = new ForwardBinding("queued-present", Hash("build"), "state", Hash("state"), Hash("assets"), 1, 1, 1);
var paths = new ForwardShaderPaths(S("forward.vert.spv"), S("hdr.frag.spv"), S("shadow.vert.spv"), S("ui.vert.spv"), S("ui.frag.spv"),
    S("forward.frag.spv.reflection.json")) { OverlayShaders = new(S("ui-overlay.vert.spv"), S("ui-overlay.frag.spv")) };
var white = new Texture2DAsset(1, 1, [255, 255, 255, 255], TextureColorSpace.Data, TextureFilter.Linear);
var gray = new Texture2DAsset(1, 1, [90, 90, 90, 255], TextureColorSpace.Data, TextureFilter.Linear);
using var window = new GameWindow(new InputActionMap([new("exit", InputSource.Keyboard, "escape")]), new("Queued present") { Visible = false, Width = 1280, Height = 720 });

// One frame of the test sequence. Every kind of edit that a running game makes appears in it.
RenderSceneFrame Frame(int n)
{
    var panel = ForwardGeometry.Quad("panel", .7f);
    for (int i = 0; i < panel.Vertices.Length; i++) panel.Vertices[i].Position.X *= .5f + .05f * (n % 7);
    var scene = new RenderSceneBuilder().AddMesh(panel)
        .AddMesh(Strip(1 + n * 5 % 11))
        .AddMesh(n % 12 < 6 ? ForwardGeometry.Quad("other", .6f) : ForwardGeometry.Sphere("other"))
        .AddOpaqueMaterial("paint", new(.7f, .1f * (n % 5), .2f, 1)).AddOpaqueMaterial("second", new(.1f, .3f, .8f, 1));
    scene.AddInstance("a", "panel", "paint", Matrix4x4.CreateTranslation(.03f * (n % 9), 0, 0), 1, false);
    scene.AddInstance("b", "other", "second", Matrix4x4.CreateScale(.3f) * Matrix4x4.CreateTranslation(-.5f, .3f, 0), 2, false);
    scene.AddInstance("d", "strip", "paint", Matrix4x4.CreateTranslation(0, -.4f, 0), 4, false);
    if (n % 4 == 3) scene.AddInstance("c", "panel", "second", Matrix4x4.CreateScale(.4f) * Matrix4x4.CreateTranslation(.4f, -.6f, 0), 3, false);
    scene.AddCamera("view", ForwardCamera.Patch);
    for (int q = 0; q <= n % 3; q++) scene.AddUi(new UiQuad(.02f + .05f * q + .002f * n, .03f, .03f, .05f, new(1, .5f, 0, 1)));
    var frame = scene.BuildFrame(binding with { Tick = n }, "view", shadowEnabled: false);
    return n % 5 == 0 ? frame : frame.WithOverlay(Layer(n % 2 == 0 ? white : gray, 900 + 5 * n));
}
// Its size changes in every frame, as the faces of something that is being cut.
ForwardMesh Strip(int quads)
{
    var one = ForwardGeometry.Quad("one", .65f); var vertices = new List<ForwardVertex>(); var indices = new List<uint>();
    for (int q = 0; q < quads; q++) { foreach (uint i in one.Indices) indices.Add(i + (uint)vertices.Count); foreach (var v in one.Vertices) vertices.Add(v with { Position = new(-.8f + .14f * q + v.Position.X * .1f, v.Position.Y * .1f, v.Position.Z) }); }
    return new ForwardMesh("strip", [.. vertices], [.. indices], Hash("strip"), "probe");
}
UiLayer Layer(Texture2DAsset texture, int x) => (UiLayer)typeof(UiLayer).GetConstructors(BindingFlags.NonPublic | BindingFlags.Instance).First(c => c.GetParameters().Length == 4)
    .Invoke([1920, 1080, new[] { new UiImageQuad(texture, new(x, 520, 80, 40), new(0, 0, 1, 1), Vector4.One) }, null]);

const int Count = 48;
foreach (string kind in new[] { "finish", "plain", "declared" })
foreach (var mode in new[] { RenderPresentMode.Fifo, RenderPresentMode.Immediate })
{
    string name = kind + "-" + mode; bool finish = kind == "finish", declared = kind == "declared";
    ForwardRenderer Renderer() => finish
        ? new(paths, new RenderPipelineSettings(1920, 1080, 1920, 1080, Exposure: 1.2f, Contrast: 1.1f, Fxaa: true), new RenderPipelineShaderPaths(S("effects.comp.spv")), gpuPresentation: true)
        : declared ? AuthorShaderComposition.CreateStandardHdrForward(paths, new RenderPipelineSettings(1920, 1080, 1920, 1080), true, true)
        : ForwardRenderer.CreateDefault(paths with { Fragment = S("forward.frag.spv") }, gpuPresentation: true);
    ForwardRenderer renderer;
    try { renderer = Renderer(); } catch (RenderContractException error) when (declared) { Console.WriteLine($"skip {name}: {error.Message}"); continue; }
    var expected = new byte[Count][];
    using (renderer)
    using (var single = renderer.CreateWindowPresenter(window.Handle, mode, new RenderFramePacing(1)))
        for (int n = 0; n < Count; n++) { window.PumpEvents(); if (declared) single.Present(Frame(n), AuthorShaderComposition.SceneId, true); else single.Present(Frame(n).ToForwardFrameInput(), true); expected[n] = single.CaptureDiagnosticRgba(); }
    Check(name + "-reference", Enumerable.Range(1, Count - 1).All(n => !expected[n].AsSpan().SequenceEqual(expected[n - 1])), "every edit is visible");
    foreach (bool values in declared ? [false] : new[] { true, false })
    {
        var overlapped = Renderer(); var local = overlapped.CreateWindowPresenter(window.Handle, mode, new RenderFramePacing(2));
        string route = name + (values ? "-values" : "-authored"); int same = 0, captures = 0, most = 0; var reasons = new HashSet<string>();
        void Begin(int n)
        {
            if (declared) { local.BeginPresent(Frame(n), AuthorShaderComposition.SceneId); return; }
            if (!values) { local.BeginPresent(Frame(n)); return; }
            var input = Frame(n).ToForwardFrameInput(); local.BeginPresent(input);
            // The caller owns its arrays again as soon as the submission returns.
            foreach (var mesh in input.Scene.Meshes) Array.Clear(mesh.Vertices); Array.Clear(input.Scene.Instances); Array.Clear(input.Ui);
        }
        for (int n = 0; n < Count; n++)
        {
            window.PumpEvents(); Begin(n); var r = overlapped.Resources(); most = Math.Max(most, (int)(r.SubmittedSerial - r.CompletedSerial));
            if (local.InspectFramePacing().FallbackReason is { } reason) reasons.Add(reason);
            // Capture after runs of one to seven overlapped frames.
            if (n % 8 != 7 && n % 5 != 4) continue;
            local.EndPresent(captureDiagnostic: true); captures++; if (expected[n].AsSpan().SequenceEqual(local.CaptureDiagnosticRgba())) same++; else Console.WriteLine($"     frame {n} differs");
        }
        Check(route + "-pixels", same == captures, $"{same} of {captures}"); Check(route + "-overlap", most == 2, $"at most {most} pending; fallbacks: {string.Join(", ", reasons)}");
        bool rejected = false; Begin(1); Begin(2);
        var bad = Frame(3).ToForwardFrameInput(); bad.Scene.Meshes[0].Vertices[0].Position.X = float.NaN;
        try { local.BeginPresent(bad); } catch (Exception error) when (error is RenderContractException or ArgumentException) { rejected = true; }
        Check(route + "-rejects", rejected && local.PresentPending, "a bad input leaves the accepted frame pending");
        local.EndPresent(true); Check(route + "-after-reject", expected[2].AsSpan().SequenceEqual(local.CaptureDiagnosticRgba()));
        Begin(4); Begin(5); local.Resize(1000, 600); Begin(6); local.EndPresent(true); Check(route + "-resize", expected[6].AsSpan().SequenceEqual(local.CaptureDiagnosticRgba()));
        Begin(7); Begin(8); local.Dispose(); overlapped.Dispose(); var left = overlapped.Resources(); Check(route + "-released", left.Live == 0 && local.Resources().Live == 0, $"{left.Live} and {local.Resources().Live} left with two frames pending at the end");
    }
}
Console.WriteLine(failed == 0 ? "all passed" : $"{failed} failed"); return failed == 0 ? 0 : 1;
