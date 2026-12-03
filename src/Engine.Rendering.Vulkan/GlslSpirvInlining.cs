using System.Buffers.Binary;
using System.Text;
using Engine.Rendering;

namespace Engine.Rendering.Vulkan;

internal static class GlslSpirvInlining
{
    internal const string NoiseCacheSuffix = "\nvulkan-glsl-noise-inlining-v1";
    internal const string PostShadowCacheSuffix = "\nvulkan-glsl-color-shadow-inlining-v1";
    private const int WordBytes = sizeof(uint);
    private const int HeaderBytes = 5 * WordBytes;
    private const uint OpName = 5;
    private const uint OpFunction = 54;
    private const uint DontInline = 2;

    internal static bool UsesPostShadow(ShaderProgram program, RenderShaderKind kind)
        // IsGlslPass identifies numerical Compute targets. The view marker belongs
        // to the GLSL Color entry and survives export and development reloads.
        => kind == RenderShaderKind.Color && program.UsesGlslPostView && RenderShadowSampling.IsGeneric(program);

    internal static void PermitInlining(string binary, int maximumBytes, ShaderProgram program, bool postShadow)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var function in program.GraphFunctionData)
            if (function.IsGlslNoiseLibrary) names.Add(function.Name);
        if (postShadow)
        {
            var shadow = MaterialShaderAuthoring.ShadowResources(program).Single();
            names.Add("_engineShadowVisibility_" + shadow.Name);
            if (RenderShadowSampling.RequiresCascades(program))
            {
                names.Add("_engineCascadeAt");
                for (int index = 0; index < RenderDirectionalShadow.MaximumCascades; index++)
                    names.Add("_engineCascadeTap" + index);
            }
        }

        byte[] bytes = ShaderProductLimits.Read(binary, maximumBytes);
        if (bytes.Length < HeaderBytes || bytes.Length % WordBytes != 0 || ReadWord(bytes) != 0x07230203)
            throw new InvalidDataException("SPIRV_HEADER: expected little-endian SPIR-V.");

        var functions = new HashSet<uint>();
        bool changed = false;
        for (int offset = HeaderBytes; offset < bytes.Length;)
        {
            Span<byte> instruction = bytes.AsSpan(offset);
            uint header = ReadWord(instruction);
            int count = (int)(header >> 16);
            int size = count * WordBytes;
            if (count == 0 || size > instruction.Length)
                throw new InvalidDataException("SPIRV_INSTRUCTION: invalid instruction word count.");

            uint opcode = header & 0xffff;
            if (opcode == OpName && count >= 3)
            {
                // Debug names precede function definitions in SPIR-V's logical layout.
                ReadOnlySpan<byte> name = instruction.Slice(2 * WordBytes, size - 2 * WordBytes);
                int terminator = name.IndexOf((byte)0);
                if (terminator >= 0 && names.Contains(Encoding.UTF8.GetString(name[..terminator])))
                    functions.Add(ReadWord(instruction[WordBytes..]));
            }
            else if (opcode == OpFunction && count == 5 && functions.Contains(ReadWord(instruction[(2 * WordBytes)..])))
            {
                // Slang kept the function shared during Cook. Let the Vulkan driver inline it
                // without changing shader instructions, finite checks or their source mapping.
                Span<byte> control = instruction.Slice(3 * WordBytes, WordBytes);
                uint flags = ReadWord(control);
                if ((flags & DontInline) != 0)
                {
                    BinaryPrimitives.WriteUInt32LittleEndian(control, flags & ~DontInline);
                    changed = true;
                }
            }

            offset += size;
        }

        if (changed) File.WriteAllBytes(binary, bytes);
    }

    private static uint ReadWord(ReadOnlySpan<byte> bytes) => BinaryPrimitives.ReadUInt32LittleEndian(bytes);
}
