namespace Engine.Rendering;

/// <summary>Changes to CPU authoring data. These flags do not authorize GPU resource or Shader replacement.</summary>
[Flags]
public enum RenderSceneChangeImpact { None = 0, Values = 1, Resources = 2, Topology = 4 }

public enum RenderSceneElementKind { Geometry, Material, Texture, Camera, DirectionalLight, Instance, RetainedInstances }

/// <summary>
/// An immutable reference to one registration in a single Scene builder. IDs are stable authoring names;
/// generations distinguish a removed registration from a later registration using the same name.
/// Handles are CPU references and are not serializable GPU handles or Simulation entity identities.
/// </summary>
public abstract class RenderSceneHandle
{
    internal object Owner { get; }
    public string Id { get; }
    public long Generation { get; }
    public RenderSceneElementKind Kind { get; }
    private protected RenderSceneHandle(object owner, string id, long generation, RenderSceneElementKind kind)
    { Owner = owner; Id = id; Generation = generation; Kind = kind; }
}

public sealed class RenderGeometryHandle : RenderSceneHandle
{ internal RenderGeometryHandle(object owner, string id, long generation) : base(owner, id, generation, RenderSceneElementKind.Geometry) { } }
public sealed class RenderMaterialHandle : RenderSceneHandle
{ internal RenderMaterialHandle(object owner, string id, long generation) : base(owner, id, generation, RenderSceneElementKind.Material) { } }
public sealed class RenderTextureHandle : RenderSceneHandle
{ internal RenderTextureHandle(object owner, string id, long generation) : base(owner, id, generation, RenderSceneElementKind.Texture) { } }
public sealed class RenderCameraHandle : RenderSceneHandle
{ internal RenderCameraHandle(object owner, string id, long generation) : base(owner, id, generation, RenderSceneElementKind.Camera) { } }
public sealed class RenderDirectionalLightHandle : RenderSceneHandle
{ internal RenderDirectionalLightHandle(object owner, string id, long generation) : base(owner, id, generation, RenderSceneElementKind.DirectionalLight) { } }
public sealed class RenderInstanceHandle : RenderSceneHandle
{ internal RenderInstanceHandle(object owner, string id, long generation) : base(owner, id, generation, RenderSceneElementKind.Instance) { } }

public sealed record RenderSceneChange(long PreviousRevision, long Revision, RenderSceneChangeImpact Impact,
    string[] Subjects, bool RequiresShaderCook);
public sealed record RenderSceneEditResult(bool Applied, long Revision, RenderSceneChange? Change,
    RenderingAuthoringDiagnostic[] Diagnostics);
public sealed record RenderSceneElement(RenderSceneElementKind Kind, string Id, long Generation, string[] References);
public sealed record RenderSceneAuthoringInspection(long Revision, RenderSceneChangeImpact LastImpact,
    RenderSceneElement[] Elements);
