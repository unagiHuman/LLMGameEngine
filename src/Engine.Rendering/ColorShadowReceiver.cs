namespace Engine.Rendering;

/// <summary>Windows Forward material Cook policy for receiving directional cascades.</summary>
public enum ColorShadowReceiver
{
    /// <summary>Use the original material wrapper and its package format.</summary>
    Legacy,
    /// <summary>Select a cascade before sampling, with a second read only in the blend band.</summary>
    SelectedCascade
}
