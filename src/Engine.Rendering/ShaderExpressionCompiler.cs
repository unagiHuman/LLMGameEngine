using System.Globalization;

namespace Engine.Rendering;

/// <summary>Compiles a bounded expression script into the supplied candidate's ordinary typed graph nodes.
/// Bindings retain their owner, type and meaning. On failure discard the candidate graph.</summary>
public sealed class ShaderExpressionCompiler
{
    private readonly ShaderGraphBuilder graph;
    private readonly Dictionary<string, ShaderValue> values = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ShaderSampled2D> resources = new(StringComparer.Ordinal);
    public ShaderExpressionCompiler(ShaderGraphBuilder graph) => this.graph = graph ?? throw new ArgumentNullException(nameof(graph));

    public void Bind<T>(string name, ShaderExpr<T> value) where T : struct
    {
        if (!ShaderTypes.Identifier(name)) throw ShaderErrors.Fail("SHADER_IDENTIFIER", "Binding requires an identifier.", actual: name);
        if (!ReferenceEquals(value.Builder, graph)) throw ShaderErrors.Fail("SHADER_GRAPH_OWNER", "Binding belongs to a different graph.");
        _ = value.Semantic;
        if (resources.ContainsKey(name) || !values.TryAdd(name, ShaderValue.From(value))) throw ShaderErrors.Fail("SHADER_SYMBOL_DUPLICATE", "Duplicate expression binding.", actual: name);
    }

    public void BindResource(string name, ShaderSampled2D resource)
    {
        if (!ShaderTypes.Identifier(name)) throw ShaderErrors.Fail("SHADER_IDENTIFIER", "Binding requires an identifier.", actual: name);
        if (resource is null || !ReferenceEquals(resource.Owner, graph)) throw ShaderErrors.Fail("SHADER_RESOURCE_OWNER", "Binding belongs to a different graph.");
        if (values.ContainsKey(name) || !resources.TryAdd(name, resource)) throw ShaderErrors.Fail("SHADER_SYMBOL_DUPLICATE", "Duplicate expression binding.", actual: name);
    }

    /// <summary>Parse let statements followed by a final expression. Existing bindings are not changed.
    /// The script has a 64 KiB input bound; generated nodes retain the graph's own budgets.</summary>
    public ShaderExpr<T> Compile<T>(string script, string file = "<expression>") where T : struct
    {
        var parser = new Parser(graph, values, resources, script, file);
        try
        {
            ShaderValue result = parser.Parse();
            if (graph.Node(result.NodeId).Type != ShaderTypes.Type<T>())
                throw parser.Error("SHADER_EXPRESSION_TYPE", "The result type does not match the requested ShaderExpr tag.");
            return new ShaderExpr<T>(graph, result.NodeId);
        }
        catch (ShaderBuildException error) when (!error.Diagnostic.Code.StartsWith("SHADER_EXPRESSION_", StringComparison.Ordinal))
        {
            throw new ShaderBuildException(error.Diagnostic with { Source = parser.Location, Hint = error.Diagnostic.Hint ?? "Discard this candidate graph and check the operation's types, meanings and bounds." });
        }
    }

    private sealed class Parser
    {
        private readonly ShaderGraphBuilder g;
        private readonly Dictionary<string, ShaderValue> vars;
        private readonly Dictionary<string, ShaderSampled2D> resources;
        private readonly string text, file;
        private int pos, line = 1, column = 1, tokenLine, tokenColumn, depth;
        private string token = "";
        private static readonly string[] builtins = ["abs", "floor", "frac", "min", "max", "clamp", "smoothstep", "saturate", "lerp", "exp", "pow", "sin", "cos", "sqrt", "log", "atan2", "dot", "float2", "float3", "float4", "sample"];
        internal Parser(ShaderGraphBuilder graph, Dictionary<string, ShaderValue> bindings, Dictionary<string, ShaderSampled2D> resourceBindings, string script, string sourceFile)
        {
            g = graph; vars = new(bindings, StringComparer.Ordinal); resources = resourceBindings;
            text = script ?? throw new ArgumentNullException(nameof(script)); file = sourceFile ?? throw new ArgumentNullException(nameof(sourceFile));
            if (text.Length > 65536) throw Error("SHADER_EXPRESSION_SYNTAX", "Expression input exceeds 65536 characters.");
            Next();
        }
        internal ShaderBuildException Error(string code, string message, string? actual = null, string? hint = null)
            => new(ShaderErrors.Diagnostic(code, message, source: new(file, Math.Max(1, tokenLine), Math.Max(1, tokenColumn)), actual: actual, hint: hint));
        internal ShaderSourceSpan Location => new(file, Math.Max(1, tokenLine), Math.Max(1, tokenColumn));
        private void Next()
        {
            while (pos < text.Length && char.IsWhiteSpace(text[pos])) Advance();
            tokenLine = line; tokenColumn = column;
            if (pos == text.Length) { token = ""; return; }
            int start = pos; char c = text[pos];
            if (char.IsAsciiLetter(c) || c == '_') { Advance(); while (pos < text.Length && (char.IsAsciiLetterOrDigit(text[pos]) || text[pos] == '_')) Advance(); }
            else if (char.IsAsciiDigit(c) || c == '.' && pos + 1 < text.Length && char.IsAsciiDigit(text[pos + 1]))
            {
                while (pos < text.Length && char.IsAsciiDigit(text[pos])) Advance();
                if (pos < text.Length && text[pos] == '.') { Advance(); while (pos < text.Length && char.IsAsciiDigit(text[pos])) Advance(); }
                if (pos < text.Length && text[pos] is 'e' or 'E') { Advance(); if (pos < text.Length && text[pos] is '+' or '-') Advance(); while (pos < text.Length && char.IsAsciiDigit(text[pos])) Advance(); }
                if (pos < text.Length && text[pos] is 'f' or 'F') Advance();
            }
            else { Advance(); if (pos < text.Length && ((c is '<' or '>' or '=' or '!') && text[pos] == '=' || c == '&' && text[pos] == '&' || c == '|' && text[pos] == '|')) Advance(); }
            token = text[start..pos];
        }
        private void Advance() { if (text[pos++] == '\n') { line++; column = 1; } else column++; }
        private bool Take(string value) { if (token != value) return false; Next(); return true; }
        private void Expect(string value) { if (!Take(value)) throw Error("SHADER_EXPRESSION_SYNTAX", "Expected '" + value + "'.", token, "Insert " + value + "."); }
        private ShaderSourceSpan Span() => new(file, tokenLine, tokenColumn);
        internal ShaderValue Parse()
        {
            while (Take("let"))
            {
                string name = token; if (!ShaderTypes.Identifier(name)) throw Error("SHADER_EXPRESSION_SYNTAX", "Expected a let identifier.", name);
                if (vars.ContainsKey(name) || resources.ContainsKey(name)) throw Error("SHADER_EXPRESSION_SYMBOL", "Name is already bound.", name);
                Next(); Expect("="); var value = Expression(); Expect(";"); vars.Add(name, value);
            }
            var result = Expression(); Take(";"); if (token != "") throw Error("SHADER_EXPRESSION_SYNTAX", "Unexpected trailing token.", token);
            return result;
        }
        private ShaderValue Expression(int minimum = 0)
        {
            if (++depth > 128) throw Error("SHADER_EXPRESSION_SYNTAX", "Expression nesting exceeds 128.", hint: "Split this expression into let bindings.");
            try { return ExpressionCore(minimum); } finally { depth--; }
        }
        private ShaderValue ExpressionCore(int minimum)
        {
            var left = Unary();
            while (true)
            {
                int precedence = token switch { "||" => 1, "&&" => 2, "==" or "!=" => 3, "<" or ">" or "<=" or ">=" => 4, "+" or "-" => 5, "*" or "/" => 6, _ => -1 };
                if (precedence < minimum) break;
                string op = token; var span = Span(); Next(); var right = Expression(precedence + 1);
                left = Binary(op, left, right, span);
            }
            if (minimum == 0 && Take("?")) { var a = Expression(); Expect(":"); var b = Expression(); left = Select(left, a, b); }
            return left;
        }
        private ShaderValue Unary()
        {
            if (Take("-")) { var v = Expression(7); return Binary("*", v, ShaderValue.From(g.Constant(-1f)), Span()); }
            if (Take("!")) return ShaderValue.From(g.Not(As<ShaderBool>(Expression(7))));
            var value = Primary();
            while (Take(".")) { string swizzle = token; var span = Span(); Next(); value = Swizzle(value, swizzle, span); }
            return value;
        }
        private ShaderValue Primary()
        {
            var span = Span();
            if (Take("(")) { var v = Expression(); Expect(")"); return v; }
            if (token == "true" || token == "false") { bool b = token == "true"; Next(); return ShaderValue.From(g.Constant(b, span)); }
            string name = token;
            if (float.TryParse(name.TrimEnd('f', 'F'), NumberStyles.Float, CultureInfo.InvariantCulture, out float number))
            { if (!float.IsFinite(number)) throw Error("SHADER_EXPRESSION_TYPE", "Literal must be finite.", name); Next(); return ShaderValue.From(g.Constant(number, span)); }
            if (name.Length == 0 || !(char.IsAsciiLetter(name[0]) || name[0] == '_') || name.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '_')) throw Error("SHADER_EXPRESSION_SYNTAX", "Expected an expression.", name);
            Next();
            if (Take("("))
            {
                if (name == "sample")
                {
                    string resource = token; if (!resources.TryGetValue(resource, out var binding)) throw Unknown(resource, resources.Keys);
                    Next(); Expect(","); var uv = Expression(); Expect(","); var lod = Expression(); Expect(")");
                    return ShaderValue.From(g.Sample(binding, As<ShaderFloat2>(uv), As<ShaderFloat>(lod), span));
                }
                var args = new List<ShaderValue>(); if (!Take(")")) { do { args.Add(Expression()); } while (Take(",")); Expect(")"); }
                return Call(name, args, span);
            }
            if (!vars.TryGetValue(name, out var result)) throw Unknown(name, vars.Keys.Concat(resources.Keys), span);
            return result;
        }
        private ShaderBuildException Unknown(string name, IEnumerable<string> candidates, ShaderSourceSpan? source = null)
        {
            var close = candidates.Concat(builtins).Distinct(StringComparer.Ordinal).OrderBy(x => Distance(name, x)).ThenBy(x => x, StringComparer.Ordinal).Take(3);
            return new(ShaderErrors.Diagnostic("SHADER_EXPRESSION_SYMBOL", "Unknown symbol.", source: source ?? Location, actual: name, hint: "Candidates: " + string.Join(", ", close)));
        }
        private static int Distance(string a, string b)
        {
            if (a.Length > 128 || b.Length > 128) return 256;
            var row = Enumerable.Range(0, b.Length + 1).ToArray();
            for (int i = 1; i <= a.Length; i++) { int diagonal = row[0]; row[0] = i; for (int j = 1; j <= b.Length; j++) { int old = row[j]; row[j] = Math.Min(Math.Min(row[j] + 1, row[j - 1] + 1), diagonal + (a[i - 1] == b[j - 1] ? 0 : 1)); diagonal = old; } }
            return row[b.Length];
        }
        private ShaderValueType Type(ShaderValue value) => g.Node(value.NodeId).Type;
        private ShaderExpr<T> As<T>(ShaderValue value) where T : struct
        {
            if (!ReferenceEquals(value.Builder, g) || Type(value) != ShaderTypes.Type<T>()) throw Error("SHADER_EXPRESSION_TYPE", "Expression type does not match operation.", Type(value).ToString(), "Use values with the required type and meaning.");
            return new(g, value.NodeId);
        }
        private ShaderValue Binary(string op, ShaderValue a, ShaderValue b, ShaderSourceSpan span)
        {
            if (op is "&&" or "||") return ShaderValue.From(op == "&&" ? g.And(As<ShaderBool>(a), As<ShaderBool>(b), span) : g.Or(As<ShaderBool>(a), As<ShaderBool>(b), span));
            if (op is "<" or ">" or "<=" or ">=" or "==" or "!=")
            {
                var x = As<ShaderFloat>(a); var y = As<ShaderFloat>(b);
                var comparison = op is "==" or "!=" ? g.Equal(x, y, span) : op is ">" or "<=" ? g.Less(y, x, span) : g.Less(x, y, span);
                return ShaderValue.From(op is "!=" or "<=" or ">=" ? g.Not(comparison, span) : comparison);
            }
            if (Type(a) != Type(b))
            {
                if (op == "*" && Type(b) == ShaderValueType.Float) return Scale(a, b, span);
                if (op == "*" && Type(a) == ShaderValueType.Float) return Scale(b, a, span);
                throw Error("SHADER_EXPRESSION_TYPE", "Arithmetic requires matching widths (except vector * scalar).", op);
            }
            return Type(a) switch { ShaderValueType.Float => Numeric<ShaderFloat>(op, a, b, span), ShaderValueType.Float2 => Numeric<ShaderFloat2>(op, a, b, span), ShaderValueType.Float3 => Numeric<ShaderFloat3>(op, a, b, span), ShaderValueType.Float4 => Numeric<ShaderFloat4>(op, a, b, span), _ => throw Error("SHADER_EXPRESSION_TYPE", "Numeric operands required.", op) };
        }
        private ShaderValue Numeric<T>(string op, ShaderValue a, ShaderValue b, ShaderSourceSpan s) where T : struct
        { var x = As<T>(a); var y = As<T>(b); return ShaderValue.From(op switch { "+" => g.Add(x, y, s), "-" => g.Subtract(x, y, s), "*" => g.Multiply(x, y, s), "/" => g.Divide(x, y, s), "min" => g.Min(x, y, s), "max" => g.Max(x, y, s), _ => throw Error("SHADER_EXPRESSION_SYMBOL", "Unsupported operator.", op) }); }
        private ShaderValue Scale(ShaderValue a, ShaderValue b, ShaderSourceSpan s) => Type(a) switch
        { ShaderValueType.Float2 => ShaderValue.From(g.Scale(As<ShaderFloat2>(a), As<ShaderFloat>(b), s)), ShaderValueType.Float3 => ShaderValue.From(g.Scale(As<ShaderFloat3>(a), As<ShaderFloat>(b), s)), ShaderValueType.Float4 => ShaderValue.From(g.Scale(As<ShaderFloat4>(a), As<ShaderFloat>(b), s)), _ => throw Error("SHADER_EXPRESSION_TYPE", "Vector required for scalar scaling.") };
        private ShaderValue Select(ShaderValue condition, ShaderValue a, ShaderValue b) => Type(a) switch
        { ShaderValueType.Float => ShaderValue.From(g.Select(As<ShaderBool>(condition), As<ShaderFloat>(a), As<ShaderFloat>(b))), ShaderValueType.Float2 => ShaderValue.From(g.Select(As<ShaderBool>(condition), As<ShaderFloat2>(a), As<ShaderFloat2>(b))), ShaderValueType.Float3 => ShaderValue.From(g.Select(As<ShaderBool>(condition), As<ShaderFloat3>(a), As<ShaderFloat3>(b))), ShaderValueType.Float4 => ShaderValue.From(g.Select(As<ShaderBool>(condition), As<ShaderFloat4>(a), As<ShaderFloat4>(b))), _ => throw Error("SHADER_EXPRESSION_TYPE", "Select requires numeric branches.") };
        private ShaderValue Swizzle(ShaderValue v, string mask, ShaderSourceSpan span)
        {
            int[] indices = mask.Select(c => "xyzw".IndexOf(c)).ToArray();
            if (indices.Length is < 1 or > 4 || indices.Any(i => i < 0)) throw Error("SHADER_EXPRESSION_SYNTAX", "Swizzle uses one to four xyzw components.", mask);
            return (Type(v), indices.Length) switch
            {
                (ShaderValueType.Float2, 1) => ShaderValue.From(g.Components<ShaderFloat>(As<ShaderFloat2>(v), indices)), (ShaderValueType.Float2, 2) => ShaderValue.From(g.Components<ShaderFloat2>(As<ShaderFloat2>(v), indices)), (ShaderValueType.Float2, 3) => ShaderValue.From(g.Components<ShaderFloat3>(As<ShaderFloat2>(v), indices)), (ShaderValueType.Float2, 4) => ShaderValue.From(g.Components<ShaderFloat4>(As<ShaderFloat2>(v), indices)),
                (ShaderValueType.Float3, 1) => ShaderValue.From(g.Components<ShaderFloat>(As<ShaderFloat3>(v), indices)), (ShaderValueType.Float3, 2) => ShaderValue.From(g.Components<ShaderFloat2>(As<ShaderFloat3>(v), indices)), (ShaderValueType.Float3, 3) => ShaderValue.From(g.Components<ShaderFloat3>(As<ShaderFloat3>(v), indices)), (ShaderValueType.Float3, 4) => ShaderValue.From(g.Components<ShaderFloat4>(As<ShaderFloat3>(v), indices)),
                (ShaderValueType.Float4, 1) => ShaderValue.From(g.Components<ShaderFloat>(As<ShaderFloat4>(v), indices)), (ShaderValueType.Float4, 2) => ShaderValue.From(g.Components<ShaderFloat2>(As<ShaderFloat4>(v), indices)), (ShaderValueType.Float4, 3) => ShaderValue.From(g.Components<ShaderFloat3>(As<ShaderFloat4>(v), indices)), (ShaderValueType.Float4, 4) => ShaderValue.From(g.Components<ShaderFloat4>(As<ShaderFloat4>(v), indices)), _ => throw Error("SHADER_EXPRESSION_TYPE", "Swizzle requires a numeric vector.", mask)
            };
        }
        private ShaderValue Call(string name, List<ShaderValue> a, ShaderSourceSpan s)
        {
            if (name is "float2" or "float3" or "float4")
            {
                int n = name[^1] - '0'; if (a.Count != n) throw Error("SHADER_EXPRESSION_TYPE", "Vector constructor requires scalar components.", name);
                var x = a.Select(As<ShaderFloat>).ToArray();
                return n switch { 2 => ShaderValue.From(g.Vector2(x[0], x[1], s)), 3 => ShaderValue.From(g.Vector3(x[0], x[1], x[2], s)), _ => ShaderValue.From(g.Vector4(x[0], x[1], x[2], x[3], s)) };
            }
            int count = name switch { "abs" or "floor" or "frac" or "saturate" or "exp" or "sin" or "cos" or "sqrt" or "log" => 1, "min" or "max" or "pow" or "atan2" or "dot" => 2, "clamp" or "smoothstep" or "lerp" => 3, _ => -1 };
            if (count < 0) throw Unknown(name, vars.Keys);
            if (a.Count != count) throw Error("SHADER_EXPRESSION_TYPE", "Incorrect builtin argument count.", name, "Expected " + count + " arguments.");
            if (name == "dot") return ShaderValue.From(g.Dot(As<ShaderFloat3>(a[0]), As<ShaderFloat3>(a[1]), s));
            if (name is "min" or "max") return Binary(name, a[0], a[1], s);
            return Type(a[0]) switch { ShaderValueType.Float => Builtin<ShaderFloat>(name, a, s), ShaderValueType.Float2 => Builtin<ShaderFloat2>(name, a, s), ShaderValueType.Float3 => Builtin<ShaderFloat3>(name, a, s), ShaderValueType.Float4 => Builtin<ShaderFloat4>(name, a, s), _ => throw Error("SHADER_EXPRESSION_TYPE", "Numeric argument required.", name) };
        }
        private ShaderValue Builtin<T>(string name, List<ShaderValue> a, ShaderSourceSpan s) where T : struct
        {
            var x = As<T>(a[0]);
            return ShaderValue.From(name switch { "abs" => g.Abs(x, s), "floor" => g.Floor(x, s), "frac" => g.Frac(x, s), "saturate" => g.Saturate(x, s), "exp" => g.Exp(x, s), "sin" => g.Sin(x, s), "cos" => g.Cos(x, s), "sqrt" => g.Sqrt(x, s), "log" => g.Log(x, s), "atan2" => g.Atan2(x, As<T>(a[1]), s), "pow" => g.Pow(x, As<ShaderFloat>(a[1]), s), "clamp" => g.Clamp(x, As<T>(a[1]), As<T>(a[2]), s), "smoothstep" => g.Smoothstep(x, As<T>(a[1]), As<T>(a[2]), s), "lerp" => g.Lerp(x, As<T>(a[1]), As<ShaderFloat>(a[2]), s), _ => throw Error("SHADER_EXPRESSION_SYMBOL", "Unsupported builtin.", name) });
        }
    }
}
