using System.Text.Json;

namespace Engine.Rendering;

/// <summary>Owned ForwardScene publication for the shared WebGPU forward host.
/// Resource changes require a new owner; accepted frame changes are atomic.</summary>
public sealed class RenderWebScene
{
    private readonly string resources;
    private readonly RenderAuthoringPlan? plan;
    private readonly string? shadowSceneId;
    public string PacketJson { get; }
    public string FrameJson { get; private set; }
    public long Revision { get; private set; }

    public RenderWebScene(ForwardFrameInput frame, RenderAuthoringPlan plan, string? shadowSceneId = null)
    {
        ForwardFrameValidation.Validate(frame);this.plan=plan;this.shadowSceneId=shadowSceneId;
        var candidate=Capture(frame.Scene,binding:frame.Binding,resetReason:frame.TemporalResetReason);
        resources=candidate.Resources;PacketJson=candidate.Packet;FrameJson=candidate.Frame;
    }
    public void Update(ForwardFrameInput frame)
    {
        ForwardFrameValidation.Validate(frame);var candidate=Capture(frame.Scene,binding:frame.Binding,resetReason:frame.TemporalResetReason);
        if(candidate.Resources!=resources)throw new RenderContractException("WEB_SCENE_RESOURCE_CHANGED");
        long next=checked(Revision+1);FrameJson=candidate.Frame;Revision=next;
    }
    public RenderWebScene(ForwardScene scene) : this(scene, null, null) { }

    /// <summary>Publish a checked common authoring plan. Cooked products belong to the SDK adapter.</summary>
    public RenderWebScene(ForwardScene scene, RenderAuthoringPlan? plan, string? shadowSceneId = null)
    {
        this.plan = plan;
        this.shadowSceneId = shadowSceneId;
        var candidate = Capture(scene);
        resources = candidate.Resources;
        PacketJson = candidate.Packet;
        FrameJson = candidate.Frame;
    }

    public void Update(ForwardScene scene)
    {
        var candidate = Capture(scene);
        if (candidate.Resources != resources) throw new RenderContractException("WEB_SCENE_RESOURCE_CHANGED");
        long revision = checked(Revision + 1);
        FrameJson = candidate.Frame;
        Revision = revision;
    }

    /// <summary>Atomically publish same-layout Shadow values with a matching Scene. Assets, Light identity, filter and map sizes remain fixed.
    /// Values travel in the frame; no shader Cook or GPU owner replacement is required.</summary>
    public void Update(ForwardScene scene, RenderDirectionalShadow shadowValues)
    {
        ArgumentNullException.ThrowIfNull(shadowValues);
        if(plan is null)throw new RenderContractException("WEB_SCENE_PLAN_REQUIRED");
        var candidate=Capture(scene,plan.WithDirectionalShadowValues(shadowValues));
        if(candidate.Resources!=resources)throw new RenderContractException("WEB_SCENE_RESOURCE_CHANGED");
        using var parsed=JsonDocument.Parse(candidate.Frame);
        string frame=RenderSceneDocumentJson.Json(writer=>{
            writer.WriteStartObject();foreach(var field in parsed.RootElement.EnumerateObject()){
                if(field.Name!="shadow"){field.WriteTo(writer);continue;}
                writer.WriteStartObject("shadow");foreach(var item in field.Value.EnumerateObject())item.WriteTo(writer);
                writer.WritePropertyName("values");writer.WriteRawValue(shadowValues.ToJson());writer.WriteEndObject();
            }writer.WriteEndObject();});
        long revision=checked(Revision+1);FrameJson=frame;Revision=revision;
    }

    private (string Resources, string Packet, string Frame) Capture(ForwardScene scene, RenderAuthoringPlan? valuePlan=null, ForwardBinding? binding=null, string? resetReason=null)
    {
        ArgumentNullException.ThrowIfNull(scene);
        if (scene.Instances is { Length: > RenderSceneDocument.MaximumInstanceCapacity } || plan is null && scene.Materials?.Any(m => m?.ProgramBinding is not null) == true)
            throw new RenderContractException("WEB_SCENE_PLAN_REQUIRED");
        var document = RenderSceneDocument.FromScene(scene, shadowEnabled: shadowSceneId is not null, shadowSceneId: shadowSceneId);
        var activePlan=valuePlan??plan;
        var check = activePlan is null ? document.Check("webgpu", RenderTargetSupport.RenderAuthoringWebGpuProfile)
            : document.Check(activePlan, "webgpu", RenderTargetSupport.RenderAuthoringWebGpuProfile);
        if (!check.CanExecute) throw new RenderContractException("WEB_SCENE_UNSUPPORTED/" + string.Join(",", check.Diagnostics.Select(d => d.Code)));
        string packet = activePlan is null ? document.ToWebGpuPacketJson() : binding is null ? document.ToWebGpuPacketJson(activePlan) : document.ToWebGpuPacketJson(activePlan,binding,resetReason);
        using var parsed = JsonDocument.Parse(packet);
        var body = parsed.RootElement.GetProperty("scene");
        // Normalize only authorized Shadow values to the original ownership token. Every other material field remains part of the resource identity.
        string materialResources=RenderSceneDocumentJson.Json(writer=>{
            writer.WriteStartArray();foreach(var material in body.GetProperty("materials").EnumerateArray()){
                var source=scene.Materials!.Single(m=>m.Id==material.GetProperty("id").GetString());
                writer.WriteStartObject();foreach(var field in material.EnumerateObject()){
                    if(field.Name!="program"||source.ProgramBinding is not{} binding||binding.Shadows.Count==0){field.WriteTo(writer);continue;}
                    var normalized=binding.WithShadows(binding.Shadows.ToDictionary(p=>p.Key,p=>plan!.InspectShadows().Single(s=>s.Id==p.Value.Id).Definition,StringComparer.Ordinal));
                    RenderSceneDocument.WritePacketBinding(writer,normalized,plan!.InspectMaterialPrograms().Single(p=>p.Id==binding.ProgramId).Fragment);
                }writer.WriteEndObject();
            }writer.WriteEndArray();});
        string resources = body.GetProperty("meshes").GetRawText() + "\n" + materialResources;
        if(scene.LodCrossfadeEnabled)resources+="\nlod-crossfade:"+body.GetProperty("instanceCapacity").GetInt32();
        if(scene.GpuGrassWindTick is not null)resources+="\ngpu-grass-v1";
        if(scene.GpuGrassPopulation is{} population)resources+="\ngpu-grass-population:"+population.Sha256;
        return (resources, packet, body.GetProperty("frame").GetRawText());
    }
}
