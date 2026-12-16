using Engine.Rendering;

namespace Engine.Three;

public static partial class THREE
{
    public enum Blending { NoBlending = 0, NormalBlending = 1, AdditiveBlending = 2, MultiplyBlending = 4, CustomBlending = 5 }
    public const Blending NoBlending = Blending.NoBlending, NormalBlending = Blending.NormalBlending,
        AdditiveBlending = Blending.AdditiveBlending, MultiplyBlending = Blending.MultiplyBlending, CustomBlending = Blending.CustomBlending;

    public enum BlendingFactor
    {
        Zero = 200, One, SrcColor, OneMinusSrcColor, SrcAlpha, OneMinusSrcAlpha,
        DstAlpha, OneMinusDstAlpha, DstColor, OneMinusDstColor, SrcAlphaSaturate
    }
    public const BlendingFactor ZeroFactor = BlendingFactor.Zero, OneFactor = BlendingFactor.One,
        SrcColorFactor = BlendingFactor.SrcColor, OneMinusSrcColorFactor = BlendingFactor.OneMinusSrcColor,
        SrcAlphaFactor = BlendingFactor.SrcAlpha, OneMinusSrcAlphaFactor = BlendingFactor.OneMinusSrcAlpha,
        DstAlphaFactor = BlendingFactor.DstAlpha, OneMinusDstAlphaFactor = BlendingFactor.OneMinusDstAlpha,
        DstColorFactor = BlendingFactor.DstColor, OneMinusDstColorFactor = BlendingFactor.OneMinusDstColor,
        SrcAlphaSaturateFactor = BlendingFactor.SrcAlphaSaturate;

    public enum BlendingEquation { Add = 100, Subtract, ReverseSubtract, Min, Max }
    public const BlendingEquation AddEquation = BlendingEquation.Add, SubtractEquation = BlendingEquation.Subtract,
        ReverseSubtractEquation = BlendingEquation.ReverseSubtract, MinEquation = BlendingEquation.Min, MaxEquation = BlendingEquation.Max;

    public abstract class MaterialBlendingParameters
    {
        public bool alphaToCoverage { get; init; }
        public Blending blending { get; init; } = NormalBlending;
        public BlendingFactor blendSrc { get; init; } = SrcAlphaFactor;
        public BlendingFactor blendDst { get; init; } = OneMinusSrcAlphaFactor;
        public BlendingEquation blendEquation { get; init; } = AddEquation;
        public BlendingFactor? blendSrcAlpha { get; init; }
        public BlendingFactor? blendDstAlpha { get; init; }
        public BlendingEquation? blendEquationAlpha { get; init; }
        public bool premultipliedAlpha { get; init; }
    }

    public abstract partial class Material
    {
        /// <summary>Use fragment alpha for sample coverage on multisampled color targets. Set before Cook.</summary>
        public bool alphaToCoverage { get; set; }
        public Blending blending { get; set; } = NormalBlending;
        public BlendingFactor blendSrc { get; set; } = SrcAlphaFactor;
        public BlendingFactor blendDst { get; set; } = OneMinusSrcAlphaFactor;
        public BlendingEquation blendEquation { get; set; } = AddEquation;
        public BlendingFactor? blendSrcAlpha { get; set; }
        public BlendingFactor? blendDstAlpha { get; set; }
        public BlendingEquation? blendEquationAlpha { get; set; }
        public bool premultipliedAlpha { get; set; }

        private ForwardColorBlend? cookedColorBlend;
        private bool blendCooked;
        private bool cookedPremultipliedAlpha;
        private bool cookedAlphaToCoverage;

        internal void InitializeBlend(MaterialBlendingParameters p)
        {
            alphaToCoverage = p.alphaToCoverage;
            (blending, blendSrc, blendDst, blendEquation) = (p.blending, p.blendSrc, p.blendDst, p.blendEquation);
            (blendSrcAlpha, blendDstAlpha, blendEquationAlpha, premultipliedAlpha) =
                (p.blendSrcAlpha, p.blendDstAlpha, p.blendEquationAlpha, p.premultipliedAlpha);
            _ = ReadBlend();
        }

        internal bool UsesTranslucentProgram => transparent || blending is AdditiveBlending or MultiplyBlending or CustomBlending ||
            this is MeshPhysicalMaterial { transmission: > 0 };

        internal ForwardColorBlend? CaptureBlend()
        {
            var state = ReadBlend();
            if (blendCooked && (state != cookedColorBlend || premultipliedAlpha != cookedPremultipliedAlpha))
                throw new RenderContractException("THREE_BLEND_CHANGED", "Create a material with the desired blending state and assign it to mesh.material.");
            if (blendCooked && alphaToCoverage != cookedAlphaToCoverage)
                throw new RenderContractException("THREE_MATERIAL_VARIANT", "Set alphaToCoverage before Cook or assign another cooked material.");
            cookedAlphaToCoverage = alphaToCoverage;
            blendCooked = true;
            cookedPremultipliedAlpha = premultipliedAlpha;
            return cookedColorBlend = state;
        }

        private ForwardColorBlend? ReadBlend()
        {
            // Checked for every material every frame. NativeAOT can rebuild
            // Enum.IsDefined metadata after a collection. Mode 3 is not supported.
            if (blending is not (NoBlending or NormalBlending or AdditiveBlending or MultiplyBlending or CustomBlending))
                throw new RenderContractException("THREE_BLEND_MODE", "Material.blending requires NoBlending, NormalBlending, AdditiveBlending, MultiplyBlending or CustomBlending.");
            if (!transparent && blending is AdditiveBlending or MultiplyBlending or CustomBlending)
                throw new RenderContractException("THREE_BLEND_TRANSPARENCY", "Set transparent = true when using additive, multiply or custom blending.");
            if (blending == CustomBlending)
            {
                var sourceAlpha = blendSrcAlpha ?? blendSrc;
                var destAlpha = blendDstAlpha ?? blendDst;
                var alphaEquation = blendEquationAlpha ?? blendEquation;
                static bool ValidFactor(BlendingFactor factor) => factor is >= ZeroFactor and <= SrcAlphaSaturateFactor;
                if (!ValidFactor(blendSrc) || !ValidFactor(blendDst) || !ValidFactor(sourceAlpha) || !ValidFactor(destAlpha) ||
                    blendDst == SrcAlphaSaturateFactor || destAlpha == SrcAlphaSaturateFactor)
                    throw new RenderContractException("THREE_BLEND_FACTOR", "CustomBlending requires supported factors. SrcAlphaSaturateFactor is source-only.");
                if (blendEquation is < AddEquation or > MaxEquation || alphaEquation is < AddEquation or > MaxEquation)
                    throw new RenderContractException("THREE_BLEND_EQUATION", "CustomBlending requires AddEquation, SubtractEquation, ReverseSubtractEquation, MinEquation or MaxEquation.");
                return new(true, Factor(blendSrc), Factor(blendDst), (ForwardBlendOperation)((int)blendEquation - 100),
                    Factor(sourceAlpha, alpha: true), Factor(destAlpha, alpha: true), (ForwardBlendOperation)((int)alphaEquation - 100));
            }
            var one = ForwardBlendFactor.One;
            var zero = ForwardBlendFactor.Zero;
            var source = premultipliedAlpha ? one : ForwardBlendFactor.SourceAlpha;
            return blending switch
            {
                NoBlending when transparent => new(false, one, zero, default, one, zero, default),
                AdditiveBlending => new(true, source, one, default, source, one, default),
                MultiplyBlending => new(true, zero, ForwardBlendFactor.SourceColor, default, zero, ForwardBlendFactor.SourceAlpha, default),
                NormalBlending when transparent && premultipliedAlpha => new(true, one, ForwardBlendFactor.OneMinusSourceAlpha,
                    default, one, ForwardBlendFactor.OneMinusSourceAlpha, default),
                _ => null
            };
        }

        private static ForwardBlendFactor Factor(BlendingFactor value, bool alpha = false) => alpha ? value switch
        {
            SrcColorFactor => ForwardBlendFactor.SourceAlpha,
            OneMinusSrcColorFactor => ForwardBlendFactor.OneMinusSourceAlpha,
            DstColorFactor => ForwardBlendFactor.DestinationAlpha,
            OneMinusDstColorFactor => ForwardBlendFactor.OneMinusDestinationAlpha,
            SrcAlphaSaturateFactor => ForwardBlendFactor.One,
            _ => (ForwardBlendFactor)((int)value - 200)
        } : (ForwardBlendFactor)((int)value - 200);
    }
}
