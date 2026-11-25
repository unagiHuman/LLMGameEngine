namespace Engine.Rendering;

/// <summary>Optional multisampling for Windows Vulkan Forward. Disabled preserves the current 1-sample render attachments.</summary>
public enum RenderMsaaSamples
{
    Disabled = 0,
    Two = 2,
    Four = 4,
    Eight = 8
}
