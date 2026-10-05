using Engine.Development;

namespace Samples.PhysicsMutableController;

internal sealed class DevelopmentNativeCode : IDevelopmentCode
{
    public string Source{get;}
    public DevelopmentNativeCode(string source){Source=source;Validate(typeof(ReloadGameplay));}
    private static void Validate([System.Diagnostics.CodeAnalysis.DynamicallyAccessedMembers(System.Diagnostics.CodeAnalysis.DynamicallyAccessedMemberTypes.All)] Type type)
    {
        const System.Reflection.BindingFlags flags=System.Reflection.BindingFlags.Public|System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.DeclaredOnly;
        var methods=type.GetMethods(flags);
        if(!type.IsAbstract||!type.IsSealed||type.GetFields(flags).Length!=0||type.GetProperties(flags).Length!=0||type.GetEvents(flags).Length!=0||type.GetConstructors(flags).Length!=0||type.GetNestedTypes(flags).Length!=0||methods.Length!=1||methods[0].Name!="Step"||!methods[0].IsStatic||methods[0].ReturnType!=typeof(long)||!methods[0].GetParameters().Select(p=>p.ParameterType).SequenceEqual(new[]{typeof(long),typeof(long)}))throw new DevelopmentException("MUTCGAME_NATIVE_STATELESS_ABI");
    }
    public string ModuleVersionId=>"native-rebuild-required";
    public int Generation=>1;
    public bool MethodSupported=>false;
    public long Step(long state,long delta)=>ReloadGameplay.Step(state,delta);
    public DevelopmentCodeResult Apply(string value,string output)=>new("restart-required",false,DevelopmentFormat.Hash(value),ModuleVersionId,1,["NativeAOT requires actual publish and a separate restored Runner."]);
    public void Dispose(){}
}
#if !NATIVE_AOT_PHYSICS_DEVELOPMENT
internal sealed class DevelopmentCoreCode : IDevelopmentCode
{
    private readonly Engine.Reload.CoreClr.GameplayModule module;
    private string source;
    private readonly string output;
    private bool disposed;
    public DevelopmentCoreCode(string source,string output){this.source=source;this.output=output;module=new(source,Path.Combine(output,"baseline-module"));}
    public string Source=>source;
    public string ModuleVersionId=>module.ModuleVersionId;
    public int Generation=>module.Generation;
    public bool MethodSupported=>true;
    public long Step(long state,long delta)=>module.Step(state,delta);
    public DevelopmentCodeResult Apply(string value,string evidence)
    {var result=module.UpdateBody(value,evidence);if(result.Applied)source=value;return new(result.Classification,result.Applied,result.SourceSha256,result.ModuleVersionId,result.Generation,result.Diagnostics.Take(64).Select(d=>d.Code+":"+d.Message).ToArray());}
    public void Dispose()
    {
        if(disposed)return;disposed=true;var registrations=module.Registrations;var weak=module.BeginUnload();var result=Engine.Reload.CoreClr.GameplayModule.WaitForUnload("physics-mutable-controller-logic",weak,1500,registrations,[]);
        File.WriteAllText(Path.Combine(output,"module-unload.json"),System.Text.Json.JsonSerializer.Serialize(result,Engine.Reload.CoreClr.CoreClrJsonContext.Default.UnloadObservation));
        if(!result.Unloaded)throw new DevelopmentException("MUTCGAME_CODE_UNLOAD");
    }
}
#endif
