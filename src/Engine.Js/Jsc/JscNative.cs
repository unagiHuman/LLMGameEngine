#nullable enable
using System.Runtime.InteropServices;

namespace Engine.Js.Jsc;

/// <summary>The public C API of the system's JavaScriptCore (macOS and iOS). Context, value, object and string references are
/// plain pointers; an exception comes back through the last argument.</summary>
internal static unsafe partial class JscNative
{
    private const string Lib = "/System/Library/Frameworks/JavaScriptCore.framework/JavaScriptCore";

    [StructLayout(LayoutKind.Sequential)]
    internal struct ClassDefinition
    {
        public int Version; public uint Attributes; public nint ClassName; public nint ParentClass; public nint StaticValues; public nint StaticFunctions;
        public nint Initialize;
        public delegate* unmanaged[Cdecl]<nint, void> Finalize;
        public nint HasProperty, GetProperty, SetProperty, DeleteProperty, GetPropertyNames;
        public delegate* unmanaged[Cdecl]<nint, nint, nint, nuint, nint*, nint*, nint> CallAsFunction;
        public nint CallAsConstructor, HasInstance, ConvertToType;
    }
    internal enum JsType { Undefined, Null, Boolean, Number, String, Object, Symbol, BigInt }
    internal enum TypedArrayType { Int8, Int16, Int32, Uint8, Uint8Clamped, Uint16, Uint32, Float32, Float64, ArrayBuffer, None, BigInt64, BigUint64 }

    [LibraryImport(Lib)] internal static partial nint JSContextGroupCreate();
    [LibraryImport(Lib)] internal static partial void JSContextGroupRelease(nint group);
    [LibraryImport(Lib)] internal static partial nint JSGlobalContextCreateInGroup(nint group, nint globalClass);
    [LibraryImport(Lib)] internal static partial void JSGlobalContextRelease(nint ctx);
    [LibraryImport(Lib)] internal static partial nint JSContextGetGlobalObject(nint ctx);
    [LibraryImport(Lib)] internal static partial nint JSEvaluateScript(nint ctx, nint script, nint thisObject, nint sourceUrl, int startingLine, nint* exception);
    [LibraryImport(Lib)] internal static partial nint JSClassCreate(ClassDefinition* definition);

    [LibraryImport(Lib)] internal static partial nint JSStringCreateWithCharacters(char* chars, nuint count);
    [LibraryImport(Lib)] internal static partial void JSStringRelease(nint text);
    [LibraryImport(Lib)] internal static partial nuint JSStringGetLength(nint text);
    [LibraryImport(Lib)] internal static partial char* JSStringGetCharactersPtr(nint text);

    [LibraryImport(Lib)] internal static partial JsType JSValueGetType(nint ctx, nint value);
    [LibraryImport(Lib)] internal static partial TypedArrayType JSValueGetTypedArrayType(nint ctx, nint value, nint* exception);
    [LibraryImport(Lib)] internal static partial byte JSValueIsArray(nint ctx, nint value);
    [LibraryImport(Lib)] internal static partial byte JSValueIsStrictEqual(nint ctx, nint a, nint b);
    [LibraryImport(Lib)] internal static partial byte JSValueIsInstanceOfConstructor(nint ctx, nint value, nint constructor, nint* exception);
    [LibraryImport(Lib)] internal static partial byte JSValueToBoolean(nint ctx, nint value);
    [LibraryImport(Lib)] internal static partial double JSValueToNumber(nint ctx, nint value, nint* exception);
    [LibraryImport(Lib)] internal static partial nint JSValueToStringCopy(nint ctx, nint value, nint* exception);
    [LibraryImport(Lib)] internal static partial nint JSValueToObject(nint ctx, nint value, nint* exception);
    [LibraryImport(Lib)] internal static partial nint JSValueMakeUndefined(nint ctx);
    [LibraryImport(Lib)] internal static partial nint JSValueMakeNull(nint ctx);
    [LibraryImport(Lib)] internal static partial nint JSValueMakeBoolean(nint ctx, byte value);
    [LibraryImport(Lib)] internal static partial nint JSValueMakeNumber(nint ctx, double value);
    [LibraryImport(Lib)] internal static partial nint JSValueMakeString(nint ctx, nint text);
    [LibraryImport(Lib)] internal static partial nint JSValueMakeSymbol(nint ctx, nint description);
    [LibraryImport(Lib)] internal static partial void JSValueProtect(nint ctx, nint value);
    [LibraryImport(Lib)] internal static partial void JSValueUnprotect(nint ctx, nint value);

    [LibraryImport(Lib)] internal static partial nint JSObjectMake(nint ctx, nint jsClass, nint data);
    [LibraryImport(Lib)] internal static partial nint JSObjectMakeArray(nint ctx, nuint count, nint* values, nint* exception);
    [LibraryImport(Lib)] internal static partial nint JSObjectMakeError(nint ctx, nuint count, nint* values, nint* exception);
    [LibraryImport(Lib)] internal static partial nint JSObjectMakeDeferredPromise(nint ctx, nint* resolve, nint* reject, nint* exception);
    [LibraryImport(Lib)] internal static partial nint JSObjectGetPrivate(nint obj);
    [LibraryImport(Lib)] internal static partial byte JSValueIsObjectOfClass(nint ctx, nint value, nint jsClass);
    [LibraryImport(Lib)] internal static partial nint JSObjectGetPrototype(nint ctx, nint obj);
    [LibraryImport(Lib)] internal static partial void JSObjectSetPrototype(nint ctx, nint obj, nint prototype);
    [LibraryImport(Lib)] internal static partial byte JSObjectIsFunction(nint ctx, nint obj);
    [LibraryImport(Lib)] internal static partial nint JSObjectCallAsFunction(nint ctx, nint obj, nint thisObject, nuint count, nint* args, nint* exception);
    [LibraryImport(Lib)] internal static partial nint JSObjectCallAsConstructor(nint ctx, nint obj, nuint count, nint* args, nint* exception);
    [LibraryImport(Lib)] internal static partial byte JSObjectHasPropertyForKey(nint ctx, nint obj, nint key, nint* exception);
    [LibraryImport(Lib)] internal static partial nint JSObjectGetPropertyForKey(nint ctx, nint obj, nint key, nint* exception);
    [LibraryImport(Lib)] internal static partial void JSObjectSetPropertyForKey(nint ctx, nint obj, nint key, nint value, uint attributes, nint* exception);
    [LibraryImport(Lib)] internal static partial byte JSObjectDeletePropertyForKey(nint ctx, nint obj, nint key, nint* exception);
    [LibraryImport(Lib)] internal static partial byte JSObjectHasProperty(nint ctx, nint obj, nint name);
    [LibraryImport(Lib)] internal static partial nint JSObjectGetProperty(nint ctx, nint obj, nint name, nint* exception);
    [LibraryImport(Lib)] internal static partial void JSObjectSetProperty(nint ctx, nint obj, nint name, nint value, uint attributes, nint* exception);
    [LibraryImport(Lib)] internal static partial nint JSObjectGetPropertyAtIndex(nint ctx, nint obj, uint index, nint* exception);
    [LibraryImport(Lib)] internal static partial void JSObjectSetPropertyAtIndex(nint ctx, nint obj, uint index, nint value, nint* exception);

    [LibraryImport(Lib)] internal static partial nint JSObjectMakeArrayBufferWithBytesNoCopy(nint ctx, nint bytes, nuint length, delegate* unmanaged[Cdecl]<nint, nint, void> deallocator, nint deallocatorContext, nint* exception);
    [LibraryImport(Lib)] internal static partial nint JSObjectGetArrayBufferBytesPtr(nint ctx, nint obj, nint* exception);
    [LibraryImport(Lib)] internal static partial nuint JSObjectGetArrayBufferByteLength(nint ctx, nint obj, nint* exception);
    [LibraryImport(Lib)] internal static partial nint JSObjectMakeTypedArray(nint ctx, TypedArrayType type, nuint length, nint* exception);
    [LibraryImport(Lib)] internal static partial nint JSObjectMakeTypedArrayWithArrayBufferAndOffset(nint ctx, TypedArrayType type, nint buffer, nuint offset, nuint length, nint* exception);
    [LibraryImport(Lib)] internal static partial nuint JSObjectGetTypedArrayByteLength(nint ctx, nint obj, nint* exception);
    [LibraryImport(Lib)] internal static partial nuint JSObjectGetTypedArrayByteOffset(nint ctx, nint obj, nint* exception);
    [LibraryImport(Lib)] internal static partial nint JSObjectGetTypedArrayBuffer(nint ctx, nint obj, nint* exception);
}
