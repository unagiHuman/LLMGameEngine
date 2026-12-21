using Engine.Rendering;
using Engine.Three.Addons;

namespace Engine.Three;

public static partial class THREE
{
    // An opaque view requires alpha = 1. Store selection in the normal length so
    // the mask and silhouette agree. Ordinary meshes share the compiled program
    // and keep their draw membership when only the scale uniform changes.
    internal sealed class ReflectionNormal(MeshNormalMaterial normal, bool register = false) : ShaderMaterial(new()
    {
        uniforms = new() { ["normalScale"] = new(.5) },
        vertexShader = normal.vertexShader,
        fragmentShader = """
            uniform float normalScale;
            varying vec3 vViewNormal;
            void main() {
                gl_FragColor = vec4(0.5 + normalScale * normalize(vViewNormal), 1.0);
            }
            """
    }, register)
    {
        private static readonly UniformValue Selected = .5, Other = .25;
        internal void Select(bool selected) => uniforms["normalScale"].value = selected ? Selected : Other;
        internal override string? InstancedVertexShader => normal.InstancedVertexShader;
    }

    public sealed partial class WebGLRenderer
    {
        private int groundViews;

        private void RecordEffectViews(EffectComposer owner, bool[] selection)
        {
            groundViews = 0;
            ReflectorForSSRPass? floor = null;
            bool show = false;
            for (int i = 0; i < owner.Registered.Count; i++)
            {
                if (owner.At(i) is not SSRPass { Ground: { } ground } pass) continue;
                if (floor is not null && floor != ground)
                    throw new RenderContractException("THREE_SSR_GROUND_REFLECTOR_UNSUPPORTED",
                        "Share the beauty view's ReflectorForSSRPass or set groundReflector = null.");
                if (floor is null)
                {
                    floor = ground;
                    floor.visible = false;
                    floor.doRender(this, pass.scene, pass.camera);
                    groundViews++;
                }
                show |= selection[i];
            }
            try
            {
                for (int i = 0; i < owner.Registered.Count; i++)
                {
                    if (owner.At(i) is not IScreenEffect effect) continue;
                    activeTarget = effect.State.Target;
                    AddDraw(effect.scene, effect.camera, null, effect: effect);
                }
            }
            finally { activeTarget = null; }
            if (floor is not null) floor.visible = show;
            try
            {
                if (owner.At(0) is SSRPass ssr) AddDraw(ssr.scene, ssr.camera, null);
                else
                {
                    var scene = (RenderPass)owner.At(0);
                    AddDraw(scene.scene, scene.camera, null);
                }
            }
            finally { if (floor is not null) floor.visible = false; }
        }

        private void CaptureEffectMaterials(EffectComposer owner)
        {
            foreach (var pass in owner.Registered)
            {
                if (pass is not IScreenEffect effect) continue;
                CaptureMaterial(effect.State.Normal);
                if (effect is SSRPass ssr) CaptureMaterial(ssr.NonReflecting);
                foreach (var mesh in effect.scene.ForwardNodes().Meshes)
                {
                    ShaderMaterial material = effect is SSRPass reflection &&
                        reflection.Normals.TryGetValue(mesh, out var normal) ? normal : effect.State.Normal;
                    if (!IsBatch(mesh)) CaptureMaterial(material);
                    else if (!swapBatchRecipes.ContainsKey((mesh, material)))
                        swapBatchRecipes.Add((mesh, material), CaptureSwapBatch(mesh, material));
                }
            }
        }

        private Dictionary<Mesh, Material>? EffectMaterials(IScreenEffect effect, ref HashSet<Object3D>? hidden, ThreeDraw? previous)
        {
            var prior = frozen && commands.Count < previousCommands.Count ? previousCommands[commands.Count] : previous;
            swapScratch.Clear();
            foreach (var mesh in effect.scene.ForwardNodes().Meshes)
            {
                if (!frozen && effect is SSRPass pass && mesh is not (Line or Points or Sprite) &&
                    !pass.Normals.ContainsKey(mesh))
                {
                    var material = new ReflectionNormal(effect.State.Normal);
                    pass.Normals.Add(mesh, material);
                    createdResources?.Materials.Add(material);
                }
                if (hidden?.Contains(mesh) == true) continue;
                if (mesh is Line or Points or Sprite)
                {
                    if (hidden != hiddenScratch)
                    {
                        hiddenScratch.Clear();
                        if (hidden is not null) hiddenScratch.UnionWith(hidden);
                        hidden = hiddenScratch;
                    }
                    hidden.Add(mesh);
                    continue;
                }
                if (effect is SSRPass ssr && ssr.Normals.TryGetValue(mesh, out var normal))
                {
                    normal.Select(ssr.Reflects(mesh));
                    swapScratch[mesh] = normal;
                }
                // Meshes introduced by a later topology edit still use the two stock recipes.
                else swapScratch[mesh] = effect is SSRPass late && !late.Reflects(mesh) ? late.NonReflecting : effect.State.Normal;
            }
            if (hidden == hiddenScratch)
                hidden = prior?.Hidden is { } old && old.SetEquals(hiddenScratch) ? old : new(hiddenScratch);
            var result = swapScratch.Count == 0 ? null : SameMaterials(swapScratch, prior?.Materials)
                ? prior!.Materials : new Dictionary<Mesh, Material>(swapScratch);
            swapScratch.Clear();
            return result;
        }

        private void AddEffectViewReaders(ThreeDraw[] draws, List<RenderViewPostInput> readers)
        {
            int view = groundViews;
            for (int i = 0; i < composer!.Registered.Count; i++)
            {
                if (composer.At(i) is not IScreenEffect effect) continue;
                string source = draws[view++].Id;
                string id = EffectComposer.PassId(i);
                Read(id + "-trace");
                if (effect is GTAOPass) Read(id + "-filter");
                Read(id);

                void Read(string pass)
                {
                    readers.Add(new(pass, "normals", source) { Filter = TextureFilter.Nearest });
                    if (effect is GTAOPass)
                        readers.Add(new(pass, "depthMap", source, RenderViewPlane.Depth) { Filter = TextureFilter.Nearest });
                }
            }
        }
    }
}
