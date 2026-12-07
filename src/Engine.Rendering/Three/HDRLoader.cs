using Engine.Rendering;
using THREE = Engine.Three.THREE;

namespace Engine.Three.Addons;

/// <summary>Radiance HDR loading through the game's author Cook.</summary>
public class HDRLoader
{
    public THREE.HDRTexture load(string url, Action<THREE.HDRTexture>? onLoad = null)
    {
        string path = ThreeAssetSnapshot.AssetPath(url, nameof(HDRLoader), ".hdr");
        var texture = new THREE.HDRTexture(path, THREE.LoadAddonAsset<EnvironmentLighting>(path));
        onLoad?.Invoke(texture);
        return texture;
    }

    public Task<THREE.HDRTexture> loadAsync(string url)
    {
        try { return Task.FromResult(load(url)); }
        catch (RenderContractException error) { return Task.FromException<THREE.HDRTexture>(error); }
    }
}
