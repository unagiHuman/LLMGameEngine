using static Engine.Rendering.ShaderGlslSyntax;

namespace Engine.Rendering;

public sealed partial class ShaderGlslCompiler
{
    private static ShaderGlslVarying Varying(Declaration declaration)
        =>new(declaration.Identifier.Text,ShaderGlslVaryings.Type(declaration.Type.Text,declaration.Type.Span),null,declaration.Identifier.Span) { Flat = declaration.Flat };

    private static ShaderGlslVarying VertexVarying(Declaration declaration, bool threeBuiltins)
    {
        var varying=Varying(declaration);
        if(ShaderGlslVaryings.BoundName(varying.Name) && !(threeBuiltins && ThreeVertexInputs.OrdinaryVarying(varying.Name)))
            throw ShaderErrors.Fail("SHADER_GLSL_VARYING_NAME","The vertex varying name is already bound by the material or vertex inputs.",
                source:varying.Source,actual:varying.Name);
        return varying;
    }

    private sealed class LinkedVaryings
    {
        private readonly ShaderGlslCompiler compiler;
        private readonly ShaderGlslVarying[] outputs;
        private readonly HashSet<string> vertexParameterNames;
        private readonly List<ShaderGlslVarying> reads=[];
        internal Dictionary<string,Bound> Inputs { get; }

        internal LinkedVaryings(ShaderGlslCompiler compiler,Unit unit,ShaderProgram vertex,Dictionary<string,Bound> fragmentBindings)
        {
            this.compiler=compiler;outputs=vertex.GlslVaryings;
            vertexParameterNames=vertex.Parameters.Select(p=>p.Name).ToHashSet(StringComparer.Ordinal);
            Inputs=new(fragmentBindings,StringComparer.Ordinal);
            foreach(var output in outputs)
                if(Inputs.ContainsKey(output.Name))
                    throw ShaderErrors.Fail("SHADER_GLSL_VARYING_NAME","The vertex varying name is already bound by the fragment.",
                        source:output.Source,actual:output.Name);
            foreach(var declaration in unit.Declarations.Where(d=>d.Qualifier.Text=="varying"))
            {
                // Built-in GLSL material varyings retain their existing bindings.
                if(fragmentBindings.ContainsKey(declaration.Identifier.Text))
                {
                    if(declaration.Flat)
                        throw ShaderErrors.Fail("SHADER_GLSL_VARYING_QUALIFIER","Built-in material varyings use their fixed interpolation.",
                            source:declaration.Identifier.Span,actual:declaration.Identifier.Text);
                    continue;
                }
                var varying=Varying(declaration);
                var output=outputs.FirstOrDefault(v=>v.Name==varying.Name);
                if(output is not null&&(output.Type!=varying.Type||output.Flat!=varying.Flat))
                    throw ShaderGlslVaryings.Mismatch(varying,output,declaration.Type.Span);
                if(!Inputs.TryAdd(varying.Name,new(declaration.Type.Text,()=>Read(varying,output))))
                    throw ShaderErrors.Fail("SHADER_GLSL_VARYING_NAME","Duplicate fragment varying declaration.",source:varying.Source,actual:varying.Name);
            }
        }

        private ShaderValue Read(ShaderGlslVarying varying,ShaderGlslVarying? output)
        {
            if(output?.NodeId is null)throw ShaderGlslVaryings.Mismatch(varying,output,varying.Source);
            ShaderGlslVaryings.CheckCapacity(reads.Count+1,varying.Source);
            var graph=compiler.graph;
            string name="glslVarying"+reads.Count.ToString(System.Globalization.CultureInfo.InvariantCulture);
            while(graph.HasShaderSymbol(name)||vertexParameterNames.Contains(name))name+="_";
            var value=varying.Type switch
            {
                ShaderValueType.Float=>ShaderValue.From(graph.Input<ShaderFloat>(name,source:varying.Source)),
                ShaderValueType.Float2=>ShaderValue.From(graph.Input<ShaderFloat2>(name,source:varying.Source)),
                ShaderValueType.Float3=>ShaderValue.From(graph.Input<ShaderFloat3>(name,source:varying.Source)),
                _=>ShaderValue.From(graph.Input<ShaderFloat4>(name,source:varying.Source))
            };
            reads.Add(varying with{NodeId=value.NodeId});
            return value;
        }

        internal void Finish()
        {
            foreach(var output in outputs)
                if(output.NodeId is not null&&!reads.Any(v=>v.Name==output.Name))
                    compiler.diagnostics.Add(new("SHADER_GLSL_VARYING_UNUSED","info",
                        $"Vertex varying '{output.Name}' is written and is not read by the fragment. No Forward location is used.",Source:output.Source));
            compiler.graph.NoteGlslVaryings(reads);
        }
    }

    private static bool VertexSceneInput(string name) => name is
        "opaqueColor" or "opaqueViewDepth" or "iChannel0" or "vScreenUv" or "vViewDepth";

    internal const string VertexResourceHint = "GLSL vertex programs can read data textures and GLSL targets. They cannot read resources such as scene inputs or RGBA8 Texture2DAsset. " + ShaderGlslVaryings.ForwardSupport;

    private static ShaderBuildException VertexResourceError(ShaderSourceSpan source,string name)
        => ShaderErrors.Fail("SHADER_GLSL_VERTEX_RESOURCE",VertexResourceHint,source:source,actual:name);

    // The legacy route accepts matrix names only in the standard clip-position expression.
    private static Unit PrepareVertex(Unit unit, bool threeBuiltins, bool threeInstances)
    {
        const string hint="Assign transformed and objectNormal in local space, or use gl_Position = projectionMatrix * modelViewMatrix * vec4(<vec3>, 1.0). Read world position in the fragment as vWorldPosition.";
        bool Forbidden(string name)=>name == "gl_Position" ||
            !threeBuiltins && name is "projectionMatrix" or "modelViewMatrix" or "modelMatrix" or "viewMatrix" or "normalMatrix";
        ShaderBuildException Reject(Token token)=>new(ShaderErrors.Diagnostic("SHADER_GLSL_VERTEX_POSITION_FORM","Unsupported vertex position or matrix use.",source:token.Span,actual:token.Text,
            hint:threeBuiltins ? "Assign gl_Position once as projectionMatrix * viewMatrix * worldPosition, or projectionMatrix * modelViewMatrix * vec4(localPosition, 1.0). Use a vec4 for affine intermediate positions and instanceMatrix only on an InstancedMesh." : hint));
        void ExpressionCheck(Expression e)
        {
            switch(e)
            {
                case Name n when Forbidden(n.Value.Text):throw Reject(n.Value);
                case Unary u:ExpressionCheck(u.Value);break;
                case Postfix p:ExpressionCheck(p.Value);break;
                case Binary b:ExpressionCheck(b.Left);ExpressionCheck(b.Right);break;
                case Conditional c:ExpressionCheck(c.Condition);ExpressionCheck(c.Yes);ExpressionCheck(c.No);break;
                case Call c:
                    if(Forbidden(c.Identifier.Text))throw Reject(c.Identifier);
                    if(c.Identifier.Text is "textureProj" or "textureOffset" or "textureGather")
                        throw VertexResourceError(c.Span,c.Identifier.Text);
                    foreach(var a in c.Arguments)ExpressionCheck(a);break;
                case Member m:ExpressionCheck(m.Target);break;
                case Subscript sub:ExpressionCheck(sub.Target);ExpressionCheck(sub.Index);break;
            }
        }
        int assignments=0;
        Statement Rewrite(Statement s,bool entry,bool topLevel=false)
        {
            switch(s)
            {
                case Block b:return b with{Statements=b.Statements.Select(x=>Rewrite(x,entry)).ToArray()};
                case Sequence q:return q with{Statements=q.Statements.Select(x=>Rewrite(x,entry,topLevel)).ToArray()};
                case Variable v:
                    if(Forbidden(v.Identifier.Text))throw Reject(v.Identifier);
                    if(v.Initial is not null)ExpressionCheck(v.Initial);
                    if(entry&&topLevel&&v.Identifier.Text is "transformed" or "objectNormal")
                    {
                        if(v.Constant)throw new ShaderBuildException(ShaderErrors.Diagnostic("SHADER_GLSL_TYPE","Vertex outputs must be mutable.",source:v.Span,hint:"Remove const from the output declaration."));
                        if(v.Type.Text!="vec3"||v.Initial is null)throw new ShaderBuildException(ShaderErrors.Diagnostic("SHADER_GLSL_TYPE","Vertex output declarations require an initialized vec3.",source:v.Span));
                        return new Assignment(new Token("=",v.Span),new Name(v.Identifier),v.Initial);
                    }
                    return v;
                case Assignment a when a.Target is Name {Value.Text:"gl_Position"} name:
                    if(!entry||a.Operator.Text!="="||++assignments!=1||a.Value is not Binary {Operator.Text:"*"} product)
                        throw Reject(name.Value);
                    if (threeBuiltins && ThreeWorldProduct(product) is { } world)
                    {
                        ExpressionCheck(world);
                        var local = new Binary(product.Operator,
                            new Name(new Token("engineThreeWorldToLocal", name.Span)), world);
                        return a with
                        {
                            Target = new Name(new Token("transformed", name.Span)),
                            Value = new Member(new Token("xyz", name.Span), local)
                        };
                    }
                    var left = product.Left;
                    var right = product.Right;
                    if (threeInstances && left is Binary { Operator.Text: "*", Right: Name { Value.Text: "instanceMatrix" } } instancedLeft)
                        left = instancedLeft.Left;
                    else if (threeInstances && right is Binary { Operator.Text: "*", Left: Name { Value.Text: "instanceMatrix" } } instancedRight)
                        right = instancedRight.Right;
                    if (left is Binary { Operator.Text: "*", Left: Name { Value.Text: "projectionMatrix" }, Right: Name { Value.Text: "modelViewMatrix" } } &&
                        right is Call { Identifier.Text: "vec4", Arguments.Length: 2 } vec && vec.Arguments[1] is Literal one &&
                        one.Value.Text.TrimEnd('f','F') == "1.0")
                    {
                        ExpressionCheck(vec.Arguments[0]);
                        return a with { Target = new Name(new Token("transformed", name.Span)), Value = vec.Arguments[0] };
                    }
                    if (!threeBuiltins || StripLeadingMatrix(product, "projectionMatrix") is not { } viewPosition)
                        throw Reject(name.Value);
                    ExpressionCheck(viewPosition);
                    var worldPosition = StripLeadingMatrix(viewPosition, "viewMatrix") ??
                        (StripLeadingMatrix(viewPosition, "modelViewMatrix") is { } objectPosition
                            ? MatrixProduct("modelMatrix", objectPosition)
                            : MatrixProduct("engineThreeViewToWorld", viewPosition));
                    return a with
                    {
                        Target = new Name(new Token("transformed", name.Span)),
                        Value = new Member(new Token("xyz", name.Span), MatrixProduct("engineThreeWorldToLocal", worldPosition))
                    };

                    Expression MatrixProduct(string matrix, Expression point) =>
                        new Binary(product.Operator, new Name(new Token(matrix, name.Span)), point);
                case Assignment a:ExpressionCheck(a.Target);ExpressionCheck(a.Value);return a;
                case ExpressionStatement e:ExpressionCheck(e.Value);return e;
                case If i:ExpressionCheck(i.Condition);return i with{Yes=Rewrite(i.Yes,entry),No=i.No is null?null:Rewrite(i.No,entry)};
                case For f:ExpressionCheck(f.Condition);return f with{Initial=Rewrite(f.Initial,entry),Increment=Rewrite(f.Increment,entry),Body=Rewrite(f.Body,entry)};
                case While w:ExpressionCheck(w.Condition);return w with{Body=Rewrite(w.Body,entry)};
                case Jump {Value:not null} j:ExpressionCheck(j.Value);return j;
                default:return s;
            }
        }

        static Expression? StripLeadingMatrix(Expression expression, string matrix)
        {
            if (expression is not Binary { Operator.Text: "*" } product) return null;
            if (product.Left is Name name && name.Value.Text == matrix) return product.Right;
            return StripLeadingMatrix(product.Left, matrix) is { } left ? product with { Left = left } : null;
        }

        static Expression? ThreeWorldProduct(Binary product)
        {
            if (product.Left is Binary { Operator.Text: "*", Left: Name { Value.Text: "projectionMatrix" },
                    Right: Name { Value.Text: "viewMatrix" } }) return product.Right;
            if (product.Left is Binary { Operator.Text: "*" } left && ThreeWorldProduct(left) is { } prefix)
                return product with { Left = prefix };
            return null;
        }
        foreach(var d in unit.Declarations)
        {
            if(Forbidden(d.Identifier.Text))throw Reject(d.Identifier);
            if(d.Qualifier.Text=="uniform"&&d.Type.Text=="sampler2D"&&VertexSceneInput(d.Identifier.Text))
                throw VertexResourceError(d.Identifier.Span,d.Identifier.Text);
            if(d.Initial is not null)ExpressionCheck(d.Initial);
        }
        return unit with{Functions=unit.Functions.Select(f=>
        {
            if(Forbidden(f.Identifier.Text))throw Reject(f.Identifier);
            foreach(var p in f.Parameters)if(Forbidden(p.Identifier.Text))throw Reject(p.Identifier);
            bool entry=f.Identifier.Text=="main";
            return f with{Body=f.Body with{Statements=f.Body.Statements.Select(s=>Rewrite(s,entry,true)).ToArray()}};
        }).ToArray()};
    }
}
