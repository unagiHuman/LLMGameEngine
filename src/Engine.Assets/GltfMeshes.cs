using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Engine.Rendering;

namespace Engine.Assets;

internal sealed partial class GltfReader
{
    private (GltfPrimitiveAsset[] Primitives, int[][] Meshes) ReadMeshes(ref GltfMaterialAsset[] materials)
    {
        var meshes = Array(root, "meshes", Capacity(1024, 16)); var primitives = new List<GltfPrimitiveAsset>(); var result = new int[meshes.Length][];
        // Three's SkinnedMesh exposes one vec4 of weights and joints. The lower-level
        // skin importer can explicitly request a second set.
        bool secondSet = includeAnimation && skinBudget is not null && sourceBudget is null;
        int defaultMaterial = -1;
        for (int m = 0; m < meshes.Length; m++)
        {
            var entries = Array(meshes[m], "primitives", Capacity(128, 128)); var indices = new List<int>();
            if (entries.Length == 0) Fail("GLTF_MESH_UNSUPPORTED", $"meshes[{m}]");
            int targetCount = -1;
            for (int p = 0; p < entries.Length; p++)
            {
                var primitive = entries[p]; string path = $"meshes[{m}].primitives[{p}]";
                if (primitive.TryGetProperty("extensions", out var extensions) && extensions.EnumerateObject().Any()) Fail("GLTF_PRIMITIVE_EXTENSION", path);
                var attributes = primitive.GetProperty("attributes");
                foreach (var attribute in attributes.EnumerateObject())
                    if (attribute.Name is not ("POSITION" or "NORMAL" or "TEXCOORD_0" or "TANGENT" or "COLOR_0") &&
                        !(includeAnimation && (attribute.Name is "JOINTS_0" or "WEIGHTS_0" ||
                            secondSet && attribute.Name is ("JOINTS_1" or "WEIGHTS_1"))))
                        Fail("GLTF_ATTRIBUTE_UNSUPPORTED", path + ".attributes." + attribute.Name);
                var position = Accessor(attributes.GetProperty("POSITION").GetInt32(), 3);
                if (position.ComponentType != 5126 || position.Normalized) Fail("GLTF_POSITION_TYPE", path);
                AccessorValues? normals = Attribute(attributes, "NORMAL", 3, position.Count), uv = Attribute(attributes, "TEXCOORD_0", 2, position.Count),
                    tangents = Attribute(attributes, "TANGENT", 4, position.Count);
                if (normals is not null && normals.ComponentType != 5126 || tangents is not null && tangents.ComponentType != 5126) Fail("GLTF_NORMAL_TYPE", path);
                if (uv is not null && !(uv.ComponentType == 5126 && !uv.Normalized || uv.ComponentType is 5121 or 5123 && uv.Normalized)) Fail("GLTF_UV_TYPE", path);
                AccessorValues? colors = null; int colorComponents = 0;
                if (attributes.TryGetProperty("COLOR_0", out var colorIndex))
                {
                    int ci = colorIndex.GetInt32(); if (ci < 0 || ci >= accessors.Length) Fail("GLTF_ACCESSOR_INDEX", path);
                    colorComponents = Text(accessors[ci], "type") == "VEC3" ? 3 : 4;
                    colors = Attribute(attributes, "COLOR_0", colorComponents, position.Count);
                    if (colors is not null && (!(colors.ComponentType == 5126 && !colors.Normalized || colors.ComponentType is 5121 or 5123 && colors.Normalized)
                        || colors.Values.Any(v => v < 0 || v > 1))) Fail("GLTF_COLOR_TYPE", path);
                }
                var vertices = new ForwardVertex[position.Count];
                AccessorValues? joints = includeAnimation ? Attribute(attributes, "JOINTS_0", 4, position.Count) : null;
                AccessorValues? weights = includeAnimation ? Attribute(attributes, "WEIGHTS_0", 4, position.Count) : null;
                AccessorValues? joints1 = secondSet ? Attribute(attributes, "JOINTS_1", 4, position.Count) : null;
                AccessorValues? weights1 = secondSet ? Attribute(attributes, "WEIGHTS_1", 4, position.Count) : null;
                ValidateSkinAttributes(joints, weights, path);
                ValidateSkinAttributes(joints1, weights1, path);
                if (joints1 is not null && joints is null) Fail("GLTF_SKIN_ATTRIBUTES", path, "JOINTS_1 and WEIGHTS_1 require the first influence set.");
                for (int i = 0; i < vertices.Length; i++)
                {
                    Vector3 point = new((float)position.Values[i * 3], (float)position.Values[i * 3 + 1], (float)position.Values[i * 3 + 2]);
                    Vector3 normal = normals is null ? Vector3.UnitY : new((float)normals.Values[i * 3], (float)normals.Values[i * 3 + 1], (float)normals.Values[i * 3 + 2]);
                    Vector2 texCoord = uv is null ? Vector2.Zero : new((float)uv.Values[i * 2], (float)uv.Values[i * 2 + 1]);
                    vertices[i] = new(point, normal, texCoord);
                }
                uint[] sourceIndices;
                if (primitive.TryGetProperty("indices", out var indexJson))
                {
                    var values = Accessor(indexJson.GetInt32(), 1, 196608);
                    if (values.ComponentType is not (5121 or 5123 or 5125) || values.Normalized) Fail("GLTF_INDEX_TYPE", path);
                    if (values.Values.Any(v => v < 0 || v >= position.Count)) Fail("GLTF_INDEX_BOUNDS", path);
                    sourceIndices = values.Values.Select(v => (uint)v).ToArray();
                }
                else sourceIndices = Enumerable.Range(0, vertices.Length).Select(i => (uint)i).ToArray();
                uint[] triangles = Triangles(sourceIndices, OptionalInt(primitive, "mode", 4), path);
                Vector4[] tangentData = tangents is null ? [] : Enumerable.Range(0, tangents.Count).Select(i => new Vector4(
                    (float)tangents.Values[i * 4], (float)tangents.Values[i * 4 + 1], (float)tangents.Values[i * 4 + 2], (float)tangents.Values[i * 4 + 3])).ToArray();
                Vector4[] colorData = colors is null ? [] : Enumerable.Range(0, colors.Count).Select(i => new Vector4(
                    (float)colors.Values[i * colorComponents], (float)colors.Values[i * colorComponents + 1], (float)colors.Values[i * colorComponents + 2], colorComponents == 4 ? (float)colors.Values[i * 4 + 3] : 1)).ToArray();
                if (joints is not null)
                {
                    int count = normals is null ? triangles.Length : vertices.Length;
                    SkinBudget(count * (64L + 8 * CpuSkinning.MaximumInfluences) + (tangents is null ? 0 : count * 32L), path);
                }
                SkinVertex[] skin = joints is null ? [] : Enumerable.Range(0, position.Count).Select(i =>
                {
                    var ji = joints.Values.AsSpan(i * 4, 4).ToArray().Select(v => checked((int)v)).ToArray();
                    var we = weights!.Values.AsSpan(i * 4, 4).ToArray();
                    if (joints1 is not null)
                    {
                        ji = [.. ji, .. joints1.Values.AsSpan(i * 4, 4).ToArray().Select(v => checked((int)v))];
                        we = [.. we, .. weights1!.Values.AsSpan(i * 4, 4)];
                    }
                    double sum = we.Sum();
                    if (we.Any(v => v < 0 || v > 1) || sum <= 0 || Math.Abs(sum - 1) > .001 || ji.Where((_, at) => we[at] > 0).Distinct().Count() != we.Count(v => v > 0)) Fail("GLTF_SKIN_WEIGHTS", path);
                    return new SkinVertex(vertices[i].Position, vertices[i].Normal, vertices[i].Uv, ji, we.Select(v => (float)(v / sum)).ToArray());
                }).ToArray();
                if (normals is null)
                {
                    if (triangles.Length > Capacity(65536, 32)) Fail("GLTF_FLAT_VERTEX_BUDGET", path);
                    vertices = triangles.Select(i => vertices[i]).ToArray();
                    if (tangentData.Length > 0) tangentData = triangles.Select(i => tangentData[i]).ToArray();
                    if (colorData.Length > 0) colorData = triangles.Select(i => colorData[i]).ToArray();
                    if (skin.Length > 0) skin = triangles.Select(i => skin[i]).ToArray();
                    for (int i = 0; i < vertices.Length; i += 3)
                    {
                        var cross = Vector3.Cross(vertices[i + 1].Position - vertices[i].Position, vertices[i + 2].Position - vertices[i].Position);
                        float length = cross.LengthSquared();
                        if (!float.IsFinite(length)) Fail("GLTF_NORMAL_NONFINITE", path);
                        Vector3 normal = length > 1e-20f ? Vector3.Normalize(cross) : Vector3.UnitY;
                        vertices[i].Normal = vertices[i + 1].Normal = vertices[i + 2].Normal = normal;
                        if (skin.Length > 0) for (int j = i; j < i + 3; j++) skin[j] = skin[j] with { Normal = normal };
                    }
                    triangles = Enumerable.Range(0, vertices.Length).Select(i => (uint)i).ToArray();
                }
                int material;
                if (primitive.TryGetProperty("material", out _)) material = Integer(primitive, "material", 0, materials.Length - 1);
                else
                {
                    if (defaultMaterial < 0) { defaultMaterial = materials.Length; materials = [..materials, DefaultMaterial("Default")]; }
                    material = defaultMaterial;
                }
                var morph = ReadMorphTargets(meshes[m], primitive, position.Count, normals is not null,
                    tangents is not null, path);
                int countTargets = morph?.Names.Count ?? 0;
                if (targetCount >= 0 && targetCount != countTargets) Fail("GLTF_MORPH_PRIMITIVE_COUNT", path);
                targetCount = countTargets;
                var materialInputs = materials[material];
                foreach (var map in new[] { materialInputs.BaseColorTexture, materialInputs.MetallicRoughnessTexture,
                    materialInputs.NormalTexture, materialInputs.OcclusionTexture, materialInputs.EmissiveTexture })
                {
                    if (map is null) continue;
                    if (map.TexCoord != 0) Fail("GLTF_UV_SET_UNSUPPORTED", path, $"Texture {map.TextureIndex} selects TEXCOORD_{map.TexCoord}. Windows Forward import exposes TEXCOORD_0.");
                    if (uv is null) Fail("GLTF_TEXTURE_COORDINATE_MISSING", path, "The material references TEXCOORD_0 but the primitive does not provide it.");
                }
                CookedBudget(vertices.Length * 32L + triangles.Length * 4L + tangentData.Length * 16L + colorData.Length * 16L);
                byte[] payload = [..MemoryMarshal.AsBytes(vertices.AsSpan()), ..MemoryMarshal.AsBytes(triangles.AsSpan())];
                var mesh = new ForwardMesh($"mesh/{m}/primitive/{p}", vertices, triangles, AssetInput.Hash(payload), "GltfSceneImporter." + path)
                {
                    Tangents = normals is null || tangentData.Length == 0 ? null : tangentData,
                    VertexColors = colorData.Any(color => color != Vector4.One) ? colorData : null
                };
                try { mesh.Validate(sourceBudget); } catch (RenderContractException error) { throw new AssetImportException("GLTF_MESH_INVALID", path, error.Code); }
                if (colorData.Any(color => color != Vector4.One))
                {
                    using var hasher = new RenderMeshContentHasher();
                    mesh = mesh with { AssetSha256 = hasher.Compute(mesh) };
                }
                if (skin.Length > 0) CookedBudget(skin.Length * 32L);
                indices.Add(primitives.Count); primitives.Add(new(mesh, material, colorData, skin, normals is null && tangentData.Length > 0 ? tangentData : null, morph));
                if (primitives.Count > Capacity(4096, 128)) Fail("GLTF_PRIMITIVE_BUDGET", "meshes");
            }
            result[m] = indices.ToArray();
        }
        return (primitives.ToArray(), result);
    }

    private static void ValidateSkinAttributes(AccessorValues? joints, AccessorValues? weights, string path)
    {
        if ((joints is null) != (weights is null)) Fail("GLTF_SKIN_ATTRIBUTES", path);
        if (joints is not null && (joints.Normalized || joints.ComponentType is not (5121 or 5123))) Fail("GLTF_JOINT_TYPE", path);
        if (weights is not null && !(weights.ComponentType == 5126 && !weights.Normalized || weights.ComponentType is 5121 or 5123 && weights.Normalized))
            Fail("GLTF_WEIGHT_TYPE", path);
    }
    private AccessorValues? Attribute(JsonElement attributes, string name, int components, int expected)
    {
        if (!attributes.TryGetProperty(name, out var index)) return null;
        var value = Accessor(index.GetInt32(), components);
        if (value.Count != expected) Fail("GLTF_ATTRIBUTE_COUNT", "attributes." + name);
        return value;
    }
    private uint[] Triangles(uint[] indices, int mode, string path)
    {
        if (indices.Length < 3) throw new AssetImportException("GLTF_TRIANGLE_COUNT", path);
        if (mode == 4)
        {
            if (indices.Length % 3 != 0) throw new AssetImportException("GLTF_TRIANGLE_COUNT", path);
            return indices;
        }
        if (mode is not (5 or 6)) throw new AssetImportException("GLTF_PRIMITIVE_MODE", path, "Triangle, triangle strip, and triangle fan are supported.");
        if ((indices.Length - 2L) * 3 > Capacity(196608, sizeof(uint))) throw new AssetImportException("GLTF_INDEX_BUDGET", path);
        var result = new uint[(indices.Length - 2) * 3];
        for (int i = 0; i < indices.Length - 2; i++)
        {
            result[i * 3] = mode == 6 ? indices[0] : indices[i + (i % 2)];
            result[i * 3 + 1] = mode == 6 ? indices[i + 1] : indices[i + (1 - i % 2)];
            result[i * 3 + 2] = indices[i + 2];
        }
        return result;
    }
}
