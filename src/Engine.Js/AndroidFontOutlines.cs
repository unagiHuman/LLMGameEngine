#if ENGINE_ANDROID
using System.Runtime.InteropServices;
using System.Text;

namespace Engine.Js;

internal static unsafe class AndroidFontOutlines
{
    public static string Read(string family, int weight, int style, string text)
    {
        byte[] result = new byte[4096];
        fixed (char* face = family, glyphs = text)
        {
            while (true)
            {
                int length;
                fixed (byte* utf8 = result)
                    length = android_outlines((ushort*)face, family.Length, weight, style, (ushort*)glyphs, text?.Length ?? -1, utf8, result.Length);
                if (length < 0 || length > 32 * 1024 * 1024) throw new InvalidOperationException("JS_ANDROID_FONT_OUTLINE: " + family);
                if (length <= result.Length) return Encoding.UTF8.GetString(result, 0, length);
                result = new byte[length];
            }
        }
    }

    [DllImport("__Internal")] private static extern int android_outlines(ushort* family, int length, int weight, int style,
        ushort* text, int textLength, byte* utf8, int capacity);
}
#endif
