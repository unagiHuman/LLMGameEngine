using System.Numerics;
using System.Text;
using Engine.Gameplay;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

if (args.Length != 2) throw new ArgumentException("Pass the SDK root and a new output directory.");
string sdk = Path.GetFullPath(args[0]), output = Path.GetFullPath(args[1]);
GameFormat.NewDirectory(output);
string Shader(string name) => Path.Combine(sdk, "shaders", name);

// setColorAt / InstancedBufferAttribute
var mesh = ForwardGeometry.Cube("cube");
Matrix4x4[] worlds = [
    Matrix4x4.CreateScale(.42f) * Matrix4x4.CreateTranslation(-1, 0, 0),
    Matrix4x4.CreateScale(.42f),
    Matrix4x4.CreateScale(.42f) * Matrix4x4.CreateTranslation(1, 0, 0)
];
Vector3[] colors = [new(.9f,.2f,.15f), new(.2f,.8f,.3f), new(.2f,.35f,1)];
var waves = new ForwardAttribute("wave", new Vector2[] { new(0,.4f), new(1,.4f), new(2,.4f) });

var vertexGraph = new ShaderGraphBuilder();
var glsl = GlslInputs.Vertex(vertexGraph, vertexGraph.Constant(0f));
glsl.BindInstanceAttribute<ShaderFloat2>("wave");
var vertex = vertexGraph.BuildVertex(glsl.CompileVertex("""
    attribute vec2 wave;
    void main() {
        transformed = position + vec3(0, sin(wave.x) * wave.y, 0);
    }
    """, displacementBound: .4f));
var author = new RenderShaderBuilder(RenderShaderKind.Material);
var graph = author.Graph;
var fragmentGlsl = GlslInputs.Material(graph, graph.Constant(0f));
fragmentGlsl.Bind("tint", graph.Uniform<ShaderFloat4>("factor", ShaderSemantic.LinearColor));
var fragment = fragmentGlsl.CompileLitMaterial("""
    void main() {
        materialBaseColor = tint.rgb;
        materialRoughness = .8;
    }
    """, vertexProgram: vertex);
var definition = author.BuildSurface("waves", fragment);
var material = new ForwardMaterial("waves", Vector4.One, 0, .8f, [255,255,255,255], new string('0',64), "InstanceExample")
    { ProgramBinding = definition.MaterialBinding("waves") };

var paths = new ForwardShaderPaths(Shader("forward.vert.spv"), Shader("hdr.frag.spv"), Shader("shadow.vert.spv"),
    Shader("ui.vert.spv"), Shader("ui.frag.spv"), Shader("forward.frag.spv.reflection.json"));
var pipeline = new RenderPipelineShaderPaths(Shader("effects.comp.spv"));
using var cooker = new ShaderDevelopmentCooker(Path.Combine(sdk, "tools/surface-cook/root"), Path.Combine(output, "cook"));
var job = new RenderAuthoringJob(cooker);
using var session = job.CreateSession(paths, new(320,180,320,180), pipeline);
var preparation = job.Build(composer =>
{
    composer.Material("waves", definition, vertex, null);
    composer.SetToneMap(ToneMapOperator.None, 1);
    return composer.Forward("main", "world", "view").Color;
}, RenderTargetProfile.WindowsLight, session.Capabilities);
if (!preparation.Succeeded) throw new InvalidOperationException(string.Join("\n", preparation.Diagnostics.Select(d => d.Message)));
using var renderer = ForwardRenderer.CreatePipeline(
    paths with { MaterialPackage = session.MaterialPackage, MaterialPrograms = preparation.MaterialPrograms },
    new(512,288,512,288), pipeline with { ColorPipeline = preparation.RequirePlan() });
var scene = new RenderSceneBuilder();
scene.Declare(draw =>
{
    draw.AddCamera("view", ForwardCamera.Create(new(1,2,5), Vector3.Zero, new(2,4,6), Vector3.Zero));
    draw.AddMesh(mesh).AddMaterial(material).AddInstances("group", mesh.Id, material.Id, worlds, 1, colors, [waves]);
});
const string payload = "{}";
string hash = GameFormat.Hash(payload);
var frame = scene.BuildFrame(new ForwardBinding("instance-example", hash, payload, hash, hash, 0, 1, 1), "view");
var image = renderer.CapturePipeline(frame.ToForwardFrameInput());
using var ppm = File.Create(Path.Combine(output, "instances.ppm"));
ppm.Write(Encoding.ASCII.GetBytes($"P6\n{image.OutputWidth} {image.OutputHeight}\n255\n"));
var pixels = image.ColorRgba.AsSpan();
var rgb = new byte[pixels.Length / 4 * 3];
for (int i = 0; i < pixels.Length / 4; i++) pixels.Slice(i * 4, 3).CopyTo(rgb.AsSpan(i * 3, 3));
ppm.Write(rgb);
