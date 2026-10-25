// Isolated launcher plumbing fixture. This is not a real SDK verifier or game.
if(args is ["--version"]){Console.WriteLine("10.0.401");return 0;}
if(args.Length>0 && args[0].EndsWith("Engine.Gameplay.SdkGenerator.dll",StringComparison.Ordinal))return 0;
string mode=File.ReadAllText(args[0]);
string? receipt=Environment.GetEnvironmentVariable("LLM_GAME_SMOKE_RECEIPT");
if(mode=="physics")
{
    if(receipt is not null)File.WriteAllText(receipt+".progress.json","{\"frames\":3}");
    Console.Error.WriteLine("Unhandled exception. Engine.Physics.RigidBodyException: DYNAMICS_BOUNDS [tick=5; substep=2; body=1]");return 3;
}
if(mode=="empty")return 4;
if(mode=="incomplete")return 0;
if(receipt is not null)
{
    int frames=int.Parse(Environment.GetEnvironmentVariable("LLM_GAME_SMOKE_FRAMES")!);
    File.WriteAllText(receipt,"{\"frames\":"+frames+"}");
    File.WriteAllText(receipt+".progress.json","{\"frames\":"+frames+"}");
}
return 0;
