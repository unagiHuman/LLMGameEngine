using Engine.Rendering;

namespace Engine.Three;

public static partial class THREE
{
    public sealed partial class WebGLRenderer
    {
        /// <summary>
        /// The uniform values one fullscreen draw call read. WebGL reads uniforms at each draw call, so a
        /// ShaderMaterial drawn several times in a frame (a blur with a per-step direction and input) draws
        /// each call with the values it had then. The storage is made at Cook, one per call slot, and the
        /// call copies into it in place: a steady frame allocates nothing.
        /// </summary>
        private sealed class QuadCall
        {
            internal QuadCall(ShaderMaterial material, ThreeDraw recorded)
            {
                Material = material;
                Samplers = new Texture[material.SamplerNames.Length];
                for (int i = 0; i < Samplers.Length; i++) Samplers[i] = QuadSampler(recorded, material, material.SamplerNames[i]);
                var values = recorded.QuadValues ?? material.ReadValues(pass: true).ToArray();
                Names = new string[values.Length];
                var storage = new ThreeUniformValue[values.Length];
                for (int i = 0; i < values.Length; i++) (Names[i], storage[i]) = values[i];
                Values = new ShaderMaterial.PassValueSink(storage) { Count = storage.Length };
            }

            internal ShaderMaterial Material { get; }
            internal Texture[] Samplers { get; }
            internal string[] Names { get; }
            internal ShaderMaterial.PassValueSink Values { get; }

            internal void Capture()
            {
                var names = Material.SamplerNames;
                for (int i = 0; i < Samplers.Length; i++) Samplers[i] = Material.SamplerValue(names[i]);
                Material.CapturePassValues(Values);
            }

            internal Texture Sampler(string name)
            {
                var names = Material.SamplerNames;
                for (int i = 0; i < names.Length; i++)
                    if (names[i] == name) return Samplers[i];
                return Material.SamplerValue(name);
            }
        }

        // Quad materials drawn more than once in the Cook frame. Each call binds its own samplers and values.
        private readonly HashSet<ShaderMaterial> perCallQuads = [];
        // Indexed by Cook draw. Null for draws whose material is drawn once (or owned by a ping-pong snapshot).
        private QuadCall?[]? quadCalls;

        /// <summary>A quad material whose draw calls each read their own uniform values (drawn more than once per frame).</summary>
        internal bool DrawsPerCall(ShaderMaterial material) => perCallQuads.Contains(material);

        private void FindPerCallQuads()
        {
            perCallQuads.Clear();
            var seen = new HashSet<ShaderMaterial>();
            foreach (var draw in declaration)
                if (draw.Material is { } material && !seen.Add(material)) perCallQuads.Add(material);
        }

        private void InitializeQuadCalls()
        {
            quadCalls = null;
            if (perCallQuads.Count == 0 || returnSteps is not null) return;
            for (int i = 0; i < cookDraws.Length; i++)
            {
                var draw = cookDraws[i];
                if (draw.Material is not { } material || !perCallQuads.Contains(material) || pingPongQuads.Contains(material)) continue;
                (quadCalls ??= new QuadCall?[cookDraws.Length])[i] = new QuadCall(material, draw);
            }
        }

        /// <summary>Called by each frozen fullscreen draw: keep the values this call reads.</summary>
        private void CaptureQuadCall(ShaderMaterial material)
        {
            if (quadCalls is not { } calls) return;
            int slot = commands[^1].CookIndex;
            if ((uint)slot < (uint)calls.Length && calls[slot] is { } call && call.Material == material) call.Capture();
        }

        /// <summary>The texture a draw call samples: its recorded snapshot, its per-call value this frame, or the material's value.</summary>
        private Texture DrawSampler(ThreeDraw draw, ShaderMaterial material, string name)
        {
            if (draw.QuadSamplers is not null) return QuadSampler(draw, material, name);
            if (quadCalls is { } calls && (uint)draw.CookIndex < (uint)calls.Length && calls[draw.CookIndex] is { } call && call.Material == material)
                return call.Sampler(name);
            return material.SamplerValue(name);
        }

        /// <summary>The texture Cook bound for a Cook draw's sampler: per call for repeated quads, else the material's binding.</summary>
        private Texture CookSampler(ThreeDraw cooked, ShaderMaterial material, string name)
            => perCallQuads.Contains(material) && cooked.QuadSamplers is not null ? QuadSampler(cooked, material, name) : material.Samplers[name];

        private bool SubmitQuadCall(int cookIndex, string? pass, bool compute, Action<string?, string, ThreeUniformValue> setValue)
        {
            if (quadCalls is not { } calls || (uint)cookIndex >= (uint)calls.Length || calls[cookIndex] is not { } call) return false;
            var values = call.Values.Values;
            for (int i = 0; i < values.Length; i++) setValue(pass, call.Names[i], values[i].ForPost(compute));
            return true;
        }

        /// <summary>
        /// Cook: a sampler that was null at the end of Create() reads the texture it holds at the first draw
        /// of the recording frame (WebGL reads the uniform at the draw). It stays on the 1x1 default otherwise.
        /// </summary>
        private void BindRecordedSamplers()
        {
            if (createdResources is not { } created) return;
            foreach (var material in created.Materials)
            {
                ThreeDraw? first = null;
                foreach (var draw in declaration)
                    if (draw.Material == material && draw.QuadSamplers is not null) { first = draw; break; }
                var released = material.BindRecordedSamplers(name => first is not null
                    ? QuadSampler(first, material, name)
                    : material.CurrentTexture(name));
                if (released is null) continue;
                foreach (var empty in released)
                    if (empty is DataTexture data && !declaration.Any(draw => draw.QuadSamplers?.Contains(empty) == true))
                        created.Textures.Remove(data);
            }
        }
    }
}
