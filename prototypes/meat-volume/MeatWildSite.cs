namespace MeatVolumePrototype;

/// <summary>Only the forest number survives a new deer. No oven or rendering resources live here.</summary>
internal readonly record struct MeatWildSite(int Number)
{
    internal bool LongLeaf => Number is 2 or 4;
    internal bool SmallStones => Number is 3 or 4;

    internal static MeatWildSite Start(string[] args, bool checking = false)
    {
        int i = Array.IndexOf(args, "--woods");
        if (i < 0) return new(checking ? 1 : Random.Shared.Next(1, 5));
        return new(i + 1 < args.Length && int.TryParse(args[i + 1], out int n) && n is >= 1 and <= 4 ? n : 1);
    }

    // Change just one material at a time. The preview and the next game always agree.
#if WEB
    internal MeatWildSite Other() => new(MeatGameProgress.Forest(Number, 0));
#else
    internal MeatWildSite Other() => new(Number switch { 1 => 2, 2 => 4, 4 => 3, _ => 1 });
#endif

    internal string Replay(string[] args)
    {
        // The host carries its own window and audio settings. Leave inspection flags behind.
        string next = $"{(args.Contains("--wild") ? MeatStage.Home : MeatStage.Hunt)} --woods {Number}";
        if (args.Contains("--make")) next += " --make";
#if !IOS
        // The iOS and web hosts supply the current input options on every launch.
        foreach (string flag in new[] { "--thumb", "--finger", "--trunk", "--half" })
            if (args.Contains(flag)) next += " " + flag;
        foreach (string flag in new[] { "--grain", "--speed" })
        {
            int i = Array.LastIndexOf(args, flag);
            if (i >= 0 && i + 1 < args.Length) next += " " + flag + " " + args[i + 1];
        }
#endif
        return next;
    }
}
