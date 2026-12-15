namespace Engine.Rendering;

internal static partial class ShaderGlslSyntax
{
    private sealed class Preprocessor(string file, bool vertex, bool allowInclude, bool three)
    {
        private sealed record Macro(string[]? Parameters, Token[] Replacement);
        private sealed record Expansion(string Name, Expansion? Parent, int Depth);
        private sealed record ConditionalSection(Token Start, bool ParentActive, bool Taken, bool Active, bool HadElse);
        private readonly Dictionary<string, Macro> macros = new(StringComparer.Ordinal);
        private readonly Stack<ConditionalSection> sections = new();
        private readonly List<Token> pending = [];
        private readonly List<Token> output = [];
        private long expansionSteps;

        private bool Active => sections.Count == 0 || sections.Peek().Active;

        internal static bool IsInclude(string source)
        {
            var (command, body) = SplitIdentifier(source);
            return command == "include" && body.TrimStart().StartsWith('<');
        }

        internal static bool ExtendedDirective(string source)
        {
            var (command, body) = SplitIdentifier(source);
            if (command is "if" or "ifdef" or "ifndef" or "elif" or "else" or "endif" or "undef") return true;
            if (command != "define") return false;
            var (name, rest) = SplitIdentifier(body.TrimStart());
            return name.Length != 0 && (rest.StartsWith('(') || rest.Trim().Length == 0 || source.EndsWith('\\'));
        }

        internal void Token(Token token)
        {
            if (Active) pending.Add(token);
        }

        internal List<Token> Finish()
        {
            Flush();
            if (sections.TryPeek(out var section))
                throw Syntax(section.Start, "Conditional directive requires #endif.");
            return output;
        }

        private void Flush()
        {
            foreach (var token in Expand(pending, null))
            {
                ValidateToken(token, vertex);
                Emit(token);
            }
            pending.Clear();
        }

        private void Emit(Token token)
        {
            if (output.Count == TokenLimit) throw Syntax(token, "Expanded GLSL exceeds the token budget.");
            output.Add(token);
        }

        internal void Directive(string source, ShaderSourceSpan span)
        {
            Flush();
            var (command, body) = SplitIdentifier(source);
            string argument = body.TrimStart();
            var at = new Token("#" + command, span);
            if (command is "if" or "ifdef" or "ifndef")
            {
                if (sections.Count == 128) throw Syntax(at, "Conditional directive nesting exceeds 128.");
                bool parent = Active;
                bool enabled = parent && (command == "if" ? Condition(argument, at)
                    : macros.ContainsKey(OneIdentifier(argument, at)) == (command == "ifdef"));
                sections.Push(new(at, parent, enabled, enabled, false));
                return;
            }
            if (command is "elif" or "else" or "endif")
            {
                if (!sections.TryPop(out var section)) throw Syntax(at, "No matching #if directive.");
                if (command == "endif" || command == "else")
                    if (Tokens(argument, at).Length != 0) throw Syntax(at, "Unexpected tokens after the directive.");
                if (command == "endif") return;
                if (section.HadElse) throw Syntax(at, "A conditional group permits one final #else.");
                bool enabled = section.ParentActive && !section.Taken && (command == "else" || Condition(argument, at));
                sections.Push(section with { Active = enabled, Taken = section.Taken || enabled, HadElse = command == "else" });
                return;
            }
            if (!Active) return;
            switch (command)
            {
                case "version": return;
                case "define": Define(argument, at); return;
                case "undef": macros.Remove(OneIdentifier(argument, at)); return;
                case "include" when allowInclude:
                    const string supported = "\"" + ShaderGlslLibrary.Path + "\"";
                    argument = argument.Split("//", 2, StringSplitOptions.None)[0].Trim();
                    if (three && argument.StartsWith('<'))
                    {
                        if (argument != "<common>")
                            throw Error("SHADER_GLSL_INCLUDE", new(argument, span), $"Three GLSL chunk {argument} is unsupported.",
                                "Use <common> or supply your own GLSL definitions.");
                        IncludeThreeCommon(at);
                        return;
                    }
                    if (argument != supported)
                        throw Error("SHADER_GLSL_INCLUDE", new(argument, span), "Unknown GLSL include.", "Available include: " + supported);
                    Emit(new(ShaderGlslLibrary.Path, span));
                    return;
                default: throw UnsupportedError(at);
            }
        }

        private void IncludeThreeCommon(Token at)
        {
            Define("PI 3.141592653589793", at);
            Define("PI2 (2.0 * PI)", at);
            Define("PI_HALF (0.5 * PI)", at);
            Define("RECIPROCAL_PI (1.0 / PI)", at);
            Define("RECIPROCAL_PI2 (1.0 / PI2)", at);
            Define("EPSILON 0.000001", at);
            if (!macros.ContainsKey("saturate")) Define("saturate(x) clamp(x, 0.0, 1.0)", at);
            const string powers = """
                float pow2(float n) { return n * n; }
                float pow3(float n) { return pow2(n) * n; }
                float pow4(float n) { return pow2(pow2(n)); }
                """;
            foreach (var token in Tokens(powers, at)) Emit(token);
        }

        private void Define(string argument, Token at)
        {
            var (name, rest) = SplitIdentifier(argument);
            if (!ShaderTypes.Identifier(name)) throw Syntax(at, "Macro definition requires an identifier.");
            var tokens = Tokens(rest, at);
            string[]? parameters = null;
            int start = 0;
            if (rest.StartsWith('('))
            {
                var list = new List<string>();
                start = 1;
                if (start < tokens.Length && tokens[start].Text != ")")
                {
                    while (true)
                    {
                        if (start >= tokens.Length || !ShaderTypes.Identifier(tokens[start].Text) || list.Contains(tokens[start].Text))
                            throw Syntax(at, "Function macro parameters must be distinct identifiers.");
                        list.Add(tokens[start++].Text);
                        if (start >= tokens.Length || tokens[start].Text != ",") break;
                        start++;
                    }
                }
                if (start >= tokens.Length || tokens[start++].Text != ")") throw Syntax(at, "Expected ')' after macro parameters.");
                parameters = list.ToArray();
            }
            var replacement = tokens[start..];
            if (replacement.Any(token => token.Text == "#"))
                throw Error("SHADER_GLSL_UNSUPPORTED", new(name, at.Span), "GLSL macro token pasting and stringification are unsupported.",
                    "Use complete identifiers or a GLSL function in the replacement.");
            if (!macros.TryAdd(name, new(parameters, replacement)))
                throw Error("SHADER_GLSL_SYMBOL", new(name, at.Span), "Duplicate macro name.", "Use #undef before changing a macro.");
        }

        private Token[] Tokens(string source, Token at)
            => Lex(source, file, vertex, raw: true).SkipLast(1).Select(t => t with { Span = at.Span }).ToArray();

        private string OneIdentifier(string source, Token at)
        {
            var tokens = Tokens(source, at);
            if (tokens is [var id] && ShaderTypes.Identifier(id.Text)) return id.Text;
            throw Syntax(at, "Expected a single macro identifier.");
        }

        private static (string Identifier, string Remainder) SplitIdentifier(string text)
        {
            int end = 0;
            while (end < text.Length && (char.IsAsciiLetterOrDigit(text[end]) || text[end] == '_')) end++;
            return (text[..end], text[end..]);
        }

        private List<Token> Expand(IReadOnlyList<Token> tokens, Expansion? parent, int argumentDepth = 0)
        {
            var result = new List<Token>();
            var input = new LinkedList<(Token Token, Expansion? Path)>(tokens.Select(token => (token, parent)));
            while (input.First is { } head)
            {
                var (token, path) = head.Value;
                input.RemoveFirst();
                if (++expansionSteps > 16L * TokenLimit || result.Count > TokenLimit)
                    throw Syntax(token, "GLSL macro expansion exceeds the token budget.");
                if (!macros.TryGetValue(token.Text, out var macro)
                    || macro.Parameters is not null && input.First?.Value.Token.Text != "(")
                {
                    result.Add(token);
                    continue;
                }
                for (var previous = path; previous is not null; previous = previous.Parent)
                    if (previous.Name == token.Text) throw Syntax(token, "Recursive GLSL macro expansion.");
                var expansion = new Expansion(token.Text, path, (path?.Depth ?? 0) + 1);
                if (expansion.Depth + argumentDepth > 128) throw Syntax(token, "GLSL macro expansion nesting exceeds 128.");
                var arguments = macro.Parameters is null ? [] : Arguments(input, macro.Parameters.Length, token);
                var replacements = new Dictionary<string, List<Token>>(StringComparer.Ordinal);
                for (int i = macro.Replacement.Length - 1; i >= 0; i--)
                {
                    var replacement = macro.Replacement[i];
                    int parameter = macro.Parameters is null ? -1 : Array.IndexOf(macro.Parameters, replacement.Text);
                    if (parameter < 0)
                        input.AddFirst((replacement with { Span = token.Span }, expansion));
                    else
                    {
                        if (!replacements.TryGetValue(replacement.Text, out var argument))
                        {
                            argument = Expand(arguments[parameter], path, argumentDepth + 1);
                            replacements.Add(replacement.Text, argument);
                        }
                        for (int j = argument.Count - 1; j >= 0; j--) input.AddFirst((argument[j], expansion));
                    }
                    if (input.Count > TokenLimit) throw Syntax(token, "Expanded GLSL exceeds the token budget.");
                }
            }
            return result;
        }

        private static List<Token>[] Arguments(LinkedList<(Token Token, Expansion? Path)> input, int arity, Token at)
        {
            var arguments = new List<List<Token>>();
            var argument = new List<Token>();
            input.RemoveFirst();
            int depth = 0;
            while (input.First is { } head)
            {
                var token = head.Value.Token;
                input.RemoveFirst();
                if (depth == 0 && token.Text == ")")
                {
                    if (argument.Count > 0 || arguments.Count > 0 || arity > 0) arguments.Add(argument);
                    if (arguments.Count != arity) throw Syntax(at, "Function macro argument count differs from its definition.");
                    return arguments.ToArray();
                }
                if (depth == 0 && token.Text == ",")
                {
                    arguments.Add(argument);
                    argument = [];
                    continue;
                }
                if (token.Text == "(") depth++;
                if (token.Text == ")") depth--;
                argument.Add(token);
            }
            throw Syntax(at, "Function macro invocation requires a closing ')'.");
        }

        private bool Condition(string source, Token at)
        {
            var raw = Tokens(source, at);
            var expression = new List<Token>();
            for (int i = 0; i < raw.Length; i++)
            {
                if (raw[i].Text != "defined") { expression.Add(raw[i]); continue; }
                bool parentheses = ++i < raw.Length && raw[i].Text == "(";
                if (parentheses) i++;
                if (i >= raw.Length || !ShaderTypes.Identifier(raw[i].Text)) throw Syntax(at, "defined requires a macro identifier.");
                expression.Add(new(macros.ContainsKey(raw[i].Text) ? "1" : "0", at.Span));
                if (parentheses && (++i >= raw.Length || raw[i].Text != ")")) throw Syntax(at, "defined requires a closing ')'.");
            }
            return new ConditionExpression(Expand(expression, null), at).Evaluate();
        }

        private static ShaderBuildException Syntax(Token at, string message)
            => Error("SHADER_GLSL_SYNTAX", at, message, "Check GLSL preprocessor syntax and expansion limits.");

        private sealed class ConditionExpression(List<Token> tokens, Token at)
        {
            private int position;
            private int depth;
            private string Current => position < tokens.Count ? tokens[position].Text : "";

            internal bool Evaluate()
            {
                int result = Parse(0, true);
                if (position != tokens.Count) throw Syntax(at, "Unexpected token in conditional expression.");
                return result != 0;
            }

            private int Parse(int minimum, bool evaluate)
            {
                if (++depth > 128) throw Syntax(at, "Conditional expression nesting exceeds 128.");
                int left = Prefix(evaluate);
                while (Precedence(Current) is var precedence && precedence >= minimum)
                {
                    string operation = Current;
                    position++;
                    bool rightActive = evaluate && (operation != "&&" || left != 0) && (operation != "||" || left == 0);
                    int right = Parse(precedence + 1, rightActive);
                    if (evaluate) left = Binary(operation, left, right);
                }
                if (minimum == 0 && Current == "?")
                {
                    position++;
                    int yes = Parse(0, evaluate && left != 0);
                    if (Current != ":") throw Syntax(at, "Conditional expression requires ':'.");
                    position++;
                    int no = Parse(0, evaluate && left == 0);
                    left = left != 0 ? yes : no;
                }
                depth--;
                return left;
            }

            private int Prefix(bool evaluate)
            {
                string token = Current;
                position++;
                if (token == "(")
                {
                    int value = Parse(0, evaluate);
                    if (Current != ")") throw Syntax(at, "Conditional expression requires ')'.");
                    position++;
                    return value;
                }
                if (token is "+" or "-" or "!" or "~")
                {
                    int operand = Parse(11, evaluate);
                    return token switch { "-" => unchecked(-operand), "!" => Truth(operand == 0), "~" => ~operand, _ => operand };
                }
                if (TryBitLiteral(token, out uint value32)) return unchecked((int)value32);
                if (ShaderTypes.Identifier(token)) return 0;
                throw Syntax(at, "Conditional expression requires an integer or macro identifier.");
            }

            private static int Truth(bool value) => value ? 1 : 0;

            private int Binary(string operation, int left, int right)
            {
                if (operation is "/" or "%" && (right == 0 || left == int.MinValue && right == -1))
                    throw Syntax(at, "Conditional expression contains an invalid integer division.");
                return operation switch
                {
                    "+" => unchecked(left + right), "-" => unchecked(left - right), "*" => unchecked(left * right),
                    "/" => left / right, "%" => left % right, "<<" => left << right, ">>" => left >> right,
                    "<" => Truth(left < right), ">" => Truth(left > right), "<=" => Truth(left <= right), ">=" => Truth(left >= right),
                    "==" => Truth(left == right), "!=" => Truth(left != right), "&" => left & right, "|" => left | right, "^" => left ^ right,
                    "&&" => Truth(left != 0 && right != 0), "||" => Truth(left != 0 || right != 0),
                    _ => throw new InvalidOperationException()
                };
            }
        }
    }

    private static int Precedence(string operation) => operation switch
    {
        "||" => 1, "&&" => 2, "|" => 3, "^" => 4, "&" => 5,
        "==" or "!=" => 6, "<" or ">" or "<=" or ">=" => 7, "<<" or ">>" => 8,
        "+" or "-" => 9, "*" or "/" or "%" => 10, _ => -1
    };
}
