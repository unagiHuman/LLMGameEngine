using Engine.Gameplay;
namespace Samples.GravityGate;
// Static factories and source-generated JsonTypeInfo are used in both CoreCLR and NativeAOT; no type-name reflection.
public static class GameRegistry
{
    public static GameRegistration GravityGate {get;}=new(GravityGateModule.DefaultGameId,"v1",static()=>new GravityGateModule(),GameJson.Default.GameState);
    public static GameSave MigrateSave(string path)=>GameSaveStore.Read(path);
}
