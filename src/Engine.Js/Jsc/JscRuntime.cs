#nullable enable
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.JavaScript.NodeApi.Runtime;
using static Engine.Js.Jsc.JscNative;

namespace Engine.Js.Jsc;

/// <summary>The part of Node-API the engine's page hosts use, on the system's JavaScriptCore instead of libnode (iPhone apps
/// may not make machine code at run time, so libnode's V8 is not an option there). One instance per page context; owner
/// thread only. A Node-API function that is not here throws NotSupportedException with its name (the base class).
/// A napi_value is the JSValueRef itself, protected from collection until its handle scope closes.</summary>
internal sealed unsafe partial class JscRuntime : JSRuntime, IDisposable
{
    private sealed class CallbackFrame { public nint This, Data; public nint* Args; public int Count; }
    private sealed class Function { public required JscRuntime Runtime; public napi_callback Callback; public nint Data; }
    private sealed class External { public required JscRuntime Runtime; public nint Data, Hint; public napi_finalize Finalize; }
    private sealed class Reference { public nint Value, Weak; public uint Count; }

    // Shared by every context of the process: classes hold no context.
    private static readonly nint functionClass = MakeClass("EngineFunction", true), externalClass = MakeClass("EngineExternal", false);

    private readonly nint group, ctx, undefined;
    private readonly nint functionPrototype, weakRef, weakRefDeref, errorConstructor, promiseConstructor, detach, define;
    private readonly List<nint> permanent = [];
    private readonly List<List<nint>> scopes = [[]];
    private readonly Stack<List<nint>> freeScopes = new();
    private readonly List<CallbackFrame> frames = [];
    private readonly Dictionary<nint, Reference> references = [];
    // Finalizers run in a collection, on whatever thread it runs: they wait here for the owner thread.
    private readonly System.Collections.Concurrent.ConcurrentQueue<(napi_finalize Call, nint Data, nint Hint)> finalizers = new();
    private long nextReference;
    private nint pending;
    private int held; // functions, externals and buffers that script still holds
    /// <summary>The page is disposed and every object it made has been finalized.</summary>
    public bool Finished => disposed && Volatile.Read(ref held) == 0 && finalizers.IsEmpty;
    private (napi_finalize Call, nint Data, nint Hint) instance;
    private bool disposed;

    public JscRuntime()
    {
        if (!OperatingSystem.IsMacOS() && !OperatingSystem.IsIOS()) throw new PlatformNotSupportedException("JS_JSC_PLATFORM: JavaScriptCore is part of macOS and iOS only");
        group = JSContextGroupCreate();
        ctx = JSGlobalContextCreateInGroup(group, 0);
        undefined = JSValueMakeUndefined(ctx);
        functionPrototype = Permanent("Function.prototype");
        errorConstructor = Permanent("Error"); promiseConstructor = Permanent("Promise");
        weakRef = Permanent("(v => new WeakRef(v))"); weakRefDeref = Permanent("(w => w.deref())");
        define = Permanent("((o, k, value, get, set, a) => { const d = {enumerable: !!(a & 2), configurable: !!(a & 4)}; if (get || set) { d.get = get; d.set = set; } else { d.value = value; d.writable = !!(a & 1); } Object.defineProperty(o, k, d); })");
        detach = Permanent("(b => { if (typeof b.transfer === 'function') b.transfer(); else structuredClone(b, {transfer: [b]}); })");
    }

    public napi_env Env => new(ctx);

    private nint Permanent(string expression)
    {
        nint v = Evaluate(expression, null);
        JSValueProtect(ctx, v); permanent.Add(v);
        return v;
    }

    /// <summary>Runs a classic script in the global scope; its name appears in stack traces.</summary>
    public nint Evaluate(string source, string? url)
    {
        nint code = Text(source), at = url is null ? 0 : Text(url), exception = 0;
        nint result = JSEvaluateScript(ctx, code, 0, at, 1, &exception);
        JSStringRelease(code); if (at != 0) JSStringRelease(at);
        if (exception != 0) throw new InvalidOperationException("JS_EVALUATE_FAILED: " + Describe(exception));
        return result;
    }

    private string Describe(nint error)
    {
        string message = ToManaged(error);
        if (JSValueGetType(ctx, error) != JsType.Object) return message;
        nint name = Text("stack"), exception = 0, stack = JSObjectGetProperty(ctx, error, name, &exception);
        JSStringRelease(name);
        return exception == 0 && JSValueGetType(ctx, stack) == JsType.String ? message + "\n" + ToManaged(stack) : message;
    }
    private string ToManaged(nint value)
    {
        nint exception = 0, text = JSValueToStringCopy(ctx, value, &exception);
        if (text == 0) return "?";
        var s = new string(JSStringGetCharactersPtr(text), 0, (int)JSStringGetLength(text));
        JSStringRelease(text);
        return s;
    }

    private static nint Text(ReadOnlySpan<char> s) { fixed (char* p = s) { char none; return JSStringCreateWithCharacters(p == null ? &none : p, (nuint)s.Length); } }
    private static nint Text(ReadOnlySpan<byte> utf8)
    {
        if (utf8.Length > 0 && utf8[^1] == 0) utf8 = utf8[..^1];
        if (utf8.Length > 256) return Text(Encoding.UTF8.GetString(utf8));
        Span<char> chars = stackalloc char[256];
        return Text((ReadOnlySpan<char>)chars[..Encoding.UTF8.GetChars(utf8, chars)]);
    }

    private nint Hold(object o) { Interlocked.Increment(ref held); return GCHandle.ToIntPtr(GCHandle.Alloc(o)); }
    private static nint MakeClass(string name, bool callable)
    {
        var d = new ClassDefinition { ClassName = Marshal.StringToCoTaskMemUTF8(name), Finalize = &Finalized };
        if (callable) d.CallAsFunction = &Called;
        return JSClassCreate(&d);
    }

    // ---- handles ----
    private napi_value Handle(nint value)
    {
        if (value == 0) return default;
        JSValueProtect(ctx, value); // no-op for numbers, booleans, null and undefined
        scopes[^1].Add(value);
        return new napi_value(value);
    }
    private int Open() { scopes.Add(freeScopes.TryPop(out var s) ? s : []); return scopes.Count; }
    private void Close(int depth)
    {
        while (scopes.Count >= depth && scopes.Count > 1)
        {
            var s = scopes[^1]; scopes.RemoveAt(scopes.Count - 1);
            foreach (nint v in s) JSValueUnprotect(ctx, v);
            s.Clear(); freeScopes.Push(s);
        }
    }
    /// <summary>Opens the scope of one entry into the page; <see cref="Leave"/> closes it.</summary>
    public int Enter() { RunFinalizers(); return Open(); }
    public void Leave(int depth) => Close(depth);

    private napi_status Result(nint value, nint exception, out napi_value result)
    {
        if (exception != 0) { result = default; return Raise(exception); }
        result = Handle(value);
        return napi_status.napi_ok;
    }
    private napi_status Raise(nint exception)
    {
        if (exception == 0) return napi_status.napi_ok;
        JSValueProtect(ctx, exception);
        if (pending != 0) JSValueUnprotect(ctx, pending);
        pending = exception;
        return napi_status.napi_pending_exception;
    }
    private bool IsObject(napi_value v) => v.Handle != 0 && JSValueGetType(ctx, v.Handle) == JsType.Object;
    private static uint ToUInt32(double d) => double.IsFinite(d) ? unchecked((uint)(long)(d % 4294967296.0)) : 0;

    // ---- calls from script ----
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static nint Called(nint context, nint function, nint self, nuint count, nint* args, nint* exception)
    {
        var f = (Function)GCHandle.FromIntPtr(JSObjectGetPrivate(function)).Target!;
        return f.Runtime.Dispatch(f, self, count, args, exception);
    }
    /// <summary>JavaScriptCore calls script by itself from the owner thread's run loop (FinalizationRegistry after a garbage
    /// collection). Such a call finds no open page: this opens it, as a call from C# does.</summary>
    internal Func<IDisposable>? Outside;
    private nint Dispatch(Function f, nint self, nuint count, nint* args, nint* exception)
    {
        if (disposed) return undefined; // the page is gone; its context only waits for its last collection
        if (scopes.Count == 1 && Outside is { } enter) { using (enter()) return DispatchInside(f, self, count, args, exception); }
        return DispatchInside(f, self, count, args, exception);
    }
    private nint DispatchInside(Function f, nint self, nuint count, nint* args, nint* exception)
    {
        int depth = Open();
        frames.Add(new CallbackFrame { This = self, Data = f.Data, Args = args, Count = (int)count });
        try
        {
            var r = ((delegate* unmanaged[Cdecl]<napi_env, napi_callback_info, napi_value>)f.Callback.Handle)(Env, new napi_callback_info(frames.Count));
            if (pending != 0) { *exception = pending; JSValueUnprotect(ctx, pending); pending = 0; return undefined; }
            return r.Handle == 0 ? undefined : r.Handle; // on this stack while its scope closes: JavaScriptCore scans the stack
        }
        finally { frames.RemoveAt(frames.Count - 1); Close(depth); }
    }
    public override napi_status GetCallbackInfo(napi_env env, napi_callback_info info, out int argc, out nint data)
    {
        var f = frames[(int)info.Handle - 1]; argc = f.Count; data = f.Data; return napi_status.napi_ok;
    }
    public override napi_status GetCallbackArgs(napi_env env, napi_callback_info info, Span<napi_value> args, out napi_value self)
    {
        // The arguments live on the caller's stack for the whole call; script still references them.
        var f = frames[(int)info.Handle - 1];
        for (int i = 0; i < args.Length; i++) args[i] = Handle(i < f.Count ? f.Args[i] : undefined);
        self = Handle(f.This);
        return napi_status.napi_ok;
    }
    public override napi_status GetNewTarget(napi_env env, napi_callback_info info, out napi_value result) { result = default; return napi_status.napi_ok; }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Finalized(nint obj)
    {
        nint data = JSObjectGetPrivate(obj);
        if (data == 0) return;
        var h = GCHandle.FromIntPtr(data);
        if (h.Target is External { Finalize.Handle: not 0 } e) e.Runtime.finalizers.Enqueue((e.Finalize, e.Data, e.Hint));
        Interlocked.Decrement(ref h.Target is Function f ? ref f.Runtime.held : ref ((External)h.Target!).Runtime.held);
        h.Free();
    }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void Deallocated(nint bytes, nint data)
    {
        var h = GCHandle.FromIntPtr(data);
        var e = (External)h.Target!;
        if (e.Finalize.Handle != 0) e.Runtime.finalizers.Enqueue((e.Finalize, e.Data, e.Hint));
        Interlocked.Decrement(ref e.Runtime.held);
        h.Free();
    }
    private void RunFinalizers()
    {
        while (finalizers.TryDequeue(out var f)) ((delegate* unmanaged[Cdecl]<napi_env, nint, nint, void>)f.Call.Handle)(Env, f.Data, f.Hint);
    }

    // ---- environment ----
    public override bool IsAvailable(string functionName) => true;
    public override napi_status GetVersion(napi_env env, out uint result) { result = 8; return napi_status.napi_ok; }
    public override napi_status GetInstanceData(napi_env env, out nint result) { result = instance.Data; return napi_status.napi_ok; }
    public override napi_status SetInstanceData(napi_env env, nint data, napi_finalize finalize, nint hint) { instance = (finalize, data, hint); return napi_status.napi_ok; }
    public override napi_status OpenHandleScope(napi_env env, out napi_handle_scope result) { result = new(Open()); return napi_status.napi_ok; }
    public override napi_status CloseHandleScope(napi_env env, napi_handle_scope scope) { Close((int)scope.Handle); return napi_status.napi_ok; }
    public override napi_status OpenEscapableHandleScope(napi_env env, out napi_escapable_handle_scope result) { result = new(Open()); return napi_status.napi_ok; }
    public override napi_status CloseEscapableHandleScope(napi_env env, napi_escapable_handle_scope scope) { Close((int)scope.Handle); return napi_status.napi_ok; }
    public override napi_status EscapeHandle(napi_env env, napi_escapable_handle_scope scope, napi_value value, out napi_value result)
    {
        JSValueProtect(ctx, value.Handle); scopes[(int)scope.Handle - 2].Add(value.Handle); result = value; return napi_status.napi_ok;
    }

    // ---- exceptions ----
    public override napi_status IsExceptionPending(napi_env env, out bool result) { result = pending != 0; return napi_status.napi_ok; }
    public override napi_status GetLastErrorInfo(napi_env env, out napi_extended_error_info? result)
    {
        result = new napi_extended_error_info { error_code = pending != 0 ? napi_status.napi_pending_exception : napi_status.napi_generic_failure };
        return napi_status.napi_ok;
    }
    public override napi_status GetAndClearLastException(napi_env env, out napi_value result)
    {
        nint e = pending; pending = 0;
        result = Handle(e == 0 ? undefined : e);
        if (e != 0) JSValueUnprotect(ctx, e);
        return napi_status.napi_ok;
    }
    public override napi_status Throw(napi_env env, napi_value error) { Raise(error.Handle); return napi_status.napi_ok; }
    private napi_status Make(string constructor, napi_value code, napi_value message, out napi_value result)
    {
        nint name = Text(constructor), exception = 0, type = JSObjectGetProperty(ctx, JSContextGetGlobalObject(ctx), name, &exception);
        JSStringRelease(name);
        nint m = message.Handle == 0 ? undefined : message.Handle;
        nint error = exception == 0 ? JSObjectCallAsConstructor(ctx, type, 1, &m, &exception) : 0;
        if (exception == 0 && code.Handle != 0 && JSValueGetType(ctx, code.Handle) != JsType.Undefined)
        {
            nint key = Text("code"); JSObjectSetProperty(ctx, error, key, code.Handle, 0, &exception); JSStringRelease(key);
        }
        return Result(error, exception, out result);
    }
    public override napi_status CreateError(napi_env env, napi_value code, napi_value msg, out napi_value result) => Make("Error", code, msg, out result);
    public override napi_status CreateTypeError(napi_env env, napi_value code, napi_value msg, out napi_value result) => Make("TypeError", code, msg, out result);
    public override napi_status CreateRangeError(napi_env env, napi_value code, napi_value msg, out napi_value result) => Make("RangeError", code, msg, out result);
    public override napi_status CreateSyntaxError(napi_env env, napi_value code, napi_value msg, out napi_value result) => Make("SyntaxError", code, msg, out result);
    private napi_status ThrowNew(string constructor, string? code, string? message)
    {
        napi_value c = default, m = default;
        if (code != null) CreateString(Env, code.AsSpan(), out c);
        CreateString(Env, (message ?? "").AsSpan(), out m);
        var s = Make(constructor, c, m, out var error);
        if (s == napi_status.napi_ok) Raise(error.Handle);
        return napi_status.napi_ok;
    }
    public override napi_status ThrowError(napi_env env, string? code, string msg) => ThrowNew("Error", code, msg);
    public override napi_status ThrowTypeError(napi_env env, string? code, string msg) => ThrowNew("TypeError", code, msg);
    public override napi_status ThrowRangeError(napi_env env, string? code, string msg) => ThrowNew("RangeError", code, msg);
    public override napi_status ThrowSyntaxError(napi_env env, string? code, string msg) => ThrowNew("SyntaxError", code, msg);

    // ---- types ----
    public override napi_status GetValueType(napi_env env, napi_value value, out napi_valuetype result)
    {
        result = JSValueGetType(ctx, value.Handle) switch
        {
            JsType.Undefined => napi_valuetype.napi_undefined, JsType.Null => napi_valuetype.napi_null, JsType.Boolean => napi_valuetype.napi_boolean,
            JsType.Number => napi_valuetype.napi_number, JsType.String => napi_valuetype.napi_string, JsType.Symbol => napi_valuetype.napi_symbol,
            JsType.BigInt => napi_valuetype.napi_bigint,
            _ => JSValueIsObjectOfClass(ctx, value.Handle, externalClass) != 0 ? napi_valuetype.napi_external
                : JSObjectIsFunction(ctx, value.Handle) != 0 ? napi_valuetype.napi_function : napi_valuetype.napi_object,
        };
        return napi_status.napi_ok;
    }
    private napi_status Is(napi_value v, nint constructor, out bool result)
    {
        nint exception = 0; result = IsObject(v) && JSValueIsInstanceOfConstructor(ctx, v.Handle, constructor, &exception) != 0;
        return Raise(exception);
    }
    private TypedArrayType ArrayType(napi_value v) { nint exception = 0; return JSValueGetTypedArrayType(ctx, v.Handle, &exception); }
    public override napi_status IsPromise(napi_env env, napi_value value, out bool result) => Is(value, promiseConstructor, out result);
    public override napi_status IsError(napi_env env, napi_value value, out bool result) => Is(value, errorConstructor, out result);
    public override napi_status IsArray(napi_env env, napi_value value, out bool result) { result = JSValueIsArray(ctx, value.Handle) != 0; return napi_status.napi_ok; }
    public override napi_status IsArrayBuffer(napi_env env, napi_value value, out bool result) { result = ArrayType(value) == TypedArrayType.ArrayBuffer; return napi_status.napi_ok; }
    public override napi_status IsTypedArray(napi_env env, napi_value value, out bool result) { result = ArrayType(value) is not (TypedArrayType.ArrayBuffer or TypedArrayType.None); return napi_status.napi_ok; }
    public override napi_status IsDataView(napi_env env, napi_value value, out bool result) { result = false; return napi_status.napi_ok; }
    public override napi_status IsBuffer(napi_env env, napi_value value, out bool result) { result = false; return napi_status.napi_ok; }
    public override napi_status StrictEquals(napi_env env, napi_value lhs, napi_value rhs, out bool result) { result = JSValueIsStrictEqual(ctx, lhs.Handle, rhs.Handle) != 0; return napi_status.napi_ok; }
    public override napi_status InstanceOf(napi_env env, napi_value value, napi_value constructor, out bool result) => Is(value, constructor.Handle, out result);

    // ---- values ----
    private bool Number(napi_value v, out double d)
    {
        if (JSValueGetType(ctx, v.Handle) != JsType.Number) { d = 0; return false; }
        nint exception = 0; d = JSValueToNumber(ctx, v.Handle, &exception); return true;
    }
    public override napi_status GetValueDouble(napi_env env, napi_value value, out double result) => Number(value, out result) ? napi_status.napi_ok : napi_status.napi_number_expected;
    public override napi_status GetValueInt32(napi_env env, napi_value value, out int result)
    {
        bool ok = Number(value, out double d); result = unchecked((int)ToUInt32(d)); return ok ? napi_status.napi_ok : napi_status.napi_number_expected;
    }
    public override napi_status GetValueUInt32(napi_env env, napi_value value, out uint result)
    {
        bool ok = Number(value, out double d); result = ToUInt32(d); return ok ? napi_status.napi_ok : napi_status.napi_number_expected;
    }
    public override napi_status GetValueInt64(napi_env env, napi_value value, out long result)
    {
        bool ok = Number(value, out double d); result = double.IsFinite(d) ? (long)d : 0; return ok ? napi_status.napi_ok : napi_status.napi_number_expected;
    }
    public override napi_status GetValueBool(napi_env env, napi_value value, out bool result)
    {
        bool ok = JSValueGetType(ctx, value.Handle) == JsType.Boolean; result = ok && JSValueToBoolean(ctx, value.Handle) != 0;
        return ok ? napi_status.napi_ok : napi_status.napi_boolean_expected;
    }
    // An empty buffer asks for the length; otherwise the text is cut to the buffer, zero-terminated, as Node-API does.
    public override napi_status GetValueStringUtf16(napi_env env, napi_value value, Span<char> buf, out int result)
    {
        result = 0;
        if (JSValueGetType(ctx, value.Handle) != JsType.String) return napi_status.napi_string_expected;
        nint exception = 0, text = JSValueToStringCopy(ctx, value.Handle, &exception);
        var chars = new ReadOnlySpan<char>(JSStringGetCharactersPtr(text), (int)JSStringGetLength(text));
        if (buf.IsEmpty) result = chars.Length;
        else { result = Math.Min(chars.Length, buf.Length - 1); chars[..result].CopyTo(buf); buf[result] = '\0'; }
        JSStringRelease(text);
        return napi_status.napi_ok;
    }
    public override napi_status GetValueStringUtf8(napi_env env, napi_value value, Span<byte> buf, out int result)
    {
        result = 0;
        if (JSValueGetType(ctx, value.Handle) != JsType.String) return napi_status.napi_string_expected;
        nint exception = 0, text = JSValueToStringCopy(ctx, value.Handle, &exception);
        var chars = new ReadOnlySpan<char>(JSStringGetCharactersPtr(text), (int)JSStringGetLength(text));
        if (buf.IsEmpty) result = Encoding.UTF8.GetByteCount(chars);
        else { System.Text.Unicode.Utf8.FromUtf16(chars, buf[..^1], out _, out result); buf[result] = 0; }
        JSStringRelease(text);
        return napi_status.napi_ok;
    }
    public override napi_status GetGlobal(napi_env env, out napi_value result) { result = Handle(JSContextGetGlobalObject(ctx)); return napi_status.napi_ok; }
    public override napi_status GetUndefined(napi_env env, out napi_value result) { result = new(undefined); return napi_status.napi_ok; }
    public override napi_status GetNull(napi_env env, out napi_value result) { result = new(JSValueMakeNull(ctx)); return napi_status.napi_ok; }
    public override napi_status GetBoolean(napi_env env, bool value, out napi_value result) { result = new(JSValueMakeBoolean(ctx, value ? (byte)1 : (byte)0)); return napi_status.napi_ok; }
    public override napi_status CreateNumber(napi_env env, double value, out napi_value result) { result = new(JSValueMakeNumber(ctx, value)); return napi_status.napi_ok; }
    public override napi_status CreateNumber(napi_env env, int value, out napi_value result) => CreateNumber(env, (double)value, out result);
    public override napi_status CreateNumber(napi_env env, uint value, out napi_value result) => CreateNumber(env, (double)value, out result);
    public override napi_status CreateNumber(napi_env env, long value, out napi_value result) => CreateNumber(env, (double)value, out result);
    private napi_status Take(nint text, out napi_value result) { result = Handle(JSValueMakeString(ctx, text)); JSStringRelease(text); return napi_status.napi_ok; }
    public override napi_status CreateString(napi_env env, ReadOnlySpan<char> utf16Str, out napi_value result) => Take(Text(utf16Str), out result);
    public override napi_status CreateString(napi_env env, ReadOnlySpan<byte> utf8Str, out napi_value result) => Take(Text(Encoding.UTF8.GetString(utf8Str).AsSpan()), out result);
    public override napi_status CreateSymbol(napi_env env, napi_value description, out napi_value result)
    {
        nint exception = 0, text = description.Handle == 0 ? Text("") : JSValueToStringCopy(ctx, description.Handle, &exception);
        if (exception != 0) return Result(0, exception, out result);
        result = Handle(JSValueMakeSymbol(ctx, text)); JSStringRelease(text); return napi_status.napi_ok;
    }
    public override napi_status CoerceToBool(napi_env env, napi_value value, out napi_value result) => GetBoolean(env, JSValueToBoolean(ctx, value.Handle) != 0, out result);
    public override napi_status CoerceToNumber(napi_env env, napi_value value, out napi_value result) { nint e = 0; double d = JSValueToNumber(ctx, value.Handle, &e); return Result(JSValueMakeNumber(ctx, d), e, out result); }
    public override napi_status CoerceToObject(napi_env env, napi_value value, out napi_value result) { nint e = 0, o = JSValueToObject(ctx, value.Handle, &e); return Result(o, e, out result); }
    public override napi_status CoerceToString(napi_env env, napi_value value, out napi_value result)
    {
        nint e = 0, text = JSValueToStringCopy(ctx, value.Handle, &e);
        return text == 0 ? Result(0, e, out result) : Take(text, out result);
    }

    // ---- objects ----
    public override napi_status CreateObject(napi_env env, out napi_value result) { result = Handle(JSObjectMake(ctx, 0, 0)); return napi_status.napi_ok; }
    public override napi_status CreateArray(napi_env env, out napi_value result) { nint e = 0, a = JSObjectMakeArray(ctx, 0, null, &e); return Result(a, e, out result); }
    public override napi_status CreateArray(napi_env env, int length, out napi_value result)
    {
        var s = CreateArray(env, out result);
        return s == napi_status.napi_ok && length > 0 ? SetNamedProperty(env, result, "length"u8, new(JSValueMakeNumber(ctx, length))) : s;
    }
    public override napi_status GetArrayLength(napi_env env, napi_value value, out int result)
    {
        result = 0;
        if (JSValueIsArray(ctx, value.Handle) == 0) return napi_status.napi_array_expected;
        var s = GetNamedProperty(env, value, "length"u8, out var n);
        return s == napi_status.napi_ok ? GetValueInt32(env, n, out result) : s;
    }
    private bool Object(napi_value v, out nint o, out napi_status status)
    {
        nint e = 0; o = IsObject(v) ? v.Handle : JSValueToObject(ctx, v.Handle, &e);
        status = Raise(e); return e == 0;
    }
    public override napi_status HasProperty(napi_env env, napi_value js_object, napi_value key, out bool result)
    {
        result = false; if (!Object(js_object, out nint o, out var s)) return s;
        nint e = 0; result = JSObjectHasPropertyForKey(ctx, o, key.Handle, &e) != 0; return Raise(e);
    }
    public override napi_status GetProperty(napi_env env, napi_value js_object, napi_value key, out napi_value result)
    {
        result = default; if (!Object(js_object, out nint o, out var s)) return s;
        nint e = 0, v = JSObjectGetPropertyForKey(ctx, o, key.Handle, &e); return Result(v, e, out result);
    }
    public override napi_status SetProperty(napi_env env, napi_value js_object, napi_value key, napi_value value)
    {
        if (!Object(js_object, out nint o, out var s)) return s;
        nint e = 0; JSObjectSetPropertyForKey(ctx, o, key.Handle, value.Handle, 0, &e); return Raise(e);
    }
    public override napi_status DeleteProperty(napi_env env, napi_value js_object, napi_value key, out bool result)
    {
        result = false; if (!Object(js_object, out nint o, out var s)) return s;
        nint e = 0; result = JSObjectDeletePropertyForKey(ctx, o, key.Handle, &e) != 0; return Raise(e);
    }
    public override napi_status HasNamedProperty(napi_env env, napi_value js_object, ReadOnlySpan<byte> utf8name, out bool result)
    {
        result = false; if (!Object(js_object, out nint o, out var s)) return s;
        nint name = Text(utf8name); result = JSObjectHasProperty(ctx, o, name) != 0; JSStringRelease(name); return napi_status.napi_ok;
    }
    public override napi_status GetNamedProperty(napi_env env, napi_value js_object, ReadOnlySpan<byte> utf8name, out napi_value result)
    {
        result = default; if (!Object(js_object, out nint o, out var s)) return s;
        nint name = Text(utf8name), e = 0, v = JSObjectGetProperty(ctx, o, name, &e); JSStringRelease(name); return Result(v, e, out result);
    }
    public override napi_status SetNamedProperty(napi_env env, napi_value js_object, ReadOnlySpan<byte> utf8name, napi_value value)
    {
        if (!Object(js_object, out nint o, out var s)) return s;
        nint name = Text(utf8name), e = 0; JSObjectSetProperty(ctx, o, name, value.Handle, 0, &e); JSStringRelease(name); return Raise(e);
    }
    public override napi_status GetElement(napi_env env, napi_value js_object, uint index, out napi_value result)
    {
        result = default; if (!Object(js_object, out nint o, out var s)) return s;
        nint e = 0, v = JSObjectGetPropertyAtIndex(ctx, o, index, &e); return Result(v, e, out result);
    }
    public override napi_status SetElement(napi_env env, napi_value js_object, uint index, napi_value value)
    {
        if (!Object(js_object, out nint o, out var s)) return s;
        nint e = 0; JSObjectSetPropertyAtIndex(ctx, o, index, value.Handle, &e); return Raise(e);
    }
    public override napi_status GetPrototype(napi_env env, napi_value js_object, out napi_value result) { result = Handle(JSObjectGetPrototype(ctx, js_object.Handle)); return napi_status.napi_ok; }

    // ---- functions ----
    public override napi_status CreateFunction(napi_env env, string? name, napi_callback cb, nint data, out napi_value result)
    {
        var f = new Function { Runtime = this, Callback = cb, Data = data };
        nint o = JSObjectMake(ctx, functionClass, Hold((object)(f)));
        JSObjectSetPrototype(ctx, o, functionPrototype);
        result = Handle(o);
        return napi_status.napi_ok;
    }
    // The library sets the C# stack trace this way on an error that a C# function throws into script.
    public override napi_status DefineProperties(napi_env env, napi_value js_object, ReadOnlySpan<napi_property_descriptor> properties)
    {
        nint* a = stackalloc nint[6];
        foreach (var p in properties)
        {
            napi_value none = new(undefined), get = none, set = none, value = p.value.Handle == 0 ? none : p.value, name = p.name;
            if (p.utf8name != 0) Take(Text(Marshal.PtrToStringUTF8(p.utf8name)!), out name);
            if (p.method.Handle != 0) CreateFunction(env, null, p.method, p.data, out value);
            if (p.getter.Handle != 0) CreateFunction(env, null, p.getter, p.data, out get);
            if (p.setter.Handle != 0) CreateFunction(env, null, p.setter, p.data, out set);
            nint e = 0;
            a[0] = js_object.Handle; a[1] = name.Handle; a[2] = value.Handle; a[3] = get.Handle; a[4] = set.Handle; a[5] = JSValueMakeNumber(ctx, (int)p.attributes);
            JSObjectCallAsFunction(ctx, define, 0, 6, a, &e);
            if (e != 0) return Raise(e);
        }
        return napi_status.napi_ok;
    }
    private static nint* Pack(ReadOnlySpan<napi_value> args, nint* to) { for (int i = 0; i < args.Length; i++) to[i] = args[i].Handle; return to; }
    public override napi_status CallFunction(napi_env env, napi_value recv, napi_value func, ReadOnlySpan<napi_value> args, out napi_value result)
    {
        result = default;
        if (!IsObject(func) || JSObjectIsFunction(ctx, func.Handle) == 0) return napi_status.napi_function_expected;
        nint* argv = stackalloc nint[args.Length + 1]; Pack(args, argv);
        nint e = 0, self = IsObject(recv) ? recv.Handle : 0;
        nint r = JSObjectCallAsFunction(ctx, func.Handle, self, (nuint)args.Length, argv, &e);
        return Result(r, e, out result);
    }
    public override napi_status NewInstance(napi_env env, napi_value constructor, ReadOnlySpan<napi_value> args, out napi_value result)
    {
        nint* argv = stackalloc nint[args.Length + 1]; Pack(args, argv);
        nint e = 0, r = JSObjectCallAsConstructor(ctx, constructor.Handle, (nuint)args.Length, argv, &e);
        return Result(r, e, out result);
    }
    public override napi_status RunScript(napi_env env, napi_value script, out napi_value result)
    {
        nint e = 0, code = JSValueToStringCopy(ctx, script.Handle, &e);
        if (e != 0) return Result(0, e, out result);
        nint r = JSEvaluateScript(ctx, code, 0, 0, 1, &e); JSStringRelease(code);
        return Result(r, e, out result);
    }

    // ---- native data ----
    public override napi_status CreateExternal(napi_env env, nint data, napi_finalize finalize_cb, nint finalize_hint, out napi_value result)
    {
        var x = new External { Runtime = this, Data = data, Finalize = finalize_cb, Hint = finalize_hint };
        result = Handle(JSObjectMake(ctx, externalClass, Hold((object)(x)))); return napi_status.napi_ok;
    }
    public override napi_status GetValueExternal(napi_env env, napi_value value, out nint result)
    {
        result = 0;
        if (JSValueIsObjectOfClass(ctx, value.Handle, externalClass) == 0) return napi_status.napi_invalid_arg;
        result = ((External)GCHandle.FromIntPtr(JSObjectGetPrivate(value.Handle)).Target!).Data; return napi_status.napi_ok;
    }
    // Calls the finalizer when obj goes: an external held by obj under a private symbol.
    public override napi_status AddFinalizer(napi_env env, napi_value value, nint finalizeData, napi_finalize finalizeCallback, nint finalizeHint)
    {
        return Hold(value, finalizeData, finalizeCallback, finalizeHint);
    }
    private napi_status Hold(napi_value obj, nint data, napi_finalize finalize, nint hint)
    {
        CreateExternal(Env, data, finalize, hint, out var x);
        nint name = Text("finalizer"), key = JSValueMakeSymbol(ctx, name), e = 0; JSStringRelease(name);
        JSObjectSetPropertyForKey(ctx, obj.Handle, key, x.Handle, 1 << 2 /* DontEnum */, &e);
        return Raise(e);
    }
    public override napi_status CreateArrayBuffer(napi_env env, nint external_data, int byte_length, napi_finalize finalize_cb, nint finalize_hint, out napi_value result)
    {
        var x = new External { Runtime = this, Data = external_data, Finalize = finalize_cb, Hint = finalize_hint };
        nint e = 0, b = JSObjectMakeArrayBufferWithBytesNoCopy(ctx, external_data, (nuint)byte_length, &Deallocated, Hold((object)(x)), &e);
        return Result(b, e, out result);
    }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvCdecl)])]
    private static void FreeBytes(nint bytes, nint data) => NativeMemory.Free((void*)bytes);
    public override napi_status CreateArrayBuffer(napi_env env, int byte_length, out nint data, out napi_value result)
    {
        data = (nint)NativeMemory.AllocZeroed((nuint)Math.Max(1, byte_length));
        nint e = 0, b = JSObjectMakeArrayBufferWithBytesNoCopy(ctx, data, (nuint)byte_length, &FreeBytes, 0, &e);
        return Result(b, e, out result);
    }
    public override napi_status DetachArrayBuffer(napi_env env, napi_value arraybuffer)
    {
        nint b = arraybuffer.Handle, e = 0; JSObjectCallAsFunction(ctx, detach, 0, 1, &b, &e); return Raise(e);
    }
    public override napi_status GetArrayBufferInfo(napi_env env, napi_value value, out nint data, out nuint length)
    {
        data = 0; length = 0;
        if (ArrayType(value) != TypedArrayType.ArrayBuffer) return napi_status.napi_arraybuffer_expected;
        nint e = 0; data = JSObjectGetArrayBufferBytesPtr(ctx, value.Handle, &e); length = JSObjectGetArrayBufferByteLength(ctx, value.Handle, &e); return Raise(e);
    }
    public override napi_status GetValueArrayBuffer(napi_env env, napi_value arraybuffer, out nint data) => GetArrayBufferInfo(env, arraybuffer, out data, out _);
    private static (TypedArrayType Type, int Size) Native(napi_typedarray_type t) => t switch
    {
        napi_typedarray_type.napi_int8_array => (TypedArrayType.Int8, 1), napi_typedarray_type.napi_uint8_array => (TypedArrayType.Uint8, 1),
        napi_typedarray_type.napi_uint8_clamped_array => (TypedArrayType.Uint8Clamped, 1), napi_typedarray_type.napi_int16_array => (TypedArrayType.Int16, 2),
        napi_typedarray_type.napi_uint16_array => (TypedArrayType.Uint16, 2), napi_typedarray_type.napi_int32_array => (TypedArrayType.Int32, 4),
        napi_typedarray_type.napi_uint32_array => (TypedArrayType.Uint32, 4), napi_typedarray_type.napi_float32_array => (TypedArrayType.Float32, 4),
        napi_typedarray_type.napi_float64_array => (TypedArrayType.Float64, 8), napi_typedarray_type.napi_bigint64_array => (TypedArrayType.BigInt64, 8),
        _ => (TypedArrayType.BigUint64, 8),
    };
    public override napi_status CreateTypedArray(napi_env env, napi_typedarray_type type, int length, napi_value arraybuffer, int byte_offset, out napi_value result)
    {
        nint e = 0, a = JSObjectMakeTypedArrayWithArrayBufferAndOffset(ctx, Native(type).Type, arraybuffer.Handle, (nuint)byte_offset, (nuint)length, &e);
        return Result(a, e, out result);
    }
    // napi: length in elements. JavaScriptCore gives a pointer to the array buffer's start, so the offset is added here.
    private napi_status Typed(napi_value value, out napi_typedarray_type type, out nuint bytes, out int size, out nint data, out napi_value buffer, out nuint offset)
    {
        type = default; bytes = offset = 0; size = 1; data = 0; buffer = default;
        var t = ArrayType(value);
        if (t is TypedArrayType.None or TypedArrayType.ArrayBuffer) return napi_status.napi_invalid_arg;
        foreach (var n in Enum.GetValues<napi_typedarray_type>()) if (Native(n).Type == t) { type = n; size = Native(n).Size; }
        nint e = 0, o = value.Handle, b = JSObjectGetTypedArrayBuffer(ctx, o, &e);
        bytes = JSObjectGetTypedArrayByteLength(ctx, o, &e); offset = JSObjectGetTypedArrayByteOffset(ctx, o, &e);
        nint start = JSObjectGetArrayBufferBytesPtr(ctx, b, &e);
        data = start == 0 ? 0 : start + (nint)offset;
        if (e != 0) return Raise(e);
        buffer = Handle(b);
        return napi_status.napi_ok;
    }
    public override napi_status GetTypedArrayInfo(napi_env env, napi_value value, out napi_typedarray_type type, out nuint length, out nint data, out napi_value arraybuffer, out nuint offset)
    {
        var s = Typed(value, out type, out nuint bytes, out int size, out data, out arraybuffer, out offset); length = bytes / (nuint)size; return s;
    }
    public override napi_status GetValueTypedArray(napi_env env, napi_value typedarray, out napi_typedarray_type type, out nint data, out napi_value arraybuffer, out int byte_offset)
    {
        var s = Typed(typedarray, out type, out _, out _, out data, out arraybuffer, out nuint o); byte_offset = (int)o; return s;
    }

    // ---- references ---- (count 0: weak)
    private void Hold(Reference r)
    {
        if (r.Count > 0) { if (r.Weak != 0) { r.Value = Deref(r); JSValueUnprotect(ctx, r.Weak); r.Weak = 0; } JSValueProtect(ctx, r.Value); return; }
        nint v = r.Value, e = 0;
        r.Weak = JSObjectCallAsFunction(ctx, weakRef, 0, 1, &v, &e);
        if (e != 0) throw new InvalidOperationException("JS_WEAK_REFERENCE: " + Describe(e));
        JSValueProtect(ctx, r.Weak); r.Value = 0;
    }
    private nint Deref(Reference r) { nint w = r.Weak, e = 0; return JSObjectCallAsFunction(ctx, weakRefDeref, 0, 1, &w, &e); }
    public override napi_status CreateReference(napi_env env, napi_value value, uint initialRefcount, out napi_ref result)
    {
        var r = new Reference { Value = value.Handle, Count = initialRefcount }; Hold(r);
        nint id = (nint)(++nextReference); references.Add(id, r); result = new(id); return napi_status.napi_ok;
    }
    public override napi_status DeleteReference(napi_env env, napi_ref @ref)
    {
        if (!references.Remove(@ref.Handle, out var r)) return disposed ? napi_status.napi_ok : napi_status.napi_invalid_arg;
        JSValueUnprotect(ctx, r.Weak != 0 ? r.Weak : r.Value); return napi_status.napi_ok;
    }
    public override napi_status RefReference(napi_env env, napi_ref @ref, out uint result)
    {
        var r = references[@ref.Handle]; if (++r.Count == 1) Hold(r); result = r.Count; return napi_status.napi_ok;
    }
    public override napi_status UnrefReference(napi_env env, napi_ref @ref, out uint result)
    {
        var r = references[@ref.Handle];
        if (r.Count == 1) { nint v = r.Value; r.Count = 0; Hold(r); JSValueUnprotect(ctx, v); } else if (r.Count > 1) r.Count--;
        result = r.Count; return napi_status.napi_ok;
    }
    public override napi_status GetReferenceValue(napi_env env, napi_ref @ref, out napi_value result)
    {
        var r = references[@ref.Handle]; nint v = r.Weak != 0 ? Deref(r) : r.Value;
        result = v == 0 || JSValueGetType(ctx, v) == JsType.Undefined ? default : Handle(v); return napi_status.napi_ok;
    }

    private readonly List<(nint Hook, nint Data)> cleanup = [];
    public override napi_status AddEnvCleanupHook(napi_env env, NodejsRuntime.napi_cleanup_hook func, nint arg) { cleanup.Add((func.Handle, arg)); return napi_status.napi_ok; }
    public override napi_status RemoveEnvCleanupHook(napi_env env, NodejsRuntime.napi_cleanup_hook func, nint arg) { cleanup.Remove((func.Handle, arg)); return napi_status.napi_ok; }

    // ---- calls from other threads ---- (the library's JSSynchronizationContext: Post, and references freed by the .NET collector)
    private sealed class ThreadCall { public nint Function, Context, FinalizeData; public NodejsRuntime.napi_threadsafe_function_call_js Call; public napi_finalize Finalize; public bool Released; }
    private readonly System.Collections.Concurrent.ConcurrentDictionary<nint, ThreadCall> threadCalls = new();
    private readonly System.Collections.Concurrent.ConcurrentQueue<(ThreadCall Call, nint Data)> posted = new();
    private long nextThreadCall;
    public override napi_status CreateThreadSafeFunction(napi_env env, napi_value func, napi_value asyncResource, napi_value asyncResourceName, int maxQueueSize, int initialThreadCount,
        nint threadFinalizeData, napi_finalize threadFinalizeCallback, nint context, NodejsRuntime.napi_threadsafe_function_call_js callJSCallback, out NodejsRuntime.napi_threadsafe_function result)
    {
        JSValueProtect(ctx, func.Handle == 0 ? undefined : func.Handle);
        nint id = (nint)Interlocked.Increment(ref nextThreadCall);
        threadCalls[id] = new ThreadCall { Function = func.Handle, Context = context, Call = callJSCallback, Finalize = threadFinalizeCallback, FinalizeData = threadFinalizeData };
        result = new(id); return napi_status.napi_ok;
    }
    public override napi_status GetThreadSafeFunctionContext(NodejsRuntime.napi_threadsafe_function func, out nint result)
    {
        bool found = threadCalls.TryGetValue(func.Handle, out var t); result = found ? t!.Context : 0; return found ? napi_status.napi_ok : napi_status.napi_invalid_arg;
    }
    public override napi_status CallThreadSafeFunction(NodejsRuntime.napi_threadsafe_function func, nint data, NodejsRuntime.napi_threadsafe_function_call_mode isBlocking)
    {
        if (!threadCalls.TryGetValue(func.Handle, out var t) || t.Released) return napi_status.napi_closing;
        posted.Enqueue((t, data)); return napi_status.napi_ok;
    }
    public override napi_status AcquireThreadSafeFunction(NodejsRuntime.napi_threadsafe_function func) => napi_status.napi_ok;
    public override napi_status RefThreadSafeFunction(napi_env env, NodejsRuntime.napi_threadsafe_function func) => napi_status.napi_ok; // no loop to keep alive
    public override napi_status UnrefThreadSafeFunction(napi_env env, NodejsRuntime.napi_threadsafe_function func) => napi_status.napi_ok;
    public override napi_status ReleaseThreadSafeFunction(NodejsRuntime.napi_threadsafe_function func, NodejsRuntime.napi_threadsafe_function_release_mode mode)
    {
        if (!threadCalls.TryRemove(func.Handle, out var t)) return napi_status.napi_invalid_arg;
        t.Released = true;
        if (t.Finalize.Handle != 0) finalizers.Enqueue((t.Finalize, t.FinalizeData, t.Context));
        return napi_status.napi_ok;
    }
    /// <summary>The calls other threads posted, in a scope on the owner thread.</summary>
    public void RunPosted()
    {
        while (posted.TryDequeue(out var p))
            if (!p.Call.Released) ((delegate* unmanaged[Cdecl]<napi_env, napi_value, nint, nint, void>)p.Call.Call.Handle)(Env, new napi_value(p.Call.Function), p.Call.Context, p.Data);
    }

    /// <summary>Ends the context. The objects' finalizers run here.</summary>
    public void Dispose()
    {
        if (disposed) return;
        for (int i = cleanup.Count - 1; i >= 0; i--) ((delegate* unmanaged[Cdecl]<nint, void>)cleanup[i].Hook)(cleanup[i].Data);
        disposed = true;
        Close(2);
        foreach (nint v in scopes[0]) JSValueUnprotect(ctx, v);
        scopes[0].Clear();
        foreach (var r in references.Values) JSValueUnprotect(ctx, r.Weak != 0 ? r.Weak : r.Value);
        references.Clear();
        foreach (nint v in permanent) JSValueUnprotect(ctx, v);
        if (pending != 0) { JSValueUnprotect(ctx, pending); pending = 0; }
        JSGlobalContextRelease(ctx); JSContextGroupRelease(group);
        RunFinalizers();
        // Last, as in Node: the library drops what it kept for this page (without this, a dropped page stays in memory).
        if (instance.Call.Handle != 0) ((delegate* unmanaged[Cdecl]<napi_env, nint, nint, void>)instance.Call.Handle)(Env, instance.Data, instance.Hint);
        instance = default;
    }
}
