using Engine.Js;
using Engine.XR;
using Engine.XR.OpenXR;
using Engine.Rendering.Vulkan;
using Engine.Rendering.WebGL2;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Numerics;

sealed record PageConfig(string html, string url, string preload, int width, int height);
sealed record HandData(float[] aim, float[] grip, float trigger, float squeeze, float x, float y,
    bool primary, bool secondary, bool stickPressed);
sealed record UpdateData(double time, bool focused, float[] head, HandData? left, HandData? right);
sealed record EyeData(int eye, int width, int height, float[] pose, float[] projection);

[JsonSerializable(typeof(PageConfig))]
[JsonSerializable(typeof(UpdateData))]
[JsonSerializable(typeof(float[]))]
[JsonSerializable(typeof(EyeData))]
[JsonSerializable(typeof(EyeData[]))]
sealed partial class PageJson : JsonSerializerContext { }

sealed class Page(string html) : IXRMultiviewApplication, IDisposable
{
    JsWebGl2Host js = null!;
    WebGl2Backend backend = null!;
    ForwardRenderer renderer = null!;
    int updates, draws;
    public ForwardFrameRecorder CreateRecorder(string[] deviceExtensions) =>
        backend = new WebGl2Backend(new WebGl2BackendOptions
        {
            DrawsWholeFrame = true,
            WholePasses = false,
            CanvasWidth = 300,
            CanvasHeight = 150,
#if ENGINE_ANDROID
            ShaderPackage = Path.Combine(AppContext.BaseDirectory, "shaders.pkg"),
#else
            ShaderPackage = Environment.GetEnvironmentVariable("ENGINE_XR_SHADER_INPUT"),
            GpuMarkers = true,
#endif
            UnfusedArithmetic = true,
            AdditionalDeviceExtensions = deviceExtensions
        });
    public void Initialize(ForwardRenderer device)
    {
        renderer = device;
        var root = AppContext.BaseDirectory;
#if ENGINE_ANDROID
        JsWebGl2Host.Bundle = null;
        string node = JsWebGl2Host.LibNodeFileName;
#else
        string node = Path.Combine(root, JsWebGl2Host.LibNodeFileName);
#endif
        js = new(backend, Submit, node, ringParts: 1);
        var config = JsonSerializer.Serialize(new PageConfig(File.ReadAllText(html),
            new Uri(Path.GetFullPath(html)).AbsoluteUri, Path.Combine(root, "js", "native-input.mjs"), 960, 540),
            PageJson.Default.PageConfig);
        js.Run(Path.Combine(root, "js", "page-entry.js"), g => g["__pageConfig"] = config);
        if (js.Call("engineReady") != "yes") throw new InvalidOperationException("This game has no EngineXR callbacks");
    }
    void Submit(WebGl2CommandFrame frame, bool wait)
    {
        if (frame != null) backend.Enqueue(frame);
        renderer.DrawExternalFrame();
    }
    static float[] Pose(XRPose p) => [p.Position.X, p.Position.Y, p.Position.Z, p.Rotation.X, p.Rotation.Y, p.Rotation.Z, p.Rotation.W];
    static HandData? Hand(XRController? c) => c is null ? null : new(Pose(c.Aim), Pose(c.Grip),
        c.Trigger, c.Squeeze, c.Stick.X, c.Stick.Y, c.Primary, c.Secondary, c.StickPressed);
    static float[] Projection(Matrix4x4 m) => [m.M11, m.M12, m.M13, m.M14, m.M21, m.M22, m.M23, m.M24, m.M31, m.M32, m.M33, m.M34, m.M41, m.M42, m.M43, m.M44];
    double time;
    public void Update(XRFrame frame)
    {
        time = frame.DisplayTimeNs / 1e6;
        var pulses = js.Call("engineUpdate", JsonSerializer.Serialize(new UpdateData(time, frame.Focused,
            Pose(frame.Head), Hand(frame.LeftController), Hand(frame.RightController)), PageJson.Default.UpdateData));
        if (frame.Focused && !string.IsNullOrEmpty(pulses) &&
            JsonSerializer.Deserialize(pulses, PageJson.Default.SingleArray) is { Length: 4 } h)
        {
            frame.Vibrate(true, h[0], (int)h[1]);
            frame.Vibrate(false, h[2], (int)h[3]);
        }
        updates++;
    }
    static EyeData View(int eye, XRCamera camera) => new(eye, camera.Width, camera.Height,
        Pose(camera.Pose), Projection(camera.Projection(.1f, 100, false)));
    public bool SupportsMultiview => js.Call("engineStereoReady") == "yes";
    public void RenderStereo(XRCamera left, XRCamera right)
    {
        js.Call("engineStereo", JsonSerializer.Serialize(new[] { View(0, left), View(1, right) }, PageJson.Default.EyeDataArray));
        SubmitDraw(true);
    }
    public void RenderEye(int eye, XRCamera camera)
    {
        js.Call("engineEye", JsonSerializer.Serialize(View(eye, camera), PageJson.Default.EyeData));
        SubmitDraw(eye == 1);
    }
    void SubmitDraw(bool last)
    {
        backend.Enqueue(js.CallFrame("frame", time, draws++));
        if (last) js.RunEventLoop();
    }
    public void Capture(int eye, int width, int height, byte[] rgba)
    {
#if !ENGINE_ANDROID
        File.WriteAllBytes($"eye{eye}.rgba", rgba);
        File.WriteAllText($"eye{eye}.json", JsonSerializer.Serialize(new { width, height }));
#endif
    }
    public void Blur() => js.Call("engineBlur");
#if ENGINE_ANDROID
    public string Status() => js.Call("engineStats");
#else
    public string Status() => JsonSerializer.Serialize(new { frames = updates, draws, workshop = JsonSerializer.Deserialize<JsonElement>(js.Call("engineStats")) });
#endif
    public void Shutdown()
    {
        try
        {
#if !ENGINE_ANDROID
            if (Environment.GetEnvironmentVariable("ENGINE_XR_SHADER_OUTPUT") is { Length: > 0 } file)
                Console.WriteLine($"XR shader package count={backend.WriteShaderPackage(file)}");
            if (Environment.GetEnvironmentVariable("ENGINE_XR_SHADER_INPUT") is { Length: > 0 })
            {
                Console.WriteLine("XR shader replay " + JsonSerializer.Serialize(backend.ShaderPackageSummary()));
                if (backend.ShadersCompiled != 0) throw new InvalidOperationException("Unexpected shader compilation during replay");
            }
#endif
        }
        finally { js?.Dispose(); }
    }
    public void Dispose() => backend?.DisposeCompiler();
}
