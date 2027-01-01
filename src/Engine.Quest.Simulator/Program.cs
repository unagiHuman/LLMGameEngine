using Engine.XR.OpenXR;
if (args.Length != 4) throw new ArgumentException("shaders html frames mode");
try
{
    if (args[1] == "--native")
    {
        OpenXRHost.Run(new NativeCheck(), args[0], int.Parse(args[2]), args[3]);
        return 0;
    }
    using var game = new Page(args[1]);
    OpenXRHost.Run(game, args[0], int.Parse(args[2]), args[3]);
    return 0;
}
catch (Exception error) { Console.Error.WriteLine(error); return 1; }
