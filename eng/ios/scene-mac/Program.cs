Directory.CreateDirectory(args[1]);
IosScene.SceneRun.Facts("/opt/homebrew/lib/libMoltenVK.dylib", Path.Combine(args[1], "vulkan.json"));
Console.WriteLine(IosScene.SceneRun.Offscreen(args[0], args[1]));
foreach (int boxes in new[] { 240, 960 }) Console.WriteLine(IosScene.SceneRun.Many(args[0], args[1], boxes));
