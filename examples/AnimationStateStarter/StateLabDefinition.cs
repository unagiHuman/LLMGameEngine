using Engine.Gameplay.Scene;

internal static class StateLabDefinition
{
    internal static AnimationStateMachineDefinition Create() => new(
        [new("Idle",0),new("Walk",1),new("Run",2),new("Dash",2,new(){Iterations=1,Speed=1.4})], "Idle",
        [new("speed",AnimationParameterKind.Number),new("dash",AnimationParameterKind.Trigger),new("reset",AnimationParameterKind.Trigger)],
        [new(null,"Idle",[new("reset")],0,Priority:1000,Interruption:AnimationTransitionInterruption.ImmediateCut,AllowSelf:true),
         new(null,"Dash",[new("dash")],.15,Priority:100),
         new("Dash","Run",[new("speed",AnimationComparison.GreaterOrEqual,1.5)],.2,1,20),
         new("Dash","Walk",[new("speed",AnimationComparison.GreaterOrEqual,.5)],.2,1,10),
         new("Dash","Idle",FadeSeconds:.2,ExitNormalizedTime:1),
         new("Idle","Run",[new("speed",AnimationComparison.GreaterOrEqual,1.5)],.25,Priority:2),
         new("Idle","Walk",[new("speed",AnimationComparison.GreaterOrEqual,.5)],.25),
         new("Walk","Run",[new("speed",AnimationComparison.GreaterOrEqual,1.5)],.25),
         new("Walk","Idle",[new("speed",AnimationComparison.Less,.5)],.25),
         new("Run","Idle",[new("speed",AnimationComparison.Less,.5)],.25),
         new("Run","Walk",[new("speed",AnimationComparison.GreaterOrEqual,.5),new("speed",AnimationComparison.Less,1.5)],.25)]);
    internal static GltfAnimationMarker[] Markers() => [new(0,.5,"survey",1),new(1,.12,"foot.L",1),new(1,.47,"foot.R",1),new(2,.16,"foot.L",1),new(2,.73,"foot.R",1)];
}
