namespace Engine.Three;

public static partial class THREE
{
    public sealed class MeshPhysicalMaterialParameters : MeshStandardMaterialParameters
    {
        public double clearcoat { get; init; }
        public double clearcoatRoughness { get; init; }
        public double sheen { get; init; }
        public Color sheenColor { get; init; } = new(0x000000);
        public double sheenRoughness { get; init; } = 1;
        public double transmission { get; init; }
        public double ior { get; init; } = 1.5;
        public double specularIntensity { get; init; } = 1;
        public Color specularColor { get; init; } = new(0xffffff);
        public double iridescence { get; init; }
        public double iridescenceIOR { get; init; } = 1.3;
        public double[] iridescenceThicknessRange { get; init; } = [100, 400];

        public Texture? clearcoatMap { get; init; }
        public Texture? clearcoatRoughnessMap { get; init; }
        public Texture? clearcoatNormalMap { get; init; }
        public Vector2 clearcoatNormalScale { get; init; } = new(1, 1);
        public Texture? sheenColorMap { get; init; }
        public Texture? sheenRoughnessMap { get; init; }
        public Texture? transmissionMap { get; init; }
        public Texture? specularIntensityMap { get; init; }
        public Texture? specularColorMap { get; init; }
        public Texture? iridescenceMap { get; init; }
        public Texture? iridescenceThicknessMap { get; init; }
        /// <summary>Positive world-space length selects screen-space refraction of opaque color.
        /// Requires positive transmission and single-view HDR Forward without MSAA or temporal guides.</summary>
        public double thickness { get; init; }
        public Texture? thicknessMap { get; init; }
        public double attenuationDistance { get; init; } = double.PositiveInfinity;
        public Color attenuationColor { get; init; } = new(0xffffff);
        public double anisotropy { get; init; }
        public double anisotropyRotation { get; init; }
        public Texture? anisotropyMap { get; init; }
        public double dispersion { get; init; }
    }

    public sealed class MeshPhysicalMaterial : MeshStandardMaterial
    {
        public MeshPhysicalMaterial(MeshPhysicalMaterialParameters? parameters = null) : base(parameters ??= new())
        {
            (clearcoat, clearcoatRoughness, sheen, sheenRoughness, transmission, ior, specularIntensity, iridescence, iridescenceIOR) =
                (parameters.clearcoat, parameters.clearcoatRoughness, parameters.sheen, parameters.sheenRoughness, parameters.transmission,
                parameters.ior, parameters.specularIntensity, parameters.iridescence, parameters.iridescenceIOR);
            sheenColor = parameters.sheenColor.clone();
            specularColor = parameters.specularColor.clone();
            iridescenceThicknessRange = parameters.iridescenceThicknessRange.ToArray();
            (clearcoatMap, clearcoatRoughnessMap, clearcoatNormalMap, sheenColorMap, sheenRoughnessMap, transmissionMap,
                specularIntensityMap, specularColorMap, iridescenceMap, iridescenceThicknessMap, thicknessMap, anisotropyMap) =
                (parameters.clearcoatMap, parameters.clearcoatRoughnessMap, parameters.clearcoatNormalMap, parameters.sheenColorMap,
                parameters.sheenRoughnessMap, parameters.transmissionMap, parameters.specularIntensityMap, parameters.specularColorMap,
                parameters.iridescenceMap, parameters.iridescenceThicknessMap, parameters.thicknessMap, parameters.anisotropyMap);
            clearcoatNormalScale = new(parameters.clearcoatNormalScale.x, parameters.clearcoatNormalScale.y);
            (thickness, attenuationDistance, anisotropy, anisotropyRotation, dispersion) = (parameters.thickness,
                parameters.attenuationDistance, parameters.anisotropy, parameters.anisotropyRotation, parameters.dispersion);
            attenuationColor = parameters.attenuationColor.clone();
        }

        public double clearcoat { get; set; }
        public double clearcoatRoughness { get; set; }
        public double sheen { get; set; }
        public Color sheenColor { get; set; }
        public double sheenRoughness { get; set; }
        public double transmission { get; set; }
        public double ior { get; set; }
        public double specularIntensity { get; set; }
        public Color specularColor { get; set; }
        public double iridescence { get; set; }
        public double iridescenceIOR { get; set; }
        public double[] iridescenceThicknessRange { get; set; }
        public Texture? clearcoatMap { get; set; }
        public Texture? clearcoatRoughnessMap { get; set; }
        public Texture? clearcoatNormalMap { get; set; }
        public Vector2 clearcoatNormalScale { get; set; }
        public Texture? sheenColorMap { get; set; }
        public Texture? sheenRoughnessMap { get; set; }
        public Texture? transmissionMap { get; set; }
        public Texture? specularIntensityMap { get; set; }
        public Texture? specularColorMap { get; set; }
        public Texture? iridescenceMap { get; set; }
        public Texture? iridescenceThicknessMap { get; set; }
        public double thickness { get; set; }
        public Texture? thicknessMap { get; set; }
        public double attenuationDistance { get; set; }
        public Color attenuationColor { get; set; }
        public double anisotropy { get; set; }
        public double anisotropyRotation { get; set; }
        public Texture? anisotropyMap { get; set; }
        public double dispersion { get; set; }
    }
}
