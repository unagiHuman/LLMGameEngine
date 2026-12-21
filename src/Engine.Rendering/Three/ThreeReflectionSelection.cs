using Engine.Rendering;
using Engine.Three.Addons;

namespace Engine.Three;

public static partial class THREE
{
    // An opaque target requires alpha = 1. Encode the SSR mask in the normal's
    // length so that selection and normal always agree at silhouettes.
    internal sealed class UnselectedNormal(MeshNormalMaterial normal) : ShaderMaterial(new()
    {
        vertexShader = normal.vertexShader,
        fragmentShader = """
            varying vec3 vViewNormal;
            void main() {
                gl_FragColor = vec4(0.5 + 0.25 * normalize(vViewNormal), 1.0);
            }
            """
    }, register: true)
    {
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
                Capture(effect.State.Normal);
                if (effect is SSRPass ssr) Capture(ssr.NonReflecting);

                void Capture(ShaderMaterial material)
                {
                    CaptureMaterial(material);
                    foreach (var mesh in effect.scene.ForwardNodes().Meshes)
                        if (IsBatch(mesh) && !swapBatchRecipes.ContainsKey((mesh, material)))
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
                swapScratch[mesh] = effect is SSRPass ssr && !ssr.Reflects(mesh) ? ssr.NonReflecting : effect.State.Normal;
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
