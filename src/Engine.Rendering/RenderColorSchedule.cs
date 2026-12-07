namespace Engine.Rendering;

// A frame can select among already cooked color passes and their existing buffers.
// The backend verifies this selection against the installed plan before changing descriptors.
internal sealed record RenderColorSchedule(string[] BypassedPasses, RenderColorSampleRoute[] Samples);

internal readonly record struct RenderColorSampleRoute(string Pass, string Sampler, string? ProducerPass);
