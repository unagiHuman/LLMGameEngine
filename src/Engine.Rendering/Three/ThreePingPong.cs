using Engine.Rendering;

namespace Engine.Three;

public static partial class THREE
{
    public sealed partial class WebGLRenderer
    {
        /// <summary>A numerical fullscreen draw that alternates between two equal targets each frame
        /// (<c>[prev, dst] = [dst, prev]</c>). The engine keeps one GLSL target for the pair: the target
        /// written this frame is that target, and the other one is its previous frame (NumericHistory).</summary>
        private sealed class PingPongPair(WebGLRenderTarget written, WebGLRenderTarget partner, int writer, ShaderMaterial material)
        {
            internal WebGLRenderTarget Written { get; } = written;
            internal WebGLRenderTarget Partner { get; } = partner;
            internal int Writer { get; } = writer;
            internal ShaderMaterial Material { get; } = material;
            internal WebGLRenderTarget? LastWrite { get; set; }
        }

        private readonly List<PingPongPair> pingPongs = [];
        private readonly Dictionary<WebGLRenderTarget, WebGLRenderTarget> pingPongCanon = new();
        private readonly HashSet<ShaderMaterial> pingPongQuads = [];
        // (reader draw id, sampler) → the draw id whose target's previous frame the sampler reads.
        private readonly Dictionary<(string Draw, string Name), string> previousReads = new();

        /// <summary>Draw ids whose numerical target keeps a previous frame for another reader.</summary>
        public IReadOnlySet<string> PreviousFrameWriters
        {
            get { CapturePrograms(); return previousReads.Values.ToHashSet(StringComparer.Ordinal); }
        }

        /// <summary>The writer whose previous frame <paramref name="reader"/>'s sampler reads, or null for a same-frame read.</summary>
        public string? PreviousFrameWriter(ThreeDraw reader, string name)
        {
            CapturePrograms();
            return previousReads.GetValueOrDefault((reader.Id, name));
        }

        private void SnapshotQuadSamplers(ShaderMaterial material)
        {
            if (material.Samplers.Count == 0 || frozen && !pingPongQuads.Contains(material)) return;
            var values = new Texture[material.Samplers.Count];
            int index = 0;
            foreach (var name in material.Samplers.Keys) values[index++] = material.SamplerValue(name);
            commands[^1] = commands[^1] with { QuadSamplers = values };
        }

        private static Texture QuadSampler(ThreeDraw draw, ShaderMaterial material, string name)
        {
            if (draw.QuadSamplers is { } values)
            {
                int index = 0;
                foreach (var key in material.Samplers.Keys)
                {
                    if (key == name) return values[index];
                    index++;
                }
            }
            return material.SamplerValue(name);
        }

        private WebGLRenderTarget? CanonTarget(WebGLRenderTarget? target)
            => target is not null && pingPongCanon.Count != 0 && pingPongCanon.TryGetValue(target, out var written) ? written : target;

        private Texture CanonTexture(Texture texture)
            => pingPongCanon.Count != 0 && texture is RenderTargetTexture color && pingPongCanon.TryGetValue(color.Target, out var written)
                ? written.texture : texture;

        /// <summary>Cook: find numerical draws whose sampler reads an equal target that the frame never writes.</summary>
        private void DetectPingPongs()
        {
            pingPongs.Clear();
            pingPongCanon.Clear();
            pingPongQuads.Clear();
            previousReads.Clear();
            if (createdResources is not { } resources) return;
            var written = declaration.Where(draw => draw.Target is not null).Select(draw => draw.Target!).ToHashSet();
            for (int i = 0; i < mainDraw; i++)
            {
                var draw = declaration[i];
                if (draw.Scene is not null || draw.LoadsTarget || draw.Material is not { } material || draw.Target is not { } target) continue;
                foreach (var name in material.Samplers.Keys)
                {
                    if (QuadSampler(draw, material, name) is not RenderTargetTexture { Target: var partner } || partner == target ||
                        written.Contains(partner) || !resources.Targets.Contains(partner) || partner == composer?.Target) continue;
                    if (partner.width != target.width || partner.height != target.height || partner.type != target.type ||
                        partner.format != target.format || partner.texture.Layout != target.texture.Layout ||
                        partner.depthTexture is not null || partner.DepthOnly || target.texture.generateMipmaps)
                        throw new RenderContractException("THREE_TARGET_SWAP_LAYOUT",
                            $"{draw.Id}/{name} reads the previous frame of a ping-pong pair. Both WebGLRenderTargets need the same size, type, format and sampler, without mipmaps or depthTexture.");
                    if (pingPongCanon.TryGetValue(partner, out var other) && other != target)
                        throw new RenderContractException("THREE_TARGET_SWAP",
                            $"{draw.Id}/{name}: a ping-pong target belongs to one pair. Create two targets for each swapped state.");
                    if (pingPongCanon.TryAdd(partner, target))
                    {
                        pingPongs.Add(new(target, partner, i, material));
                        cookedTargets.TryAdd(partner, cookedTargets[target]);
                    }
                }
            }
        }

        /// <summary>Cook: route reads of a target's previous frame. A numerical draw reads the previous frame of a target
        /// that is written later in the frame (or the other target of a ping-pong pair); after the write it reads this frame.</summary>
        private void ClassifyPreviousReads()
        {
            foreach (var pair in pingPongs)
                sources.TryAdd(pair.Partner.texture, sources[pair.Written.texture] with { Texture = pair.Partner.texture });
            for (int i = 0; i < mainDraw; i++)
            {
                var draw = declaration[i];
                if (draw.Scene is not null || draw.Material is not { } material || draw.Target is null) continue;
                foreach (var (name, original) in material.Samplers)
                {
                    var value = QuadSampler(draw, material, name);
                    var target = TextureTarget(value);
                    if (pingPongs.FirstOrDefault(pair => pair.Partner == target || pair.Written == target) is { } pair)
                    {
                        pingPongQuads.Add(material);
                        if (TextureTarget(original) is not { } cooked || cooked != pair.Partner && cooked != pair.Written)
                            throw new RenderContractException("THREE_SAMPLER_CHANGED",
                                $"{draw.Id}/{name}: create the ShaderMaterial with one of the two ping-pong textures as the uniform's first value.");
                        if (pair.Partner == target)
                            previousReads.Add((draw.Id, name), declaration[pair.Writer].Id);
                        else if (i <= pair.Writer)
                            throw new RenderContractException(i == pair.Writer ? "THREE_TARGET_FEEDBACK" : "THREE_SAMPLER_ORDER",
                                $"{draw.Id}/{name} reads the ping-pong target written by {declaration[pair.Writer].Id} " +
                                (i == pair.Writer ? "in the same draw (a feedback loop). Read the other target of the pair." : "before it is written this frame. Read the other target of the pair."));
                        continue;
                    }
                    if (!sources.TryGetValue(original, out var source) || source.Kind != SourceKind.NumericTarget || value != original) continue;
                    int producer = Array.FindIndex(declaration, pass => pass.Id == source.Id);
                    if (producer <= i) continue;
                    if (((RenderTargetTexture)original).Target.texture.generateMipmaps)
                        throw new RenderContractException("THREE_TARGET_HISTORY_MIP",
                            $"{draw.Id}/{name} reads the previous frame of {source.Id}, which has mipmaps. The previous frame keeps level 0 only; disable generateMipmaps.");
                    previousReads.Add((draw.Id, name), source.Id);
                }
            }
            if (pingPongs.Count == 0) return;
            foreach (var recipe in recipeOrder)
                foreach (var name in recipe.Material.Samplers.Keys)
                    if (pingPongs.Any(pair => pair.Partner == TextureTarget(recipe.Material.SamplerValue(name))))
                        throw new RenderContractException("THREE_SAMPLER_ORDER",
                            $"{recipe.Id}/{name} reads the ping-pong target that is not written this frame. A scene material reads the target written this frame (prev.texture after the swap).");
            for (int i = mainDraw + 1; i < declaration.Length; i++)
                if (declaration[i].Material is { } post)
                    foreach (var name in post.Samplers.Keys)
                        if (pingPongs.Any(pair => pair.Partner == TextureTarget(post.SamplerValue(name))))
                            throw new RenderContractException("THREE_SAMPLER_ORDER",
                                $"{declaration[i].Id}/{name} reads the ping-pong target that is not written this frame. Read the target written this frame.");
        }

        /// <summary>Each frame: the pair is written once, alternately, and each reader keeps its cooked role
        /// (previous frame or this frame). Returns the update to apply when the frame is accepted.</summary>
        private Action? CheckPingPongs()
        {
            if (pingPongs.Count == 0) return null;
            var writes = new WebGLRenderTarget?[pingPongs.Count];
            for (int k = 0; k < pingPongs.Count; k++)
            {
                var pair = pingPongs[k];
                writes[k] = pair.LastWrite;
                int at = -1;
                for (int j = 0; j < commands.Count; j++)
                {
                    if (commands[j].Target != pair.Written && commands[j].Target != pair.Partner) continue;
                    if (at >= 0)
                        throw new RenderContractException("THREE_TARGET_SWAP",
                            $"Draw {j + 1} writes the ping-pong pair a second time this frame. Write one target of the pair once per frame and swap them.");
                    at = j;
                }
                if (at < 0 || commands[at].Material != pair.Material) continue; // The cooked plan check reports the missing pass.
                var write = commands[at].Target!;
                var other = write == pair.Written ? pair.Partner : pair.Written;
                if (pair.LastWrite == write)
                    throw new RenderContractException("THREE_TARGET_SWAP",
                        $"Draw {at + 1} writes the same ping-pong target as the previous frame. Swap the targets once per frame ([prev, dst] = [dst, prev]).");
                for (int j = 0; j < commands.Count; j++)
                {
                    if (j >= mainDraw || commands[j].Material is not { } material || commands[j].Scene is not null) continue;
                    foreach (var name in material.Samplers.Keys)
                    {
                        var target = TextureTarget(QuadSampler(commands[j], material, name));
                        if (target != write && target != other) continue;
                        bool expected = previousReads.TryGetValue((commands[j].Id, name), out string? writer) && writer == declaration[pair.Writer].Id;
                        if (target == write && (j <= at || expected) || target == other && !expected)
                            throw new RenderContractException(j == at && target == write ? "THREE_TARGET_FEEDBACK" : "THREE_TARGET_SWAP",
                                $"Draw {j + 1} uniform '{name}' reads the ping-pong target {(target == write ? "written" : "not written")} this frame, " +
                                "but Cook routed it the other way. Before the swap the update reads the other target (previous frame); after the write, readers use the written one.");
                    }
                }
                foreach (var recipe in recipeOrder)
                    foreach (var name in recipe.Material.Samplers.Keys)
                        if (TextureTarget(recipe.Material.SamplerValue(name)) == other)
                            throw new RenderContractException("THREE_SAMPLER_ORDER",
                                $"{recipe.Id}/{name} reads the ping-pong target that is not written this frame. Set it to the target written this frame.");
                writes[k] = write;
            }
            return () =>
            {
                for (int k = 0; k < writes.Length; k++) pingPongs[k].LastWrite = writes[k];
            };
        }
    }
}
