using Engine.Rendering;
using Silk.NET.Vulkan;

namespace Engine.Rendering.Vulkan;

public sealed partial class ColorPipelinePlan
{
    internal void ValidateRasterTarget(string target, RenderMsaaSamples msaa)
    {
        if (target != "windows")
            throw new RenderContractException("MATERIAL_RASTER_MRT_WEBGPU", "Select Windows Vulkan Forward for raster MRT.");
        if (Deferred is not null)
            throw new RenderContractException("MATERIAL_RASTER_MRT_DEFERRED", "Use an opaque Forward composition for RasterOutput.");
        if (msaa != RenderMsaaSamples.Disabled)
            throw new RenderContractException("MATERIAL_RASTER_MRT_MSAA", "Disable MSAA when declaring RasterOutput.");
        if (UsesTransparentTemporalInputs || PremultipliedLayer is not null || SortedAlphaLayer is not null)
            throw new RenderContractException("MATERIAL_RASTER_MRT_TRANSLUCENT", "Use opaque scene passes with RasterOutput.");
    }
}

public sealed unsafe partial class ForwardRenderer
{
    // Slots 0 and 1 are HDR and ObjectId. Slot 2 is reserved for optional Surface data.
    private const uint RasterOutputBase = ShaderRasterOutputs.VulkanLocationBase;
    private readonly RenderImageDefinition[] _rasterOutputs = [];
    private readonly HashSet<string> _reportedUnwrittenRasterOutputs = new(StringComparer.Ordinal);
    private ShaderDiagnostic[] _rasterOutputDiagnostics = [];

    /// <summary>Warnings for raster outputs with no writing material in the most recently validated frame.</summary>
    public ShaderDiagnostic[] InspectRasterOutputDiagnostics() => [.._rasterOutputDiagnostics];

    private void ValidateRasterPrograms()
    {
        if (_rasterOutputs.Length > 0)
        {
            _pipelinePaths!.ColorPipeline!.ValidateRasterTarget(OperatingSystem.IsWindows() ? "windows" : "other", Msaa);
            if (UsesTransparentTemporal)
                throw new RenderContractException("MATERIAL_RASTER_MRT_TRANSLUCENT", "Remove the transparent temporal program or the raster output declarations.");
        }
        if (_defaultMaterialPackage is not null) ValidateRasterProgram(_defaultMaterialPackage.Fragment);
        if (_materialProgramLibrary is not null)
            foreach (var program in _materialProgramLibrary.Programs.Values) ValidateRasterProgram(program.Fragment);
    }

    private void ValidateRasterProgram(ShaderProgram program)
    {
        if (program.SurfaceOutputs?.Raster is not { } raster) return;
        // Three MRT views declare their own attachments at frame preparation.
        if (program.UsesThreeNumericPolicy && _rasterOutputs.Length == 0) return;
        if (IsDeferred)
            throw new RenderContractException("MATERIAL_RASTER_MRT_DEFERRED", "Select opaque Forward for the raster MRT material.");
        uint location = 1;
        foreach (var output in raster.Additional())
        {
            if (location > _rasterOutputs.Length || _rasterOutputs[location - 1].Id != output.Name)
                throw new RenderContractException("MATERIAL_RASTER_MRT_TARGET_REQUIRED",
                    $"Declare RasterOutput(\"{output.Name}\", ...) at location {location} for '{program.EntryPoint}'.");
            location++;
        }
    }

    private void CreateRasterOutputs()
    {
        if (_rasterOutputs.Length == 0) return;
        uint slots = RasterOutputBase + (uint)_rasterOutputs.Length;
        if (!_independentBlendEnabled || _deviceLimits.MaxColorAttachments < slots || _deviceLimits.MaxFragmentOutputAttachments < slots)
            throw new RenderContractException("MATERIAL_RASTER_MRT_DEVICE", $"RasterOutput needs {slots} color slots and Vulkan independentBlend.");
        foreach (var output in _rasterOutputs)
        {
            Format format = output.Format switch
            {
                RenderImageFormat.Rgba8Unorm => Format.R8G8B8A8Unorm,
                RenderImageFormat.Rgba16Float => Format.R16G16B16A16Sfloat,
                _ => Format.R32G32B32A32Sfloat
            };
            _vk.GetPhysicalDeviceFormatProperties(_physical, format, out var properties);
            const FormatFeatureFlags required = FormatFeatureFlags.ColorAttachmentBit | FormatFeatureFlags.SampledImageBit | FormatFeatureFlags.TransferSrcBit;
            if ((properties.OptimalTilingFeatures & required) != required)
                throw new RenderContractException("MATERIAL_RASTER_MRT_DEVICE_FORMAT", $"'{output.Id}' cannot use {output.Format} on this Vulkan device.");
            _authoredImages.Add(output.Resource, Image(_renderWidth, _renderHeight, format,
                ImageUsageFlags.ColorAttachmentBit | ImageUsageFlags.SampledBit | ImageUsageFlags.TransferSrcBit, ImageAspectFlags.ColorBit));
        }
    }

    private void ValidateRasterFrame(ForwardScene scene)
    {
        if (_rasterOutputs.Length == 0) return;
        if (scene.Views?.CubeCapture is not null)
            throw new RenderContractException("MATERIAL_RASTER_MRT_CUBE", "Remove cube capture or RasterOutput from this scene.");
        if (HasAdditionalViews(scene.Views))
            throw new RenderContractException("MATERIAL_RASTER_MRT_VIEWS", "Use only the main view with RasterOutput.");
        var written = new HashSet<string>(StringComparer.Ordinal);
        foreach (int materialIndex in scene.Instances.Select(instance => instance.MaterialIndex).Distinct())
        {
            var material = scene.Materials[materialIndex];
            if (material.Blend != ForwardMaterialBlend.Opaque)
                throw new RenderContractException("MATERIAL_RASTER_MRT_TRANSLUCENT", $"Use opaque material '{material.Id}' or remove RasterOutput.");
            if (material.RasterState.ColorWrite == false) continue;
            var binding = material.ProgramBinding ?? DeclaredMaterialBinding(material);
            var package = binding is null ? _defaultMaterialPackage : _materialProgramLibrary?.FindPackage(binding.ProgramId);
            if (package?.Fragment.SurfaceOutputs?.Raster is { } raster)
                foreach (var output in raster.Additional()) written.Add(output.Name);
        }
        _rasterOutputDiagnostics = _rasterOutputs.Where(output => !written.Contains(output.Id)).Select(output =>
            new ShaderDiagnostic("MATERIAL_RASTER_MRT_UNWRITTEN", "warning", $"No scene material writes raster output '{output.Id}'.",
                Hint: "Write it from an opaque GLSL material at the declared location, or remove the RasterOutput.")).ToArray();
        foreach (var diagnostic in _rasterOutputDiagnostics)
            if (_reportedUnwrittenRasterOutputs.Add(diagnostic.Message))
                System.Diagnostics.Trace.TraceWarning("{0}: {1}", diagnostic.Code, diagnostic.Message);
    }
}
