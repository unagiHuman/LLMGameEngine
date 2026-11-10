using System.Numerics;
using System.Text.Json;
using Engine.Rendering;

var passed = new List<string>();
void Check(bool valid, string name) { if (!valid) throw new InvalidOperationException(name); passed.Add(name); }
void Near(Vector4 actual, Vector4 expected, string name) => Check(Vector4.Distance(actual, expected) < 0.00001f, name);
ShaderDiagnostic Reject(Action action, string code, string name)
{
    try { action(); throw new InvalidOperationException(name + ": accepted"); }
    catch (ShaderBuildException error) { Check(error.Diagnostic.Code == code, name); return error.Diagnostic; }
}
void Roundtrip(ShaderProgram program, string name)
{
    var parsed = ShaderProgram.ParseJson(program.CanonicalJson);
    Check(parsed.CanonicalJson == program.CanonicalJson && parsed.IrSha256 == program.IrSha256, name + "/canonical");
    ShaderBuildResult Generate(ShaderProgram value) => ShaderCompiler.Generate(value, bindingAbi: value.SurfaceOutputs is not null ? MaterialShaderAuthoring.AbiFor(value) : value.ComputePairOutputs is not null ? ComputeShaderAuthoring.AbiFor(value) : "engine-shader-function-v1");
    var original = Generate(program); var cold = Generate(parsed);
    Check(original.Success && cold.Success && original.GeneratedSource == cold.GeneratedSource && original.Manifest!.CacheKey == cold.Manifest!.CacheKey, name + "/source");
}
var none = new Dictionary<string, Vector4>();
var expressionProgram = ExpressionExample.Build();
Check(RenderingAuthoringCatalog.Get("shader.typed-expression").PublicApi.Contains("ShaderExpressionCompiler.Bind/BindResource/Compile") && System.Text.Encoding.UTF8.GetByteCount(RenderingAuthoringCatalog.Write()) < 32768, "expression/catalog-discovery-bounded");
Near(ShaderEvaluator.Evaluate(expressionProgram, new Dictionary<string, Vector4> { ["uv"] = new(.5f, .4f, 0, 0) }), new(1.25f, .4f, .5f, 1), "expression/example-precedence-selection");
Check(ShaderAuthoringInspection.InspectCost(expressionProgram).DeclaredNativeFunctions == 0, "expression/no-implicit-native");
Roundtrip(expressionProgram, "expression/example");
var eg = new ShaderGraphBuilder(); var ec = new ShaderExpressionCompiler(eg);
ec.Bind("meaning", eg.Constant(new Vector3(1, 2, 3), ShaderSemantic.WorldPosition));
Check(ec.Compile<ShaderFloat3>("meaning * 2.0").Semantic == ShaderSemantic.WorldPosition, "expression/semantic-preserved");
var semanticError = Reject(() => ec.Compile<ShaderFloat>("meaning.x", "test.shader"), "SHADER_NUMERIC_SEMANTIC", "expression/semantic-swizzle-rejected");
Check(semanticError.Source?.File == "test.shader" && semanticError.Source.Line > 0 && semanticError.Source.Column > 0, "expression/semantic-location");
var unknown = Reject(() => ec.Compile<ShaderFloat>("\n  meenig", "test.shader"), "SHADER_EXPRESSION_SYMBOL", "expression/unknown");
Check(unknown.Source?.Line == 2 && unknown.Source.Column == 3 && unknown.Hint!.Contains("meaning", StringComparison.Ordinal), "expression/unknown-location-candidate");
var syntax = Reject(() => ec.Compile<ShaderFloat>("let a = 1.0\na", "test.shader"), "SHADER_EXPRESSION_SYNTAX", "expression/missing-semicolon");
Check(syntax.Source?.Line == 2 && syntax.Source.Column == 1, "expression/syntax-location");
Reject(() => ec.Compile<ShaderFloat>("float2(1.0, 2.0) + 1.0"), "SHADER_EXPRESSION_TYPE", "expression/width-rejected");
Reject(() => ec.Bind("foreign", new ShaderGraphBuilder().Constant(1f)), "SHADER_GRAPH_OWNER", "expression/foreign-owner");
Reject(() => ec.Compile<ShaderFloat>(new string('(', 130) + "1" + new string(')', 130)), "SHADER_EXPRESSION_SYNTAX", "expression/depth-bound");
var acceptedHash = expressionProgram.IrSha256;
Reject(() => new ShaderExpressionCompiler(new ShaderGraphBuilder()).Compile<ShaderFloat>("bad"), "SHADER_EXPRESSION_SYMBOL", "expression/candidate-rejected");
Check(expressionProgram.IrSha256 == acceptedHash, "expression/accepted-program-retained");
var rGraph = new ShaderGraphBuilder(); var rCompiler = new ShaderExpressionCompiler(rGraph);
rCompiler.BindResource("tex", rGraph.Texture2D("tex", ShaderSemantic.None)); rCompiler.Bind("uv", rGraph.Input<ShaderFloat2>("uv"));
Reject(() => rCompiler.BindResource("other", new ShaderGraphBuilder().Texture2D("foreign")), "SHADER_RESOURCE_OWNER", "expression/resource-foreign-owner");
var sampled = rCompiler.Compile<ShaderFloat4>("sample(tex, uv, 0.0)");
Check(rGraph.Build("sampled", sampled).Resources.Length == 1, "expression/resource-binding");
var budgetExpr = new ShaderGraphBuilder(); var budgetCompiler = new ShaderExpressionCompiler(budgetExpr);
Reject(() => budgetCompiler.Compile<ShaderFloat>(string.Join("", Enumerable.Range(0, 2100).Select(i => "let a" + i + " = 1.0 + 1.0;")) + "1.0"), "SHADER_NODE_BOUNDS", "expression/node-budget");
var g = new ShaderGraphBuilder();
var values = g.Uniform<ShaderFloat4>("values");
var abs = g.Abs(values); var floor = g.Floor(values); var frac = g.Frac(values);
var ramp = g.Smoothstep(g.Constant(Vector4.Zero), g.Constant(Vector4.One), values);
var output = g.Vector4(g.Component(abs, 0), g.Component(floor, 1), g.Component(frac, 2), g.Component(ramp, 3));
var program = g.Build("numericMain", output);
Check(program.IrSchemaVersion == 32 && program.UsesExtendedNumericExpressions, "schema32/new-only");
Near(ShaderEvaluator.Evaluate(program, new Dictionary<string, Vector4> { ["values"] = new(-2.75f, -1.25f, 1.2f, .5f) }), new(2.75f, -2, .2f, .5f), "float4/abs-floor-negative-frac-smoothstep");
Roundtrip(program, "numeric");
var compute = ComputeShaderAuthoring.Generate(program);
Check(compute.Success && compute.Manifest!.Capabilities.Contains(ShaderGraphBuilder.NumericExpressionsCapability), "compute/capability");
Check(compute.SourceMap.Any(item => item.Source.File.EndsWith("Program.cs", StringComparison.Ordinal) && item.Source.Line > 0), "numeric/source-map");
var missing = ShaderCompiler.Generate(program, new(Capabilities: ["compute", "float32", ShaderGraphBuilder.NumericComponentsCapability]));
Check(!missing.Success && missing.Diagnostics.Any(item => item.Expected == ShaderGraphBuilder.NumericExpressionsCapability), "target/capability-rejected");
var cost = ShaderAuthoringInspection.InspectCost(program);
Check(cost.NativeCalls == 0 && cost.DeclaredNativeFunctions == 0 && cost.AuthoredNodes == program.Nodes.Length, "numeric/no-native-cost");

var sw = new ShaderGraphBuilder();
var two = sw.Vector2(sw.Constant(-1.75f), sw.Constant(2.25f));
var three = sw.Vector3(sw.Component(two, 1), sw.Component(two, 0), sw.Constant(.75f));
var swapped = sw.Components<ShaderFloat4>(three, 2, 0, 1, 2);
var swProgram = sw.Build("swizzleMain", swapped);
Near(ShaderEvaluator.Evaluate(swProgram, none), new(.75f, 2.25f, -1.75f, .75f), "float2-float3/construct-repeat-swizzle");
Roundtrip(swProgram, "swizzle");
var c = new ShaderGraphBuilder();
var clamped = c.Clamp(c.Constant(new Vector2(-1, 3)), c.Constant(Vector2.Zero), c.Constant(Vector2.One));
var scalar = c.Smoothstep(c.Constant(1f), c.Constant(0f), c.Constant(.25f));
var cProgram = c.Build("clampMain", c.Vector4(c.Component(clamped, 0), c.Component(clamped, 1), scalar, c.Component(c.Frac(c.Constant(new Vector3(-.25f))), 2)));
Near(ShaderEvaluator.Evaluate(cProgram, none), new(0, 1, .84375f, .75f), "clamp/width2-and-descending-scalar-ramp");
Roundtrip(cProgram, "clamp");

var bo = new ShaderGraphBuilder();
var truth = bo.And(bo.Equal(bo.Constant(1f), bo.Constant(1f)), bo.Or(bo.Not(bo.Constant(false)), bo.Constant(false)));
var boolEqual = bo.Equal(truth, bo.Constant(true));
var boProgram = bo.Build("boolMain", bo.Select(boolEqual, bo.Constant(Vector4.One), bo.Constant(Vector4.Zero)));
Near(ShaderEvaluator.Evaluate(boProgram, none), Vector4.One, "boolean/exact-equal-not-and-or-select");
Roundtrip(boProgram, "boolean");

var fragment = new ShaderGraphBuilder();
var input = fragment.Constant(new Vector4(.2f, .4f, .6f, 1));
var fragmentProgram = fragment.Build("fragmentMain", fragment.Components<ShaderFloat4>(input, 2, 1, 0, 3), ShaderStage.Fragment);
Near(ShaderEvaluator.Evaluate(fragmentProgram, none), new(.6f, .4f, .2f, 1), "fragment/float4-component");
Roundtrip(fragmentProgram, "fragment");
var surface = new ShaderGraphBuilder();
var rough = surface.Component(surface.Abs(surface.Constant(new Vector2(-.3f, .8f))), 0);
var surfaceProgram = surface.BuildSurface("surfaceMain", new(surface.Constant(Vector4.One, ShaderSemantic.LinearColor), surface.Constant(0f), rough,
    surface.Constant(Vector3.Zero, ShaderSemantic.LinearColor), surface.Constant(Vector3.UnitY, ShaderSemantic.WorldNormal)));
Check(MathF.Abs(ShaderEvaluator.EvaluateSurface(surfaceProgram, none).Roughness - .3f) < .00001f, "fragment/surface-value");
Roundtrip(surfaceProgram, "surface");
Check(ShaderCompiler.Generate(surfaceProgram, bindingAbi: MaterialShaderAuthoring.AbiFor(surfaceProgram)).Success, "fragment/surface-generation");
var ts = new ShaderGraphBuilder();
var temporalSurface = new ShaderMaterialSurface(ts.Constant(Vector4.One, ShaderSemantic.LinearColor), ts.Constant(0f), ts.Abs(ts.Constant(-.4f)),
    ts.Constant(Vector3.Zero, ShaderSemantic.LinearColor), ts.Constant(Vector3.UnitY, ShaderSemantic.WorldNormal))
    { Temporal = new(ts.Constant(Vector3.Zero, ShaderSemantic.WorldPosition), ts.Constant(true), ts.Constant(1f), ts.Constant(0f)) };
var temporalProgram = ts.BuildSurface(MaterialShaderAuthoring.PremultipliedTemporalEntryPoint("numeric"), temporalSurface);
Roundtrip(temporalProgram, "fragment/numeric-with-temporal-surface");
var f = new ShaderGraphBuilder();
var folded = f.FoldRange(2, f.Constant(0f), (index, sum) => f.Add(sum, f.Frac(f.Add(index, f.Constant(.5f)))));
var foldProgram = f.Build("foldNumeric", f.Vector4(folded, f.Constant(0f), f.Constant(0f), f.Constant(1f)));
Roundtrip(foldProgram, "numeric-with-fold");
var w = new ShaderGraphBuilder();
var conditional = w.When(w.Constant(true), w.Constant(Vector4.Zero), () => w.Abs(w.Constant(new Vector4(-1))));
var conditionalProgram = w.Build("conditionalNumeric", conditional);
Roundtrip(conditionalProgram, "numeric-with-when");
var pair = new ShaderGraphBuilder();
pair.OutlineComputeValidation();
var pairValue = pair.Abs(pair.Constant(new Vector4(-.5f)));
var pairProgram = pair.BuildComputePair("numericPair", new("first", pairValue), new("second", pair.Frac(pairValue)));
Roundtrip(pairProgram, "numeric-with-pair-and-validation");
Check(ComputeShaderAuthoring.Generate(pairProgram).Success, "compute/pair-generation");

var legacy = new ShaderGraphBuilder();
var legacyProgram = legacy.Build("legacyMain", legacy.Components<ShaderFloat4>(legacy.Constant(new Vector4(1, 2, 3, 4)), 3, 2, 1, 0));
Check(legacyProgram.IrSchemaVersion == 27 && !legacyProgram.UsesExtendedNumericExpressions, "legacy/schema27-retained");
const string legacyCanonical = "{\"schemaVersion\":27,\"stage\":\"compute\",\"entryPoint\":\"legacyMain\",\"outputNodeId\":1,\"nodes\":[{\"id\":0,\"operation\":\"Constant\",\"type\":\"Float4\",\"semantic\":\"None\",\"arguments\":[],\"values\":[1,2,3,4],\"name\":null},{\"id\":1,\"operation\":\"Components\",\"type\":\"Float4\",\"semantic\":\"None\",\"arguments\":[0],\"values\":[3,2,1,0],\"name\":null}],\"nativeFunctions\":[]}";
Check(legacyProgram.CanonicalJson == legacyCanonical, "legacy/canonical-bytes-retained");
Roundtrip(legacyProgram, "legacy");
Reject(() => ShaderProgram.ParseJson(program.CanonicalJson.Replace("\"schemaVersion\":32", "\"schemaVersion\":27", StringComparison.Ordinal)), "SHADER_SCHEMA_UNSUPPORTED", "schema/new-ops-cannot-downgrade");
Reject(() => ShaderProgram.ParseJson(legacyCanonical.Replace("\"schemaVersion\":27", "\"schemaVersion\":32", StringComparison.Ordinal)), "SHADER_SCHEMA_UNSUPPORTED", "schema/no-unearned-upgrade");
var badIndex = new ShaderGraphBuilder();
Reject(() => badIndex.Component(badIndex.Constant(Vector2.Zero), 2), "SHADER_COMPONENTS_INDICES", "reject/index-outside-input-width");
var semantic = new ShaderGraphBuilder();
Reject(() => semantic.Abs(semantic.Constant(Vector3.One, ShaderSemantic.WorldPosition)), "SHADER_NUMERIC_SEMANTIC", "reject/no-semantic-stripping");
Reject(() => semantic.Component(semantic.Constant(Vector3.One, ShaderSemantic.WorldNormal), 0), "SHADER_NUMERIC_SEMANTIC", "reject/no-normal-component-stripping");
Reject(() => semantic.Components<ShaderFloat>(semantic.Constant(Vector4.One, ShaderSemantic.LinearColor), 0), "SHADER_COMPONENTS_SEMANTIC", "reject/no-color-stripping");
var owner = new ShaderGraphBuilder();
Reject(() => owner.Vector2(owner.Constant(0f), new ShaderGraphBuilder().Constant(1f)), "SHADER_GRAPH_OWNER", "reject/mixed-owner-construction");
var vertex = new ShaderGraphBuilder();
Reject(() => vertex.Build("vertexMain", vertex.Abs(vertex.Constant(Vector4.One)), ShaderStage.Vertex), "SHADER_NUMERIC_STAGE", "reject/vertex-stage");

var source = new ShaderSourceSpan("fixtures/native.cs", 27, 3, "TooManyCalls");
ShaderNativeFunction Native(string name, string expression) => new(name, ShaderValueType.Float, ShaderSemantic.None, [new("x", ShaderValueType.Float)], expression, [ShaderStage.Compute], []) { Source = source };
var tooMany = Native("Many", string.Join("+", Enumerable.Repeat("abs(x)", 65)));
var inspected = ShaderAuthoringInspection.InspectNative(tooMany);
Check(inspected.OpeningParentheses == 65 && inspected.MaximumObservedParenthesisDepth == 1 && inspected.MaximumOpeningParentheses == 64 && !inspected.WithinExpressionAndSignatureBounds && inspected.Source == source, "native/total-parentheses-vs-depth-inspection");
var bounds = Reject(() => new ShaderGraphBuilder().RegisterNative(tooMany), "SHADER_NATIVE_BOUNDS", "native/total-count-rejection");
Check(bounds.Source == source && bounds.Actual == "65" && bounds.Expected!.Contains("64", StringComparison.Ordinal) && bounds.Message.Contains("total-count", StringComparison.Ordinal), "native/bounded-source-diagnostic");
var longNative = Native("Long", new string('1', 4097));
var chars = Reject(() => new ShaderGraphBuilder().RegisterNative(longNative), "SHADER_NATIVE_DECLARATION", "native/characters-rejection");
Check(chars.Actual == "4097" && chars.Source == source, "native/character-count-and-source");
Check(chars.Hint!.Contains("ShaderExpressionCompiler", StringComparison.Ordinal), "native/declaration-hint-expression");
var invalidNative = Reject(() => new ShaderGraphBuilder().RegisterNative(Native("BadSymbol", "unknown(x)")), "SHADER_NATIVE_EXPRESSION", "native/unknown-symbol");
Check(invalidNative.Hint!.Contains("ShaderExpressionCompiler", StringComparison.Ordinal), "native/expression-hint-expression");
var argsNative = Native("Args", "x") with { Parameters = Enumerable.Range(0, 17).Select(i => new ShaderNativeParameter("arg" + i, ShaderValueType.Float)).ToArray() };
var signature = Reject(() => new ShaderGraphBuilder().RegisterNative(argsNative), "SHADER_NATIVE_DECLARATION", "native/argument-count-rejection");
Check(signature.Actual == "17" && signature.Source == source, "native/argument-count-and-source");
var budgetGraph = new ShaderGraphBuilder();
for (int i = 0; i < ShaderGraphBuilder.MaximumNativeFunctions; i++) budgetGraph.RegisterNative(Native("Native" + i, "x"));
var slots = Reject(() => budgetGraph.RegisterNative(Native("Extra", "x")), "SHADER_NATIVE_BOUNDS", "native/slot-limit");
Check(slots.Actual == "33" && slots.Source == source, "native/slot-count-and-source");
var call = budgetGraph.Call<ShaderFloat>("Native0", source, ShaderValue.From(budgetGraph.Constant(2f)));
var budgetProgram = budgetGraph.Build("budgetMain", budgetGraph.Compose(budgetGraph.Broadcast(call), budgetGraph.Constant(1f)));
var budget = ShaderAuthoringInspection.InspectNative(budgetProgram);
Check(budget.DeclaredFunctions == 32 && budget.RemainingFunctionSlots == 0 && budget.Functions.Single(item => item.Name == "Native0").MaximumCallArguments == 1, "native/program-cost");
var coldBudget = ShaderProgram.ParseJson(budgetProgram.CanonicalJson);
Check(ShaderAuthoringInspection.InspectNative(coldBudget).Functions.All(item => item.Source?.File == "<native-inspection>"), "native/cold-inspection-source-identity");
Check(coldBudget.NativeFunctions.All(function => function.Source is null), "native/inspection-does-not-alter-cold-provenance");

using var json = new Utf8JsonWriter(Console.OpenStandardOutput(), new() { Indented = true });
json.WriteStartObject(); json.WriteBoolean("passed", true); json.WriteNumber("checks", passed.Count);
json.WriteString("scope", "CPU semantics, bounded rejection, canonical/source roundtrip; no GPU/Cook execution");
json.WriteStartArray("conditions"); foreach (string name in passed) json.WriteStringValue(name); json.WriteEndArray(); json.WriteEndObject(); json.Flush();

