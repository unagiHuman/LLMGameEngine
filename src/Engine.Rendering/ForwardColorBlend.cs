namespace Engine.Rendering;

public enum ForwardBlendFactor
{
    Zero, One, SourceColor, OneMinusSourceColor, SourceAlpha, OneMinusSourceAlpha,
    DestinationAlpha, OneMinusDestinationAlpha, DestinationColor, OneMinusDestinationColor, SourceAlphaSaturate
}

public enum ForwardBlendOperation { Add, Subtract, ReverseSubtract, Min, Max }

/// <summary>Separate color and alpha attachment operations for an explicitly ordered Forward surface.</summary>
public readonly record struct ForwardColorBlend(bool Enabled, ForwardBlendFactor Source, ForwardBlendFactor Destination,
    ForwardBlendOperation Operation, ForwardBlendFactor SourceAlpha, ForwardBlendFactor DestinationAlpha, ForwardBlendOperation AlphaOperation)
{
    internal void Validate(string material)
    {
        if (!Enum.IsDefined(Source) || !Enum.IsDefined(Destination) || !Enum.IsDefined(SourceAlpha) ||
            !Enum.IsDefined(DestinationAlpha) || Destination == ForwardBlendFactor.SourceAlphaSaturate ||
            SourceAlpha == ForwardBlendFactor.SourceAlphaSaturate || DestinationAlpha == ForwardBlendFactor.SourceAlphaSaturate ||
            !Enum.IsDefined(Operation) || !Enum.IsDefined(AlphaOperation))
            throw new RenderContractException("MATERIAL_COLOR_BLEND_STATE", $"Material '{material}' has invalid color attachment blend factors or operations.");
    }
}
