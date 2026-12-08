using System.Globalization;

namespace Engine.Rendering;

// Numeric lowering shared by the GLSL statement and expression interpreter.
internal sealed class ShaderGlslArithmetic(ShaderGraphBuilder graph)
{
    internal static readonly string[] Builtins=["float","vec2","vec3","vec4","abs","floor","fract","exp","sin","cos","tan","sqrt","inversesqrt","log","sign","length","normalize","min","max","dot","pow","mod","step","distance","cross","reflect","refract","clamp","mix","smoothstep","atan"];
    internal readonly record struct Value(ShaderValue Node, ShaderValueType Type, int? Integer = null);
    private ShaderBuildException TypeError(ShaderSourceSpan at,string message,string? actual=null)
        => new(ShaderErrors.Diagnostic("SHADER_GLSL_TYPE",message,source:at,actual:actual));
    internal Value Scalar(float value,ShaderSourceSpan at)=>From(graph.Constant(value,at));
    internal Value Boolean(bool value,ShaderSourceSpan at)=>From(graph.Constant(value,at));
    internal static Value From<T>(ShaderExpr<T> value) where T:struct => new(ShaderValue.From(value),ShaderTypes.Type<T>());
    internal Value Integer(int value)=>new(default,ShaderValueType.Float,value);
    internal ShaderExpr<T> As<T>(Value value,ShaderSourceSpan at) where T:struct
    {
        if(value.Integer is {} integer)value=Scalar(integer,at);
        if(value.Type!=ShaderTypes.Type<T>() || !ReferenceEquals(value.Node.Builder,graph))throw TypeError(at,"Value has the wrong type.",value.Type.ToString());
        return new(graph,value.Node.NodeId);
    }
    internal Value ToFloat(Value value,ShaderSourceSpan at) => value.Integer is {} i ? Scalar(i,at) : value;
    internal int Width(Value value)=>value.Integer is not null?1:ShaderTypes.Components(value.Type);
    internal Value Component(Value value,int index,ShaderSourceSpan at)
    {
        value=ToFloat(value,at); if(index<0||index>=Width(value)||value.Type==ShaderValueType.Bool)throw TypeError(at,"Component index is outside the vector.");
        return value.Type switch {
            ShaderValueType.Float when index==0=>value,
            ShaderValueType.Float2=>From(graph.Components<ShaderFloat>(As<ShaderFloat2>(value,at),index)),
            ShaderValueType.Float3=>From(graph.Components<ShaderFloat>(As<ShaderFloat3>(value,at),index)),
            ShaderValueType.Float4=>From(graph.Components<ShaderFloat>(As<ShaderFloat4>(value,at),index)),
            _=>throw TypeError(at,"Numeric value required.")};
    }
    internal Value Vector(IEnumerable<Value> values, int width,ShaderSourceSpan at)
    {
        var arguments=values.ToArray();var parts=new List<Value>();foreach(var value in arguments){if(value.Type==ShaderValueType.Bool&&value.Integer is null)throw TypeError(at,"A numeric constructor cannot contain bool.");for(int i=0;i<Width(value);i++)parts.Add(Component(value,i,at));}
        if(parts.Count==1&&width>1)while(parts.Count<width)parts.Add(parts[0]);
        else if(parts.Count>width&&arguments.Length>0&&Width(arguments[^1])>1&&parts.Count-Width(arguments[^1])<width)parts.RemoveRange(width,parts.Count-width);
        if(parts.Count!=width)throw TypeError(at,"Constructor component count does not match its type.");
        var x=parts.Select(v=>As<ShaderFloat>(v,at)).ToArray();return width switch {
            1=>From(x[0]),2=>From(graph.Vector2(x[0],x[1],at)),3=>From(graph.Vector3(x[0],x[1],x[2],at)),
            4=>From(graph.Vector4(x[0],x[1],x[2],x[3],at)),_=>throw TypeError(at,"Unsupported vector width.")};
    }
    internal Value Swizzle(Value v,string pattern,ShaderSourceSpan at)
    {
        string[] alphabets=["xyzw","rgba","stpq"];string? alphabet=alphabets.FirstOrDefault(a=>pattern.All(a.Contains));
        if(alphabet is null||pattern.Length is <1 or >4)throw TypeError(at,"Invalid vector swizzle.",pattern);
        return Vector(pattern.Select(c=>Component(v,alphabet.IndexOf(c),at)),pattern.Length,at);
    }
    private Value Broadcast(Value value,int width,ShaderSourceSpan at)=>Width(value)==width?ToFloat(value,at):Width(value)==1?Vector([value],width,at):throw TypeError(at,"Numeric widths do not match.");
    internal Value Select(Value condition,Value yes,Value no,ShaderSourceSpan at)
    {
        if(yes.Integer is {} yi && no.Integer is {} ni && yi==ni)return yes;
        yes=ToFloat(yes,at);no=ToFloat(no,at);if(yes.Type!=no.Type)throw TypeError(at,"Conditional branch types differ.");
        var c=As<ShaderBool>(condition,at);
        return yes.Type switch {
            ShaderValueType.Float=>From(graph.Select(c,As<ShaderFloat>(yes,at),As<ShaderFloat>(no,at),at)),
            ShaderValueType.Float2=>From(graph.Select(c,As<ShaderFloat2>(yes,at),As<ShaderFloat2>(no,at),at)),
            ShaderValueType.Float3=>From(graph.Select(c,As<ShaderFloat3>(yes,at),As<ShaderFloat3>(no,at),at)),
            ShaderValueType.Float4=>From(graph.Select(c,As<ShaderFloat4>(yes,at),As<ShaderFloat4>(no,at),at)),
            ShaderValueType.Bool=>From(graph.Select(c,As<ShaderBool>(yes,at),As<ShaderBool>(no,at),at)),_=>throw TypeError(at,"Invalid conditional type.")};
    }
    internal Value Unary(string op,Value value,ShaderSourceSpan at)
    {
        if(op=="!")return From(graph.Not(As<ShaderBool>(value,at),at));
        if(op=="+")return value;
        if(op=="-")return value.Integer is {} i?Integer(checked(-i)):Binary("*",value,Scalar(-1,at),at);
        throw TypeError(at,"Unsupported unary operation.",op);
    }
    internal Value Binary(string op,Value a,Value b,ShaderSourceSpan at)
    {
        if(op is "&&" or "||")return From(op=="&&"?graph.And(As<ShaderBool>(a,at),As<ShaderBool>(b,at),at):graph.Or(As<ShaderBool>(a,at),As<ShaderBool>(b,at),at));
        if(op is "<" or ">" or "<=" or ">=" or "==" or "!=")
        {
            ShaderExpr<ShaderBool> comparison;
            if(op is "==" or "!=" && a.Type==ShaderValueType.Bool && b.Type==ShaderValueType.Bool)comparison=graph.Equal(As<ShaderBool>(a,at),As<ShaderBool>(b,at),at);
            else {var x=As<ShaderFloat>(a,at);var y=As<ShaderFloat>(b,at);comparison=op is "==" or "!="?graph.Equal(x,y,at):op is ">" or "<="?graph.Less(y,x,at):graph.Less(x,y,at);}
            return From(op is "!=" or "<=" or ">="?graph.Not(comparison,at):comparison);
        }
        a=ToFloat(a,at);b=ToFloat(b,at);int width=Math.Max(Width(a),Width(b));a=Broadcast(a,width,at);b=Broadcast(b,width,at);
        return width switch {1=>Numeric<ShaderFloat>(op,a,b,at),2=>Numeric<ShaderFloat2>(op,a,b,at),3=>Numeric<ShaderFloat3>(op,a,b,at),4=>Numeric<ShaderFloat4>(op,a,b,at),_=>throw TypeError(at,"Numeric operands required.")};
    }
    private Value Numeric<T>(string op,Value a,Value b,ShaderSourceSpan at) where T:struct
    {
        var x=As<T>(a,at);var y=As<T>(b,at);
        return From(op switch {"+"=>graph.Add(x,y,at),"-"=>graph.Subtract(x,y,at),"*"=>graph.Multiply(x,y,at),"/"=>graph.Divide(x,y,at),"min"=>graph.Min(x,y,at),"max"=>graph.Max(x,y,at),"atan2"=>graph.Atan2(x,y,at),_=>throw TypeError(at,"Unsupported numeric operation.",op)});
    }
    private Value Map(string op,Value value,ShaderSourceSpan at)
    {
        value=ToFloat(value,at);return value.Type switch {
            ShaderValueType.Float=>UnaryNumeric<ShaderFloat>(op,value,at),ShaderValueType.Float2=>UnaryNumeric<ShaderFloat2>(op,value,at),
            ShaderValueType.Float3=>UnaryNumeric<ShaderFloat3>(op,value,at),ShaderValueType.Float4=>UnaryNumeric<ShaderFloat4>(op,value,at),_=>throw TypeError(at,"Numeric argument required.",op)};
    }
    private Value UnaryNumeric<T>(string op,Value v,ShaderSourceSpan at) where T:struct
    {
        var x=As<T>(v,at);return From(op switch {"abs"=>graph.Abs(x,at),"floor"=>graph.Floor(x,at),"fract"=>graph.Frac(x,at),"exp"=>graph.Exp(x,at),"sin"=>graph.Sin(x,at),"cos"=>graph.Cos(x,at),"sqrt"=>graph.Sqrt(x,at),"log"=>graph.Log(x,at),_=>throw TypeError(at,"Unknown numeric function.",op)});
    }
    private Value Dot(Value a,Value b,ShaderSourceSpan at)
    {
        if(Width(a)!=Width(b)||a.Type==ShaderValueType.Bool||b.Type==ShaderValueType.Bool)throw TypeError(at,"dot requires vectors of equal width.");
        Value result=Binary("*",Component(a,0,at),Component(b,0,at),at);
        for(int i=1;i<Width(a);i++)result=Binary("+",result,Binary("*",Component(a,i,at),Component(b,i,at),at),at);
        return result;
    }
    private Value Pow(Value x,Value y,ShaderSourceSpan at)
    {
        int width=Math.Max(Width(x),Width(y));x=Broadcast(x,width,at);y=Broadcast(y,width,at);
        return Vector(Enumerable.Range(0,width).Select(i=>From(graph.Pow(As<ShaderFloat>(Component(x,i,at),at),As<ShaderFloat>(Component(y,i,at),at),at))),width,at);
    }

    private Value? ThreeBuiltin(string name, IReadOnlyList<Value> args, ShaderSourceSpan at)
    {
        if (graph.NumericChecks != ShaderNumericChecks.ThreeGpu) return null;
        var values = args.Select(arg => ToFloat(arg, at)).ToArray();
        if (values.Any(value => !ShaderTypes.Numeric(value.Type) || graph.Node(value.Node.NodeId).Semantic != ShaderSemantic.None))
            return null;

        var type = values[0].Type;
        bool vector = Width(values[0]) > 1;
        bool same = values.All(value => value.Type == type);
        switch (name)
        {
            case "dot" or "distance" when vector && same:
                return graph.GlslNumeric(name, ShaderValueType.Float, at, values);
            case "length" when vector:
                return graph.GlslNumeric(name, ShaderValueType.Float, at, values);
            case "normalize" when vector:
            case "cross" when type == ShaderValueType.Float3 && same:
            case "reflect" when vector && same:
            case "inversesqrt":
                return graph.GlslNumeric(name, type, at, values);
            case "mix" when values[1].Type == type && (values[2].Type == type || values[2].Type == ShaderValueType.Float):
                values[2] = Broadcast(values[2], Width(values[0]), at);
                return graph.GlslNumeric(name, type, at, values);
            case "smoothstep" when values.Take(2).All(edge => edge.Type == values[2].Type || edge.Type == ShaderValueType.Float):
                int width = Width(values[2]);
                values[0] = Broadcast(values[0], width, at);
                values[1] = Broadcast(values[1], width, at);
                return graph.GlslNumeric(name, values[2].Type, at, values);
            case "pow" when same:
                return graph.GlslNumeric(name, type, at, values);
            default:
                return null;
        }
    }
    internal Value Call(string name,IReadOnlyList<Value> a,ShaderSourceSpan at)
    {
        int expected=name switch {"float" or "vec2" or "vec3" or "vec4"=>-2,"abs" or "floor" or "fract" or "exp" or "sin" or "cos" or "tan" or "sqrt" or "inversesqrt" or "log" or "sign" or "length" or "normalize"=>1,
            "min" or "max" or "dot" or "pow" or "mod" or "step" or "distance" or "cross" or "reflect"=>2,"clamp" or "mix" or "smoothstep" or "refract"=>3,"atan"=>-3,_=>-1};
        if(expected==-1)
        {

            static int Distance(string x,string y){var row=Enumerable.Range(0,y.Length+1).ToArray();for(int i=1;i<=x.Length;i++){int diagonal=row[0];row[0]=i;for(int j=1;j<=y.Length;j++){int old=row[j];row[j]=Math.Min(Math.Min(row[j]+1,row[j-1]+1),diagonal+(x[i-1]==y[j-1]?0:1));diagonal=old;}}return row[y.Length];}
            string near=string.Join(", ",Builtins.OrderBy(n=>Distance(name,n)).ThenBy(n=>n,StringComparer.Ordinal).Take(3));
            throw new ShaderBuildException(ShaderErrors.Diagnostic("SHADER_GLSL_SYMBOL","Unknown function.",source:at,actual:name,hint:"Candidates: "+near));
        }
        if(expected>=0&&a.Count!=expected || expected==-3&&a.Count is not(1 or 2))throw TypeError(at,"Incorrect function argument count.",name);
        if(expected==-2){int width=name=="float"?1:name[^1]-'0';return Vector(a,width,at);}
        if (name is "dot" or "distance" or "length" or "normalize" or "cross" or "reflect" or "inversesqrt" or "mix" or "smoothstep" or "pow"
            && ThreeBuiltin(name, a, at) is { } intrinsic) return intrinsic;
        if(name is "abs" or "floor" or "fract" or "exp" or "sin" or "cos" or "sqrt" or "log")return Map(name,a[0],at);
        Value One()=>Scalar(1,at);Value Two()=>Scalar(2,at);Value Zero()=>Scalar(0,at);
        Value Add(Value x,Value y)=>Binary("+",x,y,at);Value Sub(Value x,Value y)=>Binary("-",x,y,at);Value Mul(Value x,Value y)=>Binary("*",x,y,at);Value Div(Value x,Value y)=>Binary("/",x,y,at);
        if(name is "min" or "max")return Binary(name,a[0],a[1],at);
        if(name=="dot")return Dot(a[0],a[1],at);
        if(name=="pow")return Pow(a[0],a[1],at);
        if(name=="atan")return Binary("atan2",a[0],a.Count==2?a[1]:One(),at);
        if(name=="tan")return Div(Map("sin",a[0],at),Map("cos",a[0],at));
        if(name=="inversesqrt")return Div(One(),Map("sqrt",a[0],at));
        if(name=="mod")return Sub(a[0],Mul(a[1],Map("floor",Div(a[0],a[1]),at)));
        if(name=="clamp")return Binary("min",Binary("max",a[0],a[1],at),a[2],at);
        if(name=="mix")return Add(a[0],Mul(Sub(a[1],a[0]),a[2]));
        if(name=="step") {int width=Math.Max(Width(a[0]),Width(a[1]));var edge=Broadcast(a[0],width,at);var x=Broadcast(a[1],width,at);return Vector(Enumerable.Range(0,width).Select(i=>Select(Binary("<",Component(x,i,at),Component(edge,i,at),at),Zero(),One(),at)),width,at);}
        if(name=="smoothstep") {var t=Call("clamp",[Div(Sub(a[2],a[0]),Sub(a[1],a[0])),Zero(),One()],at);return Mul(Mul(t,t),Sub(Scalar(3,at),Mul(Two(),t)));}
        if(name=="sign") {int width=Width(a[0]);return Vector(Enumerable.Range(0,width).Select(i=>{var x=Component(a[0],i,at);return Select(Binary("<",x,Zero(),at),Scalar(-1,at),Select(Binary(">",x,Zero(),at),One(),Zero(),at),at);}),width,at);}
        if(name=="length")return Map("sqrt",Dot(a[0],a[0],at),at);
        if(name=="distance"){var d=Sub(a[0],a[1]);return Map("sqrt",Dot(d,d,at),at);}
        if(name=="normalize")return Div(a[0],Map("sqrt",Dot(a[0],a[0],at),at));
        if(name=="reflect")return Sub(a[0],Mul(Mul(Two(),Dot(a[1],a[0],at)),a[1]));
        if(name=="refract")
        {
            if(a[0].Type!=a[1].Type||a[0].Type==ShaderValueType.Bool||Width(a[2])!=1||a[2].Type==ShaderValueType.Bool)throw TypeError(at,"refract requires matching numeric incident and normal types and a scalar eta.");
            var d=Dot(a[1],a[0],at);var k=Sub(One(),Mul(Mul(a[2],a[2]),Sub(One(),Mul(d,d))));
            var transmitted=Sub(Mul(a[2],a[0]),Mul(Add(Mul(a[2],d),Map("sqrt",Binary("max",k,Zero(),at),at)),a[1]));
            return Select(Binary("<",k,Zero(),at),Broadcast(Zero(),Width(a[0]),at),transmitted,at);
        }
        if(name=="cross") {if(Width(a[0])!=3||Width(a[1])!=3)throw TypeError(at,"cross requires vec3 operands.");Value C(int i,int j,int k,int l)=>Sub(Mul(Component(a[0],i,at),Component(a[1],j,at)),Mul(Component(a[0],k,at),Component(a[1],l,at)));return Vector([C(1,2,2,1),C(2,0,0,2),C(0,1,1,0)],3,at);}
        throw TypeError(at,"Unsupported function.",name);
    }
}
