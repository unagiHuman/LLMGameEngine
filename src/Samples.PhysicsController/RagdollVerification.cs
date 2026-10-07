using System.Numerics;
using System.Security.Cryptography;
using System.Text.Json;
using Engine.Core.Numerics.Prototypes;
using Engine.Physics;
using Engine.Physics.Session;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Samples.PhysicsController;

internal static class RagdollVerification
{
    private const long S = Fix64.Scale;
    internal static int Run(string[] args)
    {
        string? Argument(string key) => args.SkipWhile(a => a != key).Skip(1).FirstOrDefault();
        string output = Argument("--output") ?? throw new ArgumentException("--output <new directory> required");
        if (Path.Exists(output)) throw new ArgumentException("new output required");
        Directory.CreateDirectory(output); var checks = new List<string>(); string? failure = null;
        try
        {
            if (Argument("--resume-ragdoll") is { } saved)
            {
                var bridge = RagdollPoseBridge.Load(File.ReadAllBytes(saved));
                Check(bridge.Tick == 64 && bridge.Mode == RagdollPoseMode.Physics, "ragdoll-separate-process-midpoint", checks);
                for (int i = 0; i < 64; i++) bridge.Step();
                var expected = File.ReadAllBytes(Argument("--expected") ?? throw new ArgumentException("--expected required"));
                Check(bridge.Save().AsSpan().SequenceEqual(expected), "ragdoll-separate-process64tick-fullsave-exact", checks);
            }
            else if(args.Contains("--verify-ragdoll-profile",StringComparer.Ordinal)) checks.AddRange(RagdollProfileChecks.Run());
            else if(args.Contains("--verify-ragdoll-skin",StringComparer.Ordinal)) Skin(checks,output,Argument("--shaders"),Argument("--state"));
            else
            {
                checks.AddRange(ContactInertiaChecks.Run());
                checks.AddRange(RagdollProfileChecks.Run());
                checks.AddRange(RagdollAuthoringChecks.Run(output));
                Skin(checks, output, Argument("--shaders"),Argument("--state"));
            }
        }
        catch (Exception e) { failure = e.ToString(); }
        using(var w = new Utf8JsonWriter(File.Create(Path.Combine(output,"report.json")),new(){Indented=true}))
        {
            w.WriteStartObject(); w.WriteString("status", failure is null ? "passed" : "failed"); w.WriteNumber("processId", Environment.ProcessId);
            w.WriteNumber("checks",checks.Count); w.WriteStartArray("results"); foreach(var check in checks) w.WriteStringValue(check); w.WriteEndArray();
            w.WriteString("failure", failure); w.WriteString("scope","Focused fixed bone/COM transfer, humanoid floor landing, complete resume and one-way CPU skin. Optional offscreen GPU captures; no imported rig, get-up AI, CCD or general ragdoll certification."); w.WriteEndObject();
        }
        Console.WriteLine(failure ?? $"Ragdoll: {checks.Count} passed"); return failure is null ? 0 : 1;
    }
    private static void Check(bool condition,string name,List<string> checks)
    { if(!condition) throw new InvalidOperationException(name); checks.Add(name); }
    private static void Skin(List<string> checks,string output,string? shaders,string? statePath)
    {
        var recipe = HumanoidRagdollRecipe.Create(1,1,new(new(0,3*S/2,0),PhysicsQuaternion.Identity));
        var bridge = recipe.CreateBridge(new(default)); var skin = new RagdollSkinPresentation(recipe);
        var mesh = skin.Mesh(bridge.WorldBoneStates); var bind = skin.BindVertices;
        Check(mesh.Vertices.Length == 360 && mesh.Vertices.Zip(bind).All(v => Vector3.Distance(v.First.Position,v.Second.Position)<2e-5f),"ragdoll-skin15-inverse-bind-identity",checks);
        var before = bridge.Save(); var buildFiles = Directory.EnumerateFiles(AppContext.BaseDirectory).Where(p=>p.EndsWith(".dll",StringComparison.OrdinalIgnoreCase)||p.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)).OrderBy(p=>Path.GetFileName(p),StringComparer.Ordinal);
        var build = Convert.ToHexStringLower(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(string.Join('|',buildFiles.Select(p=>Path.GetFileName(p)+":"+Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(p))))))));
        var frame = skin.Frame(bridge,build); frame.Scene.Validate();
        Check(bridge.Save().AsSpan().SequenceEqual(before),"ragdoll-skin-frame-never-mutates-authority",checks);
        var shifted = recipe.BindWorldBoneStates; for(int i=0;i<shifted.Length;i++) shifted[i]=shifted[i] with{WorldPose=shifted[i].WorldPose with{Position=shifted[i].WorldPose.Position+new PhysicsVector3(S/4,0,0)}};
        bridge.SetAnimation(shifted); var moved = skin.Mesh(bridge.WorldBoneStates);
        Check(moved.Vertices.Zip(mesh.Vertices).All(v=>Vector3.Distance(v.First.Position-v.Second.Position,new(.25f,0,0))<2e-5f),"ragdoll-skin-all-bones-fixed-animation-translation",checks);
        var exposed = moved.Vertices[0]; moved.Vertices[0].Position = new(99);
        Check(Vector3.Distance(skin.Mesh(bridge.WorldBoneStates).Vertices[0].Position,exposed.Position)<1e-6f,"ragdoll-skin-output-arrays-owned",checks);
        bridge.EnterPhysics(shifted); for(int i=0;i<8;i++) bridge.Step();
        before=bridge.Save(); var physicsFrame=skin.Frame(bridge,build); Check(before.AsSpan().SequenceEqual(bridge.Save()),"ragdoll-skin-physics-bone-read-one-way",checks);
        bridge.BeginRecovery(); bridge.BlendRecovery(recipe.BindWorldBoneStates,Fix64.FromRaw(S/2)); var recoveryFrame=skin.Frame(bridge,build);
        var restored=RagdollPoseBridge.Load(bridge.Save());
        Check(skin.Mesh(restored.WorldBoneStates).AssetSha256==skin.Mesh(bridge.WorldBoneStates).AssetSha256,"ragdoll-skin-recovery-resume-exact-mesh",checks);
        bridge.BlendRecovery(recipe.BindWorldBoneStates,Fix64.One);bridge.FinishRecovery();
        Check(skin.Mesh(bridge.WorldBoneStates).AssetSha256==mesh.AssetSha256,"ragdoll-skin-recovery-endpoint-original-mesh",checks);
        if(shaders is not null)
        {
            var paths=new ForwardShaderPaths(Path.Combine(shaders,"forward.vert.spv"),Path.Combine(shaders,"forward.frag.spv"),Path.Combine(shaders,"shadow.vert.spv"),Path.Combine(shaders,"ui.vert.spv"),Path.Combine(shaders,"ui.frag.spv"),Path.Combine(shaders,"forward.frag.spv.reflection.json"));
            int index=0; var inputs=new List<ForwardFrameInput>{frame,physicsFrame,recoveryFrame};
            if(statePath is not null)inputs.Add(skin.Frame(RagdollPoseBridge.Load(File.ReadAllBytes(statePath)),build));
            using var gpuWriter=new Utf8JsonWriter(File.Create(Path.Combine(output,"gpu.json")),new(){Indented=true});
            gpuWriter.WriteStartArray();
            foreach(var input in inputs)
            {
                var renderer=new ForwardRenderer(paths); ForwardFrameCapture capture;
                try { capture=renderer.Capture(input); Check(capture.ObjectIds.Any(id=>id==1),"ragdoll-gpu-skinned-mesh-visible-"+index,checks); File.WriteAllBytes(Path.Combine(output,$"skin-{index}.rgba"),capture.ColorRgba); }
                finally { renderer.Dispose(); }
                var resources=renderer.Resources(); Check(resources.Live==0&&resources.AllocationBytes==0,"ragdoll-gpu-owner-released-"+index,checks);
                gpuWriter.WriteStartObject();gpuWriter.WriteNumber("capture",index);gpuWriter.WriteNumber("width",capture.Width);gpuWriter.WriteNumber("height",capture.Height);
                gpuWriter.WriteString("rgbaSha256",Convert.ToHexStringLower(SHA256.HashData(capture.ColorRgba)));gpuWriter.WriteString("canonicalState",input.Binding.CanonicalState);
                gpuWriter.WriteString("buildHash",input.Binding.BuildHash);
                gpuWriter.WriteNumber("created",resources.Created);gpuWriter.WriteNumber("destroyed",resources.Destroyed);gpuWriter.WriteNumber("live",resources.Live);gpuWriter.WriteNumber("allocationBytes",resources.AllocationBytes);gpuWriter.WriteEndObject();index++;
            }
            gpuWriter.WriteEndArray();
        }
    }
}
