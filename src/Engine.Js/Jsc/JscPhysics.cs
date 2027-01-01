#nullable enable
using Engine.Gameplay;
using Microsoft.JavaScript.NodeApi;
using static Engine.Js.Jsc.JscNative;

namespace Engine.Js.Jsc;

// Each solver gets a private context group. Only owned arrays cross threads.
// No Node-API handle or page context is touched by the simulation thread.
internal sealed class JscPhysics : IDisposable
{
    private readonly record struct Packet(float[] Values, double Id, double Time);
    private readonly HashSet<SimulationLane<Packet, float[]>> active = [];

    internal JSValue Open(string source)
    {
        JscRuntime? solver = null;
        var lane = new SimulationLane<Packet, float[]>(p =>
        {
            solver ??= new JscRuntime();
            return solver.AdvancePhysics(source, p.Values, p.Id, p.Time);
        }, () => solver?.Dispose());
        active.Add(lane);
        var api = JSValue.CreateObject();
        api["submit"] = JSValue.CreateFunction("submit", args =>
        {
            var data = args[0].GetTypedArrayData<float>().ToArray();
            if (!lane.TrySubmit(new(data, (double)args[1], (double)args[2])))
                throw new InvalidOperationException("JS_SIMULATION_BUSY");
            return JSValue.Undefined;
        });
        api["poll"] = JSValue.CreateFunction("poll", _ =>
        {
            if (!lane.TryTake(out var data)) return JSValue.Null;
            return JSValue.CreateExternalArrayBuffer(data.AsMemory());
        });
        api["terminate"] = JSValue.CreateFunction("terminate", _ =>
        {
            if (active.Remove(lane)) lane.Stop();
            return JSValue.Undefined;
        });
        return api;
    }

    public void Dispose()
    {
        foreach (var lane in active) lane.Stop();
        active.Clear();
    }
}

internal sealed unsafe partial class JscRuntime
{
    private nint physicsStep;
    internal float[] AdvancePhysics(string source, float[] values, double id, double time)
    {
        if (physicsStep == 0) physicsStep = Permanent(source);
        nint error = 0;
        nint input = JSObjectMakeTypedArray(ctx, TypedArrayType.Float32, (nuint)values.Length, &error);
        if (error != 0 || input == 0) throw new InvalidOperationException("JS_SIMULATION_INPUT");
        JSValueProtect(ctx, input);
        try
        {
            values.AsSpan().CopyTo(Floats(input));
            nint* args = stackalloc nint[] { input, JSValueMakeNumber(ctx, id), JSValueMakeNumber(ctx, time) };
            nint output = JSObjectCallAsFunction(ctx, physicsStep, 0, 3, args, &error);
            if (error != 0) throw new InvalidOperationException("JS_SIMULATION_STEP: " + Describe(error));
            if (output == 0) throw new InvalidOperationException("JS_SIMULATION_OUTPUT");
            JSValueProtect(ctx, output);
            try { return Floats(output).ToArray(); }
            finally { JSValueUnprotect(ctx, output); }
        }
        finally { JSValueUnprotect(ctx, input); }
    }

    // JavaScriptCore's pointer is valid only up to the next call into JSC.
    private Span<float> Floats(nint view)
    {
        nint error = 0;
        if (JSValueGetTypedArrayType(ctx, view, &error) != TypedArrayType.Float32 || error != 0)
            throw new InvalidOperationException("JS_SIMULATION_FLOAT32");
        nuint length = JSObjectGetTypedArrayByteLength(ctx, view, &error);
        if (error != 0) throw new InvalidOperationException("JS_SIMULATION_LENGTH");
        if (length == 0) return [];
        nuint offset = JSObjectGetTypedArrayByteOffset(ctx, view, &error);
        if (error != 0) throw new InvalidOperationException("JS_SIMULATION_OFFSET");
        nint buffer = JSObjectGetTypedArrayBuffer(ctx, view, &error);
        if (buffer == 0 || error != 0) throw new InvalidOperationException("JS_SIMULATION_BUFFER");
        nint start = JSObjectGetArrayBufferBytesPtr(ctx, buffer, &error);
        if (start == 0 || error != 0) throw new InvalidOperationException("JS_SIMULATION_DATA");
        return new Span<float>((byte*)start + offset, checked((int)(length / sizeof(float))));
    }
}
