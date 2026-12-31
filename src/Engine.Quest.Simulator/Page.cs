using Engine.Js;
using Engine.XR;
using Engine.XR.OpenXR;
using Engine.Rendering.Vulkan;
using Engine.Rendering.WebGL2;
using System.Text.Json;
using System.Numerics;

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
            GpuMarkers = true,
            AdditionalDeviceExtensions = deviceExtensions
        });
    public void Initialize(ForwardRenderer device)
    {
        renderer = device;
        var root = AppContext.BaseDirectory;
        js = new(backend, Submit, Path.Combine(root, JsWebGl2Host.LibNodeFileName), ringParts: 1);
        var config = JsonSerializer.Serialize(new
        {
            html = File.ReadAllText(html),
            url = new Uri(Path.GetFullPath(html)).AbsoluteUri,
            preload = Path.Combine(root, "js", "native-input.mjs"),
            width = 960,
            height = 540
        });
        js.Run(Path.Combine(root, "js", "page-entry.js"), g => g["__pageConfig"] = config);
        if (js.Call("engineReady") != "yes") throw new InvalidOperationException("This game has no EngineXR callbacks");
    }
    void Submit(WebGl2CommandFrame frame, bool wait)
    {
        if (frame != null) backend.Enqueue(frame);
        renderer.DrawExternalFrame();
    }
    static float[] Pose(XRPose p) => [p.Position.X, p.Position.Y, p.Position.Z, p.Rotation.X, p.Rotation.Y, p.Rotation.Z, p.Rotation.W];
    static object? Hand(XRController? c) => c is null ? null : new
    {
        aim = Pose(c.Aim),
        grip = Pose(c.Grip),
        trigger = c.Trigger,
        squeeze = c.Squeeze,
        x = c.Stick.X,
        y = c.Stick.Y,
        primary = c.Primary,
        secondary = c.Secondary,
        stickPressed = c.StickPressed
    };
    static float[] Projection(Matrix4x4 m) => [m.M11, m.M12, m.M13, m.M14, m.M21, m.M22, m.M23, m.M24, m.M31, m.M32, m.M33, m.M34, m.M41, m.M42, m.M43, m.M44];
    double time;
    public void Update(XRFrame frame)
    {
        time = frame.DisplayTimeNs / 1e6;
        js.Call("engineUpdate", JsonSerializer.Serialize(new
        {
            time,
            focused = frame.Focused,
            head = Pose(frame.Head),
            left = Hand(frame.LeftController),
            right = Hand(frame.RightController)
        }));
        updates++;
    }
    static object View(int eye, XRCamera camera) => new
    {
        eye,
        width = camera.Width,
        height = camera.Height,
        pose = Pose(camera.Pose),
        projection = Projection(camera.Projection(.1f, 100, false))
    };
    public bool SupportsMultiview => js.Call("engineStereoReady") == "yes";
    public void RenderStereo(XRCamera left, XRCamera right)
    {
        js.Call("engineStereo", JsonSerializer.Serialize(new[] { View(0, left), View(1, right) }));
        SubmitDraw(true);
    }
    public void RenderEye(int eye, XRCamera camera)
    {
        js.Call("engineEye", JsonSerializer.Serialize(View(eye, camera)));
        SubmitDraw(eye == 1);
    }
    void SubmitDraw(bool last)
    {
        backend.Enqueue(js.CallFrame("frame", time, draws++));
        if (last) js.RunEventLoop();
    }
    public void Capture(int eye, int width, int height, byte[] rgba)
    {
        File.WriteAllBytes($"eye{eye}.rgba", rgba);
        File.WriteAllText($"eye{eye}.json", JsonSerializer.Serialize(new { width, height }));
    }
    public void Blur() => js.Call("engineBlur");
    public string Status() => JsonSerializer.Serialize(new { frames = updates, draws, workshop = JsonSerializer.Deserialize<JsonElement>(js.Call("engineStats")) });
    public void Shutdown() => js?.Dispose();
    public void Dispose() => backend?.DisposeCompiler();
}
