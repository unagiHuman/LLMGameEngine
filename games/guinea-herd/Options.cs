namespace GuineaHerd;

sealed class Options
{
    public int Count = Tuning.Count, GiantCount = Tuning.GiantCount;
    public int Threads = Environment.ProcessorCount > 1 ? Environment.ProcessorCount - 1 : 1;
    public bool Demo, Resume, Ground, GiantView, Valley, Wall;
    public string Portrait = "";
    public string? Output;
    public readonly List<string> Host = [];

    public Options(string[] args)
    {
        for (int i = 0; i < args.Length; i++)
        {
            string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException(args[i] + " の値が必要です");
            int Positive() => int.TryParse(Next(), out int n) && n > 0 ? n : throw new ArgumentException("正の整数が必要です");
            switch (args[i])
            {
                case "--scene":
                    string scene = Next();
                    if (scene is not ("valley" or "wall")) throw new ArgumentException("--scene は valley / wall");
                    Wall = scene == "wall";
                    Valley = true;
                    break;
                case "--count": Count = Positive(); break;
                case "--threads": Threads = Positive(); break;
                case "--giant": GiantCount = Positive(); break;
                case "--portrait":
                    Portrait = Next();
                    if (Portrait is not ("side" or "front" or "top" or "quarter" or "walk" or "run" or "legs"))
                        throw new ArgumentException("--portrait は side / front / top / quarter / walk / run / legs");
                    break;
                case "--view":
                    string view = Next();
                    if (view is not ("ground" or "giant")) throw new ArgumentException("--view は ground / giant");
                    Ground = view == "ground";
                    GiantView = view == "giant";
                    break;
                case "--demo": Demo = true; break;
                case "--herd-test": Output = Next(); break;
                case "--resume": Resume = true; break;
                default: Host.Add(args[i]); break;
            }
        }
        if (Threads > 256 || Resume && Output == null)
            throw new ArgumentException("--threads は 1〜256、--resume は --herd-test と併用してください");
    }
}

readonly record struct Controls(float X, float Z, bool Toggle)
{
    public static Controls Script(long tick)
    {
        int t = (int)(tick % (20 * Tuning.Hz));
        // Reverse the next lap so the loop never runs into a corner.
        int sign = tick / (20 * Tuning.Hz) % 2 == 0 ? 1 : -1;
        return new(t >= 7 * Tuning.Hz && t < 11 * Tuning.Hz ? sign : 0, t < 4 * Tuning.Hz ? sign : 0,
            t is 4 * Tuning.Hz or 11 * Tuning.Hz or 14 * Tuning.Hz or 17 * Tuning.Hz);
    }
}
