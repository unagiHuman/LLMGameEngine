using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Gameplay;
using Engine.Gameplay.Development;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Samples.GravityGate;

/// <summary>Explicit immutable presentation recipe. Optics and optional world foam are owned by the DPV.
/// A different FFT recipe requires a new session; complete Reload keeps its topology and seed.</summary>
public sealed record DevelopmentWaterConfiguration(OceanFftSettings Waves, string TimePassId = "fft-spectrum",
    float SecondsPerTick = 1f / 64f, bool MovingCamera = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? FoamTimePassId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool DeformationTemporal = false);

public sealed partial class DevelopmentPresentation
{
    private DevelopmentWaterConfiguration? _waterConfiguration;
    private OceanFftDefinition? _waterRecipe;
    private string? _waterConfigurationSha256;
    private readonly ConditionalWeakTable<ForwardRenderer,WaterTimeReceipt> _waterTimeReceipts = new();
    private readonly ConditionalWeakTable<DevelopmentGpuRenderOwner,WaterTimeReceipt> _gpuWaterTimeReceipts = new();
    private sealed class WaterTimeReceipt
    {
        internal int Tick = int.MinValue;
        internal Dictionary<string, float[]>? FoamUniforms;
    }

    public void EnableWater(string configurationPath)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_waterConfiguration is not null || _giAuthor is not null || _atmosphereController is not null)
            throw new GameException("DEV_WATER_LANE_CONFLICT");
        var info = new FileInfo(Path.GetFullPath(configurationPath));
        if (!info.Exists || info.Length is <= 0 or > 8192) throw new GameException("DEV_WATER_CONFIG_SIZE");
        byte[] bytes = File.ReadAllBytes(info.FullName);
        if (bytes.Length is <= 0 or > 8192) throw new GameException("DEV_WATER_CONFIG_SIZE");
        DevelopmentWaterConfiguration configuration;
        try
        {
            configuration = JsonSerializer.Deserialize(bytes, DevelopmentWaterJson.Default.DevelopmentWaterConfiguration)
                ?? throw new GameException("DEV_WATER_CONFIG");
            static bool ValidPass(string value) => value is { Length: > 0 and <= 48 }
                && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');
            if (configuration.Waves is null || !ValidPass(configuration.TimePassId)
                || configuration.FoamTimePassId is {} foamPass && (!ValidPass(foamPass) || foamPass == configuration.TimePassId)
                || configuration.DeformationTemporal && configuration.FoamTimePassId is null
                || !float.IsFinite(configuration.SecondsPerTick) || configuration.SecondsPerTick is <= 0 or > 1)
                throw new GameException("DEV_WATER_CONFIG");
            _waterRecipe = OceanFftAuthoring.Build(configuration.Waves);
        }
        catch (RenderContractException error) { throw new GameException(error.Code); }
        catch (JsonException) { throw new GameException("DEV_WATER_CONFIG"); }
        _waterConfiguration = configuration;
        _waterConfigurationSha256 = GameFormat.Hash(JsonSerializer.SerializeToUtf8Bytes(configuration,
            DevelopmentWaterJson.Default.DevelopmentWaterConfiguration));
        var mesh = _waterRecipe.CreateGeometry("game-sphere");
        byte[] payload = ForwardReloadPayload.EncodeMesh(mesh);
        var replacement = Visual("mesh", "game-sphere", payload, GameFormat.Hash(payload), "water-recipe:" + _waterConfigurationSha256);
        InitialVisual = DevelopmentFormat.SealVisual(InitialVisual.Assets.Select(a =>
            a.Kind == "mesh" && a.StableId == "game-sphere" ? replacement : a).ToArray());
    }

    private void RequireWaterVisual(DevVisualContract visual, DevelopmentPipelinePackage? package = null)
    {
        if (_waterConfiguration is null) return;
        var mesh = visual.Assets.Single(a => a.Kind == "mesh" && a.StableId == "game-sphere");
        var expected = InitialVisual.Assets.Single(a => a.Kind == "mesh" && a.StableId == "game-sphere");
        if (mesh.SourceDescriptor != "water-recipe:" + _waterConfigurationSha256 || mesh.CookedSha256 != expected.CookedSha256)
            throw new GameException("DEV_WATER_RECIPE_CHANGED");
        if (package is null) return;
        var plan = package.ColorPipeline ?? throw new GameException("DEV_WATER_PIPELINE_REQUIRED");
        string passId = "user-" + _waterConfiguration.TimePassId;
        var pass = plan.Inspect().SingleOrDefault(p => p.Id == passId);
        var geometry = plan.InspectGeometryInputs().SingleOrDefault(g => g.MeshId == "game-sphere");
        if (package.Deferred is null || pass is null || geometry is null || geometry.Bounds != _waterRecipe!.Bounds)
            throw new GameException("DEV_WATER_PIPELINE_RECIPE");
        // The seed texture and all-time bounds are owned by the DPV. Match them to the explicit
        // immutable recipe before a candidate can publish; a newly configured seed cannot relabel it.
        if (plan.ShaderPackage(passId).Program.IrSha256 != _waterRecipe!.Shader.Program.IrSha256
            || !pass.Samples.Any(t => t.Kind == "texture2D" && t.ContentSha256 == _waterRecipe!.InitialSpectrum.ContentSha256)
            || !pass.Uniforms.Keys.Order().SequenceEqual(_waterRecipe!.Shader.Uniforms.Keys.Order())
            || pass.Uniforms.Any(p => p.Key != _waterRecipe.Time.Name && !p.Value.SequenceEqual(_waterRecipe.Shader.Uniforms[p.Key])))
            throw new GameException("DEV_WATER_PIPELINE_SPECTRUM");
        // Old no-foam N8/16 owned plans predate clock declarations and remain readable.
        // A new clock plan must name the evolution clock explicitly so Time cannot reset foam.
        if ((_waterConfiguration.FoamTimePassId is not null || plan.UsesHistoryClocks || _waterConfiguration.Waves.Resolution > 16)
            && !(pass.HistoryClockUniforms ?? []).SequenceEqual([_waterRecipe.Time.Name]))
            throw new GameException("DEV_WATER_PIPELINE_CLOCK");
        if (_waterConfiguration.FoamTimePassId is {} foamId)
        {
            var foam = plan.Inspect().SingleOrDefault(p => p.Id == "user-" + foamId);
            if (foam is null || foam.Kind != "compute"
                || !(foam.HistoryClockUniforms ?? []).SequenceEqual(["waterFoamTime"])
                || !foam.Uniforms.TryGetValue("waterFoamTime", out var time) || time.Length != 1
                || !float.IsFinite(time[0]) || MathF.Abs(time[0]) > OceanWaveAuthoring.MaximumTimeSeconds
                || !plan.ShaderPackage(foam.Id).Program.Parameters.Any(p => p.Kind == "uniform"
                    && p.Name == "waterFoamTime" && p.Type == ShaderValueType.Float))
                throw new GameException("DEV_WATER_FOAM_CLOCK");
            var field = plan.InspectBuffers().SingleOrDefault(b => b.Resource == foam.Output);
            var histories = plan.InspectHistory().Where(h => h.Source == foam.Output).ToArray();
            var history = histories.Length == 1 ? histories[0] : null;
            if (field is null || field.Format != RenderBufferFormat.Rgba32Float || field.Lifetime != RenderResourceLifetime.Retained
                || field.Extent.Width is < 8 or > WaterFoamOptions.MaximumResolution || field.Extent.Height != field.Extent.Width
                || history is null || history.Space != ShaderSemantic.None || history.Extent != field.Extent
                || !foam.Samples.Any(s => s.Kind == "storageBuffer" && s.Resource == history.Resource))
                throw new GameException("DEV_WATER_FOAM_HISTORY");
        }
        else if (plan.Inspect().Any(p => p.HistoryClockUniforms?.Contains("waterFoamTime", StringComparer.Ordinal) == true))
            throw new GameException("DEV_WATER_FOAM_CLOCK_REQUIRED");
        if (_waterConfiguration.DeformationTemporal)
        {
            var recipe = _waterRecipe!;
            // This lane explicitly opts into a fixed identity-World grid. The owned Plan, rather
            // than a convenient flag, must provide the correspondence and all four cache sources.
            if (geometry.WorldGrid != new RenderGeometryWorldGrid(recipe.Grid.Width, recipe.Grid.Height, 1)
                || !package.Deferred.Layout.Attachments.Any(a => a.Id == "surface-uv"
                    && a.StorageFormat == RenderGBufferAttachmentFormat.Rg32Float
                    && a.Channel(0) == RenderGBufferChannel.SurfaceUvX && a.Channel(1) == RenderGBufferChannel.SurfaceUvY))
                throw new GameException("DEV_WATER_DEFORMATION_CORRESPONDENCE");
            var histories = plan.InspectHistory();
            var previousVertices = histories.Where(h => h.Source == geometry.ResourceId).ToArray();
            var hdr = histories.Where(h => h.Space == ShaderSemantic.LinearColor).ToArray();
            var surface = histories.Where(h => h.Space == ShaderSemantic.None && h.Extent == RenderBufferExtent.Render
                && h.Source != geometry.ResourceId).ToArray();
            if (histories.Length != 4 || previousVertices.Length != 1 || hdr.Length != 1
                || surface.Length != 1
                || previousVertices[0].Space != ShaderSemantic.None
                || previousVertices[0].Extent != new RenderBufferExtent(recipe.Grid.Width * 2, recipe.Grid.Height)
                || hdr[0].Extent != RenderBufferExtent.Render
                || !plan.InspectBuffers().Any(b => b.Resource == surface[0].Source
                    && b.Format == RenderBufferFormat.Rgba32Float && b.Lifetime == RenderResourceLifetime.Retained
                    && b.Extent == RenderBufferExtent.Render))
                throw new GameException("DEV_WATER_DEFORMATION_HISTORY");
            var passes = plan.Inspect();
            var deformation = passes.SingleOrDefault(p => p.ReadsMotion && p.Samples.Any(s =>
                s.Kind == "storageBuffer" && s.Resource == previousVertices[0].Resource));
            var resolve = passes.SingleOrDefault(p => p.Output == hdr[0].Source);
            // Target Compile appends Bloom/Tone/FXAA after the authored linear output. History
            // stores the HDR resolve before those effects, never the final sRGB display resource.
            var tone = passes.SingleOrDefault(p => p.Id == "user-target-tone" && p.Kind == "tone");
            var bloom = passes.SingleOrDefault(p => p.Id == "user-target-bloom" && p.Kind == "bloom");
            if (plan.Composition is null || tone is null || hdr[0].Source != (bloom?.Input ?? tone.Input)
                || deformation is null || resolve is null || resolve.Kind != "shader"
                || resolve.OutputSpace != ShaderSemantic.LinearColor || !resolve.ReadsMotion
                || !resolve.Samples.Any(s => s.Kind == "colorBuffer" && s.Resource == hdr[0].Resource)
                || !resolve.Samples.Any(s => s.Kind == "storageBuffer" && s.Resource == surface[0].Resource)
                || !resolve.Samples.Any(s => s.Kind == "storageBuffer" && s.Resource == deformation.Output))
                throw new GameException("DEV_WATER_DEFORMATION_HDR_STORE");
        }
    }

    private ForwardFrameInput WaterInput(GameState state, ForwardBinding binding, ForwardMesh[] meshes, ForwardMaterial[] materials)
    {
        var configuration = _waterConfiguration!;
        float seconds = checked((float)(state.Tick * (double)configuration.SecondsPerTick));
        if (!float.IsFinite(seconds) || MathF.Abs(seconds) > 1e6f) throw new GameException("DEV_WATER_TIME_DOMAIN");
        float motion = configuration.MovingCamera ? .35f * MathF.Sin(seconds * .5f) : 0;
        Vector3 eye = new(1.8f + motion, 4.5f, 6.5f);
        var projection = Matrix4x4.CreatePerspectiveFieldOfView(.9f, _gpuDisplayCamera ? 1920f / 1080f : 1f, .05f, 30f);
        projection.M22 = -projection.M22;
        var camera = ForwardCamera.Game with { Eye = eye, ViewProjection = Matrix4x4.CreateLookAt(eye, new(0, -.2f, 0), Vector3.UnitY) * projection };
        ForwardInstance[] instances =
        [
            new(1, 0, 0, Matrix4x4.Identity, false, GravityGateModule.SphereId) { MotionIdentity = "water/ocean/registration-1" },
            new(2, 2, 1, Matrix4x4.CreateTranslation(0, -.85f, 0), false, "65000000-0000-4000-8000-000000000005") { MotionIdentity = "water/bed/registration-1" },
            new(3, 1, 2, Matrix4x4.CreateScale(.35f, .65f, .35f) * Matrix4x4.CreateTranslation(.65f, -.2f, .2f), false, GravityGateModule.GateId) { MotionIdentity = "water/rock/registration-1" }
        ];
        return new(binding, new(meshes, materials, instances, camera), state.Settings.QualityProfile, false, false, []);
    }

    private void UpdateWaterTime(ForwardRenderer renderer, ForwardFrameInput input)
    {
        if (_waterConfiguration is null || renderer.DeferredFrameSubmissionMode=="forward") return;
        var receipt = _waterTimeReceipts.GetValue(renderer, _ => new());
        if(receipt.Tick==input.Binding.Tick)return;
        float time = checked((float)(input.Binding.Tick * (double)_waterConfiguration.SecondsPerTick));
        var evolution = _waterRecipe!.WithTime(time);
        if (_waterConfiguration.FoamTimePassId is {} foamId)
        {
            // Immutable per-renderer DPV values are copied once; the complete candidate owns
            // domain, flow and source expressions. Both clocks advance before the next Draw.
            receipt.FoamUniforms ??= renderer.InspectColorPipeline().Single(p => p.Id == "user-" + foamId).Uniforms;
            receipt.FoamUniforms["waterFoamTime"][0] = time;
            renderer.SetColorUniforms("user-" + foamId, receipt.FoamUniforms);
        }
        renderer.SetColorUniforms("user-" + _waterConfiguration.TimePassId, evolution.Uniforms);
        receipt.Tick=input.Binding.Tick;
    }

    private void UpdateWaterTime(DevelopmentGpuRenderOwner renderer, ForwardFrameInput input)
    {
        if (_waterConfiguration is null || renderer.DeferredFrameSubmissionMode == "forward") return;
        var receipt = _gpuWaterTimeReceipts.GetValue(renderer, _ => new());
        if (receipt.Tick == input.Binding.Tick) return;
        float time = checked((float)(input.Binding.Tick * (double)_waterConfiguration.SecondsPerTick));
        var evolution = _waterRecipe!.WithTime(time);
        if (_waterConfiguration.FoamTimePassId is {} foamId)
        {
            receipt.FoamUniforms ??= renderer.InspectColorPipeline().Single(p => p.Id == "user-" + foamId).Uniforms;
            receipt.FoamUniforms["waterFoamTime"][0] = time;
            renderer.SetColorUniforms("user-" + foamId, receipt.FoamUniforms);
        }
        renderer.SetColorUniforms("user-" + _waterConfiguration.TimePassId, evolution.Uniforms);
        receipt.Tick = input.Binding.Tick;
    }

    private RenderShaderUniformUpdate[] WaterFrameParameters(DevelopmentGpuRenderOwner renderer,ForwardFrameInput input)
    {
        if(_waterConfiguration is null||renderer.DeferredFrameSubmissionMode=="forward")return [];
        var receipt=_gpuWaterTimeReceipts.GetValue(renderer,_=>new());
        float time=checked((float)(input.Binding.Tick*(double)_waterConfiguration.SecondsPerTick));
        var evolution=_waterRecipe!.WithTime(time);
        var updates=new List<RenderShaderUniformUpdate>(2);
        if(_waterConfiguration.FoamTimePassId is{} foamId)
        {
            // One initial inspection, then packet-owned values. No uniform Control/Fence
            // between consecutive sea frames; the packet freezes both clocks with its Scene.
            receipt.FoamUniforms??=renderer.InspectColorPipeline().Single(p=>p.Id=="user-"+foamId).Uniforms;
            receipt.FoamUniforms["waterFoamTime"][0]=time;
            updates.Add(new("user-"+foamId,receipt.FoamUniforms));
        }
        updates.Add(new("user-"+_waterConfiguration.TimePassId,evolution.Uniforms));
        return updates.ToArray();
    }

    private DevFrameObject WaterObject(DevSnapshot snapshot, ForwardObjectProvenance value)
    {
        string path = Path.Combine(_module.ContentRoot,"DevelopmentWaterAssets.cs");
        byte[] source=File.ReadAllBytes(path);
        if(GameFormat.Hash(source)!=DevelopmentWaterCompiledIdentity.SourceSha256)throw new GameException("DEV_WATER_SOURCE_CHANGED");
        string[] lines=DevelopmentFormat.Utf8.GetString(source).Replace("\r\n","\n",StringComparison.Ordinal).Split('\n');
        int line=Array.FindIndex(lines,l=>l.Contains("private ForwardFrameInput WaterInput(",StringComparison.Ordinal))+1;
        if(line<=0)throw new GameException("DEV_SOURCE_SPAN_MISSING");
        string name=value.ObjectId switch{1=>"FFT Water",2=>"Water Bed",3=>"Water Rock",_=>"Water Scene"};
        string provenance=JsonSerializer.Serialize(new DevelopmentWaterObjectSource(value.SourceEntityId,snapshot.StateSha256,
            _waterConfigurationSha256!,value.MeshAssetSha256,value.MaterialAssetSha256,"readonly presentation; Time=Game.Tick*SecondsPerTick; GPU results never return to simulation"),
            DevelopmentWaterJson.Default.DevelopmentWaterObjectSource);
        return new(value.ObjectId,value.SourceEntityId,name,value.MeshId,value.MaterialId,"DevelopmentPresentation.WaterInput",path,line,
            GameFormat.Hash(source),string.Join("\n",lines.Skip(line-1).Take(5)),provenance);
    }

    private static void WriteWaterObservation(Utf8JsonWriter writer,DevelopmentPipelinePackage pipeline,ForwardRenderer renderer)
    {
        var geometry=pipeline.ColorPipeline?.InspectGeometryInputs();
        if(geometry is not{Length:>0})return;
        // Generic generated geometry and current pass parameters remain inspectable in the Console.
        // No image/tensor readback is performed while writing this metadata.
        writer.WriteStartArray("computeGeometry");foreach(var input in geometry)
        {
            writer.WriteStartObject();writer.WriteString("meshId",input.MeshId);writer.WriteString("resource",input.ResourceId);
            writer.WriteStartArray("minimum");writer.WriteNumberValue(input.Bounds.Minimum.X);writer.WriteNumberValue(input.Bounds.Minimum.Y);writer.WriteNumberValue(input.Bounds.Minimum.Z);writer.WriteEndArray();
            writer.WriteStartArray("maximum");writer.WriteNumberValue(input.Bounds.Maximum.X);writer.WriteNumberValue(input.Bounds.Maximum.Y);writer.WriteNumberValue(input.Bounds.Maximum.Z);writer.WriteEndArray();
            if(input.WorldGrid is {} grid)
            {writer.WriteStartObject("worldGrid");writer.WriteNumber("width",grid.Width);writer.WriteNumber("height",grid.Height);writer.WriteNumber("objectId",grid.ObjectId);writer.WriteEndObject();}
            writer.WriteEndObject();
        }writer.WriteEndArray();
        writer.WriteStartArray("historySources");foreach(var history in pipeline.ColorPipeline!.InspectHistory())
        {
            writer.WriteStartObject();writer.WriteString("id",history.Id);writer.WriteString("source",history.Source);
            writer.WriteString("space",history.Space.ToString());writer.WriteNumber("width",history.Extent.Width);writer.WriteNumber("height",history.Extent.Height);
            writer.WriteEndObject();
        }writer.WriteEndArray();
        writer.WriteStartArray("currentRenderParameters");foreach(var pass in renderer.InspectColorPipeline().Where(p=>p.Uniforms.Count>0))
        {
            writer.WriteStartObject();writer.WriteString("passId",pass.Id);writer.WriteStartObject("uniforms");
            foreach(var uniform in pass.Uniforms.OrderBy(p=>p.Key,StringComparer.Ordinal))
            {writer.WriteStartArray(uniform.Key);foreach(float value in uniform.Value)writer.WriteNumberValue(value);writer.WriteEndArray();}
            writer.WriteEndObject();
            if(pass.HistoryClockUniforms is {Length:>0} clocks)
            {writer.WriteStartArray("historyClockUniforms");foreach(string clock in clocks)writer.WriteStringValue(clock);writer.WriteEndArray();}
            writer.WriteEndObject();
        }writer.WriteEndArray();
        writer.WriteStartArray("computeHistory");foreach(var history in renderer.InspectColorHistory())
        {
            writer.WriteStartObject();writer.WriteString("id",history.Id);writer.WriteBoolean("valid",history.Valid);
            writer.WriteNumber("frames",history.Frames);writer.WriteNumber("generation",history.Generation);
            writer.WriteString("resetReason",history.ResetReason);writer.WriteNumber("width",history.Width);writer.WriteNumber("height",history.Height);
            writer.WriteEndObject();
        }writer.WriteEndArray();
        writer.WriteStartArray("geometryValidation");foreach(var proof in renderer.InspectGeometryValidation())
        {writer.WriteStartObject();writer.WriteNumber("hostMappedBytes",proof.HostMappedBytes);writer.WriteEndObject();}writer.WriteEndArray();
    }
}

internal sealed record DevelopmentWaterObjectSource(string EntityId,string SnapshotSha256,string RecipeSha256,
    string MeshSha256,string MaterialSha256,string Fields);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, IncludeFields = true,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow)]
[JsonSerializable(typeof(DevelopmentWaterConfiguration))]
[JsonSerializable(typeof(DevelopmentWaterObjectSource))]
internal partial class DevelopmentWaterJson : JsonSerializerContext;
