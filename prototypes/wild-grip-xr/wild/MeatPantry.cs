namespace MeatVolumePrototype;

/// <summary>What is strewn or spread on a dish.</summary>
public enum Season { Salt, Miso, Sansho }
/// <summary>Where something comes from. Nothing asks for it yet; gathering will.</summary>
public enum Origin { Pack, Forest, Stream }

/// <summary>What there is to season with, and where all of it is found.</summary>
public static class MeatPantry
{
    /// <summary>Grams that one drawn dab or fleck stands for, and the share of salt in it. Miso holds about 2.2 g of salt in a spoon of 18 g.</summary>
    public const float Dab = .12f, Fleck = .0025f, MisoSalt = .12f;
    /// <summary>Grams on 100 g: from here miso gives the dish its name, sansho is smelled, sansho numbs the tongue.</summary>
    public const float Named = 1, Scent = .04f, Numb = .50f;
    public static float Grams(Season s) => s switch { Season.Miso => Dab, Season.Sansho => Fleck, _ => MeatDish.Pinch };
    public static string Name(Season s) => s switch { Season.Miso => "味噌", Season.Sansho => "山椒", _ => "塩" };
    public static Origin From(Season s) => s == Season.Sansho ? Origin.Forest : Origin.Pack;
    public static Origin From(MeatLarder.Kind k) => k == MeatLarder.Kind.Cress ? Origin.Stream : Origin.Forest;
}
