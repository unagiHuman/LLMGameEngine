using System.Numerics;
using System.Security.Cryptography;
using System.Text;
using Engine.Assets;
using Engine.Core.Numerics.Prototypes;
using Engine.Gameplay;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

if (args.Length != 2) throw new ArgumentException("Pass the SDK root and a new output directory.");
string sdk = Path.GetFullPath(args[0]), output = Path.GetFullPath(args[1]);
GameFormat.NewDirectory(output);
string Shader(string name) => Path.Combine(sdk, "shaders", name);
string hdrPath = Path.Combine(output, "studio.hdr");
StudioHdr.Write(hdrPath);
var image = EnvironmentImageCooker.Load(hdrPath);
var lighting = EnvironmentLighting.Cook(image, cacheDirectory: Path.Combine(output, "environment-cache")).Lighting;
var environment = new ForwardEnvironment(lighting, Intensity: .95f, WorldToEnvironmentYaw: .2f);
var background = new ForwardEnvironmentBackground(lighting.SpecularCube, Blurriness: .3f);

var material = new RenderShaderBuilder(RenderShaderKind.Material);
var graph = material.Graph;
var compiler = material.GlslMaterial(graph.Constant(0f), environment);
const string fragment = """
    uniform samplerCube sceneEnvironmentDiffuse;
    uniform samplerCube sceneEnvironmentSpecular;
    uniform float sceneEnvironmentSpecularMipCount;
    uniform float sceneEnvironmentIntensity;
    uniform float sceneEnvironmentYaw;
    varying vec3 vNormal;
    varying vec3 vViewDirection;

    vec3 environmentDirection(vec3 direction) {
        float s = sin(sceneEnvironmentYaw);
        float c = cos(sceneEnvironmentYaw);
        return vec3(c * direction.x - s * direction.z, direction.y, s * direction.x + c * direction.z);
    }

    void main() {
        vec3 normal = normalize(vNormal);
        vec3 toEye = normalize(vViewDirection);
        vec3 reflected = reflect(-toEye, normal);
        float roughness = .22;
        vec3 diffuse = texture(sceneEnvironmentDiffuse, environmentDirection(normal)).rgb;
        float lod = roughness * (2.0 - roughness) * (sceneEnvironmentSpecularMipCount - 1.0);
        vec3 reflection = textureLod(sceneEnvironmentSpecular, environmentDirection(reflected), lod).rgb;
        float edge = 1.0 - clamp(dot(normal, toEye), 0.0, 1.0);
        float fresnel = .22 + .78 * pow(edge, 5.0);
        gl_FragColor = vec4(sceneEnvironmentIntensity * mix(.18 * diffuse, reflection, fresnel), 1.0);
    }
    """;
var surface = material.BuildSurface("studioReflection", GlslOutputs.Material(graph, compiler.CompileMaterial(fragment, "reflection.frag.glsl")));

var scene = new RenderSceneBuilder().AddMesh(PrimitiveFactory.Sphere("sphere", Fix64.FromInt64(1), 48, 32).Mesh);
scene.AddCamera("view", ForwardCamera.Create(new(0, 0, 4), Vector3.Zero, new(3, 4, 3), Vector3.Zero)
    with { Ambient = 0, LightIntensity = 0 });
scene.AddMaterial(new ForwardMaterial("studio-reflection", Vector4.One, 0, .5f, [255,255,255,255],
    GameFormat.Hash("glsl-studio-reflection"), "Studio.Reflection")
    { ProgramBinding = surface.MaterialBinding("mirror") });
scene.AddInstance("ball", "sphere", "studio-reflection", Matrix4x4.Identity, 1, castShadow: false);
var frame = scene.BuildFrame(new("studio", new string('0',64), "capture", GameFormat.Hash("capture"),
    GameFormat.Hash("glsl-studio-assets"), 0, 1, 1), "view", shadowEnabled: false).WithEnvironment(environment, background);

var paths = new ForwardShaderPaths(Shader("forward.vert.spv"), Shader("hdr.frag.spv"),
    Shader("shadow.vert.spv"), Shader("ui.vert.spv"), Shader("ui.frag.spv"), Shader("forward.frag.spv.reflection.json"));
var effects = new RenderPipelineShaderPaths(Shader("effects.comp.spv"));
var size = new RenderPipelineSettings(384,384,384,384);
using var cooker = new ShaderDevelopmentCooker(Path.Combine(sdk, "tools/surface-cook/root"), Path.Combine(output, "shader-cook"));
var job = new RenderAuthoringJob(cooker);
using var session = job.CreateSession(paths, size, effects);
var result = job.TryApply(session, session.Revision, frame, "world", size, effects, c =>
{
    c.Material("mirror", surface);
    c.SetToneMap(ToneMapOperator.AcesFilmic, 1);
    return c.Forward("geometry", "world", "view").Color;
}, RenderTargetProfile.WindowsLight);
if (!result.Applied)
    throw new InvalidOperationException(string.Join(Environment.NewLine, result.Diagnostics.Select(d => d.Code + ": " + d.Message)));
var capture = result.Application!.Frame!;
using (var file = File.Create(Path.Combine(output, "reflection.ppm")))
{
    file.Write(Encoding.ASCII.GetBytes($"P6\n{capture.OutputWidth} {capture.OutputHeight}\n255\n"));
    for (int i = 0; i < capture.ColorRgba.Length; i += 4) file.Write(capture.ColorRgba.AsSpan(i, 3));
}
Console.WriteLine($"reflection {Convert.ToHexStringLower(SHA256.HashData(capture.ColorRgba))}");
session.Dispose();
var resources = session.Resources();
if (resources.Live != 0 || resources.AllocationBytes != 0) throw new InvalidOperationException("GPU resources were not released.");
Console.WriteLine(resources);

const string sampler = "uniform samplerCube localCube;\n";
ShaderGlslCompiler WithCube()
{
    var candidate = new ShaderGraphBuilder();
    var glsl = new ShaderGlslCompiler(candidate);
    glsl.BindCube("localCube", candidate.TextureCube("cube"));
    return glsl;
}
Expect("SHADER_GLSL_CUBE_STAGE", () => WithCube().CompileVertex(sampler + "void main(){transformed=vec3(0.0);}", 0));
Expect("SHADER_GLSL_CUBE_OPERATION", () => WithCube().CompileMaterial(sampler +
    "void main(){gl_FragColor=textureGrad(localCube,vec3(1.0),vec3(0.0),vec3(0.0));}"));
Expect("SHADER_GLSL_CUBE_OPERATION", () => WithCube().CompileMaterial(sampler +
    "void main(){gl_FragColor=textureProj(localCube,vec4(1.0));}"));
Expect("SHADER_GLSL_TYPE", () => WithCube().CompileMaterial(sampler +
    "void main(){gl_FragColor=texture(localCube,vec2(1.0));}"));

static void Expect(string code, Action action)
{
    try { action(); }
    catch (ShaderBuildException error) when (error.Diagnostic.Code == code)
    {
        Console.WriteLine(code);
        return;
    }
    throw new InvalidOperationException($"Expected {code}.");
}
