using System.Numerics;
using Engine.Rendering;
using Engine.Rendering.Vulkan;
using Samples.VfxExplosion;

internal static partial class Program
{
    private static void RunExplosion(string root, string output)
    {
        Directory.CreateDirectory(output);
        var lab = new ExplosionLabScene(new string('a', 64));
        var mesh = GpuParticleEffectAuthoring.CreateMesh("explosion-particles", lab.Options); mesh.Validate();
        Check("explosion-public-clock-contract", new[] { float.NaN, float.PositiveInfinity, -.001f, 86401f }.All(time =>
            Refuses(() => lab.Input(time)) && Refuses(() => lab.VolumeAmount(time)) && Refuses(() => lab.FrameAt(time, 0, 192, 128))
            && Refuses(() => lab.FrameAt(0, time, 192, 128)) && Refuses(() => ExplosionAppearance.LightAmount(time))
            && Refuses(() => ExplosionLabScene.ShockwaveGain(time))), "Invalid effect, Camera, volume and light clocks are refused before authoring mutation.");
        var timeline = new[] { 0f, .64f, .65f, .70f, .84f, 1.08f, 1.7f, 2.31f, 3.6f, 4.2f, 6f };
        bool declarations = lab.Options.TotalCapacity == 128 && lab.Options.Emitters.Count == 2
            && lab.Options.Emitters.Sum(e => e.Geometry.Emitter.Capacity) == 96;
        foreach (float time in timeline) {
            var frame = lab.Input(time); frame.Validate(lab.Options);
            declarations &= frame.Time == time && frame.Emitters.All(e => e.Frame.Time == time && e.Frame.Sections.Length <= 8
                && e.Frame.Sections.All(s => !s.Open && float.IsFinite(s.StartTime) && float.IsFinite(s.EndTime)
                    && s.StartTime >= .65f && s.EndTime <= 1.10f));
        }
        var before = lab.Input(.64f); var begun = lab.Input(.70f); var smoke = lab.Input(.84f); var finished = lab.Input(6);
        Check("explosion-finite-public-emitter-timeline", declarations
            && before.Emitters.All(e => e.Frame.Sections.Sum(s => s.CountAt(.64f, lab.Options.Emitters.Single(r => r.Id == e.Id).Geometry.Emitter.Rate)) == 0)
            && ExplosionAlive(lab.Options, begun, 0) == 0 && ExplosionAlive(lab.Options, begun, 1) == 24
            && ExplosionAlive(lab.Options, smoke, 0) >= 14 && ExplosionAlive(lab.Options, smoke, 1) == 24
            && Enumerable.Range(0, 2).All(e => ExplosionAlive(lab.Options, finished, e) == 0)
            && lab.VolumeAmount(.64f) == 0 && lab.VolumeAmount(.84f) == 1 && lab.VolumeAmount(1.86f) == 0
            && ExplosionLabScene.ShockwaveGain(1.30f) == 0 && ExplosionAppearance.LightAmount(1.86f) == 0,
            "Finite closed births: warm embers begin first, smoke follows; both partitions and volume/light/ring finish without repetition. Three schedules fit eight rows.");
        lab.Input(0);
        string[] features = ["forward-premultiplied-hdr-v1", "forward-additive-hdr-v1", ColorPipelinePlan.ForwardMaterialFieldCapability,
            ColorPipelinePlan.ScopedHistoryCapability, MaterialShaderAuthoring.TransparentTemporalCapability,
            ColorPipelinePlan.TransparentLayerHistoryAppearanceCapability];
        var profile = new RenderTargetProfile("windows-vfx-explosion", 1, "windows", ["forward-v1"], requiredFeatures: features);
        var facts = new RenderDeviceCapabilities("declared explosion fixture", "1.3", true, true, true, true, true,
            8, 128u * 1024 * 1024, 1024, 256, "D32_SFLOAT", false, features: features);
        using var cooker = new ShaderDevelopmentCooker(root, Path.Combine(output, "cook"), null, ShaderCookReflectionEncoding.CompactJson);
        var job = new RenderAuthoringJob(cooker); var built = job.Build(lab.Compose, profile, facts);
        Check("explosion-public-sample-cook", built.Succeeded, string.Join(';', built.Diagnostics.Select(d => d.Code + ":" + d.Message)));
        var plan = built.RequirePlan(); string json = ColorPipelineJson.Write(plan), path = Path.Combine(output, "plan.json"); File.WriteAllText(path, json);
        Check("explosion-owned-plan-and-budgets", ColorPipelineJson.Write(ColorPipelineJson.Load(path)) == json
            && plan.Inspect().Length <= 24 && plan.InspectHistory().Length == 4 && plan.InspectBuffers().Length <= 24
            && plan.UsesComputeGeometry && plan.ShaderPackage(lab.Particles!.PassId).Program.NativeFunctions.Length <= 32
            && plan.ShaderPackage(lab.Volume!.IntegratePass.Id).Program.NativeFunctions.Length <= 32
            && lab.Volume.Options.Steps == 16 && lab.Options.Emitters.Sum(e => e.Atlas.LogicalBytes) == 67840,
            "Owned plan roundtrips; 128 sorted slots, two emitters, four Histories, sixteen volume steps and existing Pass/Buffer/Native limits retained.");
        cooker.BeginJob(); var shaders = Path.Combine(root, "artifacts/ocean-quality-q1/fixed-shaders/a");
        var paths = new ForwardShaderPaths(Path.Combine(shaders, "forward.vert.spv"), Path.Combine(shaders, "hdr.frag.spv"),
            Path.Combine(shaders, "shadow.vert.spv"), Path.Combine(shaders, "ui.vert.spv"), Path.Combine(shaders, "ui.frag.spv"),
            Path.Combine(shaders, "forward.frag.spv.reflection.json"));
        var settings = new RenderPipelineSettings(192, 128, 192, 128); var effects = new RenderPipelineShaderPaths(Path.Combine(shaders, "effects.comp.spv"));
        using var session = job.CreateSession(paths, settings, effects);
        try {
            var applied = job.TryApply(session, session.Revision, lab.FrameAt(0, 1.2f, 192, 128), "world", settings, effects, lab.Compose, profile); Collect(applied);
            Check("explosion-gpu-candidate-applied", applied.Applied, string.Join(';', applied.Diagnostics.Select(d => d.Code + ":" + d.Message)));
            var particles = lab.Particles!; var volume = lab.Volume!; int cooks = cooker.CookCount;
            bool finite = true, bounds = true, ranges = true, alive = true, ordinary = true, zeroVolume = true, activeVolume = false;
            foreach (float time in timeline) {
                var input = lab.FrameAt(time, 1.2f, 192, 128).ToForwardFrameInput(); var frame = lab.Input(time);
                job.SetParameters(session, session.Revision, particles.PassId, particles.WithFrame(frame));
                job.SetParameters(session, session.Revision, volume.IntegratePass.Id, volume.WithValues(time, lab.VolumeAmount(time)));
                var draw = session.Draw(input);
                ordinary &= draw.ColorRgba.Length == 0 && session.LastReadbackObservation() is { HostMappedBytes: 0, Copies.Length: 0 } && cooker.CookCount == cooks;
                var centers = session.ReadPipelineTensor(particles.Centers.ResourceId); var keys = session.ReadPipelineTensor(particles.Keys.ResourceId);
                var vertices = session.ReadPipelineTensor(particles.Vertices.ResourceId); var state = session.ReadPipelineTensor(particles.PackedState.ResourceId);
                var record = session.ReadPipelineTensor(volume.Record.ResourceId); var incoming = session.ReadPipelineTensor(volume.Input.ResourceId);
                var color = session.ReadPipelineTensor(volume.Color.ResourceId);
                finite &= centers.All(float.IsFinite) && keys.All(float.IsFinite) && vertices.All(float.IsFinite) && state.All(float.IsFinite)
                    && record.All(float.IsFinite) && incoming.All(float.IsFinite) && color.All(float.IsFinite);
                ranges &= centers.Where((_, i) => i % 4 == 3).All(v => v >= 0 && v <= 1)
                    && record.Where((_, i) => i % 4 == 3).All(v => v >= 0 && v <= 1)
                    && record.Where((_, i) => i % 4 != 3).All(v => v >= 0);
                for (int e = 0; e < lab.Options.Emitters.Count; e++) {
                    int offset = lab.Options.SlotOffset(e), capacity = lab.Options.Emitters[e].Geometry.Emitter.Capacity;
                    int count = Enumerable.Range(offset, capacity).Count(slot => keys[slot * 4 + 3] == 1);
                    alive &= count == ExplosionAlive(lab.Options, frame, e);
                }
                for (int vertex = 0; vertex < mesh.Vertices.Length; vertex++) {
                    int i = vertex * 8; var p = new Vector3(vertices[i], vertices[i + 1], vertices[i + 2]);
                    var n = new Vector3(vertices[i + 3], vertices[i + 4], vertices[i + 5]); var b = lab.Options.GeometryBounds;
                    bounds &= p.X >= b.Minimum.X && p.X <= b.Maximum.X && p.Y >= b.Minimum.Y && p.Y <= b.Maximum.Y
                        && p.Z >= b.Minimum.Z && p.Z <= b.Maximum.Z && Math.Abs(n.LengthSquared() - 1) < .001;
                }
                if (lab.VolumeAmount(time) == 0) zeroVolume &= Same(incoming, color)
                    && record.Where((_, i) => i % 4 == 3).All(v => v == 1) && record.Where((_, i) => i % 4 != 3).All(v => v == 0);
                if (time == .84f) activeVolume = record.Where((_, i) => i % 4 != 3).Any(v => v > .05f)
                    && record.Where((_, i) => i % 4 == 3).Any(v => v < .999f);
            }
            Check("explosion-finite-gpu-fields-and-bounds", finite && bounds && ranges,
                "Initial/active/cooling/expired GPU particle vertices, state, centers and volume stay finite, bounded, unit-normal and nonnegative with age/transmission in [0,1].");
            Check("explosion-gpu-emitter-life-matches-timeline", alive,
                "Each original-slot GPU alive count agrees with its independent finite public schedule minus expired births, including all-dead before and after the event.");
            Check("explosion-finite-volume-contribution", zeroVolume && activeVolume,
                "The actual active fireball contributes emission and absorption; zero Amount before/after leaves incoming RGBA bit exact with identity integration records.");
            Check("explosion-normal-draw-no-readback-or-recook", ordinary,
                "Normal Draw transfers no images or GPU particle fields and does not recook. Explicit inspection is separate; CPU shockwave uploads remain part of the sample.");

            const float held = .92f; var heldInput = lab.FrameAt(held, 1.2f, 192, 128).ToForwardFrameInput();
            job.SetParameters(session, session.Revision, particles.PassId, particles.WithFrame(lab.Input(held)));
            job.SetParameters(session, session.Revision, volume.IntegratePass.Id, volume.WithValues(held, lab.VolumeAmount(held)));
            // Rewind invalidates prior correspondence; settle the fixed Camera and transparent History explicitly.
            for (int i = 0; i < 16; i++) session.Draw(heldInput);
            var packedHeld = session.ReadPipelineTensor(particles.PackedState.ResourceId); var centersHeld = session.ReadPipelineTensor(particles.Centers.ResourceId);
            var volumeHeld = session.ReadPipelineTensor(volume.Record.ResourceId); var image = session.Capture(heldInput);
            session.Draw(heldInput);
            Check("explosion-same-clock-exact-numerics", Same(packedHeld, session.ReadPipelineTensor(particles.PackedState.ResourceId))
                && Same(centersHeld, session.ReadPipelineTensor(particles.Centers.ResourceId)) && Same(volumeHeld, session.ReadPipelineTensor(volume.Record.ResourceId)),
                "Repeated clock holds exact birth/velocity state, analytic centers and current fireball integration after fixed-Camera History warmup.");
            byte[] saved = job.SaveCurrent(session); File.WriteAllBytes(Path.Combine(output, "explosion.dpv"), saved);
            File.WriteAllText(Path.Combine(output, "explosion-input.json"), lab.Controller.Save());
            var package = DevelopmentPipelinePackage.Load(saved); var defaults = package.MaterialPrograms!.Defaults;
            Check("explosion-owned-atlases-and-material-defaults", saved.Length <= DevelopmentPipelinePackage.MaximumBytes
                && defaults.TryGetValue("explosion-effect", out var effectBinding) && effectBinding.Textures.Count == 2 && effectBinding.Fields.Count == 4
                && lab.Options.Emitters.All(e => effectBinding.Textures.Values.Any(t => t.ContentSha256 == e.Atlas.ContentSha256))
                && heldInput.Scene.Materials.Where(m => m.ProgramBinding is not null).All(m => defaults.ContainsKey(m.Id)),
                "Draw-time owned package saves both actual procedural atlases, four particle fields and current opaque/ring defaults within 512KiB; bytes=" + saved.Length);
            using var cold = package.CreateRenderer();
            try {
                var noBindings = heldInput with { Scene = heldInput.Scene with {
                    Materials = heldInput.Scene.Materials.Select(m => m with { ProgramBinding = null }).ToArray() } };
                // Cold owns no previous GPU checkpoint. Both displays converge at the same held clock independently.
                for (int i = 0; i < 16; i++) cold.DrawPipeline(noBindings);
                var restored = cold.CapturePipeline(noBindings);
                Check("explosion-bindingless-cold-exact", Same(packedHeld, cold.ReadPipelineTensor(particles.PackedState.ResourceId))
                    && Same(centersHeld, cold.ReadPipelineTensor(particles.Centers.ResourceId)) && Same(volumeHeld, cold.ReadPipelineTensor(volume.Record.ResourceId))
                    && image.ColorRgba.SequenceEqual(restored.ColorRgba),
                    "Saved clocks/atlases/defaults reconstruct exact state, centers, fireball integration and fixed-Camera display after independent transparent History warmup; same caller Scene, all bindings removed.");
                var draw = cold.DrawPipeline(noBindings);
                Check("explosion-cold-normal-draw-no-readback", draw.ColorRgba.Length == 0 && cold.LastReadbackObservation() is { HostMappedBytes: 0, Copies.Length: 0 },
                    "Restored owner remains GPU-only during ordinary drawing.");
            } finally { cold.Dispose(); teardowns.Add(cold.Resources()); }
            long revision = session.Revision;
            var rejected = job.TryApply(session, revision, lab.FrameAt(held, 1.2f, 192, 128), "world", settings, effects, c => {
                var view = c.Forward("scene", "world", "view");
                return BoundedVolumeAuthoring.Build(c, "explosion-invalid", view.Color, view.Depth,
                    ExplosionVolume.Options(held) with { Steps = 9 }, ExplosionVolume.Medium).Color;
            }, profile); Collect(rejected); session.Draw(heldInput);
            Check("explosion-invalid-candidate-retains-owner", !rejected.Applied && session.Revision == revision
                && job.SaveCurrent(session).SequenceEqual(saved) && Same(packedHeld, session.ReadPipelineTensor(particles.PackedState.ResourceId))
                && Same(volumeHeld, session.ReadPipelineTensor(volume.Record.ResourceId)),
                "Unsupported volume step candidate is rejected before publication; accepted revision, owned save and current particle/volume numerics survive.");
        } finally { session.Dispose(); teardowns.Add(session.Resources()); }
    }

    private static int ExplosionAlive(GpuParticleEffectOptions options, GpuParticleEffectFrame frame, int emitterIndex)
    {
        var emitter = options.Emitters[emitterIndex].Geometry.Emitter; var rows = frame.Emitters[emitterIndex].Frame.Sections;
        int born = rows.Sum(s => s.CountAt(frame.Time, emitter.Rate));
        int expired = rows.Sum(s => s.CountAt(Math.Max(0, frame.Time - emitter.LifetimeSeconds), emitter.Rate));
        return Math.Max(0, born - Math.Max(expired, frame.Emitters[emitterIndex].Frame.KilledBirthCount));
    }
}
