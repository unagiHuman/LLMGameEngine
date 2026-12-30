#if ENGINE_ANDROID_DIAGNOSTICS
using Silk.NET.Vulkan;

namespace Engine.Rendering.WebGL2;

// Emulator only. Each draw gets a distinct immutable set. The engine slot fence
// covers all its command buffers, including secondary render-pass buffers.
unsafe sealed class AndroidDiagnosticDescriptors
{
    private readonly List<DescriptorPool> pools = [];
    private int index, allocated;

    internal void Reset(Gpu g)
    {
        foreach (var pool in pools) Gpu.Check(g.vk.ResetDescriptorPool(g.Device, pool, 0));
        index = allocated = 0;
    }

    internal void Destroy(Gpu g)
    {
        foreach (var pool in pools) g.vk.DestroyDescriptorPool(g.Device, pool, null);
        pools.Clear();
    }

    private static DescriptorPool Create(Gpu g)
    {
        DescriptorPoolSize* sizes = stackalloc DescriptorPoolSize[]
        {
            new(DescriptorType.UniformBuffer, 2048), new(DescriptorType.CombinedImageSampler, 2048),
            new(DescriptorType.StorageBuffer, 256), new(DescriptorType.Sampler, 256),
            new(DescriptorType.SampledImage, 256), new(DescriptorType.StorageImage, 256)
        };
        var create = new DescriptorPoolCreateInfo
        {
            SType = StructureType.DescriptorPoolCreateInfo, MaxSets = 256, PoolSizeCount = 6, PPoolSizes = sizes
        };
        DescriptorPool pool;
        Gpu.Check(g.vk.CreateDescriptorPool(g.Device, &create, null, &pool));
        return pool;
    }

    internal void Bind(Gpu g, PipelineLayout layout, DescriptorSetLayout template, uint count, WriteDescriptorSet* writes, PipelineBindPoint point)
    {
        var allocate = new DescriptorSetAllocateInfo
        {
            SType = StructureType.DescriptorSetAllocateInfo, DescriptorSetCount = 1, PSetLayouts = &template
        };
        DescriptorSet set;
        while (true)
        {
            if (index == pools.Count) pools.Add(Create(g));
            allocate.DescriptorPool = pools[index];
            Result status = g.vk.AllocateDescriptorSets(g.Device, &allocate, &set);
            if (allocated > 0 && status is Result.ErrorOutOfPoolMemory or Result.ErrorFragmentedPool)
            {
                index++;
                allocated = 0;
                continue;
            }
            Gpu.Check(status);
            allocated++;
            break;
        }
        for (uint i = 0; i < count; i++) writes[i].DstSet = set;
        g.vk.UpdateDescriptorSets(g.Device, count, writes, 0, null);
        g.vk.CmdBindDescriptorSets(g.Cmd, point, layout, 0, 1, &set, 0, null);
    }
}

// The Android emulator lacks negativeOneToOne. Inject z = (z + w) * 0.5
// immediately before every return from the vertex entry point. Only the module
// passed to Vulkan changes. Reflection, package bytes and cache keys stay intact.
static class AndroidDiagnosticDepth
{
    internal static uint[] ConvertVertex(uint[] words)
    {
        var shader = new Spirv(words);
        const int output = 3, builtIn = 11, position = 0;
        int vector = 0, member = -1;
        uint variable = 0;
        foreach (var v in shader.Vars.Where(v => v.Storage == output))
        {
            int type = shader.Types[v.Type].A;
            if (shader.Dec(v.Id, builtIn, out int kind, out _) && kind == position)
            {
                variable = (uint)v.Id; vector = type; break;
            }
            if (shader.Types[type].Members is not { } members) continue;
            member = Array.FindIndex(Enumerable.Range(0, members.Length).ToArray(),
                i => shader.MemberDecs.TryGetValue((type, i, builtIn), out int k) && k == position);
            if (member >= 0) { variable = (uint)v.Id; vector = members[member]; break; }
        }
        if (variable == 0 || shader.Types[vector] is not { Op: 23, B: 4 } vec || shader.Types[vec.A] is not { Op: 22, A: 32 })
            throw new InvalidOperationException("ANDROID_DIAGNOSTICS_VERTEX_POSITION");
        uint scalar = (uint)vec.A;
        uint next = words[3];
        var declarations = new List<uint>();
        uint integer = (uint)shader.Types.FirstOrDefault(t => t.Value is { Op: 21, A: 32 }).Key;
        if (integer == 0) declarations.AddRange([4u << 16 | 21, integer = next++, 32, 0]); // OpTypeInt
        uint pointer = (uint)shader.Types.FirstOrDefault(t => t.Value.Op == 32 && t.Value.B == output && t.Value.A == vec.A).Key;
        if (pointer == 0) declarations.AddRange([4u << 16 | 32, pointer = next++, output, scalar]); // OpTypePointer
        uint zIndex = next++, wIndex = next++, half = next++, field = 0;
        declarations.AddRange([4u << 16 | 43, integer, zIndex, 2, 4u << 16 | 43, integer, wIndex, 3,
            4u << 16 | 43, scalar, half, 0x3f000000]); // OpConstant
        if (member >= 0) declarations.AddRange([4u << 16 | 43, integer, field = next++, (uint)member]);

        var result = new List<uint>(words.Length + 80);
        result.AddRange(words.AsSpan(0, 5));
        uint Address(uint component)
        {
            uint id = next++;
            if (field == 0) result.AddRange([5u << 16 | 65, pointer, id, variable, component]);
            else result.AddRange([6u << 16 | 65, pointer, id, variable, field, component]); // OpAccessChain
            return id;
        }
        uint main = 0;
        bool inside = false, converted = false;
        for (int i = 5; i < words.Length;)
        {
            int op = (int)(words[i] & 0xffff), size = (int)(words[i] >> 16);
            if (size == 0 || size > words.Length - i) throw new InvalidOperationException("ANDROID_DIAGNOSTICS_SPIRV");
            if (op == 15 && words[i + 1] == 0) main = words[i + 2]; // OpEntryPoint Vertex
            if (op == 54) // OpFunction
            {
                result.AddRange(declarations);
                declarations.Clear();
                inside = words[i + 2] == main;
            }
            if (op == 56) inside = false;
            if (inside && op == 253) // OpReturn
            {
                uint zPtr = Address(zIndex), wPtr = Address(wIndex), z = next++, w = next++, sum = next++, clipZ = next++;
                result.AddRange([4u << 16 | 61, scalar, z, zPtr, 4u << 16 | 61, scalar, w, wPtr, // OpLoad
                    5u << 16 | 129, scalar, sum, z, w, 5u << 16 | 133, scalar, clipZ, sum, half, // OpFAdd, OpFMul
                    3u << 16 | 62, zPtr, clipZ]); // OpStore
                converted = true;
            }
            result.AddRange(words.AsSpan(i, size));
            i += size;
        }
        if (!converted) throw new InvalidOperationException("ANDROID_DIAGNOSTICS_VERTEX_ENTRY");
        result[3] = next;
        return result.ToArray();
    }
}
#endif
