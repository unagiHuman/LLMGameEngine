using System.Globalization;

namespace Engine.Rendering;

// Syntax only. Lowering and ownership checks use the ordinary typed graph; no backend source is passed through.
internal static partial class ShaderGlslSyntax
{
    internal readonly record struct Token(string Text, ShaderSourceSpan Span);
    internal abstract record Expression(ShaderSourceSpan Span);
    internal sealed record Literal(Token Value) : Expression(Value.Span);
    internal sealed record Name(Token Value) : Expression(Value.Span);
    internal sealed record Unary(Token Operator, Expression Value) : Expression(Operator.Span);
    internal sealed record Postfix(Token Operator, Expression Value) : Expression(Operator.Span);
    internal sealed record Binary(Token Operator, Expression Left, Expression Right) : Expression(Operator.Span);
    internal sealed record Conditional(Token Operator, Expression Condition, Expression Yes, Expression No) : Expression(Operator.Span);
    internal sealed record Call(Token Identifier, Expression[] Arguments) : Expression(Identifier.Span);
    internal sealed record Member(Token Identifier, Expression Target) : Expression(Identifier.Span);
    internal sealed record Subscript(Token Open, Expression Target, Expression Index) : Expression(Open.Span);
    internal abstract record Statement(ShaderSourceSpan Span);
    internal sealed record Block(Token Open, Statement[] Statements) : Statement(Open.Span);
    internal sealed record Sequence(Token Origin, Statement[] Statements) : Statement(Origin.Span);
    internal sealed record Variable(Token Type, Token Identifier, Expression? Initial, bool Constant = false) : Statement(Type.Span);
    internal sealed record Assignment(Token Operator, Expression Target, Expression Value) : Statement(Operator.Span);
    internal sealed record ExpressionStatement(Expression Value) : Statement(Value.Span);
    internal sealed record If(Token Keyword, Expression Condition, Statement Yes, Statement? No) : Statement(Keyword.Span);
    internal sealed record For(Token Keyword, Statement Initial, Expression Condition, Statement Increment, Statement Body) : Statement(Keyword.Span);
    internal sealed record While(Token Keyword, Expression Condition, Statement Body, bool TestAfterBody) : Statement(Keyword.Span);
    internal sealed record Jump(Token Keyword, Expression? Value) : Statement(Keyword.Span);
    internal sealed record Discard(Token Keyword) : Statement(Keyword.Span);
    internal sealed record Declaration(Token Qualifier, Token Type, Token Identifier, Expression? Initial = null)
    {
        internal int? OutputLocation { get; init; }
        internal bool Flat { get; init; }
        internal bool Centroid { get; init; }
    }
    internal sealed record Parameter(Token Qualifier, Token Type, Token Identifier);
    internal sealed record Structure(Token Identifier, (Token Type, Token Identifier)[] Fields);
    internal sealed record Function(Token Type, Token Identifier, Parameter[] Parameters, Block Body)
    {
        internal bool Library { get; init; }
    }
    internal sealed record Unit(Declaration[] Declarations, Function[] Functions)
    {
        internal int TokenCount { get; init; }
        internal ShaderSourceSpan? FragmentDepthSource { get; init; }
        internal ShaderSourceSpan? LegacyFragmentColorSource { get; init; }
        internal bool HasDiscard { get; init; }
        internal string[] DerivedPostInputs { get; init; } = [];
        internal Structure[] Structures { get; init; } = [];
    }

    private static readonly HashSet<string> types = new(StringComparer.Ordinal)
        { "void", "float", "vec2", "vec3", "vec4", "bool", "int", "ivec2", "ivec3", "ivec4", "uint", "uvec2", "uvec3", "uvec4", "bvec2", "bvec3", "bvec4", "mat2", "mat3", "mat4", "sampler2D", "sampler2DShadow", "samplerCube", "sampler2DArray", "sampler3D" };
    private static readonly HashSet<string> unsupported = new(StringComparer.Ordinal)
        { "iFrame", "iMouse" };
    internal const int MaximumArrayLength = 16;
    internal static int TokenLimit => Three.THREE.CurrentDataBudget is { } budget
        ? (int)Math.Min(Array.MaxLength, budget.NativeBytes / System.Runtime.CompilerServices.Unsafe.SizeOf<Token>())
        : 65536;
    // The complete linked block, including non-array parameters, is checked by Vulkan.
    internal static int MaximumUniformArraySlots => Three.THREE.CurrentLimits is { } limits
        ? (int)(limits.UniformBytes / 16)
        : Three.THREE.CurrentDataBudget is { } policy ? (int)Math.Min(int.MaxValue / 16, policy.InputBytes / 16) : 256;
    internal static int MaximumUniformArrayLength(string elementType) => MaximumUniformArraySlots / (elementType switch
    {
        "mat4" => 4, "mat3" => 3, "mat2" => 2, _ => 1
    });
    internal static bool MatrixType(string type) => type is "mat2" or "mat3" or "mat4";
    internal static bool ArrayType(string type, out string element, out int length)
    {
        int bracket = type.IndexOf('[');
        if (bracket >= 0 && type.EndsWith(']') && int.TryParse(type.AsSpan(bracket + 1, type.Length - bracket - 2), NumberStyles.None, CultureInfo.InvariantCulture, out length))
        { element = type[..bracket]; return true; }
        length = 0; element = ""; return false;
    }
    private static bool Unsupported(string text) => unsupported.Contains(text) || text.StartsWith("iChannel", StringComparison.Ordinal)
        && text.Length > 8 && text != "iChannel0";
    private static ShaderBuildException Error(string code, Token at, string message, string? hint = null)
        => new(ShaderErrors.Diagnostic(code, message, source: at.Span, actual: at.Text, hint: hint));
    private static ShaderBuildException UnsupportedError(Token at)
        => Error("SHADER_GLSL_UNSUPPORTED", at, "Unsupported GLSL construct: " + at.Text,
            "Use the documented GLSL subset and explicit bound inputs.");

    internal static Unit Parse(string source, string file,bool vertex=false,bool linkedMaterial=false,bool three=false)
    {
        ArgumentNullException.ThrowIfNull(source); ArgumentNullException.ThrowIfNull(file);
        long characters = Three.THREE.CurrentDataBudget?.NativeBytes / sizeof(char) ?? 65536;
        if (source.Length > characters) throw Error("SHADER_GLSL_SYNTAX", new("", new(file,1,1)), $"GLSL source exceeds {characters} characters.");
        var tokens = Lex(source, file, vertex, three: three);
        return new Parser(tokens, vertex || linkedMaterial, three).Parse() with
        {
            TokenCount = tokens.Count - 1,
            FragmentDepthSource = tokens.FirstOrDefault(token => token.Text == "gl_FragDepth").Span,
            LegacyFragmentColorSource = tokens.FirstOrDefault(token => token.Text == "gl_FragColor").Span,
            HasDiscard = tokens.Any(token => token.Text == "discard"),
            DerivedPostInputs = tokens.Where(token => token.Text is "fragCoord" or "iResolution" or "cameraPosition")
                .Select(token => token.Text).Distinct(StringComparer.Ordinal).ToArray()
        };
    }

    private static List<Token> Lex(string source, string file,bool vertex=false,bool allowInclude=true,
        Preprocessor? preprocessor=null,bool raw=false,bool three=false)
    {
        var tokens = new List<Token>(); var macros = new Dictionary<string, List<Token>>(StringComparer.Ordinal);
        int p=0, line=1, col=1; bool lineStart=true;
        void Advance() { if(source[p++]=='\n'){line++;col=1;lineStart=true;}else col++; }
        void Append(Token token, HashSet<string>? expanding=null)
        {
            if (macros.TryGetValue(token.Text,out var replacement))
            {
                expanding ??= new(StringComparer.Ordinal);
                if(!expanding.Add(token.Text)) throw UnsupportedError(token);
                foreach(var part in replacement) Append(part with { Span=token.Span },expanding);
                expanding.Remove(token.Text);
            }
            else tokens.Add(token);
            if(tokens.Count>TokenLimit)throw Error("SHADER_GLSL_SYNTAX",token,"Expanded GLSL exceeds the token budget.");
        }
        while(p<source.Length)
        {
            char c=source[p];
            if(char.IsWhiteSpace(c)){Advance();continue;}
            int start=p, startLine=line, startColumn=col; var span=new ShaderSourceSpan(file,line,col);
            if(c=='/'&&p+1<source.Length&&source[p+1]=='/') {while(p<source.Length&&source[p]!='\n')Advance();continue;}
            if(c=='/'&&p+1<source.Length&&source[p+1]=='*')
            {
                Advance();Advance();bool closed=false;
                while(p<source.Length){if(source[p]=='*'&&p+1<source.Length&&source[p+1]=='/'){Advance();Advance();closed=true;break;}Advance();}
                if(!closed)throw Error("SHADER_GLSL_SYNTAX",new("/*",span),"Unterminated comment.");continue;
            }
            if(c=='#'&&lineStart&&!raw)
            {
                while(p<source.Length&&source[p]!='\n')Advance();
                string directive=source[(start+1)..p].Trim();
                if (preprocessor is null && (Preprocessor.ExtendedDirective(directive) || three && Preprocessor.IsInclude(directive)))
                    return Lex(source, file, vertex, allowInclude, new Preprocessor(file, vertex, allowInclude, three), three: three);
                if (preprocessor is not null)
                {
                    while (directive.EndsWith('\\') && p < source.Length)
                    {
                        Advance();
                        int rest = p;
                        while (p < source.Length && source[p] != '\n') Advance();
                        directive = directive[..^1] + source[rest..p].TrimEnd();
                    }
                    preprocessor.Directive(directive, span);
                    continue;
                }
                if(directive.StartsWith("version ",StringComparison.Ordinal))continue;
                if (allowInclude && (directive == "include"
                    || (directive.StartsWith("include", StringComparison.Ordinal) && char.IsWhiteSpace(directive[7]))))
                {
                    string argument = directive[7..].Split("//", 2, StringSplitOptions.None)[0].Trim();
                    const string supported = "\"" + ShaderGlslLibrary.Path + "\"";
                    if (argument != supported)
                        throw Error("SHADER_GLSL_INCLUDE", new(argument, span), "Unknown GLSL include.",
                            "Available include: " + supported);
                    Append(new(ShaderGlslLibrary.Path, span));
                    continue;
                }
                if(!directive.StartsWith("define ",StringComparison.Ordinal))throw UnsupportedError(new("#"+directive.Split(' ',2)[0],span));
                string body=directive[7..].TrimStart();int i=0;
                while(i<body.Length&&(char.IsAsciiLetterOrDigit(body[i])||body[i]=='_'))i++;
                string name=body[..i];
                if(!ShaderTypes.Identifier(name)||i==body.Length)throw Error("SHADER_GLSL_SYNTAX",new(name,span),"Object-like define requires a name and value.");
                if(body[i]=='(')throw UnsupportedError(new("function macro",span));
                if(macros.ContainsKey(name))throw Error("SHADER_GLSL_SYMBOL",new(name,span),"Duplicate macro name.");
                var replacement=Lex(body[i..],file,vertex,allowInclude:false);replacement.RemoveAt(replacement.Count-1);macros.Add(name,replacement);continue;
            }
            lineStart=false;
            if(char.IsAsciiLetter(c)||c=='_') {Advance();while(p<source.Length&&(char.IsAsciiLetterOrDigit(source[p])||source[p]=='_'))Advance();}
            else if(char.IsAsciiDigit(c)||c=='.'&&p+1<source.Length&&char.IsAsciiDigit(source[p+1]))
            {
                if (c == '0' && p + 1 < source.Length && source[p + 1] is 'x' or 'X')
                {
                    Advance(); Advance();
                    while (p < source.Length && char.IsAsciiHexDigit(source[p])) Advance();
                    if (p < source.Length && source[p] is 'u' or 'U') Advance();
                }
                else
                {
                    while(p<source.Length&&char.IsAsciiDigit(source[p]))Advance();
                    if(p<source.Length&&source[p]=='.'){Advance();while(p<source.Length&&char.IsAsciiDigit(source[p]))Advance();}
                    if(p<source.Length&&source[p] is 'e' or 'E'){Advance();if(p<source.Length&&source[p] is '+' or '-')Advance();while(p<source.Length&&char.IsAsciiDigit(source[p]))Advance();}
                    if(p<source.Length&&source[p] is 'f' or 'F' or 'u' or 'U')Advance();
                }
            }
            else
            {
                Advance();
                if (p < source.Length && c == source[p] && c is '<' or '>')
                {
                    Advance();
                    if (p < source.Length && source[p] == '=') Advance();
                }
                else if(p<source.Length&&((c is '<' or '>' or '=' or '!' or '+' or '-' or '*' or '/' or '%' or '&' or '|' or '^' && source[p]=='=')
                    || c==source[p]&&c is '+' or '-' or '&' or '|'))Advance();
            }
            var token=new Token(source[start..p],new(file,startLine,startColumn));
            if (raw) tokens.Add(token);
            else if (preprocessor is not null) preprocessor.Token(token);
            else
            {
                ValidateToken(token, vertex);
                Append(token);
            }
        }
        if (preprocessor is not null) tokens = preprocessor.Finish();
        tokens.Add(new("",new(file,line,col)));return tokens;
    }

    private static void ValidateToken(Token token, bool vertex)
    {
        if (Unsupported(token.Text))
            throw UnsupportedError(token);
    }

    internal static bool IsBitLiteral(string text) => text.EndsWith('u') || text.EndsWith('U') || text.StartsWith("0x", StringComparison.OrdinalIgnoreCase);

    internal static bool TryBitLiteral(string text, out uint value)
    {
        text = text.TrimEnd('u', 'U');
        return text.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            ? uint.TryParse(text.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out value)
            : uint.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }

    private sealed class Parser(List<Token> tokens,bool varyingContract,bool three)
    {
        private int p, depth;
        private readonly HashSet<string> structureNames = new(StringComparer.Ordinal);
        private Token Current => tokens[Math.Min(p,tokens.Count-1)];
        private Token Next(){var t=Current;if(p<tokens.Count-1)p++;return t;}
        private bool Take(string text){if(Current.Text!=text)return false;Next();return true;}
        private Token Expect(string text){if(Current.Text!=text)throw Error("SHADER_GLSL_SYNTAX",Current,"Expected '"+text+"'.");return Next();}
        private Token Identifier(){var t=Current;if(t.Text.Length is <1 or >64 || !(char.IsAsciiLetter(t.Text[0]) || t.Text[0]=='_') || t.Text.Any(c=>!char.IsAsciiLetterOrDigit(c) && c!='_'))throw Error("SHADER_GLSL_SYNTAX",t,"Expected an identifier.");return Next();}
        private bool KnownType(string name) => types.Contains(name) || structureNames.Contains(name);
        private Token Type(){var t=Current;if(!KnownType(t.Text))throw Error("SHADER_GLSL_TYPE",t,"Expected a supported GLSL type.");return Next();}
        private Token ArraySuffix(Token type, bool uniform = false)
        {
            if (!Take("[")) return type;
            var bound = Current;
            int maximum = uniform ? MaximumUniformArrayLength(type.Text) : MaximumArrayLength;
            if (!int.TryParse(bound.Text, NumberStyles.None, CultureInfo.InvariantCulture, out int length) || length < 1 || length > maximum)
                throw uniform
                    ? Error("SHADER_GLSL_ARRAY_BOUND", bound, $"A uniform {type.Text} array size must be a decimal integer in 1..{maximum} ({MaximumUniformArraySlots} 16-byte uniform slots).",
                        "Split the uniform array, or put larger tables in a DataTexture and read it with texture2D or texelFetch.")
                    : Error("SHADER_GLSL_ARRAY_BOUND", bound, $"Array size must be a decimal integer in 1..{MaximumArrayLength}.", "Use a fixed-size array or separate buffers and textures for larger collections.");
            Next(); Expect("]");
            if (Current.Text == "[") throw Error("SHADER_GLSL_ARRAY_BOUND", Current, "Nested array dimensions are not supported.", "Use a single flattened array.");
            return type with { Text = $"{type.Text}[{length.ToString(CultureInfo.InvariantCulture)}]" };
        }
        private void Enter(){if(++depth>128)throw Error("SHADER_GLSL_SYNTAX",Current,"GLSL nesting exceeds 128.");}
        private void Leave()=>depth--;
        internal Unit Parse()
        {
            var declarations=new List<Declaration>();var functions=new List<Function>();var structures=new List<Structure>();
            Token? includeNoise = null;
            while(Current.Text!="")
            {
                if (Current.Text == ShaderGlslLibrary.Path) { includeNoise ??= Current; Next(); continue; }
                if (Take("struct"))
                {
                    var structureName = Identifier();
                    if (KnownType(structureName.Text) || structures.Count >= 16) throw Error("SHADER_GLSL_STRUCT", structureName, "Duplicate struct type or more than 16 struct declarations.", "Declare distinct types and keep at most 16 structs.");
                    Expect("{"); var fields = new List<(Token Type, Token Identifier)>();
                    do
                    {
                        var type = Type();
                        do
                        {
                            var field = Identifier(); var fieldType = ArraySuffix(type);
                            if (fields.Count >= 16 || fields.Any(existing => existing.Identifier.Text == field.Text) || fieldType.Text == "void" || fieldType.Text.StartsWith("sampler", StringComparison.Ordinal))
                                throw Error("SHADER_GLSL_STRUCT", field, "Struct requires unique non-resource fields, up to 16.", "Use a distinct numeric, matrix or previously declared aggregate field.");
                            fields.Add((fieldType, field));
                        } while (Take(","));
                        Expect(";");
                    } while (Current.Text != "}");
                    Expect("}"); Expect(";"); structures.Add(new(structureName, [.. fields])); structureNames.Add(structureName.Text);
                    continue;
                }
                if(Take("precision")){Identifier();Type();Expect(";");continue;}
                Token? layout=null;
                int? locationIndex = null;
                if(Current.Text=="layout")
                {
                    layout=Next();Expect("(");Expect("location");Expect("=");bool negative=Take("-");var index=Number();Expect(")");
                    if (int.TryParse(index.Text, NumberStyles.None, CultureInfo.InvariantCulture, out int location)) locationIndex = location;
                    if (negative) locationIndex = -locationIndex;
                }
                bool flat = false, centroid = false;
                if(varyingContract)
                {
                    if (three && Current.Text == "centroid")
                    {
                        var qualifier = Next();
                        centroid = true;
                        if (Current.Text != "varying")
                            throw Error("SHADER_GLSL_VARYING_QUALIFIER", qualifier, "Use centroid varying on both sides of the Three material interface.");
                    }
                    if(Current.Text is "noperspective" or "centroid" or "sample" or "patch" or "invariant" or "precise")
                        throw Error("SHADER_GLSL_VARYING_QUALIFIER",Current,"The Forward varying interface supports smooth and flat interpolation.");
                    if(Current.Text is "smooth" or "flat")
                    {
                        var interpolation=Next();
                        flat = interpolation.Text == "flat";
                        if(Current.Text!="varying")throw Error("SHADER_GLSL_VARYING_QUALIFIER",interpolation,"Use smooth varying or flat varying with the Forward GLSL interface.");
                    }
                    if(Current.Text=="varying"&&layout is {} location)
                        throw Error("SHADER_GLSL_VARYING_QUALIFIER",location,"Forward assigns varying locations. Declare the varying without a location.");
                }
                if(Current.Text=="const")
                {
                    var q=Next();var t=Type();
                    do {var id=Identifier();var type=ArraySuffix(t);Expect("=");declarations.Add(new(q,type,id,Expression()));}while(Take(","));
                    Expect(";");continue;
                }
                if(Current.Text is "uniform" or "varying" or "in" or "out" or "attribute")
                {
                    var q=Next();
                    if(varyingContract&&q.Text=="varying"&&Current.Text is "highp" or "mediump" or "lowp" or "flat" or "centroid" or "sample" or "noperspective" or "smooth")
                        throw Error("SHADER_GLSL_VARYING_QUALIFIER",Current,"Use varying or smooth varying with an unqualified float or vector type.");
                    if (q.Text == "out" && layout is not null && Current.Text is "highp" or "mediump" or "lowp") Next();
                    var t=Type();
                    do
                    {
                        var id=Identifier();
                        if (q.Text == "out" && layout is not null && locationIndex is null)
                            throw Error("SHADER_GLSL_OUTPUT_LOCATION", id, "Output location is not an integer.", "Use layout(location=n) with consecutive integer values starting at zero.");
                        declarations.Add(new(q,ArraySuffix(t,q.Text=="uniform"),id) { OutputLocation = q.Text == "out" ? locationIndex : null, Flat = flat, Centroid = centroid });
                    } while(Take(","));Expect(";");continue;
                }
                var returnType=Type();var name=Identifier();
                if (layout is null && Current.Text is "=" or "," or ";" or "[")
                {
                    var qualifier = new Token("private", returnType.Span);
                    declarations.Add(new(qualifier, ArraySuffix(returnType), name, Take("=") ? Expression() : null));
                    while (Take(",")) {var identifier=Identifier();declarations.Add(new(qualifier, ArraySuffix(returnType), identifier, Take("=") ? Expression() : null));}
                    Expect(";");
                    continue;
                }
                Expect("(");var parameters=new List<Parameter>();
                if(!Take(")"))
                {
                    do {var q=Current.Text is "in" or "out" or "inout"?Next():new Token("in",Current.Span);var type=Type();var id=Identifier();parameters.Add(new(q,ArraySuffix(type),id));}while(Take(","));Expect(")");
                }
                functions.Add(new(returnType,name,parameters.ToArray(),Block()));
            }
            return new(declarations.ToArray(), includeNoise is { } include
                ? ShaderGlslLibrary.WithNoise(functions, tokens.Count - 2, include.Span) : functions.ToArray()) { Structures = [.. structures] };
        }
        private Token Number(bool allowIntegerBits = false)
        {
            var token = Current;
            if (allowIntegerBits && IsBitLiteral(token.Text))
            {
                if (!TryBitLiteral(token.Text, out _))
                    throw Error("SHADER_GLSL_TYPE", token, "Integer literal must fit in 32 bits.", "Use a decimal or hexadecimal 32-bit literal.");
                return Next();
            }
            if (!float.TryParse(token.Text.TrimEnd('f','F'), NumberStyles.Float, CultureInfo.InvariantCulture, out float value) || !float.IsFinite(value))
                throw Error("SHADER_GLSL_SYNTAX", token, "Expected a finite number.");
            return Next();
        }
        private Block Block()
        {
            var open=Expect("{");Enter();try{var body=new List<Statement>();while(Current.Text!="}"&&Current.Text!="")body.Add(Statement());Expect("}");return new(open,body.ToArray());}finally{Leave();}
        }
        private Statement Statement()
        {Enter();try{return StatementCore();}finally{Leave();}}
        private Statement StatementCore()
        {
            if (Current.Text == ";") return new Sequence(Next(), []);
            if(Current.Text=="{")return Block();
            if(Current.Text=="if") {var k=Next();Expect("(");var condition=Expression();Expect(")");var yes=Statement();var no=Take("else")?Statement():null;return new If(k,condition,yes,no);}
            if(Current.Text=="for")
            {
                var k=Next();Expect("(");
                var init=Current.Text==";"?new Sequence(k,[]):Simple();Expect(";");
                var condition=Current.Text==";"?new Name(new("true",k.Span)):Expression();Expect(";");
                var increment=Current.Text==")"?new Sequence(k,[]):Simple();Expect(")");
                return new For(k,init,condition,increment,Statement());
            }
            if(Current.Text=="while")
            {
                var keyword=Next();Expect("(");var condition=Expression();Expect(")");
                return new While(keyword,condition,Statement(),false);
            }
            if(Current.Text=="do")
            {
                var keyword=Next();var body=Statement();Expect("while");Expect("(");var condition=Expression();Expect(")");Expect(";");
                return new While(keyword,condition,body,true);
            }
            if(Current.Text is "break" or "continue" or "return") {var k=Next();Expression? value=k.Text=="return"&&Current.Text!=";"?Expression():null;Expect(";");return new Jump(k,value);}
            if(Current.Text=="discard") {var keyword=Next();Expect(";");return new Discard(keyword);}
            var simple=Simple();Expect(";");return simple;
        }
        private Statement Simple()
        {
            if(Current.Text == "const" || KnownType(Current.Text) && (char.IsAsciiLetter(tokens[p + 1].Text.FirstOrDefault()) || tokens[p + 1].Text.StartsWith('_')))
            {
                bool constant = Take("const");
                var t=Type();var list=new List<Statement>();
                do {var id=Identifier();var type=ArraySuffix(t);list.Add(new Variable(type,id,Take("=")?Expression():null,constant));} while(Take(","));
                return list.Count==1?list[0]:new Sequence(t,list.ToArray());
            }
            var left=Expression();
            if(Current.Text is "=" or "+=" or "-=" or "*=" or "/=" or "%=" or "&=" or "|=" or "^=" or "<<=" or ">>=") {var op=Next();return new Assignment(op,left,Expression());}
            if(left is Postfix postfix)return new Assignment(postfix.Operator,postfix.Value,new Literal(new("1",postfix.Span)));
            return new ExpressionStatement(left);
        }
        private Expression Expression(int minimum=0)
        {
            Enter();try
            {
                Expression left;
                if(Current.Text is "-" or "+" or "!" or "~" or "++" or "--") {var op=Next();left=new Unary(op,Expression(11));}
                else if(Take("(")){left=Expression();Expect(")");}
                else if(char.IsAsciiDigit(Current.Text.FirstOrDefault())||Current.Text.StartsWith(".",StringComparison.Ordinal)&&Current.Text.Length>1)left=new Literal(Number(allowIntegerBits: true));
                else
                {
                    var id=Identifier();
                    if (KnownType(id.Text) && Current.Text == "[") id = ArraySuffix(id);
                    if(Take("(")){var args=new List<Expression>();if(!Take(")")){do{args.Add(Expression());}while(Take(","));Expect(")");}left=new Call(id,args.ToArray());}
                    else left=new Name(id);
                }
                while (Current.Text is "." or "[")
                {
                    if (Take(".")) left = new Member(Identifier(), left);
                    else { var open = Next(); var index = Expression(); Expect("]"); left = new Subscript(open, left, index); }
                }
                if (Current.Text is "++" or "--") left = new Postfix(Next(), left);
                while(true)
                {
                    int precedence = Precedence(Current.Text);
                    if(precedence<minimum)break;var op=Next();left=new Binary(op,left,Expression(precedence+1));
                }
                if(minimum==0&&Current.Text=="?"){var op=Next();var yes=Expression();Expect(":");left=new Conditional(op,left,yes,Expression());}
                return left;
            }finally{Leave();}
        }
    }
}
