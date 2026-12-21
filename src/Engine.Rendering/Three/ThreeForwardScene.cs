using Engine.Rendering;
using N = System.Numerics;

namespace Engine.Three;

public static partial class THREE
{
    private static int materialSelectionRevision;
    private static int materialLifetimeRevision;

    public sealed partial class Scene
    {
        private int forwardTreeRevision = -1, selectionRevision = -1;
        private Light[] lights = [];
        private Mesh[] meshes = [];
        private LOD[] lods = [];
        private Mesh[] invisibleMaterials = [];
        // The previous distinct content. A subtree moved here for one render of each frame
        // (shadowScene.add(group); render; scene.add(group)) alternates between two contents.
        private Light[]? otherLights;
        private Mesh[] otherMeshes = [];
        private LOD[] otherLods = [];
        private Mesh[] otherInvisible = [];
        private int otherSelectionRevision = -1;
        private Stack<Object3D>? contentWalk;

        internal (Light[] Lights, Mesh[] Meshes) ForwardNodes()
        {
            if (forwardTreeRevision == TreeRevision) return (lights, meshes);
            if (forwardTreeRevision != -1 && Holds(lights, meshes, lods))
            {
                forwardTreeRevision = TreeRevision;
                return (lights, meshes);
            }
            if (otherLights is not null && Holds(otherLights, otherMeshes, otherLods))
            {
                (lights, otherLights) = (otherLights, lights);
                (meshes, otherMeshes) = (otherMeshes, meshes);
                (lods, otherLods) = (otherLods, lods);
                (invisibleMaterials, otherInvisible) = (otherInvisible, invisibleMaterials);
                (selectionRevision, otherSelectionRevision) = (otherSelectionRevision, selectionRevision);
                forwardTreeRevision = TreeRevision;
                return (lights, meshes);
            }
            List<Light> newLights = [];
            List<Mesh> newMeshes = [];
            List<LOD>? newLods = null;
            var pending = new Stack<Object3D>();
            pending.Push(this);
            while (pending.TryPop(out var node))
            {
                if (node is Light light) newLights.Add(light);
                if (node is Mesh mesh) newMeshes.Add(mesh);
                if (node is LOD lod) (newLods ??= []).Add(lod);
                for (int i = node.children.Count - 1; i >= 0; i--) pending.Push(node.children[i]);
            }
            if (forwardTreeRevision != -1)
                (otherLights, otherMeshes, otherLods, otherInvisible, otherSelectionRevision) =
                    (lights, meshes, lods, invisibleMaterials, selectionRevision);
            (lights, meshes) = (newLights.ToArray(), newMeshes.ToArray());
            lods = newLods?.ToArray() ?? [];
            forwardTreeRevision = TreeRevision;
            selectionRevision = -1;
            return (lights, meshes);
        }

        /// <summary>Whether the tree lists exactly these lights, meshes and LODs in traversal order. Allocates nothing.</summary>
        private bool Holds(Light[] expectedLights, Mesh[] expectedMeshes, LOD[] expectedLods)
        {
            var pending = contentWalk ??= new();
            pending.Clear();
            pending.Push(this);
            int light = 0, mesh = 0, lod = 0;
            bool same = true;
            while (same && pending.TryPop(out var node))
            {
                if (node is Light) same = light < expectedLights.Length && ReferenceEquals(expectedLights[light++], node);
                if (node is Mesh) same &= mesh < expectedMeshes.Length && ReferenceEquals(expectedMeshes[mesh++], node);
                if (node is LOD) same &= lod < expectedLods.Length && ReferenceEquals(expectedLods[lod++], node);
                for (int i = node.children.Count - 1; i >= 0; i--) pending.Push(node.children[i]);
            }
            pending.Clear();
            return same && light == expectedLights.Length && mesh == expectedMeshes.Length && lod == expectedLods.Length;
        }

        internal void UpdateLods(Object3D camera)
        {
            _ = ForwardNodes();
            foreach (var lod in lods)
                if (lod.autoUpdate) lod.update(camera);
        }

        internal Mesh[] InvisibleMaterials()
        {
            int revision = Volatile.Read(ref materialSelectionRevision);
            if (revision == 0) return [];
            _ = ForwardNodes();
            if (selectionRevision != revision)
            {
                invisibleMaterials = meshes.Where(mesh => !mesh.material.visible).ToArray();
                selectionRevision = revision;
            }
            return invisibleMaterials;
        }
    }

    public sealed partial class WebGLRenderer
    {
        public WebGLShadowMap shadowMap { get; } = new();
        public ForwardSceneLighting? SceneLighting => acceptedForward.Lighting;

        private readonly Dictionary<MeshColorMaterial, ThreeMaterialRecipe> forwardRecipes = new();
        private readonly Dictionary<MeshColorMaterial, ThreeMaterialRecipe> forwardUv1Recipes = new();
        private readonly Dictionary<MeshColorMaterial, ThreeMaterialRecipe> instancedForwardRecipes = new();
        private readonly Dictionary<MeshColorMaterial, ThreeMaterialRecipe> instancedUv1Recipes = new();
        private readonly List<ThreeMaterialRecipe> forwardRecipeOrder = [];
        private readonly List<LightValue> lightValues = [];
        private readonly List<Addons.CSM> cascadeGroups = [];
        private ForwardFrame acceptedForward = new(null, [], []);
        private ThreeForwardMaterial.Values?[] submittedValues = [];
        private MaterialValue[] submittedMaterials = [];
        private int observedLifetimeRevision;
        private bool softSpotShadows;
        private static bool RectangularShadow(Light light)
        {
            var extent = light switch
            {
                DirectionalLight directional => directional.shadow.mapSize,
                PointLight point => point.shadow.mapSize,
                SpotLight spot => spot.shadow.mapSize,
                _ => null
            };
            return extent is not null && extent.x != extent.y;
        }

        private readonly record struct MaterialValue(ThreeForwardMaterial.Values Uniforms, ForwardRasterState Raster, int Revision);
        private sealed record ForwardFrame(ForwardSceneLighting? Lighting, LightValue[] Lights, MaterialValue[] Materials,
            ThreeEnvironment Environment = default);
        private enum LightModel { Ambient, Hemisphere, Directional, Point, Spot, RectArea }
        private readonly record struct Rectangle(N.Vector3 Right, N.Vector3 Up, float Width, float Height);
        private readonly record struct LightValue(LightModel Model, N.Vector3 Color, float Intensity, N.Vector3 Position,
            N.Vector3 Direction, N.Vector3 Ground = default, ForwardLightFalloff Falloff = default, float Angle = 0,
            ShadowValue? Shadow = null, Rectangle Area = default, N.Vector4 Cascade = default);
        private readonly record struct ShadowValue(ShadowMapType Filter, N.Vector2 Size, float Bias, float NormalBias, float Radius,
            N.Vector3 Up, ShadowLens Lens, string Owner = "DirectionalLight", string Name = "");

        private ThreeMaterialRecipe CaptureForwardMaterial(MeshColorMaterial material, bool instanced = false, bool aoUv1 = false)
        {
            var captured = aoUv1 ? instanced ? instancedUv1Recipes : forwardUv1Recipes : instanced ? instancedForwardRecipes : forwardRecipes;
            if (captured.TryGetValue(material, out var existing)) return existing;
            CheckCookMaterial(material);
            material.CheckAlive();
            var values = new ThreeForwardMaterial(material, CompensateScreen ? Display : null, usesOffscreenCameras,
                instanceColor: instanced, aoUv1: aoUv1, sceneFog: declaration[mainDraw].Scene!.fog is not null,
                softSpotShadows: softSpotShadows)
            {
                RectangularShadows = declaration[mainDraw].Scene!.ForwardNodes().Lights.Any(RectangularShadow)
            };
            Uniforms uniforms = new();
            if (values.Imported is null && material.map is { } map) uniforms.Add("map", new(map));
            values.AddAuxiliarySamplers(uniforms);
            var samplers = new ShaderMaterial(new() { uniforms = uniforms }, register: false);
            values.SyncSampler(samplers);
            var recipe = new ThreeMaterialRecipe(Name("threeSurface", (uint)forwardRecipeOrder.Count), samplers)
            {
                Standard = values,
                PerViewCamera = true,
                Sample = (name, graph) => MaterialSampler(graph, name, samplers, auxiliaryMap: name != "map")
            };
            forwardRecipeOrder.Add(recipe);
            captured.Add(material, recipe);
            recipeOrder.Add(recipe);
            return recipe;
        }

        private void SyncForwardSamplers()
        {
            foreach (var recipe in forwardRecipeOrder) recipe.Standard!.SyncSampler(recipe.Material);
        }

        private ForwardFrame PrepareForwardFrame()
        {
            var scene = commands[mainDraw].Scene!;
            var (lights, _) = scene.ForwardNodes();
            var environment = ReadEnvironment(scene);
            int lifetime = Volatile.Read(ref materialLifetimeRevision);
            if (lifetime != observedLifetimeRevision)
            {
                foreach (var root in sceneLayers.Keys)
                    foreach (var mesh in root.ForwardNodes().Meshes)
                    {
                        mesh.material.CheckAlive();
                        mesh.geometry.CheckAlive();
                    }
                observedLifetimeRevision = lifetime;
            }
            foreach (var (material, recipe) in billboardRecipes)
                if (!material.Disposed) SyncBillboardFog(material, recipe, scene.fog);
            if (forwardRecipeOrder.Count == 0 && lights.Length == 0 && scene.fog is null && sceneLayers.Count == 1)
                return acceptedForward.Lights.Length == 0 && environment == acceptedForward.Environment
                    ? acceptedForward : new(null, [], [], environment);

            var fog = scene.fog?.Forward();
            if (fog is not null) fog.Validate();
            foreach (var root in sceneLayers.Keys)
            {
                if (root == scene) continue;
                var (otherLights, otherMeshes) = root.ForwardNodes();
                if (otherLights.Length != 0 || otherMeshes.Any(mesh => mesh.material is MeshLitMaterial) && lights.Length != 0 ||
                    otherMeshes.Any(mesh => mesh.material is MeshColorMaterial { fog: true } or BillboardMaterial { fog: true }) && root.fog?.Forward() != fog)
                    throw UnsupportedProperty("Distinct lighting or fog in WebGLRenderer.render scenes", "Share one lit Scene across its views. Independent unlit target scenes are supported.");
            }

            lightValues.Clear();
            cascadeGroups.Clear();
            foreach (var light in lights)
            {
                if (HiddenLight(light, scene)) continue;
                // As in Three.js, a light contributes only when its layers share a channel with the main camera's.
                if (Layers.NonDefaultCount != 0 && commands[mainDraw].SceneCamera is { } viewer && !light.layers.test(viewer.layers)) continue;
                var value = ReadLight(light);
                if (light is DirectionalLight { CascadeOwner: { } owner } sun)
                {
                    int group = cascadeGroups.IndexOf(owner);
                    if (group < 0)
                    {
                        group = cascadeGroups.Count;
                        cascadeGroups.Add(owner);
                    }
                    value = value with { Cascade = new(owner.Interval(sun.CascadeIndex),
                        (group + 1) * (shadowMap.type == PCFSoftShadowMap ? -1 : 1)) };
                }
                lightValues.Add(value);
            }
            bool sameLights = lightValues.Count == acceptedForward.Lights.Length &&
                System.Runtime.InteropServices.CollectionsMarshal.AsSpan(lightValues).SequenceEqual(acceptedForward.Lights);
            var nextMaterials = acceptedForward.Materials;
            for (int i = 0; i < forwardRecipeOrder.Count; i++)
            {
                var recipe = forwardRecipeOrder[i];
                var standard = recipe.Standard!;
                if (fog is not null && standard.UsesNativeGltf && standard.Material.fog && IsSceneMaterial(standard.Material))
                    throw new RenderContractException("THREE_GLTF_FOG",
                        $"'{recipe.Id}' requires a fog program. Cook with scene fog and an opaque glTF base-color material without vertex colors or extra maps, or explicitly set material.fog = false.");
                var value = new MaterialValue(standard.ReadValues(fog, environment.MaterialEnvironmentIntensity,
                    ReadMaterialEnvironment(standard, environment)) with
                    { CascadeGroup = standard.Material.CascadeOwner is { } owner ? cascadeGroups.IndexOf(owner) + 1 : 0 },
                    standard.Raster(), standard.Material.Revision);
                if (i < nextMaterials.Length && value == nextMaterials[i]) continue;
                if (ReferenceEquals(nextMaterials, acceptedForward.Materials))
                {
                    nextMaterials = new MaterialValue[forwardRecipeOrder.Count];
                    acceptedForward.Materials.CopyTo(nextMaterials, 0);
                }
                standard.Forward(recipe.Id, value.Raster, value.Uniforms).Validate();
                nextMaterials[i] = value;
            }
            if (sameLights && ReferenceEquals(nextMaterials, acceptedForward.Materials) && environment == acceptedForward.Environment)
                return acceptedForward;
            return new(sameLights ? acceptedForward.Lighting : BuildLights(),
                sameLights ? acceptedForward.Lights : lightValues.ToArray(), nextMaterials, environment);
        }

        private bool IsSceneMaterial(Material material)
        {
            foreach (var root in sceneLayers.Keys)
                foreach (var mesh in root.ForwardNodes().Meshes)
                    if (mesh.material == material) return true;
            return false;
        }

        private static bool HiddenLight(Light light, Scene scene)
        {
            if (scene.HiddenSubtreeCount == 0) return false;
            for (Object3D? node = light; node is not null; node = node.parent)
            {
                if (!node.visible) return true;
                if (node == scene) break;
            }
            return false;
        }

        private LightValue ReadLight(Light light)
        {
            var color = light.color?.value ?? new N.Vector3(float.NaN);
            float strength = ToFloat(light.intensity);
            if (!RenderMath.Finite(color) || N.Vector3.Min(color, N.Vector3.Zero) != N.Vector3.Zero ||
                !float.IsFinite(strength) || strength < 0 || !RenderMath.Finite(color * strength))
                throw new RenderContractException("THREE_LIGHT_VALUE", $"{light.GetType().Name} requires finite nonnegative color and intensity.");
            bool casts = shadowMap.enabled && light.castShadow;
            if (casts && light is not (DirectionalLight or PointLight or SpotLight))
                throw UnsupportedProperty(light.GetType().Name + ".castShadow", "Use DirectionalLight, PointLight or SpotLight castShadow, or disable castShadow on this light.");

            light.RefreshAncestors();
            var position = light.World.Translation;
            return light switch
            {
                AmbientLight => new(LightModel.Ambient, color, strength, default, default),
                HemisphereLight h => new(LightModel.Hemisphere, color, strength, default, position, h.groundColor?.value ?? new(float.NaN)),
                DirectionalLight d => new(LightModel.Directional, color, strength, casts ? position : default,
                    position - TargetPosition(d.target), Shadow: casts ? ReadShadow(d.shadow, d.name) : null),
                PointLight p => new(LightModel.Point, color, strength, position, default, Falloff: new(ToFloat(p.distance), ToFloat(p.decay)),
                    Shadow: casts ? ReadLocalShadow(p.shadow, p.distance, "PointLight", p.name) : null),
                SpotLight s => new(LightModel.Spot, color, strength, position, TargetPosition(s.target) - position,
                    Falloff: new(ToFloat(s.distance), ToFloat(s.decay), ToFloat(s.penumbra)), Angle: ToFloat(s.angle),
                    Shadow: casts ? ReadLocalShadow(s.shadow, s.distance, "SpotLight", s.name) : null),
                RectAreaLight rect => new(LightModel.RectArea, color, strength, position, default,
                    Area: new(N.Vector3.Normalize(N.Vector3.TransformNormal(N.Vector3.UnitX, rect.World)),
                        N.Vector3.Normalize(N.Vector3.TransformNormal(N.Vector3.UnitY, rect.World)),
                        ToFloat(rect.width), ToFloat(rect.height))),
                _ => throw UnsupportedProperty(light.GetType().Name, "Use AmbientLight, HemisphereLight, DirectionalLight, PointLight, SpotLight or RectAreaLight.")
            };
        }

        private static N.Vector3 TargetPosition(Object3D target)
        {
            if (target is null) throw new RenderContractException("THREE_LIGHT_TARGET", "Supply a light target Object3D.");
            target.RefreshAncestors();
            return target.World.Translation;
        }

        private ShadowValue ReadShadow(DirectionalLightShadow shadow, string name)
            => new(shadowMap.type, shadow.mapSize.value, ToFloat(shadow.bias), ToFloat(shadow.normalBias), ToFloat(shadow.radius),
                shadow.camera.up.value, shadow.camera.Lens(), Name: name);

        // Three.js: the shadow camera far follows a positive light distance; spot fov follows 2 × angle × focus.
        private ShadowValue ReadLocalShadow(LocalLightShadow shadow, double distance, string owner, string name)
        {
            if (shadow is SpotLightShadow { focus: not 1 })
                throw UnsupportedProperty("SpotLight.shadow.focus other than 1", "Keep focus = 1; the spot shadow covers the full cone.");
            if (shadow is SpotLightShadow && softSpotShadows != (shadowMap.type == PCFSoftShadowMap))
                throw new RenderContractException("THREE_SPOT_SHADOW_VARIANT",
                    "Switching spot shadows to or from PCFSoftShadowMap requires cooking the matching receiver.");
            float near = ToFloat(shadow.camera.near), far = distance > 0 ? ToFloat(distance) : ToFloat(shadow.camera.far);
            if (!(near > 0 && far > near) || !float.IsFinite(far))
                throw new RenderContractException("THREE_SHADOW_CAMERA", $"{owner} '{name}' shadow requires 0 < shadow.camera.near < far (far = distance when distance > 0).");
            return new(shadowMap.type, shadow.mapSize.value, ToFloat(shadow.bias), ToFloat(shadow.normalBias), ToFloat(shadow.radius),
                N.Vector3.UnitY, new(-1, 1, -1, 1, near, far), owner, name);
        }

        private static ForwardLightShadow MakeLocalShadow(ShadowValue shadow)
        {
            var filter = ShadowFilter(shadow);
            CheckShadowMapSize(shadow);
            return new((int)shadow.Size.X, shadow.Bias, shadow.NormalBias, shadow.Filter == BasicShadowMap ? 0 : shadow.Radius,
                shadow.Lens.Near, shadow.Lens.Far) { Filter = filter, HeightOverride = Height(shadow) };
        }

        private static string ShadowOwner(string kind, string name, int index)
            => name.Length != 0 ? $"{kind} '{name}'" : $"{kind} #{index} (unnamed)";

        private static ForwardLocalShadowFilter ShadowFilter(ShadowValue shadow) => shadow.Filter switch
        {
            BasicShadowMap or PCFShadowMap => ForwardLocalShadowFilter.Pcf,
            PCFSoftShadowMap => ForwardLocalShadowFilter.PcfSoft,
            _ => throw UnsupportedProperty("renderer.shadowMap.type", "Use BasicShadowMap, PCFShadowMap or PCFSoftShadowMap.")
        };

        private static int? Height(ShadowValue shadow) => shadow.Size.X == shadow.Size.Y ? null : (int)shadow.Size.Y;

        private static void CheckShadowMapSize(ShadowValue shadow)
        {
            static bool Valid(float side) => float.IsFinite(side) && side >= 1 && side < int.MaxValue &&
                side == MathF.Truncate(side) && (CurrentLimits is not { } limits || side <= limits.Texture);
            if (!Valid(shadow.Size.X) || !Valid(shadow.Size.Y))
                throw UnsupportedProperty(shadow.Owner + ".shadow.mapSize",
                    $"Requested {shadow.Size.X}x{shadow.Size.Y}. Use positive integer dimensions within maxImageDimension2D={CurrentLimits?.Texture}.");
        }

        private static ForwardLightShadow MakeShadow(ShadowValue shadow, N.Vector3 eye, N.Vector3 directionToLight)
        {
            var filter = ShadowFilter(shadow);
            CheckShadowMapSize(shadow);
            float width = shadow.Size.X;
            var cross = N.Vector3.Cross(directionToLight, shadow.Up);
            if (!RenderMath.Finite(shadow.Up) || shadow.Up.LengthSquared() == 0)
                throw new RenderContractException("THREE_SHADOW_CAMERA", "DirectionalLight.shadow.camera.up must be finite and nonzero.");
            var up = cross.LengthSquared() > 1e-8f ? shadow.Up
                : MathF.Abs(directionToLight.Y) > .999f ? N.Vector3.UnitZ : N.Vector3.UnitY;
            var view = N.Matrix4x4.CreateLookTo(eye, -directionToLight, up);
            var lens = shadow.Lens.Projection();
            // Match the GLSL OrthographicCamera convention. Rasterization still
            // uses the original Vulkan Y direction and [0,1] depth range.
            var camera = new ThreeCameraFrame(view, new(lens.M11, -lens.M22, lens.M33 * 2, lens.M43 * 2 - 1),
                new(lens.M41, -lens.M42));
            return new((int)width, shadow.Bias, shadow.NormalBias, shadow.Filter == BasicShadowMap ? 0 : shadow.Radius, shadow.Lens.Near, shadow.Lens.Far)
            { DirectionalProjection = view * lens, Filter = filter, ThreeCamera = camera, HeightOverride = Height(shadow) };
        }

        private ForwardSceneLighting? BuildLights()
        {
            if (lightValues.Count == 0) return null;
            List<RenderLight> direct = [];
            List<RenderRectAreaLight>? rectangles = null;
            Dictionary<string, ForwardLightFalloff> falloff = new(StringComparer.Ordinal);
            Dictionary<string, ForwardLightShadow> shadows = new(StringComparer.Ordinal);
            Dictionary<string, N.Vector4>? intervals = null;
            List<string> shadowOwners = [];
            long shadowLayers = 0, width = 0, height = 0;
            bool rectangular = false;
            N.Vector3 ambient = default;
            List<RenderHemisphereLight> hemispheres = [];
            for (int i = 0; i < lightValues.Count; i++)
            {
                var value = lightValues[i];
                string id = Name("threeLight", (uint)i);
                if (value.Shadow is { } map)
                {
                    width = Math.Max(width, (long)map.Size.X);
                    height = Math.Max(height, (long)map.Size.Y);
                    rectangular |= map.Size.X != map.Size.Y;
                }
                switch (value.Model)
                {
                    case LightModel.Ambient:
                        ambient += value.Color * value.Intensity;
                        break;
                    case LightModel.Hemisphere:
                        hemispheres.Add(new(value.Color * value.Intensity, value.Ground * value.Intensity, direction: value.Direction));
                        break;
                    case LightModel.Directional:
                        var directional = RenderLight.Directional(id, value.Direction, value.Color, value.Intensity, value.Shadow is not null);
                        direct.Add(directional);
                        if (value.Cascade.W != 0) (intervals ??= new(StringComparer.Ordinal)).Add(id, value.Cascade);
                        if (value.Shadow is { } shadow)
                        {
                            shadows.Add(id, MakeShadow(shadow, value.Position, directional.DirectionToLight));
                            shadowOwners.Add(ShadowOwner("DirectionalLight", shadow.Name, i));
                            shadowLayers++;
                        }
                        break;
                    case LightModel.RectArea:
                        var area = value.Area;
                        (rectangles ??= []).Add(new(id, value.Position, area.Right, area.Up,
                            area.Width, area.Height, value.Color, value.Intensity));
                        break;
                    case LightModel.Point:
                        direct.Add(RenderLight.Point(id, value.Position, value.Color, value.Intensity, value.Falloff.Distance > 0 ? value.Falloff.Distance : 1));
                        falloff.Add(id, value.Falloff);
                        if (value.Shadow is { } pointShadow)
                        {
                            shadows.Add(id, MakeLocalShadow(pointShadow));
                            shadowOwners.Add(ShadowOwner("PointLight", pointShadow.Name, i));
                            shadowLayers += 6;
                        }
                        break;
                    case LightModel.Spot:
                        direct.Add(RenderLight.Spot(id, value.Position, value.Direction, value.Color, value.Intensity,
                            value.Falloff.Distance > 0 ? value.Falloff.Distance : 1, 0, value.Angle));
                        falloff.Add(id, value.Falloff);
                        if (value.Shadow is { } spotShadow)
                        {
                            shadows.Add(id, MakeLocalShadow(spotShadow));
                            shadowOwners.Add(ShadowOwner("SpotLight", spotShadow.Name, i));
                            shadowLayers++;
                        }
                        break;
                }
            }
            if (CurrentLimits is { } limits && shadowLayers > limits.Layers)
                throw new RenderContractException("THREE_SHADOW_CAPACITY",
                    $"Shadows of {string.Join(", ", shadowOwners)} need {shadowLayers} layers, maxImageArrayLayers={limits.Layers}.");
            if (shadows.Count > 0)
            {
                if (rectangular &&
                    forwardRecipeOrder.Any(recipe => recipe.Standard is { RectangularShadows: false, UsesNativeGltf: false, Material: MeshLitMaterial }))
                    throw new RenderContractException("THREE_SHADOW_VARIANT", "Declare the rectangular map before Cook so the receiver uses both dimensions.");
                // One array layer per directional or spot light and six per point light.
                decimal needed = (decimal)width * height * shadowLayers * 4;
                if (needed > budget.NativeBytes - budget.ReservedInFlightBytes - budget.ReservedUploadBytes)
                    throw new RenderContractException("THREE_SHADOW_BUDGET",
                        $"Shadows of {string.Join(", ", shadowOwners)} need {shadowLayers} layers of {width}x{height} = {needed} depth bytes, native budget {budget.NativeBytes} bytes. Reduce shadow.mapSize or the number of shadow-casting lights.");
            }
            if (ambient != N.Vector3.Zero)
            {
                if (hemispheres.Count == 0) hemispheres.Add(new(ambient, ambient));
                else
                {
                    var first = hemispheres[0];
                    hemispheres[0] = RenderHemisphereLight.Restore(first.SkyColor + ambient, first.GroundColor + ambient, 1, first.Direction);
                }
            }
            var result = new ForwardSceneLighting(new RenderLighting(direct, budget), falloff, shadows, null, rectangles,
                hemispheres.ToArray(), intervals);
            result.ValidateBudget(budget);
            return result;
        }

        private void SubmitForwardValues(Action<string, string, ThreeUniformValue> setUniform)
        {
            for (int i = 0; i < forwardRecipeOrder.Count; i++)
            {
                var values = acceptedForward.Materials[i].Uniforms;
                if (submittedValues[i] == values) continue;
                var recipe = forwardRecipeOrder[i];
                if (recipe.Standard!.UsesNativeGltf) continue;
                foreach (var (name, value) in recipe.Standard!.UniformValues(values)) setUniform(recipe.Id, name, value);
                submittedValues[i] = values;
            }
        }

        private void SubmitForwardRaster(RenderSceneBuilder builder)
        {
            int first = 0;
            while (first < submittedMaterials.Length && !ForwardRasterChanged(first)) first++;
            if (first < submittedMaterials.Length) ApplyForwardRaster(builder, first);
        }

        private bool ForwardRasterChanged(int index) => !forwardRecipeOrder[index].Standard!.UsesNativeGltf
                ? submittedMaterials[index].Raster != acceptedForward.Materials[index].Raster ||
                    submittedMaterials[index].Uniforms.EnvironmentIntensity != acceptedForward.Materials[index].Uniforms.EnvironmentIntensity ||
                    submittedMaterials[index].Uniforms.Environment != acceptedForward.Materials[index].Uniforms.Environment
                : submittedMaterials[index] != acceptedForward.Materials[index];

        private void ApplyForwardRaster(RenderSceneBuilder builder, int first)
        {
            ApplyEdit(builder, candidate =>
            {
                for (int index = first; index < submittedMaterials.Length; index++)
                {
                    if (!ForwardRasterChanged(index)) continue;
                    var value = acceptedForward.Materials[index];
                    var recipe = forwardRecipeOrder[index];
                    candidate.SetMaterial(recipe.Id, recipe.Standard!.Forward(recipe.Id, value.Raster, value.Uniforms));
                }
            });
            acceptedForward.Materials.AsSpan(first).CopyTo(submittedMaterials.AsSpan(first));
        }

        private bool CastShadow(Mesh mesh) => mesh is not (Points or Sprite) && mesh.castShadow && commands[mainDraw].Hidden?.Contains(mesh) != true;

        /// <summary>A per-render material instance casts no shadow: the mesh's own instance already does.</summary>
        private bool CastShadow(InstanceRegistration entry) => !entry.Swap && CastShadow(entry.Mesh);

        private bool ReceiveShadow(InstanceRegistration entry) => ReceiveShadow(entry.Mesh, entry.Material);

        private bool ReceiveShadow(Mesh mesh) => ReceiveShadow(mesh, mesh.material);

        private bool ReceiveShadow(Mesh mesh, Material material) => material is ShaderMaterial
            ? hasShaderBatches || hasNamedVertexAttributes || usesOffscreenCameras || OmitShadowlessBinding
            : mesh.receiveShadow || OmitShadowlessBinding;

        private void SetPoseFlags(InstanceRegistration entry)
            => (entry.FrustumCulled, entry.CastShadow, entry.ReceiveShadow) =
                (entry.Mesh.frustumCulled, CastShadow(entry), ReceiveShadow(entry));
    }
}
