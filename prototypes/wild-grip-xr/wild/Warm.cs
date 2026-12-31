#if !IOS
using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;

/// <summary>On the Mac a method is compiled the first time it is used. The first press on the deer or the first cut asks for dozens at once, and the picture stands still for 15 to 20 ms.
/// So they are compiled beforehand, beside the game, while the player still looks around. The iPhone and the browser compile everything when the game is built.</summary>
internal static class Warm
{
    internal static double Took { get; private set; } internal static int Many { get; private set; }
    internal static void Start() => new Thread(All) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "Warm" }.Start();
    private static void All()
    {
        long from = Stopwatch.GetTimestamp(); int many = 0;
        foreach (var type in typeof(Warm).Assembly.GetTypes())
        {
            if (type.ContainsGenericParameters || (type.DeclaringType ?? type).Name.EndsWith("Checks", StringComparison.Ordinal)) continue;
            foreach (var m in type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                if (m.IsAbstract || m.ContainsGenericParameters || m.GetMethodBody() is null) continue;
                try { RuntimeHelpers.PrepareMethod(m.MethodHandle); many++; } catch (Exception e) when (e is not OutOfMemoryException) { /* It is compiled when it is used, as before. */ }
            }
        }
        (Many, Took) = (many, Stopwatch.GetElapsedTime(from).TotalMilliseconds);
    }
}
#endif
