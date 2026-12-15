using System.Numerics;

namespace Engine.Rendering;

/// <summary>CPU interpretation of the public expression semantics, for diagnostics and small numerical references.</summary>
public static class ShaderEvaluator
{
    /// <summary>Evaluate both local-space roots of an authored vertex program.</summary>
    public static (Vector3 Position,Vector3 Normal) EvaluateVertex(ShaderProgram program,IReadOnlyDictionary<string,Vector4> parameters)
    {
        ArgumentNullException.ThrowIfNull(program);
        int normal=program.VertexNormalNodeId??throw ShaderErrors.Fail("SHADER_REFERENCE_VERTEX","The program has no authored vertex normal.");
        var values=EvaluateNodes(program,parameters,null);var p=values[program.OutputNodeId];var n=values[normal];
        if(!RenderMath.Finite(p)||!RenderMath.Finite(n))throw ShaderErrors.Fail("SHADER_REFERENCE_NONFINITE","The vertex output contains a nonfinite value.");
        return (new(p.X,p.Y,p.Z),new(n.X,n.Y,n.Z));
    }
    public static Vector4 Evaluate(ShaderProgram program, IReadOnlyDictionary<string, Vector4> parameters)
        => EvaluateCore(program, parameters, null);
    // The Fold interpreter is a test oracle only; the public reference keeps its existing refusal.
    internal static Vector4 EvaluateFoldForTest(ShaderProgram program, IReadOnlyDictionary<string, Vector4> parameters)
        => EvaluateCore(program, parameters, null, allowFoldForTest:true);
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
        Func<string, Vector2, float, Vector4>? sampler,RenderViewInputs? view=null,int depthWidth=0,int depthHeight=0,bool allowFoldForTest=false)
    {
        ArgumentNullException.ThrowIfNull(program);
        if(program.SurfaceOutputs is not null)throw ShaderErrors.Fail("SHADER_REFERENCE_SURFACE","Use EvaluateSurface to inspect all declared surface fields.");
        if(program.ComputePairOutputs is not null)throw ShaderErrors.Fail("SHADER_REFERENCE_COMPUTE_PAIR","A paired Compute program cannot be evaluated as one float4 output.");
        var values=EvaluateNodes(program,parameters,sampler,view,depthWidth,depthHeight,allowFoldForTest);Vector4 output=values[program.OutputNodeId];
        if(!RenderMath.Finite(output))throw ShaderErrors.Fail("SHADER_REFERENCE_NONFINITE","The output contains a nonfinite value.");return output;
    }
    public static MaterialSurfaceValue EvaluateSurface(ShaderProgram program,IReadOnlyDictionary<string,Vector4> parameters,Func<string,Vector2,float,Vector4>? sampler=null)
    {
        ArgumentNullException.ThrowIfNull(program);
        program = program.ThreeShadowCoverage ?? program;
        var s=program.SurfaceOutputs??throw ShaderErrors.Fail("SHADER_REFERENCE_SURFACE","The program has no Surface outputs.");
        var values=EvaluateNodes(program,parameters,sampler);Vector3 Three(int i)=>new(values[i].X,values[i].Y,values[i].Z);
        var value=new MaterialSurfaceValue(values[s.BaseColor],values[s.Metallic].X,values[s.Roughness].X,Three(s.Emission),Three(s.Normal)){LightingRadiance=s.LightingRadiance is {} light?Three(light):null};
        if(value.LightingRadiance is {} radiance&&(!RenderMath.Finite(radiance)||radiance.X<0||radiance.Y<0||radiance.Z<0))throw ShaderErrors.Fail("SHADER_SURFACE_LIGHTING_VALUE","Lighting radiance must be finite and nonnegative.");
        bool validAlpha=MaterialShaderAuthoring.IsGlslLit(program)||MaterialShaderAuthoring.IsPremultiplied(program)||MaterialShaderAuthoring.IsMasked(program)||MaterialShaderAuthoring.IsStraightAlpha(program)?value.BaseColor.W is >=0 and <=1:value.BaseColor.W==1;
        if(!RenderMath.Finite(value.BaseColor)||!float.IsFinite(value.Metallic)||!float.IsFinite(value.Roughness)||!RenderMath.Finite(value.Emission)||!RenderMath.Finite(value.Normal)||!validAlpha||value.BaseColor.X<0||value.BaseColor.Y<0||value.BaseColor.Z<0||value.Metallic is <0 or >1||value.Roughness is <0 or >1||value.Emission.X<0||value.Emission.Y<0||value.Emission.Z<0||!float.IsFinite(value.Normal.LengthSquared())||value.Normal.LengthSquared()<1e-8f)
            throw ShaderErrors.Fail("SHADER_SURFACE_VALUE","Surface fields must be finite with valid opacity, nonnegative colors, metallic/roughness in [0,1] and a nonzero normal.");
        if(s.Temporal is {} temporal){var point=Three(temporal.PreviousWorldPosition);float identity=values[temporal.Identity].X,reactive=values[temporal.Reactive].X;
            if(!RenderMath.Finite(point)||!float.IsFinite(identity)||identity is <1 or >16777216||identity!=MathF.Floor(identity)||!float.IsFinite(reactive)||reactive is <0 or >1)throw ShaderErrors.Fail("SHADER_TEMPORAL_SURFACE_VALUE","Previous point must be finite; identity is exact1..16777216 and reactive is unit.");
            value=value with{Temporal=new(point,values[temporal.Valid].X!=0,identity,reactive)};}
        if (s.Physical is { } physical)
        {
            var coat = values[physical.CoatAnisotropy];
            var coatNormal = Three(physical.CoatNormal);
            float coatLengthSquared = coatNormal.LengthSquared();
            var film = values[physical.Film];
            var specular = values[physical.Specular];
            var sheen = values[physical.Sheen];
            float ior = values[physical.Ior].X;
            static bool InUnitInterval(Vector4 v) =>
                RenderMath.Finite(v) && Vector4.Clamp(v, Vector4.Zero, Vector4.One) == v;
            if (!RenderMath.Finite(coat) || !InUnitInterval(new(coat.X, coat.Y, coat.Z, 0)) ||
                !RenderMath.Finite(coatNormal) || coat.X > 0 && (!float.IsFinite(coatLengthSquared) || coatLengthSquared < 1e-8f) ||
                !RenderMath.Finite(film) || film.X is < 0 or > 1 || film.Y < 1 || film.Z < 0 ||
                !float.IsFinite(ior) || ior < 1 || !InUnitInterval(specular) || !InUnitInterval(sheen))
                throw ShaderErrors.Fail("SHADER_SURFACE_PHYSICAL_VALUE", "Physical outputs require finite normal and rotation, valid unit factors, nonnegative film thickness and IOR >= 1.");
            value = value with { Physical = new(coat.X, coat.Y, coatNormal, coat.Z, coat.W, film.X, film.Y, film.Z,
                ior, Three(physical.Specular), specular.W, Three(physical.Sheen), sheen.W) };
        }
        return value;
    }
    private static Vector4[] EvaluateNodes(ShaderProgram program,IReadOnlyDictionary<string,Vector4> parameters,Func<string,Vector2,float,Vector4>? sampler,RenderViewInputs? cameraView=null,int depthWidth=0,int depthHeight=0,bool allowFoldForTest=false,ShaderGraphFunction? function=null,ShaderGlslControl.Invocation? invocation=null)
    {
        ArgumentNullException.ThrowIfNull(program); ArgumentNullException.ThrowIfNull(parameters);
        if (function is null) ShaderValidation.Program(program);
        var activeNodes = function is null ? program.NodeData.ToArray() : function.NodeData.ToArray();
        var values = new Vector4[activeNodes.Length];
        if (invocation is null && program.UsesGlslRuntimeControl) invocation = new();
        var control = invocation is not null && activeNodes.Any(ShaderGlslControl.IsOperation)
            ? new ShaderGlslControl.Interpreter(activeNodes, values, invocation) : null;
        bool sampled=program.ResourceData.Length>0,view=RenderViewInputs.RequiresView(program),surface=program.SurfaceOutputs is not null;
        var projectedDepthArguments=program.NodeData.ToArray().Where(n=>n.Operation==ShaderOperation.ViewProjectedViewDepth).Select(n=>n.Arguments[0]).ToHashSet();
        void EvaluateOne(ShaderNode node)
        {
            Vector4 A(int index) => values[node.Arguments[index]];
            Vector4 ViewValue()
            {
                if(cameraView is null)throw ShaderErrors.Fail("SHADER_REFERENCE_VIEW","Supply the explicit current View and Depth extent to evaluate coordinate operations.",node);
                try
                {
                    if(node.Operation==ShaderOperation.ViewEye)return new(cameraView.Eye,0);
                    if (node.Operation == ShaderOperation.ViewMatrixColumn)
                    {
                        var column = (int)A(0).X;
                        var matrix = column < 4 ? cameraView.InverseViewProjection : cameraView.ViewProjection;
                        return (column % 4) switch
                        {
                            0 => new(matrix.M11, matrix.M12, matrix.M13, matrix.M14),
                            1 => new(matrix.M21, matrix.M22, matrix.M23, matrix.M24),
                            2 => new(matrix.M31, matrix.M32, matrix.M33, matrix.M34),
                            _ => new(matrix.M41, matrix.M42, matrix.M43, matrix.M44)
                        };
                    }
                    if(node.Operation==ShaderOperation.ViewTexelSize){_=RenderViewInputs.TexelUv(Vector2.Zero,depthWidth,depthHeight);return new(1f/depthWidth,1f/depthHeight,0,0);}
                    if(node.Operation==ShaderOperation.ViewTexelUv){var uv=RenderViewInputs.TexelUv(new(A(0).X,A(0).Y),depthWidth,depthHeight);return new(uv.X,uv.Y,0,0);}
                    if(node.Operation==ShaderOperation.ViewDepthBounds)return cameraView.DepthBounds(new(A(0).X,A(0).Y),new(A(1).X,A(1).Y),A(2).X,A(3).X);
                    if(node.Operation==ShaderOperation.ViewDepthMonotonic)return new(cameraView.DepthIsMonotonic(new(A(0).X,A(0).Y))?1:0,0,0,0);
                    if(node.Operation==ShaderOperation.ViewIncidentDirection)return new(cameraView.IncidentDirection(new(A(0).X,A(0).Y,A(0).Z)),0);
                    if(node.Operation is ShaderOperation.ViewProjectedUv or ShaderOperation.ViewProjectedDepth or ShaderOperation.ViewProjectedValid or ShaderOperation.ViewProjectedViewDepth)
                    {
                        if(projectedDepthArguments.Contains(node.Arguments[0]))
                        {
                            var projectedDepth=cameraView.ProjectWithDepth(new(A(0).X,A(0).Y,A(0).Z));
                            return node.Operation==ShaderOperation.ViewProjectedUv?new(projectedDepth.Uv.X,projectedDepth.Uv.Y,0,0):new(node.Operation switch{ShaderOperation.ViewProjectedValid=>projectedDepth.Valid?1:0,ShaderOperation.ViewProjectedViewDepth=>projectedDepth.ViewDepth,_=>projectedDepth.DeviceDepth},0,0,0);
                        }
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
                for (int i = 0; i < ShaderTypes.Components(node.Type) && (function is null || program.NumericChecks == ShaderNumericChecks.PerNode); i++)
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
                ShaderOperation.GlslTypedNumeric when ShaderGlslTypedNumeric.IsVisualFloat(node.Name) => ShaderGlslTypedNumeric.EvaluateVisualFloat(node, activeNodes, values),
                ShaderOperation.GlslTypedNumeric when invocation is not null => ShaderGlslTypedNumeric.EvaluateControlInteger(node, activeNodes, values),
                ShaderOperation.GlslTypedNumeric => throw ShaderErrors.Fail("SHADER_REFERENCE_GLSL_TYPED_NUMERIC", "Use GPU Capture to evaluate typed GLSL numerical operations.", node),
                ShaderOperation.UniformIndex => values[UniformIndexSource.Resolve(node, activeNodes, A(0).X)],
                ShaderOperation.Constant => Constant(node),
                ShaderOperation.SampleBufferTexel or ShaderOperation.BufferExtent => throw ShaderErrors.Fail("SHADER_REFERENCE_BUFFER_TEXEL", "Raw buffer texel loads require GPU Capture or a dedicated raw-texel reference; a normalized sampler does not provide the resolved resource extent.", node),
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
                ShaderOperation.Components => SelectComponents(A(0), node.Values),
                ShaderOperation.NumericConstruct => new(A(0).X, A(1).X, node.Arguments.Length >= 3 ? A(2).X : 0, node.Arguments.Length >= 4 ? A(3).X : 0),
                ShaderOperation.Abs => Map(A(0), node.Type, MathF.Abs),
                ShaderOperation.Floor => Map(A(0), node.Type, MathF.Floor),
                ShaderOperation.Frac => Map(A(0), node.Type, value => value - MathF.Floor(value)),
                ShaderOperation.Equal => new(A(0).X == A(1).X ? 1 : 0, 0, 0, 0),
                ShaderOperation.Not => new(A(0).X == 0 ? 1 : 0, 0, 0, 0),
                ShaderOperation.And => new(A(0).X != 0 && A(1).X != 0 ? 1 : 0, 0, 0, 0),
                ShaderOperation.Or => new(A(0).X != 0 || A(1).X != 0 ? 1 : 0, 0, 0, 0),
                ShaderOperation.Max => Zip(A(0), A(1), node.Type, MathF.Max),
                ShaderOperation.Min => Zip(A(0), A(1), node.Type, MathF.Min),
                ShaderOperation.Dot => new(A(0).X * A(1).X + A(0).Y * A(1).Y + A(0).Z * A(1).Z, 0, 0, 0),
                ShaderOperation.Lerp => Zip(A(0), A(1), node.Type, (a, b) => a + (b - a) * A(2).X),
                ShaderOperation.Saturate => Map(A(0), node.Type, value => Math.Clamp(value, 0, 1)),
                ShaderOperation.Exp => Map(A(0), node.Type, MathF.Exp),
                ShaderOperation.Sin => Map(A(0), node.Type, MathF.Sin),
                ShaderOperation.GlslGradientLod when node.Arguments.Length == 0 => Vector4.Zero,
                ShaderOperation.GlslGradientLod
                    => throw ShaderErrors.Fail("SHADER_REFERENCE_TEXTURE_GRAD", "Gradient LOD requires the resolved numerical texture extent. Use GPU capture.", node),
                ShaderOperation.GlslDerivativeX or ShaderOperation.GlslDerivativeY
                    or ShaderOperation.FragmentDerivativeX or ShaderOperation.FragmentDerivativeY or ShaderOperation.TextureFootprintLod or ShaderOperation.SampleImageImplicit
                    => throw ShaderErrors.Fail("SHADER_REFERENCE_FRAGMENT_DERIVATIVE", "Screen derivatives require neighbouring fragment invocations. Use GPU capture.", node),
                ShaderOperation.Cos => Map(A(0), node.Type, MathF.Cos),
                ShaderOperation.Sqrt => Map(A(0), node.Type, MathF.Sqrt),
                ShaderOperation.Log => Map(A(0), node.Type, MathF.Log),
                ShaderOperation.Atan2 => Zip(A(0), A(1), node.Type, MathF.Atan2),
                ShaderOperation.Pow => Map(A(0), node.Type, value => MathF.Pow(value, A(1).X)),
                ShaderOperation.Less => new(A(0).X < A(1).X ? 1 : 0, 0, 0, 0),
                ShaderOperation.Select => A(0).X != 0 ? A(1) : A(2),
                ShaderOperation.LinearToSrgb => new(RenderMath.EncodeSrgb(A(0).X), RenderMath.EncodeSrgb(A(0).Y), RenderMath.EncodeSrgb(A(0).Z), 0),
                ShaderOperation.Native => throw ShaderErrors.Fail("SHADER_REFERENCE_NATIVE", "Native Slang is not executed as CLR code; supply a separate trusted reference or GPU capture.", node),
                ShaderOperation.Call => EvaluateCall(),
                ShaderOperation.Sample2D => Sample(),
                ShaderOperation.Sample2DWhen => ConditionalSample(),
                ShaderOperation.SampleSurfaceIdentity => throw ShaderErrors.Fail("SHADER_REFERENCE_SURFACE_IDENTITY", "Surface identity requires the actual integer ObjectId and same-frame Depth attachments; the generic floating-point sampler cannot provide this GPU context.", node),
                ShaderOperation.FoldIndex or ShaderOperation.FoldAccumulator or ShaderOperation.FoldRange => throw ShaderErrors.Fail("SHADER_REFERENCE_FOLD", "Fold execution requires a trusted independent oracle or GPU capture.", node),
                _ when RenderPreviousViewShader.IsOperation(node.Operation)=>throw ShaderErrors.Fail("SHADER_REFERENCE_PREVIOUS_VIEW", "Previous View projection requires the previous completed camera context; the current View reference is insufficient.", node),
                _ when RenderViewShader.IsOperation(node.Operation)=>ViewValue(),
                _ => throw ShaderErrors.Fail("SHADER_OPERATION_UNSUPPORTED", "The operation has no CPU reference.", node)
            };
            if((function is null || program.NumericChecks == ShaderNumericChecks.PerNode) && node.Operation is (ShaderOperation.Sin or ShaderOperation.Cos or ShaderOperation.Sqrt or ShaderOperation.Log or ShaderOperation.Atan2))
                for(int i=0;i<ShaderTypes.Components(node.Type);i++)if(!float.IsFinite(Component(result,i)))throw ShaderErrors.Fail("SHADER_REFERENCE_NONFINITE","A transcendental operation produced a nonfinite value, even if a later selection would hide it.",node);
            if (function is not null && program.NumericChecks == ShaderNumericChecks.PerNode && ShaderTypes.Numeric(node.Type))
                for (int i = 0; i < ShaderTypes.Components(node.Type); i++) if (!float.IsFinite(Component(result, i)))
                    throw ShaderErrors.Fail("SHADER_REFERENCE_NONFINITE", "A graph function node produced a nonfinite value.", node);
            values[node.Id] = result;

            Vector4 EvaluateCall()
            {
                var target = program.GraphFunctionData.First(f => f.Name == node.Name);
                var names = target.Parameters;
                var arguments = new Dictionary<string, Vector4>(StringComparer.Ordinal);
                for (int i = 0; i < names.Length; i++) arguments.Add(names[i].Name, A(i));
                return EvaluateNodes(program, arguments, sampler, cameraView, depthWidth, depthHeight, allowFoldForTest, target, invocation)[target.OutputNodeId];
            }
        }
        var scopeProgram = function?.ScopeProgram() ?? program;
        if(scopeProgram.UsesFoldRanges && (allowFoldForTest || function is not null))
        {
            var nodes=activeNodes;var regions=ShaderFoldRanges.Validate(scopeProgram);
            foreach(var node in nodes.Where(n=>n.Operation is ShaderOperation.Input or ShaderOperation.Uniform))EvaluateOne(node);
            void Finite(Vector4 value,ShaderNode node)
            {
                for(int i=0;i<ShaderTypes.Components(node.Type);i++)
                    if((function is null || program.NumericChecks == ShaderNumericChecks.PerNode) && !float.IsFinite(Component(value,i)))throw ShaderErrors.Fail("SHADER_REFERENCE_NONFINITE","Control-flow values must be finite.",node);
            }
            void EvaluateRange(int start,int end)
            {
                for(int i=start;i<end;i++)
                {
                    var region=regions.Values.Where(r=>r.Start==i&&r.Result.Id<end).OrderByDescending(r=>r.Result.Id).FirstOrDefault();
                    if(region is not null)
                    {
                        var node=region.Result;
                        if(region.Fold)
                        {
                            var value=values[node.Arguments[0]];Finite(value,node);
                            for(int iteration=0;iteration<(int)node.Values[0];iteration++)
                            {
                                values[node.Arguments[1]]=new(iteration,0,0,0);values[node.Arguments[2]]=value;
                                EvaluateRange(region.Start+2,node.Id);value=values[node.Arguments[3]];Finite(value,node);
                            }
                            values[node.Id]=value;
                        }
                        else
                        {
                            var value=values[node.Arguments[1]];Finite(value,node);
                            if(values[node.Arguments[0]].X!=0){EvaluateRange(region.Start,node.Id);value=values[node.Arguments[2]];Finite(value,node);}
                            values[node.Id]=value;
                        }
                        i=node.Id;continue;
                    }
                    if(nodes[i].Operation is ShaderOperation.Input or ShaderOperation.Uniform)continue;
                    if (control?.Step(ref i) == true) continue;
                    EvaluateOne(nodes[i]);
                }
            }
            EvaluateRange(0,nodes.Length);
        }
        else if(!scopeProgram.UsesConditionalRegions)
        {
            if (control is null) foreach(var node in activeNodes)EvaluateOne(node);
            else
            {
                foreach (var node in activeNodes)
                    if (node.Operation is ShaderOperation.Input or ShaderOperation.Uniform) EvaluateOne(node);
                for (int index = 0; index < activeNodes.Length; index++)
                    if (activeNodes[index].Operation is not (ShaderOperation.Input or ShaderOperation.Uniform) && !control.Step(ref index))
                        EvaluateOne(activeNodes[index]);
            }
        }
        else
        {
            var nodes=activeNodes;var regions=ShaderConditionalRegions.Validate(scopeProgram);
            foreach(var node in nodes.Where(n=>n.Operation is ShaderOperation.Input or ShaderOperation.Uniform))EvaluateOne(node);
            void Finite(Vector4 value,ShaderNode node)
            {
                for(int i=0;i<ShaderTypes.Components(node.Type);i++)
                    if((function is null || program.NumericChecks == ShaderNumericChecks.PerNode) && !float.IsFinite(Component(value,i)))throw ShaderErrors.Fail("SHADER_REFERENCE_NONFINITE","Conditional fallback and selected output must be finite.",node);
            }
            void EvaluateRange(int start,int end)
            {
                for(int i=start;i<end;i++)
                {
                    var region=regions.Values.Where(r=>r.Start==i&&r.Result.Id<end).OrderByDescending(r=>r.Result.Id).FirstOrDefault();
                    if(region is not null)
                    {
                        var node=region.Result;var result=values[node.Arguments[1]];Finite(result,node);
                        if(values[node.Arguments[0]].X!=0)
                        {
                            EvaluateRange(region.Start,node.Id);result=values[node.Arguments[2]];Finite(result,node);
                        }
                        values[node.Id]=result;i=node.Id;continue;
                    }
                    if(nodes[i].Operation is ShaderOperation.Input or ShaderOperation.Uniform)continue;
                    if (control?.Step(ref i) == true) continue;
                    EvaluateOne(nodes[i]);
                }
            }
            EvaluateRange(0,nodes.Length);
        }
        if (function is not null) return values;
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
    private static Vector4 SelectComponents(Vector4 value, float[] indices) => new(Component(value, (int)indices[0]),
        indices.Length >= 2 ? Component(value, (int)indices[1]) : 0, indices.Length >= 3 ? Component(value, (int)indices[2]) : 0,
        indices.Length >= 4 ? Component(value, (int)indices[3]) : 0);
    private static float Component(Vector4 value, int index) => index switch { 0 => value.X, 1 => value.Y, 2 => value.Z, _ => value.W };
}
