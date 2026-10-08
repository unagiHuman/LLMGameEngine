using System.Numerics;

namespace Engine.Rendering;

/// <summary>CPU interpretation of the public expression semantics, for diagnostics and small numerical references.</summary>
public static class ShaderEvaluator
{
    public static Vector4 Evaluate(ShaderProgram program, IReadOnlyDictionary<string, Vector4> parameters)
        => EvaluateCore(program, parameters, null);
    /// <summary>Resolve named samples through an explicit trusted CPU reference. Depth uses the callback's X component and LOD zero.</summary>
    public static Vector4 Evaluate(ShaderProgram program, IReadOnlyDictionary<string, Vector4> parameters,
        Func<string, Vector2, float, Vector4> sampler)
    {
        ArgumentNullException.ThrowIfNull(sampler);
        return EvaluateCore(program, parameters, sampler);
    }
    /// <summary>Evaluate current-view coordinate operations with an explicit trusted camera and Depth extent.</summary>
    public static Vector4 Evaluate(ShaderProgram program,IReadOnlyDictionary<string,Vector4> parameters,RenderViewInputs view,
        int depthWidth,int depthHeight,Func<string,Vector2,float,Vector4>? sampler=null)
    {ArgumentNullException.ThrowIfNull(view);return EvaluateCore(program,parameters,sampler,view,depthWidth,depthHeight);}
    private static Vector4 EvaluateCore(ShaderProgram program, IReadOnlyDictionary<string, Vector4> parameters,
        Func<string, Vector2, float, Vector4>? sampler,RenderViewInputs? view=null,int depthWidth=0,int depthHeight=0)
    {
        ArgumentNullException.ThrowIfNull(program);
        if(program.SurfaceOutputs is not null)throw ShaderErrors.Fail("SHADER_REFERENCE_SURFACE","Use EvaluateSurface to inspect all declared surface fields.");
        if(program.ComputePairOutputs is not null)throw ShaderErrors.Fail("SHADER_REFERENCE_COMPUTE_PAIR","A paired Compute program cannot be evaluated as one float4 output.");
        var values=EvaluateNodes(program,parameters,sampler,view,depthWidth,depthHeight);Vector4 output=values[program.OutputNodeId];
        if(!RenderMath.Finite(output))throw ShaderErrors.Fail("SHADER_REFERENCE_NONFINITE","The output contains a nonfinite value.");return output;
    }
    public static MaterialSurfaceValue EvaluateSurface(ShaderProgram program,IReadOnlyDictionary<string,Vector4> parameters,Func<string,Vector2,float,Vector4>? sampler=null)
    {
        ArgumentNullException.ThrowIfNull(program);var s=program.SurfaceOutputs??throw ShaderErrors.Fail("SHADER_REFERENCE_SURFACE","The program has no Surface outputs.");
        var values=EvaluateNodes(program,parameters,sampler);Vector3 Three(int i)=>new(values[i].X,values[i].Y,values[i].Z);
        var value=new MaterialSurfaceValue(values[s.BaseColor],values[s.Metallic].X,values[s.Roughness].X,Three(s.Emission),Three(s.Normal)){LightingRadiance=s.LightingRadiance is {} light?Three(light):null};
        if(value.LightingRadiance is {} radiance&&(!RenderMath.Finite(radiance)||radiance.X<0||radiance.Y<0||radiance.Z<0))throw ShaderErrors.Fail("SHADER_SURFACE_LIGHTING_VALUE","Lighting radiance must be finite and nonnegative.");
        if(!RenderMath.Finite(value.BaseColor)||!float.IsFinite(value.Metallic)||!float.IsFinite(value.Roughness)||!RenderMath.Finite(value.Emission)||!RenderMath.Finite(value.Normal)||value.BaseColor.W!=1||value.BaseColor.X<0||value.BaseColor.Y<0||value.BaseColor.Z<0||value.Metallic is <0 or >1||value.Roughness is <0 or >1||value.Emission.X<0||value.Emission.Y<0||value.Emission.Z<0||!float.IsFinite(value.Normal.LengthSquared())||value.Normal.LengthSquared()<1e-8f)
            throw ShaderErrors.Fail("SHADER_SURFACE_VALUE","Opaque surface fields must be finite, nonnegative colors, alpha one, metallic/roughness in [0,1] and a nonzero normal.");
        return value;
    }
    private static Vector4[] EvaluateNodes(ShaderProgram program,IReadOnlyDictionary<string,Vector4> parameters,Func<string,Vector2,float,Vector4>? sampler,RenderViewInputs? cameraView=null,int depthWidth=0,int depthHeight=0)
    {
        ArgumentNullException.ThrowIfNull(program); ArgumentNullException.ThrowIfNull(parameters);
        ShaderValidation.Program(program); var values = new Vector4[program.NodeData.Length];
        bool sampled=program.ResourceData.Length>0,view=RenderViewInputs.RequiresView(program),surface=program.SurfaceOutputs is not null;
        foreach (ShaderNode node in program.NodeData)
        {
            Vector4 A(int index) => values[node.Arguments[index]];
            Vector4 ViewValue()
            {
                if(cameraView is null)throw ShaderErrors.Fail("SHADER_REFERENCE_VIEW","Supply the explicit current View and Depth extent to evaluate coordinate operations.",node);
                try
                {
                    if(node.Operation==ShaderOperation.ViewEye)return new(cameraView.Eye,0);
                    if(node.Operation==ShaderOperation.ViewTexelSize){_=RenderViewInputs.TexelUv(Vector2.Zero,depthWidth,depthHeight);return new(1f/depthWidth,1f/depthHeight,0,0);}
                    if(node.Operation==ShaderOperation.ViewTexelUv){var uv=RenderViewInputs.TexelUv(new(A(0).X,A(0).Y),depthWidth,depthHeight);return new(uv.X,uv.Y,0,0);}
                    if(node.Operation==ShaderOperation.ViewDepthMonotonic)return new(cameraView.DepthIsMonotonic(new(A(0).X,A(0).Y))?1:0,0,0,0);
                    if(node.Operation==ShaderOperation.ViewIncidentDirection)return new(cameraView.IncidentDirection(new(A(0).X,A(0).Y,A(0).Z)),0);
                    if(node.Operation is ShaderOperation.ViewProjectedUv or ShaderOperation.ViewProjectedDepth or ShaderOperation.ViewProjectedValid)
                    {
                        var projected=cameraView.Project(new(A(0).X,A(0).Y,A(0).Z));
                        return node.Operation==ShaderOperation.ViewProjectedUv?new(projected.Uv.X,projected.Uv.Y,0,0):new(node.Operation==ShaderOperation.ViewProjectedValid?projected.Valid?1:0:projected.DeviceDepth,0,0,0);
                    }
                    var sample=cameraView.Sample(new(A(0).X,A(0).Y),A(1).X);
                    return node.Operation switch{ShaderOperation.ViewWorldPosition=>new(sample.WorldPosition,0),ShaderOperation.ViewDepth=>new(sample.ViewDepth,0,0,0),ShaderOperation.ViewDistance=>new(sample.CameraDistance,0,0,0),_=>new(sample.SurfaceValid?1:0,0,0,0)};
                }
                catch(RenderContractException e){throw ShaderErrors.Fail("SHADER_REFERENCE_VIEW",e.Code,node);}
            }
            Vector4 Sample()
            {
                if (sampler is null) throw ShaderErrors.Fail("SHADER_REFERENCE_RESOURCE", "Supply an explicit resource sampling reference.", node, actual: node.Name);
                var uv = new Vector2(A(0).X, A(0).Y); float lod = A(1).X;
                if (!float.IsFinite(uv.X) || !float.IsFinite(uv.Y) || !float.IsFinite(lod))
                    throw ShaderErrors.Fail("SHADER_REFERENCE_NONFINITE", "Sampling UV and explicit LOD must be finite.", node);
                var sample = sampler(node.Name!, uv, lod);
                for (int i = 0; i < ShaderTypes.Components(node.Type); i++)
                    if (!float.IsFinite(Component(sample, i))) throw ShaderErrors.Fail("SHADER_REFERENCE_NONFINITE", "The sample contains a nonfinite value.", node);
                return Shape(sample, node.Type);
            }
            Vector4 ConditionalSample()
            {
                if(!float.IsFinite(A(0).X)||!float.IsFinite(A(0).Y)||!float.IsFinite(A(1).X))
                    throw ShaderErrors.Fail("SHADER_REFERENCE_NONFINITE","Conditional sampling coordinates and LOD must be finite even when disabled.",node);
                for(int i=0;i<ShaderTypes.Components(node.Type);i++)if(!float.IsFinite(Component(A(3),i)))
                    throw ShaderErrors.Fail("SHADER_REFERENCE_NONFINITE","Conditional sampling fallback must be finite even when enabled.",node);
                return A(2).X!=0?Sample():A(3);
            }
            Vector4 result;
            if (node.Operation is ShaderOperation.Input or ShaderOperation.Uniform)
            {
                if (!parameters.TryGetValue(node.Name!, out result)) throw ShaderErrors.Fail("SHADER_REFERENCE_PARAMETER", "A parameter value is missing.", node, actual: node.Name);
                for (int i = 0; i < ShaderTypes.Components(node.Type); i++)
                    if (!float.IsFinite(Component(result, i))) throw ShaderErrors.Fail("SHADER_REFERENCE_NONFINITE", "Parameter values must be finite.", node);
                if (node.Type == ShaderValueType.Bool && result.X is not (0 or 1)) throw ShaderErrors.Fail("SHADER_REFERENCE_BOOL", "A bool value must be zero or one.", node);
                result = Shape(result, node.Type);
            }
            else result = node.Operation switch
            {
                ShaderOperation.Constant => Constant(node),
                ShaderOperation.SampleBufferTexel => throw ShaderErrors.Fail("SHADER_REFERENCE_BUFFER_TEXEL", "Raw buffer texel loads require GPU Capture or a dedicated raw-texel reference; a normalized sampler does not provide the resolved resource extent.", node),
                ShaderOperation.Add => Zip(A(0), A(1), node.Type, (a, b) => a + b),
                ShaderOperation.Subtract => Zip(A(0), A(1), node.Type, (a, b) => a - b),
                ShaderOperation.Multiply => Zip(A(0), A(1), node.Type, (a, b) => a * b),
                ShaderOperation.Divide => Zip(A(0), A(1), node.Type, (a, b) =>
                {
                    if((sampled||view||surface)&&(b==0||!float.IsFinite(a)||!float.IsFinite(b)))
                        throw ShaderErrors.Fail("SHADER_REFERENCE_NONFINITE", "Sampled and View Shader division requires finite operands and a nonzero denominator, even if a later operation hides its result.", node);
                    float quotient=a/b;
                    if((view&&!sampled||surface)&&!float.IsFinite(quotient))
                        throw ShaderErrors.Fail("SHADER_REFERENCE_NONFINITE", "Resource-free View Shader division requires a finite quotient, even if a later operation hides its result.", node);
                    return quotient;
                }),
                ShaderOperation.Scale => Map(A(0), node.Type, value => value * A(1).X),
                ShaderOperation.Broadcast => new(A(0).X, A(0).X, A(0).X, 0),
                ShaderOperation.Rgb => new(A(0).X, A(0).Y, A(0).Z, 0),
                ShaderOperation.Compose => new(A(0).X, A(0).Y, A(0).Z, A(1).X),
                ShaderOperation.Max => Zip(A(0), A(1), node.Type, MathF.Max),
                ShaderOperation.Min => Zip(A(0), A(1), node.Type, MathF.Min),
                ShaderOperation.Dot => new(A(0).X * A(1).X + A(0).Y * A(1).Y + A(0).Z * A(1).Z, 0, 0, 0),
                ShaderOperation.Lerp => Zip(A(0), A(1), node.Type, (a, b) => a + (b - a) * A(2).X),
                ShaderOperation.Saturate => Map(A(0), node.Type, value => Math.Clamp(value, 0, 1)),
                ShaderOperation.Exp => Map(A(0), node.Type, MathF.Exp),
                ShaderOperation.Pow => Map(A(0), node.Type, value => MathF.Pow(value, A(1).X)),
                ShaderOperation.Less => new(A(0).X < A(1).X ? 1 : 0, 0, 0, 0),
                ShaderOperation.Select => A(0).X != 0 ? A(1) : A(2),
                ShaderOperation.LinearToSrgb => new(RenderMath.EncodeSrgb(A(0).X), RenderMath.EncodeSrgb(A(0).Y), RenderMath.EncodeSrgb(A(0).Z), 0),
                ShaderOperation.Native => throw ShaderErrors.Fail("SHADER_REFERENCE_NATIVE", "Native Slang is not executed as CLR code; supply a separate trusted reference or GPU capture.", node),
                ShaderOperation.Sample2D => Sample(),
                ShaderOperation.Sample2DWhen => ConditionalSample(),
                ShaderOperation.SampleSurfaceIdentity => throw ShaderErrors.Fail("SHADER_REFERENCE_SURFACE_IDENTITY", "Surface identity requires the actual integer ObjectId and same-frame Depth attachments; the generic floating-point sampler cannot provide this GPU context.", node),
                _ when RenderPreviousViewShader.IsOperation(node.Operation)=>throw ShaderErrors.Fail("SHADER_REFERENCE_PREVIOUS_VIEW", "Previous View projection requires the previous completed camera context; the current View reference is insufficient.", node),
                _ when RenderViewShader.IsOperation(node.Operation)=>ViewValue(),
                _ => throw ShaderErrors.Fail("SHADER_OPERATION_UNSUPPORTED", "The operation has no CPU reference.", node)
            };
            values[node.Id] = result;
        }
        Vector4 output = values[program.OutputNodeId];
        if (!float.IsFinite(output.X) || !float.IsFinite(output.Y) || !float.IsFinite(output.Z) || !float.IsFinite(output.W))
            throw ShaderErrors.Fail("SHADER_REFERENCE_NONFINITE", "The output contains a nonfinite value.");
        return values;
    }
    private static Vector4 Constant(ShaderNode node) => new(node.Values[0], node.Values.Length > 1 ? node.Values[1] : 0,
        node.Values.Length > 2 ? node.Values[2] : 0, node.Values.Length > 3 ? node.Values[3] : 0);
    private static Vector4 Shape(Vector4 value, ShaderValueType type) => new(value.X, ShaderTypes.Components(type) >= 2 ? value.Y : 0,
        ShaderTypes.Components(type) >= 3 ? value.Z : 0, ShaderTypes.Components(type) >= 4 ? value.W : 0);
    private static Vector4 Map(Vector4 value, ShaderValueType type, Func<float, float> apply) => new(apply(value.X), ShaderTypes.Components(type) >= 2 ? apply(value.Y) : 0,
        ShaderTypes.Components(type) >= 3 ? apply(value.Z) : 0, ShaderTypes.Components(type) >= 4 ? apply(value.W) : 0);
    private static Vector4 Zip(Vector4 a, Vector4 b, ShaderValueType type, Func<float, float, float> apply) => new(apply(a.X, b.X), ShaderTypes.Components(type) >= 2 ? apply(a.Y, b.Y) : 0,
        ShaderTypes.Components(type) >= 3 ? apply(a.Z, b.Z) : 0, ShaderTypes.Components(type) >= 4 ? apply(a.W, b.W) : 0);
    private static float Component(Vector4 value, int index) => index switch { 0 => value.X, 1 => value.Y, 2 => value.Z, _ => value.W };
}
