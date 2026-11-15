using System.Numerics;
using Engine.Rendering;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private static int GlslCpuRun()
    {
        try
        {
            ShaderProgram Material(string source,out ShaderGlslCompiler compiler)
            {
                var graph=new ShaderGraphBuilder();compiler=new(graph);compiler.Bind("vUv",graph.Input<ShaderFloat2>("uv"));
                return graph.Build("glslCpu",compiler.CompileMaterial(source,"test.glsl"));
            }
            Vector4 Eval(ShaderProgram p,float x,float y)=>ShaderEvaluator.Evaluate(p,new Dictionary<string,Vector4>{{"uv",new(x,y,0,0)}});
            const string branch="varying vec2 vUv; float f(float x){ if(x<0.0) return -x; return x; } void main(){ gl_FragColor=vec4(f(vUv.x),vUv.y,0.5,1.0); }";
            var branchProgram=Material(branch,out _);Check("glsl-early-return-negative",Eval(branchProgram,-2,.25f)==new Vector4(2,.25f,.5f,1),"masked early return");
            Check("glsl-early-return-positive",Eval(branchProgram,3,.25f)==new Vector4(3,.25f,.5f,1),"remaining return path");
            var define=Material("#define GAIN 0.5\nvarying vec2 vUv; void main(){gl_FragColor=vec4(vUv * GAIN,0.0,1.0);}",out _);
            Check("glsl-object-macro",Eval(define,1,.5f)==new Vector4(.5f,.25f,0,1),"object macro expands to typed nodes");
            var matrix=Material("varying vec2 vUv; void main(){vec2 a=mat2(1.0,2.0,3.0,4.0)*vUv;gl_FragColor=vec4(a,0.0,1.0);}",out _);
            Check("glsl-mat2-column-major",Eval(matrix,2,3)==new Vector4(11,16,0,1),"GLSL matrix columns");
            var vectorMatrix=Material("varying vec2 vUv; void main(){vec2 a=vUv*mat2(1.0,2.0,3.0,4.0);gl_FragColor=vec4(a,0.0,1.0);}",out _);
            Check("glsl-vector-mat2",Eval(vectorMatrix,2,3)==new Vector4(8,18,0,1),"vector times GLSL matrix");
            var unrolled=Material("varying vec2 vUv; void main(){float a=0.0;for(int i=0;i<4;i++){if(float(i)>vUv.x) break;a+=1.0;}gl_FragColor=vec4(a,0.0,0.0,1.0);}",out var unrolledCompiler);
            Check("glsl-unrolled-break",Eval(unrolled,1,.5f)==new Vector4(2,0,0,1)&&unrolledCompiler.Diagnostics.Any(d=>d.Code=="SHADER_GLSL_LOOP_UNROLLED"),"eager masked break");
            var graph=new ShaderGraphBuilder();var post=new ShaderGlslCompiler(graph);post.Bind("fragCoord",graph.Input<ShaderFloat2>("uv"));
            var fold=post.CompilePost("void mainImage(out vec4 c,in vec2 p){float a=0.0;for(int i=0;i<64;i++){if(a>p.x) break;a+=1.0;}c=vec4(a,0.0,0.0,1.0);}","fold.glsl");
            var foldProgram=graph.Build("foldProbe",fold);Check("glsl-fold-selected",foldProgram.UsesFoldRanges&&post.Diagnostics.Any(d=>d.Code=="SHADER_GLSL_LOOP_FOLD")&&ShaderProgram.ParseJson(foldProgram.CanonicalJson).IrSha256==foldProgram.IrSha256&&ComputeShaderAuthoring.Generate(foldProgram).Success,"fold owns mask and state");
            var fg=new ShaderGraphBuilder();var fc=new ShaderGlslCompiler(fg);fc.Bind("fragCoord",fg.Input<ShaderFloat2>("uv"));
            var fv=fc.CompilePost("float twice(float x){return x*2.0;}void mainImage(out vec4 c,in vec2 p){float a=0.0;for(int i=0;i<4;i++){a+=twice(p.x);}c=vec4(a,0.0,0.0,1.0);}","fold-function.glsl");
            var fp=fg.Build("foldFunction",fv);Check("glsl-fold-pure-function",fp.UsesFoldRanges&&fc.Diagnostics.Any(d=>d.Code=="SHADER_GLSL_LOOP_FOLD")&&ComputeShaderAuthoring.Generate(fp).Success,"inlined pure helper fits carried state");
            var mg=new ShaderGraphBuilder();var mc=GlslInputs.Material(mg,mg.Constant(0f));
            var materialRgba=mc.CompileMaterial("varying vec2 vUv; void main(){gl_FragColor=vec4(vUv,0.5,1.0);}","material.glsl");
            var surface=mg.BuildSurface("glslSurface",GlslOutputs.Material(mg,materialRgba));MaterialShaderAuthoring.Validate(surface,MaterialShaderAuthoring.Vertex());
            var materialValue=ShaderEvaluator.EvaluateSurface(surface,new Dictionary<string,Vector4>{{"uv",new(.25f,.75f,0,0)},{"worldNormal",new(0,0,1,0)}});
            Check("glsl-material-emission",materialValue.BaseColor==new Vector4(0,0,0,1)&&materialValue.Emission==new Vector3(.25f,.75f,.5f),"opaque unlit emission boundary");
            var pg=new ShaderGraphBuilder();var pc=GlslInputs.Post(pg,pg.Constant(0f),pg.Constant(new Vector2(100,200)));
            var postColor=GlslOutputs.Color(pg,pc.CompilePost("uniform vec3 iResolution;void mainImage(out vec4 c,in vec2 p){c=vec4(p/iResolution.xy,0.5,1.0);}","post.glsl"));
            var postProgram=pg.Build("glslPost",postColor);ColorShaderAuthoring.Validate(postProgram);
            Check("glsl-post-lower-left",ShaderEvaluator.Evaluate(postProgram,new Dictionary<string,Vector4>{{"uv",new(.25f,.75f,0,0)}})==new Vector4(.25f,.25f,.5f,1),"pixel coordinate flips Y");
            var ng=new ShaderGraphBuilder();var bad=ng.Sqrt(ng.Constant(-1f));var hidden=ng.Select(ng.Constant(false),bad,ng.Constant(1f));
            var hiddenProgram=ng.Build("hidden",ng.Vector4(hidden,ng.Constant(0f),ng.Constant(0f),ng.Constant(1f)));
            try{_ = ShaderEvaluator.Evaluate(hiddenProgram,new Dictionary<string,Vector4>());throw new Exception("hidden nonfinite accepted");}catch(ShaderBuildException error){Check("glsl-cpu-hidden-nonfinite",error.Diagnostic.Code=="SHADER_REFERENCE_NONFINITE",error.Diagnostic.Code);}
            void Rejected(string id,string source,string code)
            {
                try{_ = Material(source,out _);throw new Exception("accepted "+id);}catch(ShaderBuildException error){Check(id,error.Diagnostic.Code==code&&error.Diagnostic.Source is {File:"test.glsl",Line:>0,Column:>0},error.Diagnostic.Code);}
            }
            Rejected("glsl-reject-alpha","void main(){gl_FragColor=vec4(0.5);}","SHADER_GLSL_TYPE");
            Rejected("glsl-reject-while","void main(){while(true){} }","SHADER_GLSL_UNSUPPORTED");
            Rejected("glsl-reject-array","void main(){float a[2];}","SHADER_GLSL_UNSUPPORTED");
            Rejected("glsl-reject-recursion","float f(float x){return f(x);} void main(){gl_FragColor=vec4(1.0);}","SHADER_GLSL_UNSUPPORTED");
            Rejected("glsl-reject-out-parameter","void f(out float x){} void main(){gl_FragColor=vec4(1.0);}","SHADER_GLSL_UNSUPPORTED");
            Rejected("glsl-reject-loop-bound","void main(){for(int i=0;i<257;i++){}gl_FragColor=vec4(1.0);}","SHADER_GLSL_LOOP_BOUND");
            Rejected("glsl-reject-unknown","void main(){gl_FragColor=vec4(vUvv,0.0,1.0);}","SHADER_GLSL_SYMBOL");
            Rejected("glsl-reject-caller-scope","float f(float x){return hidden;} void main(){float hidden=1.0;gl_FragColor=vec4(f(1.0));}","SHADER_GLSL_SYMBOL");
            foreach(var check in Checks)Console.WriteLine(check.Name+": "+check.Passed+" "+check.Detail);
            return 0;
        }
        catch(Exception error){Console.Error.WriteLine(error);return 1;}
    }
}
