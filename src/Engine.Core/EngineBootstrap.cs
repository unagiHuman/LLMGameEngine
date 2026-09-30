namespace Engine.Core;

/// <summary>Day 1 startup probe. This does not create a simulation or renderer.</summary>
public static class EngineBootstrap
{
    public const string Name = "CSharpLlmFirstEngine";

    public static string Start() => Name;
}
