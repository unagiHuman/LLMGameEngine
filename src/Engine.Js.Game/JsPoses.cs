using Microsoft.JavaScript.NodeApi;

namespace Engine.Js.Game;

/// <summary>One synchronous call per pose. The page can retain references to bone properties and matrix elements.</summary>
internal sealed class JsPoses : IJsPageExtension
{
    public void Setup(JsPageExtensionContext context)
    {
        var poses = JSValue.CreateObject();
        poses["mark"] = JsPoseSolve.Mark; // the page leaves a host of another version alone
        poses["create"] = JSValue.CreateFunction("create", a =>
        {
            int count = a[0].GetValueInt32();
            if (count is < 1 or > 4096) throw new ArgumentException("JS_POSE_ARGUMENTS");
            var pose = new JsPoseSolve(count);
            var o = JSValue.CreateObject();
            o["A"] = new JSTypedArray<double>(pose.A);
            o["body"] = JSValue.CreateFunction("body", _ => { pose.body(); return default; });
            o["animal"] = JSValue.CreateFunction("animal", _ => { pose.animal(); return default; });
            return o;
        });
        var global = context.Global;
        global["__enginePoses"] = poses;
    }

    public bool Finish(JsPageExtensionContext context, Dictionary<string, object> summary) => true;
}
