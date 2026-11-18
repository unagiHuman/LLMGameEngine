// Copy Program.cs, WaterScene.cs and ../coastal-water/Png.cs into a scene-window project.
if (args.Length != 2) throw new ArgumentException("Pass the SDK root and a new output directory.");
string sdk = Path.GetFullPath(args[0]);
WaterScene.Capture(Path.Combine(sdk, "tools", "surface-cook", "root"), Path.Combine(sdk, "shaders"), Path.GetFullPath(args[1]));
