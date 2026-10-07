using System.Text;
using System.Xml.Linq;
using Engine.Gameplay;

namespace Engine.Gameplay.SdkGenerator;

internal static class PhysicsControllerDevelopmentTemplate
{
    internal static readonly string[] Sources=["ControllerScene.cs.template","ControllerSceneCommands.cs.template","PhysicsControllerGame.cs.template","ControllerGameSnapshot.cs.template","ControllerObservation.cs.template","ControllerInspect.cs.template",
        "PhysicsControllerPresentation.cs.template","PhysicsControllerCapture.cs.template","PhysicsControllerLogic.cs.template","ControllerReplayHistory.cs.template","DevelopmentCode.cs.template","DevelopmentProgram.cs.template","ControllerProductionChecks.cs.template","Program.cs.template"];
    private static readonly string[] Projects=["Engine.Contracts","Engine.Core","Engine.Physics","Engine.Physics.Session","Engine.Rendering","Engine.Rendering.Vulkan","Engine.Development"];
    private static readonly string[] Shaders=["forward.vert.spv","forward.frag.spv","shadow.vert.spv","ui.vert.spv","ui.frag.spv","forward.frag.spv.reflection.json"];
    internal static void GenerateInto(TemplateDescriptor descriptor,byte[] bytes,string template,string root,string name,string output)
    {
        if(descriptor.SchemaVersion!=9 || descriptor.Id!="physics-controller-development-v1" || descriptor.Serializer!="DEVHOST1/PHYCGM21+PHYCGM22+PHYCGM23+PHYCGM24+PHYCGM25+PHYCGM26+PHYCGM27+PHYCGM28" || descriptor.SaveMigration!="version21-fixed-version22-editable-version23-locomotion-version24-integrated-version25-route-version26-coupled-version27-material-version28-jointtypes-strict-no-profile-or-layout-migration" || descriptor.Factory!="PhysicsControllerGame"
            || descriptor.TargetFramework!="net10.0" || descriptor.Runtime!="win-x64" || descriptor.SourceFiles is null || !descriptor.SourceFiles.SequenceEqual(Sources) || descriptor.ContentFiles is not {Length:0}
            || descriptor.PublicProjects is null || !descriptor.PublicProjects.SequenceEqual(Projects) || descriptor.ShaderFiles is null || !descriptor.ShaderFiles.SequenceEqual(Shaders)) throw new GameException("SDK_PHYSICS_CONTROLLER_SCHEMA");
        var references=Projects.Select(p=>AssetCache.SafePath(root,"src/"+p+"/"+p+".csproj")).ToArray(); if(references.Any(p=>!File.Exists(p))) throw new GameException("SDK_ENGINE_MISSING");
        foreach(string source in Sources)
        {
            string text=File.ReadAllText(AssetCache.SafePath(template,source)); File.WriteAllText(AssetCache.SafePath(output,source[..^9]),text.Replace("namespace Samples.PhysicsController;","namespace Generated."+name+";",StringComparison.Ordinal),new UTF8Encoding(false));
        }
        string projectText=File.ReadAllText(AssetCache.SafePath(template,"Samples.PhysicsController.csproj.template")).Replace("namespace Samples.PhysicsController%3B","namespace Generated."+name+"%3B",StringComparison.Ordinal);
        var project=XDocument.Parse(projectText); foreach(var reference in project.Descendants("ProjectReference")) { string path=reference.Attribute("Include")!.Value.Replace("../","src/",StringComparison.Ordinal); reference.SetAttributeValue("Include",AssetCache.SafePath(root,path)); }
        project.Save(Path.Combine(output,name+".csproj")); File.WriteAllText(Path.Combine(output,"README.md"),File.ReadAllText(AssetCache.SafePath(template,"README.md")),new UTF8Encoding(false));
        var files=Directory.GetFiles(output).Order(StringComparer.Ordinal).Select(p=>new GeneratedFile(Path.GetFileName(p),GameFormat.Hash(File.ReadAllBytes(p)),new FileInfo(p).Length)).ToArray();
        GameEvidence.Write(Path.Combine(output,"game-sdk-manifest.json"),new TemplateManifest(9,name,descriptor.Id,GameFormat.Hash(bytes),root,references,"Generated."+name+".PhysicsControllerGame",descriptor.Serializer,descriptor.SaveMigration,Shaders,files,
            "Windows x64 public Dynamic16 / Joint18 / geometric Yaw17, Locomotion23, Integrated24, Route25, Coupled26 Material27 and Joint28 owners. Stabilization19 is supported only by Dynamic16 and Joint18. Fixed scenes keep PHYCGM21; editable Dynamic16/Joint18 scenes use PHYCGM22 with MUTEDT22 lifetimes. Locomotion23 keeps PHYCGM23 with v15 walking/jump/steps and absolute translation plans. Integrated24 uses PHYCGM24 with owned dynamic/Joint response, walking/jump/steps and full-handle translation/Y-axis yaw platform plans. Route25 uses PHYCGM25 with a single Integrated24 owner and saved Once, Loop or PingPong routes of up to eight absolute-position/yaw-rate legs. Coupled26 uses PHYCGM26 and one coupled rigid/ECS tick for multiple upright Capsule actors, bounded arbitrary-axis kinematic Box rotation and finite-mass dynamic supports. Selected actor input and full-handle body impulses are saved. Scene editing is inherent and stabilization is unsupported in 23/24/25/26/27/28. Material27 uses PHYCGM27/CPLSES27/RIGSES27 with per-collider static and dynamic friction, restitution, deterministic combine modes and nullable full-handle authored Material CAS. Body, Plane and Mesh coefficients are saved and inspected. Joint28 uses PHYCGM28/CPLSES28/RIGSES28 with all seven Joint kinds, immutable typed frames/axis settings, full-handle owned Joint CAS and exact pending definitions. Material27 capabilities remain available. DEVHOST1 preserves the selected codec. Recent replay history defaults to one second; 5s, 10s or full policies preserve retention across exact restart. Omitted startup profile, mode, Scene editing and history inherit the snapshot; explicit mismatches are rejected. Actual CoreCLR Method or NativeAOT rebuild restart preserves the selected owner, pending plans and route phase. Implicit profile or older codec migration, unbounded rotation paths, general quality and real-time64 certification are outside this template."),SdkJson.Default.TemplateManifest);
    }
}
