using System.Security;
using System.Text;
using Engine.Gameplay;

namespace Engine.Gameplay.SdkGenerator;

internal static class PhysicsWalkTemplate
{
    internal static readonly string[] Sources=["PhysicsWalkScene.cs.template","PhysicsWalkGame.cs.template","PhysicsWalkPresentation.cs.template","NativeWalk.cs.template","PhysicsWalkWindow.cs.template","PhysicsWalkChecks.cs.template","Program.cs.template","PngCapture.cs.template"];
    private static readonly string[] Projects=["Engine.Contracts","Engine.Core","Engine.Physics","Engine.Physics.Session","Engine.Rendering","Engine.Rendering.Vulkan"];
    private static readonly string[] Shaders=["forward.vert.spv","forward.frag.spv","shadow.vert.spv","ui.vert.spv","ui.frag.spv","forward.frag.spv.reflection.json"];
    internal static void GenerateInto(TemplateDescriptor d,byte[] descriptorBytes,string template,string root,string name,string output,BinarySdkBinding? binary=null)
    {
        if(d.Id!="physics-walk-v1"||d.TargetFramework!="net10.0"||d.Runtime!="win-x64"||d.Factory!="PhysicsWalkScene.CreateSession"||d.Serializer!="PHYWALK1"||d.SaveMigration!="version1-strict-no-migration"||d.SourceFiles is null||!d.SourceFiles.SequenceEqual(Sources)||d.ContentFiles is not {Length:0}||d.PublicProjects is null||!d.PublicProjects.SequenceEqual(Projects)||d.ShaderFiles is null||!d.ShaderFiles.SequenceEqual(Shaders))throw new GameException("SDK_PHYSICS_TEMPLATE_SCHEMA");
        var references=Projects.Select(p=>AssetCache.SafePath(root,"src/"+p+"/"+p+".csproj")).ToArray();
        foreach(string path in references)if(binary is null&&!File.Exists(path))throw new GameException("SDK_ENGINE_MISSING");
        foreach(string source in Sources)
        {
            string text=File.ReadAllText(AssetCache.SafePath(template,source));
            File.WriteAllText(AssetCache.SafePath(output,source[..^9]),text.Replace("namespace Samples.PhysicsWalk;","namespace Generated."+name+";",StringComparison.Ordinal),new UTF8Encoding(false));
        }
        string include=string.Join("",references.Select(path=>"<ProjectReference Include=\""+SecurityElement.Escape(path)+"\" />"));
        string project="""
<Project Sdk="Microsoft.NET.Sdk">
<PropertyGroup><TargetFramework>net10.0</TargetFramework><LangVersion>14.0</LangVersion><Nullable>enable</Nullable><ImplicitUsings>enable</ImplicitUsings><TreatWarningsAsErrors>true</TreatWarningsAsErrors><OutputType>Exe</OutputType><IsAotCompatible>true</IsAotCompatible><Deterministic>true</Deterministic><RestorePackagesWithLockFile>true</RestorePackagesWithLockFile><JsonSerializerIsReflectionEnabledByDefault>false</JsonSerializerIsReflectionEnabledByDefault><AllowUnsafeBlocks>true</AllowUnsafeBlocks><WindowsSdkPackageVersion>10.0.26100.9169</WindowsSdkPackageVersion></PropertyGroup>
<ItemGroup>__REFERENCES__</ItemGroup>
<PropertyGroup Condition="'$(RuntimeIdentifier)' == 'win-x64' and '$(PublishAot)' == 'true'"><_LockedWindowsSdkRoot>$(NuGetPackageRoot)/microsoft.windows.sdk.cpp.x64/$(WindowsSdkPackageVersion)/c</_LockedWindowsSdkRoot></PropertyGroup>
<ItemGroup Condition="'$(RuntimeIdentifier)' == 'win-x64' and '$(PublishAot)' == 'true'"><AdditionalNativeLibraryDirectories Include="$(_LockedWindowsSdkRoot)/um/x64" /><AdditionalNativeLibraryDirectories Include="$(_LockedWindowsSdkRoot)/ucrt/x64" /></ItemGroup>
<Target Name="CheckLockedWindowsSdk" BeforeTargets="LinkNative" Condition="'$(RuntimeIdentifier)' == 'win-x64' and '$(PublishAot)' == 'true'"><Error Condition="!Exists('$(_LockedWindowsSdkRoot)/um/x64/AdvAPI32.Lib')" Text="Restore eng/WindowsSdk/WindowsSdk.csproj before NativeAOT publishing." /></Target>
</Project>
""";
        project=project.Replace("__REFERENCES__",include,StringComparison.Ordinal);
        if(binary is null)File.WriteAllText(Path.Combine(output,name+".csproj"),project,new UTF8Encoding(false));else binary.WriteProject(output,name,project);
        var files=(binary?.GameFiles(output)??Directory.EnumerateFiles(output,"*",SearchOption.AllDirectories)).Order(StringComparer.Ordinal).Select(path=>new GeneratedFile(Path.GetRelativePath(output,path).Replace('\\','/'),GameFormat.Hash(File.ReadAllBytes(path)),new FileInfo(path).Length)).ToArray();
        GameEvidence.Write(Path.Combine(output,"game-sdk-manifest.json"),new TemplateManifest(3,name,d.Id,GameFormat.Hash(descriptorBytes),binary is null?root:"",binary is null?references:[],"Generated."+name+".PhysicsWalkScene.CreateSession",d.Serializer,d.SaveMigration,d.ShaderFiles,files,"Windows x64 independent fixed six-root PhysicsSession game / 64Hz / PHYWALK1 complete Session and applied UUID tape; public game-authored Scene; dedicated Window runner; GravityGate Console/Reload not provided",binary?.Describe(output)),SdkJson.Default.TemplateManifest);
    }
}
