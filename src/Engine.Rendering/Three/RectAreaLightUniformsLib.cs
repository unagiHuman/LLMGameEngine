using Engine.Rendering;

namespace Engine.Three.Addons;

/// <summary>Preload the same LTC tables that Forward loads on first use.</summary>
public static class RectAreaLightUniformsLib
{
    public static void init() => ForwardSceneLighting.PrepareRectLookup();
}
