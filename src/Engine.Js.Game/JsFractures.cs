using Microsoft.JavaScript.NodeApi;

namespace Engine.Js.Game;

/// <summary>The C# half of js/engine/fracture.js: globalThis.__engineFractures on every page. create() gives the pieces of one scene, with the arrays of
/// fracture-solve.js, which belong to C#; run() moves them all. Docs: spec/js-fracture-v1.md.</summary>
internal sealed class JsFractures : IJsPageExtension
{
    public void Setup(JsPageExtensionContext context)
    {
        var o = JSValue.CreateObject(); o["create"] = JSValue.CreateFunction("create", _ => Create());
        var global = context.Global; global["__engineFractures"] = o;
    }
    public bool Finish(JsPageExtensionContext context, Dictionary<string, object> summary) => true;

    private static JSValue Create()
    {
        var solve = new JsFractureSolve(); var o = JSValue.CreateObject();
        o["room"] = JSValue.CreateFunction("room", a =>
        {
            var bodies = a[0].GetValueInt32(); if (bodies is < 1 or > 1 << 17) throw new ArgumentException("JS_FRACTURE_ARGUMENTS"); solve.room(bodies);
            var r = JSValue.CreateObject(); r["B"] = new JSTypedArray<double>(solve.B); r["G"] = new JSTypedArray<double>(solve.G); r["H"] = new JSTypedArray<double>(solve.H); return r;
        });
        o["triangles"] = JSValue.CreateFunction("triangles", a => new JSTypedArray<double>(solve.triangles(a[0].GetValueInt32())));
        o["blocks"] = JSValue.CreateFunction("blocks", _ => { solve.blocks(); return default; });
        o["swift"] = JSValue.CreateFunction("swift", a => { solve.swift = a[0].GetValueDouble(); return default; });
        o["place"] = JSValue.CreateFunction("place", a => { solve.place(a[0].GetValueInt32(), a[1].GetValueDouble()); return default; });
        o["wake"] = JSValue.CreateFunction("wake", a => { solve.wake(a[0].GetValueInt32()); return default; });
        o["run"] = JSValue.CreateFunction("run", a => { solve.bodies = a[1].GetValueInt32(); solve.run(a[0].GetValueInt32()); return default; });
        return o;
    }
}
