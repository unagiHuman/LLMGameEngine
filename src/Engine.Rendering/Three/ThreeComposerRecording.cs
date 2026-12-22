using Engine.Rendering;
using Engine.Three.Addons;
using System.Text.RegularExpressions;

namespace Engine.Three;

public static partial class THREE
{
    public sealed partial class WebGLRenderer
    {
        private EffectComposer? composer;
        private bool[]? composerSelection;
        private TextureLayout? composerTargetLayout;
        private DepthTexture? composerTargetDepth;

        internal bool HasComposer => composer is not null;
        internal EffectComposer? CookedComposer { get { CapturePrograms(); return composer; } }
        internal bool ComposerOutputEnabled => composer is not null && composer.Registered.Count != 0 &&
            (composer.Registered[^1] is OutputPass && composerSelection![^1] || ComposerDrawsScreen);

        // Three.js draws the scene straight to the canvas when RenderPass is the only enabled pass,
        // so its materials apply the renderer's tone mapping and output color space themselves.
        private bool ComposerDrawsScreen => composer is not null && composerSelection is { } selection &&
            selection.Length != 0 && selection[0] && composer.At(0) is RenderPass && !selection.AsSpan(1).Contains(true);

        internal void RegisterComposer(EffectComposer value)
        {
            if (frozen || composer is not null)
                throw new RenderContractException("THREE_COMPOSER_OWNER", "Create one EffectComposer for this renderer inside ThreeScene.Create().");
            composer = value;
        }

        internal void CheckComposerPass(EffectComposer owner, Pass pass, bool registered)
        {
            if (owner != composer)
                throw new RenderContractException("THREE_COMPOSER_OWNER", "The pass belongs to another EffectComposer.");
            if (pass is not (RenderPass or SSAARenderPass or ShaderPass or UnrealBloomPass or IScreenEffect or OutputPass))
                throw new RenderContractException("THREE_COMPOSER_PASS_UNSUPPORTED",
                    $"{pass.GetType().Name} has no Cook path. Use RenderPass, SSAARenderPass, TAARenderPass, ShaderPass, UnrealBloomPass, GTAOPass, SSRPass or OutputPass.");
            if (!registered && (frozen || inAnimationCallback))
                throw new RenderContractException("THREE_COMPOSER_PASS_NOT_COOKED",
                    "Add each possible pass in ThreeScene.Create(). Use enabled, removePass or addPass on an existing registered pass.");
            if (pass is IScreenEffect effect) effect.State.Follow(owner.EffectSize(viewport));
            if (pass is ShaderPass shader)
            {
                if (!registered && resourceRegistration is { } resources && !resources.Materials.Contains(shader.material))
                    throw new RenderContractException("THREE_MATERIAL_NOT_COOKED", "Create ShaderPass and its ShaderMaterial inside ThreeScene.Create().");
                if (!shader.material.UsesFullscreenVertex() && Regex.Replace(shader.material.vertexShader, @"\s+", "") !=
                    "varyingvec2vUv;voidmain(){vUv=uv;gl_Position=projectionMatrix*modelViewMatrix*vec4(position,1.0);}")
                    throw new RenderContractException("THREE_COMPOSER_VERTEX", "Use the standard fullscreen vertex shader or supply only a fragmentShader.");
                if (shader.material.transparent || shader.material.UniformLayout.Any(uniform => uniform.Name == shader.textureID))
                    throw new RenderContractException("THREE_COMPOSER_SHADER", "Use opaque ShaderPass output and a sampler2D for textureID.");
                if (resourceRegistration is not null) shader.material.UsedAsQuad = true;
            }
        }

        private bool IsComposerMaterial(ShaderMaterial material)
            => composer?.Registered.OfType<ShaderPass>().Any(shader => shader.material == material) == true;

        internal void RecordComposer(EffectComposer owner)
        {
            if (commands.Count != 0 || activeTarget is not null || owner != composer)
                throw new RenderContractException("THREE_COMPOSER_ORDER", "Render the EffectComposer once per frame. It owns the main scene and final output.");
            var selection = owner.Select(viewport, frozen);
            if (frozen)
            {
                if (owner.Target is { } target && (target.texture.Layout != composerTargetLayout || target.depthTexture != composerTargetDepth))
                    throw new RenderContractException("THREE_COMPOSER_TARGET", "Keep the cooked render target sampler and depthTexture.");
                ValidateComposerValues(selection);
            }
            if (owner.SamplingPass is not null) RecordSamples(owner.ScenePass(selection));
            else if (owner.EffectCount != 0) RecordEffectViews(owner, selection);
            else if (owner.At(0) is RenderPass scene) AddDraw(scene.scene, scene.camera, null);
            else throw new RenderContractException("THREE_COMPOSER_ORDER", "Register the scene pass first.");
            composerSelection = selection;
        }

        private void FreezeComposer()
        {
            if (composer is null) return;
            CheckComposerDraws();
            composer.ValidateRegistration();
            composer.PrepareEffects(viewport);
            if (composer.Target is { } target)
            {
                if (createdResources is { } resources && !resources.Targets.Contains(target))
                    throw new RenderContractException("THREE_TARGET_NOT_COOKED", "Create the EffectComposer render target inside ThreeScene.Create().");
                composer.FreezeTarget(viewport);
                composerTargetLayout = target.texture.Layout;
                composerTargetDepth = target.depthTexture;
                if (composerTargetDepth?.CookSampler() is { } depthLayout && depthLayout != DepthSampler)
                    throw new RenderContractException("THREE_COMPOSER_TARGET", "Use a nearest-clamp DepthTexture on the EffectComposer target.");
            }
            ValidateComposerValues(selection: null);
            foreach (var shader in composer.Registered.OfType<ShaderPass>())
                foreach (var (name, texture) in shader.material.Samplers)
                    if (name != shader.textureID && RequireSource(texture, name) is { Kind: not SourceKind.Data } source &&
                        !(source.Kind == SourceKind.Main && source.Plane == RenderViewPlane.Depth))
                        throw new RenderContractException("THREE_COMPOSER_SAMPLER", "Use a cooked data or image texture, or the composer target depthTexture, for extra ShaderPass samplers.");
        }

        private void CheckComposerDraws()
        {
            if (composer is not null && (composerSelection is null || commands.Count != 1 + composer.EffectCount + groundViews))
                throw new RenderContractException("THREE_COMPOSER_ORDER", "Call composer.render() once instead of mixing it with direct draws.");
        }

        private void ValidateComposerValues(bool[]? selection)
        {
            var passes = composer!.Registered;
            for (int i = 0; i < passes.Count; i++)
            {
                if (selection is not null && !selection[i] || passes[i] is not ShaderPass shader) continue;
                shader.material.CheckAlive();
                shader.material.CheckLayout();
                foreach (var (name, texture) in shader.material.Samplers)
                    if (name != shader.textureID && shader.material.SamplerValue(name) != texture)
                        throw IncompatibleSampler(name);
                foreach (var _ in shader.material.ReadValues(pass: true)) { }
            }
        }

        private RenderColorSchedule? ComposerSchedule()
        {
            if (composer is null) return null;
            var bypassed = new List<string>();
        var omitted = new List<string>();
            for (int i = 0; i < composerSelection!.Length; i++)
            {
                if (composerSelection[i]) continue;
                string id = EffectComposer.PassId(i);
                if (composer.At(i) is ShaderPass) bypassed.Add(id);
            if (composer.At(i) is UnrealBloomPass)
            {
                bypassed.Add(PyramidBloomPassIds.Composite(id));
                omitted.AddRange(PyramidBloomPassIds.Computations(id));
            }
            }
        return bypassed.Count == 0 ? null : new(bypassed.ToArray(), []) { OmittedComputes = omitted.ToArray() };
        }

        internal const string ComposerOutputUniform = "threeApplyOutput";

        private void SubmitComposerValues(Action<string?, string, ThreeUniformValue> setValue)
        {
            if (composer is null) return;
            static ThreeUniformValue Scalar(double value) => new(ShaderValueType.Float, new((float)value, 0, 0, 0));
            setValue(null, ComposerOutputUniform, Scalar(ComposerOutputEnabled ? 1 : 0));
            for (int i = 0; i < composerSelection!.Length; i++)
            {
                if (composer.At(i) is IScreenEffect effect)
                {
                    effect.Submit(composerSelection[i], setValue);
                    continue;
                }
                if (!composerSelection[i] || composer.At(i) is RenderPass or OutputPass) continue;
                string id = composer.SamplingPass is null ? EffectComposer.PassId(i) : composer.SamplePassId(i);
                switch (composer.At(i))
                {
                    case ShaderPass shader:
                        foreach (var (name, value) in shader.material.ReadValues(pass: true)) setValue(id, name, value.ForPost(composer.TargetExtent is not null));
                        break;
                    case UnrealBloomPass bloom:
                        setValue(PyramidBloomPassIds.Prefilter(id), "threshold", Scalar(bloom.threshold));
                        setValue(PyramidBloomPassIds.Composite(id), "strength", Scalar(bloom.AdditiveIntensity));
                        setValue(PyramidBloomPassIds.Composite(id), "radius", Scalar(bloom.radius));
                        break;
                }
            }
        }
    }
}
