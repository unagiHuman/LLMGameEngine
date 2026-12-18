using Engine.Js.Game;
using Microsoft.JavaScript.NodeApi;

namespace Engine.Js.Ecs.Fast;

/// <summary>J14b: a JS game (JsGame.Run, template js-ecs-fast) reads the ECS fast path through FastRenderBridge.
/// The page uses the same js/engine/ecs.js (EcsBridge) as with EcsRenderBridge.</summary>
public static class FastJsGame
{
    /// <summary>The bridge's shared arrays as globalThis.__ecs (describe, matrices[], entities[], counts, events,
    /// requests; the EcsRenderBridge layout), which js/engine/ecs.js (EcsBridge) reads. Call it in
    /// JsGameOptions.Setup (also on a development reload), after FastRenderBridge.Rebuild().</summary>
    public static void ExposeEcs(this JsGameContext context, FastRenderBridge bridge)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(bridge);
        var o = JSValue.CreateObject();
        o["describe"] = bridge.Describe();
        var m = JSValue.CreateArray(bridge.KindCount); var e = JSValue.CreateArray(bridge.KindCount);
        for (int i = 0; i < bridge.KindCount; i++) { m[i] = JSValue.CreateExternalArrayBuffer(bridge.Matrices(i)); e[i] = JSValue.CreateExternalArrayBuffer(bridge.Entities(i)); }
        o["matrices"] = m; o["entities"] = e;
        o["counts"] = JSValue.CreateExternalArrayBuffer(bridge.Counts); o["events"] = JSValue.CreateExternalArrayBuffer(bridge.Events);
        o["requests"] = JSValue.CreateExternalArrayBuffer(bridge.Requests);
        context.SetGlobal("__ecs", o);
    }
}
