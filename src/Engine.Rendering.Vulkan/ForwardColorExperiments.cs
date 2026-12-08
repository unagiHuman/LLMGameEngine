using System.Numerics;
using System.Security.Cryptography;
using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed unsafe partial class ForwardRenderer
{
    private static readonly Lazy<SpirvAsset> ConstantColorFragment = new(() => BuildConstantColorFragment(transparent: false));
    private static readonly Lazy<SpirvAsset> ConstantTransparentFragment = new(() => BuildConstantColorFragment(transparent: true));

    private bool ProfileThreeTransparent(ProgramTarget? program) => _profileColorExperiment == "three-transparent-constant" &&
        program is not null && program.Package.Fragment.HasGlslTranslucentMaterial && ThreeVertexInputs.IsThreeProgram(program.Package.Vertex);

    private static SpirvAsset BuildConstantColorFragment(bool transparent)
    {
        // Fragment main writes constant color and object ID zero. Alpha 0.5 keeps destination blending active.
        uint alpha = transparent ? 0x0000000bu : 0x0000000cu;
        var shader = new SpirvAsset(transparent ? "profile-constant-transparent" : "profile-constant-color", "", [
            0x07230203, 0x00010300, 0x00000000, 0x00000010, 0x00000000, 0x00020011, 0x00000001, 0x0003000e,
            0x00000000, 0x00000001, 0x0007000f, 0x00000004, 0x00000001, 0x6e69616d, 0x00000000, 0x00000002,
            0x00000003, 0x00030010, 0x00000001, 0x00000007, 0x00040047, 0x00000002, 0x0000001e, 0x00000000,
            0x00040047, 0x00000003, 0x0000001e, 0x00000001, 0x00020013, 0x00000004, 0x00030021, 0x00000005,
            0x00000004, 0x00030016, 0x00000006, 0x00000020, 0x00040017, 0x00000007, 0x00000006, 0x00000004,
            0x00040015, 0x00000008, 0x00000020, 0x00000000, 0x00040020, 0x00000009, 0x00000003, 0x00000007,
            0x00040020, 0x0000000a, 0x00000003, 0x00000008, 0x0004002b, 0x00000006, 0x0000000b, 0x3f000000,
            0x0004002b, 0x00000006, 0x0000000c, 0x3f800000, 0x0007002c, 0x00000007, 0x0000000d, 0x0000000b,
            0x0000000b, 0x0000000b, alpha, 0x0004002b, 0x00000008, 0x0000000e, 0x00000000, 0x0004003b,
            0x00000009, 0x00000002, 0x00000003, 0x0004003b, 0x0000000a, 0x00000003, 0x00000003, 0x00050036,
            0x00000004, 0x00000001, 0x00000000, 0x00000005, 0x000200f8, 0x0000000f, 0x0003003e, 0x00000002,
            0x0000000d, 0x0003003e, 0x00000003, 0x0000000e, 0x000100fd, 0x00010038,
        ]);
        return shader with { Sha256 = Convert.ToHexStringLower(SHA256.HashData(shader.Encode())) };
    }

    private SpirvAsset ColorExperimentFragment(SpirvAsset fragment)
    {
        if (_profileColorExperiment == "constant") return ConstantColorFragment.Value;
        if (_profileColorExperiment != "no-discard") return fragment;

        const uint opTypeBool = 20, opConstantTrue = 41, opConstantFalse = 42, opFunction = 54,
            opSelectionMerge = 247, opLabel = 248, opBranchConditional = 250, opKill = 252;
        // Only bypass a selection whose discard arm consists solely of OpKill and whose
        // other arm is the merge block. Other control flow remains intact.
        uint[] original = fragment.Words;
        uint booleanType = 0, constantTrue = 0, constantFalse = 0;
        int firstFunction = 0;
        List<(int Condition, bool TakeTrue)>? conditions = null;
        for (int i = 5; i < original.Length; i += (int)(original[i] >> 16))
        {
            uint instruction = original[i];
            if (instruction == (2u << 16 | opTypeBool)) booleanType = original[i + 1];
            if (instruction == (3u << 16 | opConstantTrue)) constantTrue = original[i + 2];
            if (instruction == (3u << 16 | opConstantFalse)) constantFalse = original[i + 2];
            if (firstFunction == 0 && (instruction & 0xffff) == opFunction) firstFunction = i;
            if (instruction != (3u << 16 | opSelectionMerge) || i + 9 >= original.Length ||
                original[i + 3] != (4u << 16 | opBranchConditional) ||
                original[i + 7] != (2u << 16 | opLabel) || original[i + 9] != (1u << 16 | opKill)) continue;
            uint merge = original[i + 1], trueTarget = original[i + 5], falseTarget = original[i + 6], kill = original[i + 8];
            if (trueTarget == kill && falseTarget == merge) (conditions ??= []).Add((i + 4, false));
            if (falseTarget == kill && trueTarget == merge) (conditions ??= []).Add((i + 4, true));
        }
        if (conditions is null || firstFunction == 0 || booleanType == 0) return fragment;

        // Use global boolean constants so the selection and SSA predecessors stay valid.
        uint[] words = (uint[])original.Clone();
        List<uint> constants = [];
        if (constantTrue == 0)
        {
            constantTrue = words[3]++;
            constants.AddRange([3u << 16 | opConstantTrue, booleanType, constantTrue]);
        }
        if (constantFalse == 0)
        {
            constantFalse = words[3]++;
            constants.AddRange([3u << 16 | opConstantFalse, booleanType, constantFalse]);
        }
        foreach (var condition in conditions) words[condition.Condition] = condition.TakeTrue ? constantTrue : constantFalse;
        var variant = fragment with
        {
            Path = fragment.Path + "#profile-no-discard",
            Words = words[..firstFunction].Concat(constants).Concat(words[firstFunction..]).ToArray()
        };
        return variant with { Sha256 = Convert.ToHexStringLower(SHA256.HashData(variant.Encode())) };
    }

    private void RecordDepthOrderedOpaque(ForwardFrameInput input, ShadowTarget target, List<ForwardInstance> instances,
        ref int draws, ref int instanceDraws)
    {
        var scene = input.Scene;
        var camera = scene.Camera;
        List<(int First, int Count, float Depth)> ranges = [];
        for (int first = 0; first < ForwardGeometryVisibleCount;)
        {
            var instance = instances[first];
            var material = scene.Materials[instance.MaterialIndex];
            bool mirrored = UsesMirroredFaces(material, instance);
            int count = 1;
            if (input.Instanced)
                while (first + count < ForwardGeometryVisibleCount)
                {
                    var next = instances[first + count];
                    if (next.MeshIndex != instance.MeshIndex || next.MaterialIndex != instance.MaterialIndex ||
                        next.ReceiveShadow != instance.ReceiveShadow || UsesMirroredFaces(material, next) != mirrored) break;
                    count++;
                }
            if (material.Blend == ForwardMaterialBlend.Opaque && material.PbrMaps?.UsesTransmission != true)
            {
                float depth = float.PositiveInfinity;
                for (int i = first; i < first + count; i++)
                    depth = MathF.Min(depth, Vector3.Dot(camera.Eye - instances[i].World.Translation, camera.ViewDirection));
                ranges.Add((first, count, depth));
            }
            first += count;
        }
        ranges.Sort(static (a, b) =>
        {
            int order = a.Depth.CompareTo(b.Depth);
            return order != 0 ? order : a.First.CompareTo(b.First);
        });
        Pipeline current = default;
        foreach (var range in ranges)
        {
            var instance = instances[range.First];
            DrawForwardMaterial(scene, target.Set, instance, range.First, range.Count, ref current, ref draws);
            if (range.Count > 1) instanceDraws += HasTwoFaceDraws(scene.Materials[instance.MaterialIndex]) ? 2 : 1;
        }
    }
}
