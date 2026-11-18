if (args.Length != 4) throw new ArgumentException("Pass capture, compare, verify or stats, the source root, the cooked shader directory and a new output directory.");
string root = Path.GetFullPath(args[1]), shaders = Path.GetFullPath(args[2]), output = Path.GetFullPath(args[3]);
switch (args[0])
{
    case "capture": WaterScene.Capture(root, shaders, output); break;
    case "compare": WaterProof.Compare(root, shaders, output); break;
    case "verify": WaterProof.Verify(root, shaders, output); break;
    case "stats": WaterProof.Stats(root, shaders, output); break;
    default: throw new ArgumentException("Expected capture, compare, verify or stats.");
}
