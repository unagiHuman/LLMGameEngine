using Engine.Rendering;
using N = System.Numerics;

namespace Engine.Three;

public static partial class THREE
{
    public sealed class Points : Mesh
    {
        public Points(BufferGeometry geometry, Material? material = null) : base(geometry, material ?? new PointsMaterial())
            => frustumCulled = false;

        public bool isPoints => true;

        private BufferGeometry? source, expanded;
        private ThreeMaterialRecipe? vertexRecipe;
        private (BufferAttribute Attribute, int Version)[] snapshot = [];
        private int revision;

        internal BufferGeometry Quads(ThreeMaterialRecipe recipe, RenderBudgetPolicy budget)
        {
            var input = geometry;
            input.CheckAlive();
            if (input == source && recipe == vertexRecipe && input.Revision == revision &&
                !snapshot.Any(item => item.Attribute.Version != item.Version)) return expanded!;

            var positions = input.attributes.position;
            var order = input.RayIndices;
            int count = order?.Length ?? positions.count;
            int vertices = checked(count * 4), indexCount = checked(count * 6);
            var attributes = recipe.PointVertexAttributes();
            RenderSceneBudget.Mesh(vertices, indexCount, budget);
            budget.ValidateInput(checked(vertices * (32L + attributes.Length * 16L) + indexCount * 4L));
            var result = new BufferGeometry();
            var coords = new float[checked(vertices * 2)];
            var normals = new float[checked(vertices * 3)];
            var location = new float[normals.Length];
            var indices = new int[indexCount];
            var originalNormal = input.getAttribute("normal");
            if (originalNormal is not null && originalNormal.count != positions.count)
                throw new RenderContractException("THREE_POINT_ATTRIBUTE_COUNT", "Points requires one normal per position.");
            for (int i = 0; i < count; i++)
            {
                int from = order is null ? i : (int)order[i];
                if ((uint)from >= positions.count)
                    throw new RenderContractException("THREE_POINT_INDEX", "A Points index refers outside the position attribute.");
                int v = i * 4, k = i * 6;
                for (int corner = 0; corner < 4; corner++)
                {
                    Array.Copy(positions.array, from * 3, location, (v + corner) * 3, 3);
                    if (originalNormal is null) normals[(v + corner) * 3 + 2] = 1;
                    else Array.Copy(originalNormal.array, from * 3, normals, (v + corner) * 3, 3);
                    coords[(v + corner) * 2] = corner & 1;
                    coords[(v + corner) * 2 + 1] = corner >> 1;
                }
                indices[k] = v;
                indices[k + 1] = v + 2;
                indices[k + 2] = v + 1;
                indices[k + 3] = v + 1;
                indices[k + 4] = v + 2;
                indices[k + 5] = v + 3;
            }
            result.setAttribute("position", new Float32BufferAttribute(location, 3)).setAttribute("normal", new Float32BufferAttribute(normals, 3))
                .setAttribute("uv", new Float32BufferAttribute(coords, 2)).setIndex(indices);

            foreach (var attribute in attributes)
            {
                string inputName = attribute.Name switch { PointUv => "uv", PointColor => "color", _ => attribute.Name };
                var original = input.getAttribute(inputName);
                int components = (int)attribute.Type + 1;
                if (original is not null && (original is InstancedBufferAttribute || original.count != positions.count ||
                    original.itemSize != components && !(inputName == "color" && original.itemSize == 3 && components == 4)))
                    throw new RenderContractException("THREE_POINT_ATTRIBUTE_COUNT", $"Points requires one matching '{inputName}' item per position.");
                if (original is null && inputName is not ("uv" or "color"))
                    throw new RenderContractException("THREE_ATTRIBUTE_LAYOUT", $"Points geometry is missing '{inputName}'.");

                var values = new float[checked(vertices * components)];
                for (int i = 0; i < count; i++)
                {
                    int from = order is null ? i : (int)order[i];
                    for (int corner = 0; corner < 4; corner++)
                    {
                        int to = (4 * i + corner) * components;
                        if (original is null)
                        {
                            if (inputName == "color") values.AsSpan(to, components).Fill(1);
                            continue;
                        }
                        Array.Copy(original.array, from * original.itemSize, values, to, original.itemSize);
                        if (original.itemSize == 3 && components == 4) values[to + 3] = 1;
                    }
                }
                result.setAttribute(attribute.Name, new(values, components));
            }
            snapshot = input.AttributeInputs.Values.Select(attribute => (attribute, attribute.Version)).ToArray();
            (source, vertexRecipe, revision, expanded) = (input, recipe, input.Revision, result);
            return result;
        }
    }

    public abstract class BillboardMaterialParameters : MaterialBlendingParameters
    {
        public Color color { get; init; } = new(0xffffff);
        public Texture? map { get; init; }
        public Texture? alphaMap { get; init; }
        public bool sizeAttenuation { get; init; } = true;
        public bool fog { get; init; } = true;
        public bool transparent { get; init; }
        public double opacity { get; init; } = 1;
        public double alphaTest { get; init; }
        public bool depthWrite { get; init; } = true;
        public bool depthTest { get; init; } = true;
    }

    public sealed class PointsMaterialParameters : BillboardMaterialParameters
    {
        public double size { get; init; } = 1;
        public bool vertexColors { get; init; }
    }

    public sealed class SpriteMaterialParameters : BillboardMaterialParameters
    {
        public SpriteMaterialParameters() => transparent = true;
        public double rotation { get; init; }
    }

    public abstract class BillboardMaterial : Material
    {
        private protected BillboardMaterial(BillboardMaterialParameters parameters)
        {
            (color, map, alphaMap, sizeAttenuation, transparent, opacity, alphaTest, depthWrite, depthTest) =
                (parameters.color.clone(), parameters.map, parameters.alphaMap, parameters.sizeAttenuation,
                    parameters.transparent || parameters.blending is AdditiveBlending or MultiplyBlending or CustomBlending,
                    parameters.opacity, parameters.alphaTest, parameters.depthWrite, parameters.depthTest);
            side = DoubleSide;
            fog = parameters.fog;
            InitializeBlend(parameters);
            resourceRegistration?.BillboardMaterials.Add(this);
        }

        public Color color { get; set; }
        public Texture? map { get; set; }
        public Texture? alphaMap { get; set; }
        public bool sizeAttenuation { get; set; }
        public bool fog { get; set; }
        public double alphaTest { get; set; }
        public bool depthWrite { get; set; }
        public bool depthTest { get; set; }
    }

    public sealed class PointsMaterial : BillboardMaterial
    {
        public PointsMaterial(PointsMaterialParameters? parameters = null) : base(parameters ??= new())
            => (size, vertexColors) = (parameters.size, parameters.vertexColors);
        public double size { get; set; }
        public bool vertexColors { get; set; }
    }

    public sealed class SpriteMaterial : BillboardMaterial
    {
        public SpriteMaterial(SpriteMaterialParameters? parameters = null) : base(parameters ??= new())
            => rotation = parameters.rotation;
        public double rotation { get; set; }
    }

    public sealed class Sprite : Mesh
    {
        private static readonly BufferGeometry Quad = new PlaneGeometry();

        public Sprite(SpriteMaterial? material = null) : base(Quad, material ?? new SpriteMaterial())
            => frustumCulled = false;

        public bool isSprite => true;
        public Vector2 center { get; } = new(.5, .5);
    }

    private const string PointUv = "enginePointUv";
    private const string PointColor = "enginePointColor";

    public sealed partial class WebGLRenderer
    {
        private readonly Dictionary<Material, ThreeMaterialRecipe> pointRecipes = new();
        private readonly Dictionary<BillboardMaterial, ThreeMaterialRecipe> billboardRecipes = new();

        private ThreeMaterialRecipe CapturePointShader(ShaderMaterial shader)
        {
            if (pointRecipes.TryGetValue(shader, out var existing)) return existing;
            var recipe = new ThreeMaterialRecipe(Name("threeMaterial", (uint)recipeOrder.Count), shader)
            {
                PointQuad = true, PerViewCamera = usesOffscreenCameras, OffCenterCamera = offCenterCameras,
                ScreenOutput = CompensateScreen ? Display : null,
                Sample = (name, graph) => MaterialSampler(graph, name, shader)
            };
            pointRecipes.Add(shader, recipe);
            recipeOrder.Add(recipe);
            return recipe;
        }

        private ThreeMaterialRecipe CaptureBillboardMaterial(BillboardMaterial material)
        {
            if (billboardRecipes.TryGetValue(material, out var existing)) return existing;
            var points = material as PointsMaterial;
            bool hasColor = points?.vertexColors == true;
            bool hasMap = material.map is not null, hasAlphaMap = material.alphaMap is not null;
            bool decodeMap = material.map is DataTexture { colorSpace: SRGBColorSpace };
            var uniforms = new Uniforms
            {
                ["billboardColor"] = new(material.color),
                ["billboardOpacity"] = new(material.opacity),
                ["billboardCutoff"] = new(material.alphaTest),
                ["billboardAttenuates"] = new(material.sizeAttenuation),
                ["billboardFog"] = new(new Vector4(1, 0, 1, 0)),
                ["billboardFogColor"] = new(new Color())
            };
            if (hasMap) uniforms.Add("map", new(material.map));
            if (hasAlphaMap) uniforms.Add("alphaMap", new(material.alphaMap));
            if (points is not null) uniforms.Add("billboardSize", new(points.size));
            else uniforms.Add("billboardRotation", new(((SpriteMaterial)material).rotation));
            string pointColor = hasColor ? "attribute vec4 enginePointColor; varying vec4 pointTint;" : "";
            const string depth = "varying float billboardDepth;";
            string vertex = points is not null ? depth + pointColor + """
                void main() {
                    vec4 p = modelViewMatrix * vec4(position, 1.0);
                    billboardDepth = -p.z;
                    gl_Position = projectionMatrix * p;
                    gl_PointSize = billboardSize;
                    if (billboardAttenuates && projectionMatrix[2].w != 0.0)
                        gl_PointSize *= 0.5 * enginePointViewport.y / max(-p.z, 0.00001);
                """ + (hasColor ? "pointTint = enginePointColor; }" : "}") : depth + """
                varying vec2 vUv;
                void main() {
                    vec4 p = viewMatrix * modelMatrix[3];
                    billboardDepth = -p.z;
                    vec2 size = vec2(length(modelMatrix[0].xyz), length(modelMatrix[1].xyz));
                    if (!billboardAttenuates && projectionMatrix[2].w != 0.0) size *= -p.z;
                    vec2 offset = (uv - modelMatrix[2].xy) * size;
                    float s = sin(billboardRotation);
                    float c = cos(billboardRotation);
                    p.xy += vec2(c * offset.x - s * offset.y, s * offset.x + c * offset.y);
                    gl_Position = projectionMatrix * p;
                    vUv = uv;
                }
                """;
            string uv = points is null ? "vUv" : "vec2(gl_PointCoord.x, 1.0 - gl_PointCoord.y)";
            // Apply fog to the displayed RGB only. The renderer's chunk bindings keep
            // texture views linear and compensate for the final screen conversion.
            string fogColor = CompensateScreen ? "engineThreeColorChunk(billboardFogColor)" : "billboardFogColor";
            string mapSample = !hasMap ? "" : !decodeMap ? $"rgba *= texture2D(map, {uv});" : $$"""
                vec4 texel = texture2D(map, {{uv}});
                vec3 decoded = mix(texel.rgb / 12.92, pow((max(texel.rgb, vec3(0.0)) + 0.055) / 1.055, vec3(2.4)), step(vec3(0.04045), texel.rgb));
                rgba *= vec4(decoded, texel.a);
                """;
            string fragment = depth + (points is null ? "varying vec2 vUv;" : "") +
                (hasColor ? "varying vec4 pointTint;" : "") + "void main() { vec4 rgba = vec4(billboardColor, billboardOpacity);" +
                (hasColor ? "rgba *= pointTint;" : "") + mapSample +
                (hasAlphaMap ? $"rgba.a *= texture2D(alphaMap, {uv}).g;" : "") +
                (material.alphaTest <= 0 || material.alphaToCoverage ? "" : material.transparent ? "rgba.a *= step(billboardCutoff, rgba.a);" : "if (rgba.a < billboardCutoff) discard;") +
                $$"""
                    gl_FragColor = rgba;
                    #include <tonemapping_fragment>
                    #include <colorspace_fragment>
                    float distanceFog = max(0.0, billboardDepth);
                    float scaled = min(16.0, distanceFog * billboardFog.w);
                    float amount = billboardFog.x == 0.0 ? smoothstep(billboardFog.y, billboardFog.z, distanceFog) : 1.0 - exp(-scaled * scaled);
                    gl_FragColor.rgb = mix(gl_FragColor.rgb, {{fogColor}}, amount);
                }
                """;
            var shader = new ShaderMaterial(new()
            {
                vertexShader = vertex, fragmentShader = fragment, uniforms = uniforms,
                alphaToCoverage = material.alphaToCoverage,
                transparent = material.transparent, depthWrite = material.depthWrite, depthTest = material.depthTest, side = DoubleSide,
                blending = material.blending, blendSrc = material.blendSrc, blendDst = material.blendDst, blendEquation = material.blendEquation,
                blendSrcAlpha = material.blendSrcAlpha, blendDstAlpha = material.blendDstAlpha, blendEquationAlpha = material.blendEquationAlpha,
                premultipliedAlpha = material.premultipliedAlpha
            }, register: false);
            var recipe = new ThreeMaterialRecipe(Name("threeMaterial", (uint)recipeOrder.Count), shader)
            {
                PointQuad = points is not null, PerViewCamera = usesOffscreenCameras, OffCenterCamera = offCenterCameras, Billboard = material,
                DecodeBillboardMap = decodeMap, BillboardAlphaTest = material.alphaTest > 0,
                ScreenOutput = CompensateScreen ? Display : null,
                Sample = (name, graph) => MaterialSampler(graph, name, shader)
            };
            billboardRecipes.Add(material, recipe);
            if (points is not null) pointRecipes.Add(points, recipe);
            recipeOrder.Add(recipe);
            SyncBillboardMaterial(material, recipe);
            SyncBillboardFog(material, recipe, declaration[mainDraw].Scene!.fog);
            return recipe;
        }

        private static void SyncBillboardFog(BillboardMaterial material, ThreeMaterialRecipe recipe, SceneFog? fog)
        {
            var values = recipe.Material.uniforms;
            var settings = (Vector4)values["billboardFog"].rawValue!;
            if (!material.fog || fog is null)
            {
                settings.set(1, 0, 1, 0);
                return;
            }
            values["billboardFogColor"].rawValue = fog.color;
            if (fog is Fog range) settings.set(0, range.near, range.far, 0);
            else settings.set(1, 0, 1, ((FogExp2)fog).density);
        }

        private static void SyncBillboardMaterial(BillboardMaterial material, ThreeMaterialRecipe recipe)
        {
            var shader = recipe.Material;
            var values = shader.uniforms;
            var points = material as PointsMaterial;
            if ((material.map is not null) != values.ContainsKey("map") ||
                recipe.DecodeBillboardMap != (material.map is DataTexture { colorSpace: SRGBColorSpace }) ||
                (material.alphaMap is not null) != values.ContainsKey("alphaMap") ||
                points is not null && points.vertexColors != shader.vertexShader.Contains(PointColor, StringComparison.Ordinal) ||
                (material.alphaTest > 0) != recipe.BillboardAlphaTest ||
                material.transparent != shader.transparent || material.depthWrite != shader.depthWrite || material.depthTest != shader.depthTest ||
                material.CaptureBlend() != shader.CaptureBlend())
                throw new RenderContractException("THREE_BILLBOARD_LAYOUT",
                    "Keep billboard map presence and sRGB decoding, vertexColors, alphaTest > 0, blend and depth layout fixed after Cook. Assign another cooked material to change layout.");
            if (material.opacity is < 0 or > 1 || material.alphaTest is < 0 or > 1 || points is { size: < 0 })
                throw new RenderContractException("THREE_BILLBOARD_VALUE", "Billboard opacity and alphaTest require [0,1], and size must be nonnegative.");
            values["billboardColor"].rawValue = material.color;
            values["billboardOpacity"].rawValue = material.opacity;
            values["billboardCutoff"].rawValue = material.alphaTest;
            values["billboardAttenuates"].rawValue = material.sizeAttenuation;
            if (material.map is { } map) values["map"].rawValue = map;
            if (material.alphaMap is { } alphaMap) values["alphaMap"].rawValue = alphaMap;
            if (points is not null) values["billboardSize"].rawValue = points.size;
            else values["billboardRotation"].rawValue = ((SpriteMaterial)material).rotation;
        }

        private static N.Matrix4x4 DrawWorld(Mesh mesh)
        {
            var world = mesh.World;
            if (mesh is not Sprite sprite) return world;
            float width = new N.Vector3(world.M11, world.M12, world.M13).Length();
            float height = new N.Vector3(world.M21, world.M22, world.M23).Length();
            var value = N.Matrix4x4.CreateScale(Math.Max(width, 1e-10f), Math.Max(height, 1e-10f), 1);
            value.M31 = sprite.center.value.X;
            value.M32 = sprite.center.value.Y;
            value.Translation = world.Translation;
            return value;
        }

        private BufferGeometry DrawGeometry(Mesh mesh, ThreeMaterialRecipe? recipe = null)
            => mesh switch
            {
                Points points => points.Quads(recipe ?? ResolveRecipe(mesh), budget),
                Line line => line.Quads(budget),
                _ => mesh.geometry
            };
    }
}
