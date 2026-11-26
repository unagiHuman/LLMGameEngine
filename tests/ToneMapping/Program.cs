using System.Numerics;
using Engine.Rendering;

if (args.Length != 0)
{
    try
    {
        if (args[0] == "postfx") PostFxGpu.Run(args[1], args[2], args[3], args[4]);
        else if (args[0] == "ssao-assert") PostFxGpu.AssertSsao(args[1], args.Length > 2 ? args[2] : null);
        else Gpu.Run(args[0], args[1], args[2]);
    }
    catch (Exception error) { Console.Error.WriteLine(error); Environment.ExitCode = 1; }
    return;
}

try
{
static void Check(bool condition, string name)
{
    if (!condition) throw new Exception(name);
    Console.WriteLine("PASS " + name);
}
static RenderAuthoringPlan Plan(ToneMapOperator? op)
{
    var b = new RenderAuthoringBuilder();
    return b.Build(op.HasValue ? b.ToneMap("tone", b.SceneColor, op.Value) : b.ToneMap("tone", b.SceneColor));
}
var legacy = Plan(null);
Check(legacy.CanonicalJson == Plan(ToneMapOperator.Reinhard).CanonicalJson, "legacy-reinhard-identical-json");
Check(RenderAuthoringPlanJson.Parse(legacy.CanonicalJson).CanonicalJson == legacy.CanonicalJson, "legacy-format-load");
var aces = Plan(ToneMapOperator.AcesFilmic);
Check(RenderAuthoringPlanJson.Parse(aces.CanonicalJson).CanonicalJson == aces.CanonicalJson, "aces-save-load");
Check(aces.InspectPasses().Any(p => p.Kind == "shader"), "aces-inspect-shader");
Check(RenderTargetSupport.Check(aces, "windows").CanExecute, "aces-windows-target-declaration");
var old = aces.CanonicalJson;
try { Plan((ToneMapOperator)123); throw new Exception("unknown operator accepted"); }
catch (RenderContractException e) { Check(e.Code == "TONEMAP_OPERATOR_UNSUPPORTED" && aces.CanonicalJson == old, "unknown-keeps-accepted-plan"); }
try { var b = new RenderAuthoringBuilder(); var srgb = b.ToneMap("first", b.SceneColor); b.ToneMap("second", srgb, ToneMapOperator.AcesFilmic); throw new Exception("sRGB input accepted"); }
catch (RenderContractException e) { Check(e.Code == "AUTHORING_COLOR_SPACE", "reject-srgb-input"); }
var shader = RenderToneMapping.AcesFilmic();
Check(ColorShaderAuthoring.Generate(shader).Success, "aces-color-shader-generated");
Check(System.Text.Encoding.UTF8.GetByteCount(RenderingAuthoringCatalog.Write()) < 32768, "catalog-bounded");
static double Reference(double value)
{
    double x = Math.Max(0, value);
    double linear = Math.Clamp(x * (2.51 * x + .03) / (x * (2.43 * x + .59) + .14), 0, 1);
    return linear <= .0031308 ? 12.92 * linear : 1.055 * Math.Pow(linear, 1 / 2.4) - .055;
}
foreach (float x in new[] { -1f, 0f, .0001f, .001f, .01f, .18f, 1f, 4f, 20f })
{
    var actual = ShaderEvaluator.Evaluate(shader, new Dictionary<string, Vector4> { ["color"] = new(x, x, x, 1) });
    Check(Math.Abs(actual.X - Reference(x)) < .00001, $"independent-patch-{x}");
}
foreach (var op in new[] { ToneMapOperator.AgX, ToneMapOperator.Neutral })
{
    var program = RenderToneMapping.WithExposure(op, 1f);
    Check(ColorShaderAuthoring.Generate(program).Success, "postfx-generated-" + op);
    Check(RenderAuthoringPlanJson.Parse(Plan(op).CanonicalJson).CanonicalJson == Plan(op).CanonicalJson,
        "postfx-authoring-roundtrip-" + op);
    foreach (var input in new Vector4[] { new(0, 0, 0, 1), new(.18f, .18f, .18f, 1), new(.2f, 4f, 20f, 1) })
    {
        var output = ShaderEvaluator.Evaluate(program, new Dictionary<string, Vector4> { ["color"] = input });
        Check(float.IsFinite(output.X) && float.IsFinite(output.Y) && float.IsFinite(output.Z)
            && output.X is >= 0 and <= 1 && output.Y is >= 0 and <= 1 && output.Z is >= 0 and <= 1 && output.W == 1,
            $"postfx-finite-{op}-{input}");
    }
}
ProfileTests.Run();
}
catch (Exception error) { Console.Error.WriteLine(error); Environment.ExitCode = 1; }
