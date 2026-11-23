using Engine.Gameplay;

if (args.Length != 3)
    throw new ArgumentException("Usage: ThreeJsExamples <SDK root> <new output folder> <case>");
string sdk = Path.GetFullPath(args[0]);
string output = Path.GetFullPath(args[1]);
GameFormat.NewDirectory(output);
using var examples = new ThreeJsExamples(sdk, output);
switch (args[2])
{
    case "gltf": examples.Gltf(); break;
    case "animation": examples.Animation(); break;
    case "texture": examples.Texture(); break;
    case "lod": examples.Lod(); break;
    case "normals": examples.Normals(); break;
    case "line": examples.Line(); break;
    case "cutout": examples.Cutout(); break;
    case "text": examples.Text(); break;
    case "environment": examples.EnvironmentLight(); break;
    case "probe": examples.Probe(); break;
    case "particles": examples.Particles(); break;
    case "ao": examples.AmbientOcclusion(); break;
    case "bloom": examples.Bloom(); break;
    case "resolution": examples.Resolution(); break;
    default: throw new ArgumentException($"Unknown example: {args[2]}");
}
