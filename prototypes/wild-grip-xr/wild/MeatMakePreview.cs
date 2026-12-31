#if !IOS
using System.Numerics;

namespace MeatVolumePrototype;

internal static class MeatMakePreview
{
    // Same condensation and crust channels as the GPU, without fibre textures.
    internal static Vector3 Flesh(float packed, Vector2 uv, Vector3 raw)
    {
        bool cut = packed >= .4975f;
        float cooked = (packed - (cut ? .5f : 0)) / .49f;
        if (cooked < .02f) return raw;
        float brown = cut ? uv.Y : uv.X;
        if (!cut && brown >= 7.99f) brown -= 8;
        if (brown is < 0 and > -.04f) return raw;
        var colour = Vector3.Lerp(raw, new(.31f, .16f, .092f), Math.Clamp(cooked, 0, 1));
        colour = Vector3.Lerp(colour, new(.215f, .072f, .026f), Math.Clamp((brown - .04f) / .46f, 0, 1));
        return Vector3.Lerp(colour, new(.062f, .021f, .01f), Math.Clamp((brown - .42f) / 1.08f, 0, 1));
    }

    internal static void Angles(MeatScene scene, string path)
    {
        var old = (scene.Target, scene.Yaw, scene.Pitch, scene.Distance);
        var site = scene.Make!;
        try
        {
            var focus = site.Center + .045f * Vector3.UnitY;
            (scene.Target, scene.Yaw, scene.Pitch, scene.Distance) = (focus, .29f, .61f, .97f);
            MeatEarthPreview.Save(scene, path + "-angle.png");
            (scene.Target, scene.Yaw, scene.Pitch, scene.Distance) =
                (site.Meat?.At ?? focus, -.24f, .90f, .51f);
            MeatEarthPreview.Save(scene, path + "-close.png");
        }
        finally
        {
            (scene.Target, scene.Yaw, scene.Pitch, scene.Distance) = old;
            scene.Camera();
        }
    }
}
#endif
