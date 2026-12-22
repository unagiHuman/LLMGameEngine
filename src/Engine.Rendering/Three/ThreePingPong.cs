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
        private sealed record Iteration(int Start, int Count, WebGLRenderTarget First, WebGLRenderTarget Second)
        {
            internal WebGLRenderTarget? LastWrite;
            internal bool Includes(WebGLRenderTarget? target) => target == First || target == Second;
        }
        private readonly List<Iteration> iterations = [];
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
            if (frozen) CaptureQuadCall(material);
            if (material.Samplers.Count == 0 || frozen && returnSteps is null && !pingPongQuads.Contains(material)) return;
            var values = new Texture[material.Samplers.Count];
            int index = 0;
            foreach (var name in material.SamplerNames) values[index++] = material.SamplerValue(name);
            commands[^1] = commands[^1] with
            {
                QuadSamplers = values,
                // Frames with a resolved target order (returnSteps) have no QuadCall slots; keep each call's values here.
                QuadValues = !frozen || iterations.Count != 0 || returnSteps is not null && perCallQuads.Contains(material) ? material.ReadValues(pass: true).ToArray() : null
            };
        }

        private static Texture QuadSampler(ThreeDraw draw, ShaderMaterial material, string name)
        {
            if (draw.QuadSamplers is { } values)
            {
                int index = 0;
                foreach (var key in material.SamplerNames)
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
                ? written.textures[color.Location] : texture;

        /// <summary>Unroll the declared alternating writes. Each step gets a distinct graph destination;
        /// only the last step is stored as history for the first step of the next frame.</summary>
        private void DetectIterations()
        {
            iterations.Clear();
            for (int i = 0; i + 1 < mainDraw; i++)
            {
                var draw = declaration[i];
                if (draw.Material is not { } material || declaration[i + 1].Material != material) continue;
                var a = draw.Target!;
                var b = declaration[i + 1].Target!;
                bool Reads(ThreeDraw pass, WebGLRenderTarget target) =>
                    material.SamplerNames.Any(name => TextureTarget(QuadSampler(pass, material, name)) == target);
                if (!Reads(draw, b) || !Reads(declaration[i + 1], a)) continue;
                if (a == b || a.type != b.type || a.format != b.format || a.depthTexture != null ||
                    a.textures.Count != b.textures.Count || a.samples != b.samples ||
                    draw.Layout != declaration[i + 1].Layout)
                    throw new RenderContractException("THREE_TARGET_SWAP_LAYOUT",
                        $"{draw.Id}: alternate two distinct targets of equal size, attachment count, samples, type and sampler without depthTexture.");
                int end = i;
                while (end < mainDraw && declaration[end].Material == material && (declaration[end].Target == a || declaration[end].Target == b))
                {
                    var step = declaration[end];
                    bool even = (end - i) % 2 == 0;
                    if (step.Target != (even ? a : b) || step.Layout != draw.Layout || Reads(step, step.Target!) || !Reads(step, even ? b : a))
                        throw new RenderContractException("THREE_TARGET_FEEDBACK",
                            $"{step.Id}: read the last result and swap both targets after each iteration. Never sample the destination.");
                    foreach (var (name, original) in material.Samplers)
                    {
                        var value = QuadSampler(step, material, name);
                        if (value != original && !(value is RenderTargetTexture next && original is RenderTargetTexture prior &&
                            next.Location == prior.Location && (next.Target == a || next.Target == b) && (prior.Target == a || prior.Target == b)))
                            throw IncompatibleSampler(name);
                    }
                    end++;
                }
                var chain = new Iteration(i, end - i, a, b);
                if (declaration.Where((item, index) => index < i || index >= end).Any(item => chain.Includes(item.Target)))
                    throw new RenderContractException("THREE_TARGET_SWAP", $"{draw.Id}: keep all writes to this pair consecutive, with the same FullScreenQuad material.");
                iterations.Add(chain);
                pingPongCanon.Add(b, a);
                pingPongQuads.Add(material);
                i = end - 1;
            }
            // Distinct materials can seed a → b → a without previous-frame feedback.
            var seen = new HashSet<(WebGLRenderTarget, ShaderMaterial)>();
            foreach (var draw in declaration.Take(mainDraw))
                if (draw.Material is { } shader && !seen.Add((draw.Target!, shader)) && !iterations.Any(chain => chain.Includes(draw.Target)))
                    throw new RenderContractException("THREE_TARGET_SWAP", $"{draw.Id}: to write the same numerical target with the same material again, alternate two targets and read the opposite one at each step.");
        }

        private void DetectPingPongs()
        {
            pingPongs.Clear();
            pingPongCanon.Clear();
            pingPongQuads.Clear();
            previousReads.Clear();
            DetectIterations();
            if (createdResources is not { } resources) return;
            var written = declaration.Where(draw => draw.Target is not null).Select(draw => draw.Target!).ToHashSet();
            for (int i = 0; i < mainDraw; i++)
            {
                var draw = declaration[i];
                if (draw.Scene is not null || draw.LoadsTarget || draw.Material is not { } material || draw.Target is not { } target) continue;
                foreach (var name in material.SamplerNames)
                {
                    if (QuadSampler(draw, material, name) is not RenderTargetTexture { Target: var partner } || partner == target ||
                        written.Contains(partner) || !resources.Targets.Contains(partner) || partner == composer?.Target) continue;
                    if (iterations.Any(chain => chain.Includes(target)) || partner.textures.Count != target.textures.Count || partner.samples != target.samples ||
                        partner.width != target.width || partner.height != target.height || partner.type != target.type ||
                        partner.format != target.format || partner.texture.Layout != target.texture.Layout ||
                        partner.depthTexture is not null || partner.DepthOnly || target.depthTexture is not null)
                        throw new RenderContractException("THREE_TARGET_SWAP_LAYOUT",
                            $"{draw.Id}/{name} reads the previous frame of a ping-pong pair. Both WebGLRenderTargets need the same size, type, format, samples, attachment count and sampler, without depthTexture.");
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
                foreach (var color in pair.Partner.textures)
                    sources.TryAdd(color, sources[pair.Written.textures[color.Location]] with { Texture = color });
            for (int i = 0; i < mainDraw; i++)
            {
                var draw = declaration[i];
                if (draw.Scene is not null || draw.Material is not { } material || draw.Target is null) continue;
                foreach (var (name, original) in material.Samplers)
                {
                    var value = QuadSampler(draw, material, name);
                    var target = TextureTarget(value);
                    if (iterations.FirstOrDefault(chain => chain.Includes(target)) is { } steps)
                    {
                        pingPongQuads.Add(material);
                        if (i < steps.Start)
                            throw new RenderContractException("THREE_SAMPLER_ORDER", $"{draw.Id}/{name}: read this pair after the iteration or in its first step.");
                        if (i == steps.Start)
                            previousReads.Add((draw.Id, name), AttachmentId(declaration[steps.Start + steps.Count - 1].Id, ((RenderTargetTexture)value).Location));
                        continue;
                    }
                    if (pingPongs.FirstOrDefault(pair => pair.Partner == target || pair.Written == target) is { } pair)
                    {
                        pingPongQuads.Add(material);
                        if (TextureTarget(original) is not { } cooked || cooked != pair.Partner && cooked != pair.Written)
                            throw new RenderContractException("THREE_SAMPLER_CHANGED",
                                $"{draw.Id}/{name}: create the ShaderMaterial with one of the two ping-pong textures as the uniform's first value.");
                        if (pair.Partner == target)
                            previousReads.Add((draw.Id, name), AttachmentId(declaration[pair.Writer].Id, ((RenderTargetTexture)value).Location));
                        else if (i <= pair.Writer)
                            throw new RenderContractException(i == pair.Writer ? "THREE_TARGET_FEEDBACK" : "THREE_SAMPLER_ORDER",
                                $"{draw.Id}/{name} reads the ping-pong target written by {declaration[pair.Writer].Id} " +
                                (i == pair.Writer ? "in the same draw (a feedback loop). Read the other target of the pair." : "before it is written this frame. Read the other target of the pair."));
                        continue;
                    }
                    if (!sources.TryGetValue(original, out var source) || source.Kind != SourceKind.NumericTarget || value != original) continue;
                    source = LatestWrite(declaration, i, original, source);
                    int producer = original is RenderTargetTexture { Location: > 0 } extra
                        ? Array.FindIndex(declaration, pass => pass.Target == extra.Target)
                        : Array.FindIndex(declaration, pass => pass.Id == source.Id);
                    if (producer <= i) continue;
                    previousReads.Add((draw.Id, name), source.Id);
                }
            }
            if (iterations.Count > 0)
            {
                foreach (var draw in declaration.Skip(mainDraw))
                    if (draw.Material is { } post && post.SamplerNames.Any(name =>
                        iterations.Any(chain => chain.Includes(TextureTarget(QuadSampler(draw, post, name))))))
                        pingPongQuads.Add(post);
            }
            if (pingPongs.Count == 0) return;
            foreach (var recipe in recipeOrder)
                foreach (var name in recipe.Material.SamplerNames)
                    if (pingPongs.Any(pair => pair.Partner == TextureTarget(recipe.Material.SamplerValue(name))))
                        throw new RenderContractException("THREE_SAMPLER_ORDER",
                            $"{recipe.Id}/{name} reads the ping-pong target that is not written this frame. A scene material reads the target written this frame (prev.texture after the swap).");
            for (int i = mainDraw + 1; i < declaration.Length; i++)
                if (declaration[i].Material is { } post)
                    foreach (var name in post.SamplerNames)
                        if (pingPongs.Any(pair => pair.Partner == TextureTarget(post.SamplerValue(name))))
                            throw new RenderContractException("THREE_SAMPLER_ORDER",
                                $"{declaration[i].Id}/{name} reads the ping-pong target that is not written this frame. Read the target written this frame.");
        }

        /// <summary>Each frame: the pair is written once, alternately, and each reader keeps its cooked role
        /// (previous frame or this frame). Returns the update to apply when the frame is accepted.</summary>
        private Action? CheckPingPongs()
        {
            if (pingPongs.Count == 0 && iterations.Count == 0) return null;
            return PreparePingPongSwap();
        }

        private bool HeldChain(Iteration chain)
        {
            for (int j = chain.Start; j < chain.Start + chain.Count; j++)
                if (!commands[j].Hold || commands[j].CookIndex != j) return false;
            return true;
        }

        // The accepted frame's swap state, published by acceptPingPongSwap. Kept between frames so the
        // steady check allocates nothing (CheckPingPongs runs once per accepted or rejected frame).
        private WebGLRenderTarget?[] pendingIterationWrites = [], pendingPingPongWrites = [];
        private Action? acceptPingPongSwap;

        private static WebGLRenderTarget? Expected(Iteration chain, bool flipped, WebGLRenderTarget? target)
            => !flipped || !chain.Includes(target) ? target : target == chain.First ? chain.Second : chain.First;

        private Action PreparePingPongSwap()
        {
            if (pendingIterationWrites.Length != iterations.Count) pendingIterationWrites = new WebGLRenderTarget?[iterations.Count];
            if (pendingPingPongWrites.Length != pingPongs.Count) pendingPingPongWrites = new WebGLRenderTarget?[pingPongs.Count];
            var last = pendingIterationWrites;
            for (int k = 0; k < iterations.Count; k++)
            {
                var chain = iterations[k];
                // A frame that skips the whole chain (a bake drawn once) keeps both targets, as WebGL does:
                // readers keep the target written last. KeepSkippedTargets holds the Cook steps, whose
                // last buffer holds that result, so the reader route follows the last accepted swap.
                bool held = commands.Count == cookDraws.Length && HeldChain(chain);
                if (commands.Count != cookDraws.Length || commands[chain.Start].Target is not { } first ||
                    !chain.Includes(first) || !held && first == chain.LastWrite)
                    throw new RenderContractException("THREE_TARGET_SWAP", "Keep the declared iteration count and start by reading the last accepted result.");
                var cookLast = cookDraws[chain.Start + chain.Count - 1].Target;
                bool flipped = held ? chain.LastWrite is { } kept && kept != cookLast : first != chain.First;
                for (int j = 0; j < commands.Count; j++)
                {
                    var actual = commands[j];
                    var cooked = cookDraws[j];
                    if (held && j >= chain.Start && j < chain.Start + chain.Count) continue;
                    if ((chain.Includes(cooked.Target) || chain.Includes(actual.Target)) &&
                        (actual.Target != Expected(chain, flipped, cooked.Target) || actual.Material != cooked.Material || actual.Layout != cooked.Layout))
                        throw new RenderContractException("THREE_TARGET_SWAP", $"Draw {j + 1}: keep the cooked ping-pong order and layout.");
                    if (actual.Material != cooked.Material)
                        throw new RenderContractException("THREE_TARGET_SWAP", $"Draw {j + 1}: keep the fullscreen reader order fixed when iterating.");
                    if (actual.Material is not { } shader) continue;
                    foreach (var name in shader.SamplerNames)
                    {
                        var from = TextureTarget(QuadSampler(cooked, shader, name));
                        var to = TextureTarget(QuadSampler(actual, shader, name));
                        if (chain.Includes(from) || chain.Includes(to) ? to != Expected(chain, flipped, from) :
                            chain.Includes(actual.Target) && QuadSampler(actual, shader, name) != QuadSampler(cooked, shader, name))
                            throw new RenderContractException("THREE_TARGET_SWAP", $"Draw {j + 1}/{name}: keep the cooked read and swap the targets after every write.");
                    }
                }
                foreach (var recipe in recipeOrder)
                    foreach (var name in recipe.Material.SamplerNames)
                    {
                        var texture = recipe.Material.Samplers[name];
                        if (chain.Includes(TextureTarget(texture)) && TextureTarget(recipe.Material.SamplerValue(name)) != Expected(chain, flipped, TextureTarget(texture)))
                            throw IncompatibleSampler(name);
                    }
                last[k] = held ? chain.LastWrite : commands[chain.Start + chain.Count - 1].Target!;
            }
            var writes = pendingPingPongWrites;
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
                    foreach (var name in material.SamplerNames)
                    {
                        var target = TextureTarget(QuadSampler(commands[j], material, name));
                        if (target != write && target != other) continue;
                        bool expected = previousReads.TryGetValue((commands[j].Id, name), out string? writer) && writer == AttachmentId(declaration[pair.Writer].Id, ((RenderTargetTexture)QuadSampler(commands[j], material, name)).Location);
                        if (target == write && (j <= at || expected) || target == other && !expected)
                            throw new RenderContractException(j == at && target == write ? "THREE_TARGET_FEEDBACK" : "THREE_TARGET_SWAP",
                                $"Draw {j + 1} uniform '{name}' reads the ping-pong target {(target == write ? "written" : "not written")} this frame, " +
                                "but Cook routed it the other way. Before the swap the update reads the other target (previous frame); after the write, readers use the written one.");
                    }
                }
                foreach (var recipe in recipeOrder)
                    foreach (var name in recipe.Material.SamplerNames)
                        if (TextureTarget(recipe.Material.SamplerValue(name)) == other)
                            throw new RenderContractException("THREE_SAMPLER_ORDER",
                                $"{recipe.Id}/{name} reads the ping-pong target that is not written this frame. Set it to the target written this frame.");
                writes[k] = write;
            }
            return acceptPingPongSwap ??= () =>
            {
                for (int k = 0; k < pendingPingPongWrites.Length; k++) pingPongs[k].LastWrite = pendingPingPongWrites[k];
                for (int k = 0; k < pendingIterationWrites.Length; k++) iterations[k].LastWrite = pendingIterationWrites[k];
            };
        }
    }
}
