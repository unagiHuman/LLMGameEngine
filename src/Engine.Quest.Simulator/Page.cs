using Engine.Js;
using Engine.Rendering.Vulkan;
using Engine.Rendering.WebGL2;
using Silk.NET.OpenXR;
using System.Text.Json;

sealed class Page : IDisposable
{
    readonly JsWebGl2Host js;
    readonly WebGl2Backend backend;
    readonly ForwardRenderer renderer;
    public Silk.NET.Vulkan.Image Output { get; private set; }
    public Page(ForwardRenderer renderer, WebGl2Backend backend, string html)
    {
        this.renderer = renderer;
        this.backend = backend;
        var root = AppContext.BaseDirectory;
        js = new(backend, Submit, Path.Combine(root, JsWebGl2Host.LibNodeFileName), ringParts: 1);
        try
        {
            var config = JsonSerializer.Serialize(new { html = File.ReadAllText(html), url = new Uri(Path.GetFullPath(html)).AbsoluteUri, preload = Path.Combine(root, "js", "quest.mjs"), width = 1680, height = 880 });
            js.Run(Path.Combine(root, "js", "page-entry.js"), g =>
            {
                g["__pageConfig"] = config;
                g["questSimulator"] = true;
            });
        }
        catch { js.Dispose(); throw; }
    }
    void Submit(WebGl2CommandFrame frame, bool wait)
    {
        if (frame != null) backend.Enqueue(frame);
        Output = renderer.DrawExternalFrame();
    }
    static float[] Eye(View v) => [v.Pose.Position.X,v.Pose.Position.Y,v.Pose.Position.Z,
        v.Pose.Orientation.X,v.Pose.Orientation.Y,v.Pose.Orientation.Z,v.Pose.Orientation.W,
        v.Fov.AngleLeft,v.Fov.AngleRight,v.Fov.AngleDown,v.Fov.AngleUp];
    public void Draw(View left, View right, double time, int index, object hands)
    {
        if (js.Call("questPose", JsonSerializer.Serialize(new { eyes = new[] { Eye(left), Eye(right) }, hands })) != "ready") throw new InvalidOperationException("Missing stereo handler");
        Submit(js.CallFrame("frame", time, index), true);
        js.RunEventLoop();
    }
    public void Capture() => Submit(js.CallFrame("capture", Path.GetFullPath("stereo.png")), true);
    public void Blur() => js.Call("questBlur");
    public string Status() => js.Call("questStatus");
    public void Dispose() { try { js.Call("questStop"); } finally { js.Dispose(); } }
}
