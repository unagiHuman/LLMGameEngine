using static Engine.Rendering.ShaderGlslSyntax;

namespace Engine.Rendering;

public sealed partial class ShaderGlslCompiler
{
    // Validate the complete syntax tree before lowering: matrix names are meaningful only in
    // the one accepted clip-position expression, never as general graph inputs.
    private static Unit PrepareVertex(Unit unit)
    {
        const string hint="Assign transformed and objectNormal in local space, or use gl_Position = projectionMatrix * modelViewMatrix * vec4(<vec3>, 1.0). Read world position in the fragment as vWorldPosition.";
        static bool Forbidden(string name)=>name is "gl_Position" or "projectionMatrix" or "modelViewMatrix" or "modelMatrix" or "viewMatrix" or "normalMatrix";
        static ShaderBuildException Reject(Token token)=>new(ShaderErrors.Diagnostic("SHADER_GLSL_VERTEX_POSITION_FORM","Unsupported vertex position or matrix use.",source:token.Span,actual:token.Text,hint:hint));
        void ExpressionCheck(Expression e)
        {
            switch(e)
            {
                case Name n when Forbidden(n.Value.Text):throw Reject(n.Value);
                case Unary u:ExpressionCheck(u.Value);break;
                case Binary b:ExpressionCheck(b.Left);ExpressionCheck(b.Right);break;
                case Conditional c:ExpressionCheck(c.Condition);ExpressionCheck(c.Yes);ExpressionCheck(c.No);break;
                case Call c:
                    if(Forbidden(c.Identifier.Text))throw Reject(c.Identifier);
                    foreach(var a in c.Arguments)ExpressionCheck(a);break;
                case Member m:ExpressionCheck(m.Target);break;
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
                        if(v.Type.Text!="vec3"||v.Initial is null)throw new ShaderBuildException(ShaderErrors.Diagnostic("SHADER_GLSL_TYPE","Vertex output declarations require an initialized vec3.",source:v.Span));
                        return new Assignment(new Token("=",v.Span),new Name(v.Identifier),v.Initial);
                    }
                    return v;
                case Assignment a when a.Target is Name {Value.Text:"gl_Position"} name:
                    if(!entry||a.Operator.Text!="="||++assignments!=1||a.Value is not Binary {Operator.Text:"*",Left:Binary {Operator.Text:"*",Left:Name {Value.Text:"projectionMatrix"},Right:Name {Value.Text:"modelViewMatrix"}},Right:Call {Identifier.Text:"vec4",Arguments.Length:2} vec}
                       ||vec.Arguments[1] is not Literal one||!float.TryParse(one.Value.Text.TrimEnd('f','F'),System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out var scalar)||scalar!=1f)throw Reject(name.Value);
                    ExpressionCheck(vec.Arguments[0]);return a with{Target=new Name(new Token("transformed",name.Span)),Value=vec.Arguments[0]};
                case Assignment a:ExpressionCheck(a.Target);ExpressionCheck(a.Value);return a;
                case ExpressionStatement e:ExpressionCheck(e.Value);return e;
                case If i:ExpressionCheck(i.Condition);return i with{Yes=Rewrite(i.Yes,entry),No=i.No is null?null:Rewrite(i.No,entry)};
                case For f:ExpressionCheck(f.Condition);return f with{Initial=Rewrite(f.Initial,entry),Increment=Rewrite(f.Increment,entry),Body=Rewrite(f.Body,entry)};
                case Jump {Value:not null} j:ExpressionCheck(j.Value);return j;
                default:return s;
            }
        }
        foreach(var d in unit.Declarations){if(Forbidden(d.Identifier.Text))throw Reject(d.Identifier);if(d.Initial is not null)ExpressionCheck(d.Initial);}
        return unit with{Functions=unit.Functions.Select(f=>
        {
            if(Forbidden(f.Identifier.Text))throw Reject(f.Identifier);
            foreach(var p in f.Parameters)if(Forbidden(p.Identifier.Text))throw Reject(p.Identifier);
            bool entry=f.Identifier.Text=="main";
            return f with{Body=f.Body with{Statements=f.Body.Statements.Select(s=>Rewrite(s,entry,true)).ToArray()}};
        }).ToArray()};
    }
}
