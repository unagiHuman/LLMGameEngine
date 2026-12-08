using static Engine.Rendering.ShaderGlslSyntax;

namespace Engine.Rendering;

public sealed partial class ShaderGlslCompiler
{
    private sealed partial class Lower
    {
        private readonly Dictionary<Call, HoistedFootprint> hoistedFootprints = new(ReferenceEqualityComparer.Instance);
        private sealed record HoistedFootprint(Data Coordinate, ShaderGlslArithmetic.Value Dx, ShaderGlslArithmetic.Value Dy,
            ShaderExpr<ShaderFloat> Lod = default);

        // A footprint is shared by the quad. To move it ahead of a branch, prove that its operands
        // are visible there and remain unchanged throughout the entire region, including its loops.
        private bool TryPrepareRegion(Statement statement, out List<Call> prepared)
        {
            prepared = [];
            if (unit.HasDiscard)
            {
                NoteEagerControl(statement, "discard coverage must remain available to the masked shadow shader",
                    "Use eager control in the cutout material, or move expensive shading into a separate opaque material without discard.");
                return false;
            }
            var writes = new HashSet<string>(StringComparer.Ordinal);
            var visited = new HashSet<string>(StringComparer.Ordinal);
            var sites = new List<(Call Call, ShaderSampled2D? Resource)>();
            var derivedInputs = new HashSet<string>(StringComparer.Ordinal);
            string? fallback = null;
            bool independent = true;

            static string? TargetName(Expression target) => target switch
            {
                Name name => name.Value.Text,
                Member member => TargetName(member.Target),
                Subscript subscript => TargetName(subscript.Target),
                _ => null
            };
            void Write(Expression target)
            {
                if (TargetName(target) is { } name) writes.Add(name);
            }
            void InspectExpression(Expression expression)
            {
                switch (expression)
                {
                    case Name input when ThreeControlFlow && (vertexEntry && input.Value.Text is
                        "instanceMatrix" or "modelViewMatrix" or "normalMatrix" or "engineThreeWorldToLocal" or "engineThreeViewToWorld" ||
                        passEntry && input.Value.Text is "uv" or "vUv"):
                        derivedInputs.Add(input.Value.Text);
                        break;
                    case Unary unary:
                        if (unary.Operator.Text is "++" or "--") Write(unary.Value);
                        InspectExpression(unary.Value);
                        break;
                    case Postfix postfix:
                        Write(postfix.Value); InspectExpression(postfix.Value); break;
                    case Binary binary:
                        InspectExpression(binary.Left); InspectExpression(binary.Right); break;
                    case Conditional conditional:
                        InspectExpression(conditional.Condition); InspectExpression(conditional.Yes); InspectExpression(conditional.No); break;
                    case Member member:
                        InspectExpression(member.Target); break;
                    case Subscript subscript:
                        InspectExpression(subscript.Target); InspectExpression(subscript.Index); break;
                    case Call call:
                        foreach (var argument in call.Arguments) InspectExpression(argument);
                        string name = call.Identifier.Text;
                        if (functions.TryGetValue(name, out var function))
                        {
                            for (int i = 0; i < Math.Min(call.Arguments.Length, function.Parameters.Length); i++)
                                if (function.Parameters[i].Qualifier.Text != "in") Write(call.Arguments[i]);
                            if (visited.Add(name))
                            {
                                bool previous = independent;
                                independent = false;
                                InspectStatement(function.Body);
                                independent = previous;
                            }
                            break;
                        }
                        if (!materialFragment || hoistedFootprints.ContainsKey(call)) break;
                        if (name is "dFdx" or "dFdy" or "fwidth")
                        {
                            if (call.Arguments.Length == 1) AddSite(call, null);
                            break;
                        }
                        bool implicitSample = name is "texture" or "texture2D" || ThreeControlFlow && name == "textureCube";
                        if (!implicitSample || call.Arguments.Length != 2) break;
                        if (call.Arguments[0] is not Name sampler)
                        {
                            fallback ??= "implicit LOD uses a sampler expression inside the region";
                            break;
                        }
                        // A helper parameter has no stable binding in the caller. Declared module
                        // samplers can still be inspected for explicitly non-mipped reads.
                        var slot = (independent ? FindLocal(sampler.Value.Text) : null) ?? globals.GetValueOrDefault(sampler.Value.Text);
                        if (slot is null)
                        {
                            fallback ??= "implicit LOD is evaluated with a helper parameter";
                            break;
                        }
                        if (slot.Type == "samplerCube") AddSite(call, null);
                        else if (slot.Type == "sampler2D" &&
                            slot.Value.Resource is { } resource &&
                            (resource.Binding.Kind == "texture2D" || resource.Binding.NumericTexture.MipFilter != TextureMipFilter.None))
                            AddSite(call, resource);
                        break;
                }
            }
            void AddSite(Call call, ShaderSampled2D? resource)
            {
                if (!independent) fallback ??= "the derivative is evaluated in a called function";
                else sites.Add((call, resource));
            }
            void InspectStatement(Statement child)
            {
                switch (child)
                {
                    case Block block:
                        foreach (var item in block.Statements) InspectStatement(item);
                        break;
                    case Sequence sequence:
                        foreach (var item in sequence.Statements) InspectStatement(item);
                        break;
                    case Variable variable:
                        writes.Add(variable.Identifier.Text);
                        if (variable.Initial is { } initial) InspectExpression(initial);
                        break;
                    case Assignment assignment:
                        Write(assignment.Target); InspectExpression(assignment.Target); InspectExpression(assignment.Value); break;
                    case ExpressionStatement expression:
                        InspectExpression(expression.Value); break;
                    case If branch:
                        InspectExpression(branch.Condition); InspectStatement(branch.Yes);
                        if (branch.No is { } other) InspectStatement(other);
                        break;
                    case For loop:
                        InspectStatement(loop.Initial); InspectExpression(loop.Condition);
                        InspectStatement(loop.Increment); InspectStatement(loop.Body); break;
                    case While loop:
                        InspectExpression(loop.Condition); InspectStatement(loop.Body); break;
                    case Jump { Value: { } value }:
                        InspectExpression(value); break;
                }
            }
            bool Available(Expression expression) => expression switch
            {
                Literal => true,
                Name name => !writes.Contains(name.Value.Text) &&
                    (FindLocal(name.Value.Text) ?? globals.GetValueOrDefault(name.Value.Text)) is { Load: null },
                Member member => Available(member.Target),
                Unary { Operator.Text: "+" or "-" } unary => Available(unary.Value),
                Binary { Operator.Text: "+" or "-" or "*" or "/" } binary => Available(binary.Left) && Available(binary.Right),
                Call call => !functions.ContainsKey(call.Identifier.Text) &&
                    call.Identifier.Text is "float" or "vec2" or "vec3" or "vec4" && call.Arguments.All(Available),
                _ => false
            };
            static Expression Coordinate(Call call) => call.Arguments[^1];

            InspectStatement(statement);
            // Existing lit materials already use runtime sample branches. Three representative lit
            // materials changed rendered pixels when these branches moved their footprints or became
            // eager. Keep their established evaluation, including the original derivative position.
            // This is limited to branches selected by the previous compiler, not new GLSL control.
            if (!PreferRuntimeBranches && litMaterial && statement is If branch && WasRuntimeSampleBranch(branch) &&
                (sites.Count != 0 || fallback is not null))
            {
                diagnostics.Add(new("SHADER_GLSL_CONTROL_LEGACY_DERIVATIVE", "info",
                    "Preserves the existing lit-material branch and derivative position for image compatibility.",
                    Source: statement.Span));
                return true;
            }
            if (sites.Count != 0 && (runtimeConstructionDepth != 0 || loopDepth != 0 ||
                sites.Any(site => !Available(Coordinate(site.Call)))))
                fallback ??= "the derivative operand is only available inside non-uniform control flow";
            if (fallback is not null)
            {
                NoteEagerControl(statement, fallback,
                    "Compute derivatives before the branch and pass the results into its arms. For texture reads, use textureGrad with precomputed gradients, or textureLod with an explicit level.");
                return false;
            }
            // Lazy Three matrix and fullscreen UV bindings emit derived nodes. Resolve those used by this
            // region in its parent scope, before the first branch can cache a derived value.
            foreach (string name in derivedInputs)
                if (globals.TryGetValue(name, out var input)) _ = input.Value;
            foreach (var (call, resource) in sites)
            {
                if (hoistedFootprints.ContainsKey(call)) continue;
                var coordinate = Evaluate(Coordinate(call), True);
                if (coordinate.Type is not ("float" or "vec2" or "vec3" or "vec4"))
                    throw TypeError(call.Span, "Derivative requires a float or a floating-point vector.", coordinate.Type);
                if (resource?.Binding.Kind == "storageBuffer")
                {
                    var uv = math.As<ShaderFloat2>(coordinate.Number, call.Span);
                    hoistedFootprints.Add(call, new(coordinate, default, default, graph.TextureFootprintLod(resource, uv, call.Span)));
                }
                else
                    hoistedFootprints.Add(call, new(coordinate, Derivative(coordinate, true, call.Span),
                        Derivative(coordinate, false, call.Span)));
                prepared.Add(call);
            }
            return true;
        }

        private void NoteEagerControl(Statement statement, string reason, string hint)
            => diagnostics.Add(PreferRuntimeBranches || ThreeControlFlow
                ? new("SHADER_GLSL_CONTROL_EAGER", "warning", $"GLSL evaluates both paths because {reason}.",
                    Source: statement.Span, Actual: reason, Hint: hint)
                : new("SHADER_GLSL_CONTROL_EAGER", "info", "GLSL control keeps eager evaluation.",
                    Source: statement.Span, Actual: reason));
    }
}
