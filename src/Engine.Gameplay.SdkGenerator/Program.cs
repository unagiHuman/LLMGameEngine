using Engine.Gameplay;
using System.Security;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
namespace Engine.Gameplay.SdkGenerator;
public sealed record TemplateDescriptor(int SchemaVersion,string Id,string TargetFramework,string Runtime,string Factory,string Serializer,string SaveMigration,string[] SourceFiles,string[] ContentFiles,string[] PublicProjects,string[] ShaderFiles)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public string? Variant { get; init; }
}
public sealed record GeneratedFile(string Path,string Sha256,long Bytes);
public sealed record TemplateManifest(int SchemaVersion,string GameName,string TemplateId,string TemplateSha256,string EngineRoot,string[] PublicProjectReferences,string Factory,string Serializer,string SaveMigration,string[] ShaderFiles,GeneratedFile[] Files,string Scope,
    [property: JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] GeneratedBinarySdkBinding? BinarySdk=null)
{
    [JsonIgnore(Condition=JsonIgnoreCondition.WhenWritingNull)] public string? TemplateVariant { get; init; }
}
[JsonSourceGenerationOptions(PropertyNamingPolicy=JsonKnownNamingPolicy.CamelCase,WriteIndented=true)]
[JsonSerializable(typeof(TemplateDescriptor))]
[JsonSerializable(typeof(TemplateManifest))]
public partial class SdkJson:JsonSerializerContext;
public static class Program
{
    private static string Arg(string[] args,string key){int i=Array.IndexOf(args,key);return i>=0&&i+1<args.Length?args[i+1]:throw new GameException("SDK_ARGUMENT");}
    public static int Main(string[] args)
    {
        try
        {
            if(args.Contains("--write-api-index",StringComparer.Ordinal))
            {
                ValidateBinaryArguments(args,["--write-api-index","--profiles"]);
                ApiIndex.Write(Arg(args,"--write-api-index"),Arg(args,"--profiles"));
                return 0;
            }
            if(args.Contains("--verify-release-shaders",StringComparer.Ordinal))
            {
                ValidateBinaryArguments(args,["--verify-release-shaders"]);
                Engine.Rendering.Vulkan.ShaderReleaseGuard.VerifyDirectory(Arg(args,"--verify-release-shaders"));
                return 0;
            }
            if(args.Contains("--verify-release-shader-zip",StringComparer.Ordinal))
            {
                ValidateBinaryArguments(args,["--verify-release-shader-zip"]);
                Engine.Rendering.Vulkan.ShaderReleaseGuard.VerifyZip(Arg(args,"--verify-release-shader-zip"));
                return 0;
            }
            if(args.Contains("--prepare-alpha-material",StringComparer.Ordinal))
            {
                ValidateBinaryArguments(args,["--prepare-alpha-material","--output"]);
                using var cooker = new Engine.Rendering.Vulkan.ShaderDevelopmentCooker(Arg(args,"--prepare-alpha-material"), Arg(args,"--output") + "-cache");
                var package = cooker.CookMaterial(Engine.Rendering.MaterialShaderAuthoring.StraightAlphaFragment()).Package;
                string output = Directory.CreateDirectory(Arg(args,"--output")).FullName;
                foreach (var file in package.ExportFiles()) File.WriteAllBytes(Path.Combine(output, file.Key), file.Value);
                return 0;
            }
            if(args.Contains("--prepare-scene-material",StringComparer.Ordinal))
            {
                ValidateBinaryArguments(args,["--prepare-scene-material","--output"]);
                _=Engine.Rendering.Vulkan.ShaderDevelopmentCooker.CookMaterialToDirectory(Engine.Rendering.MaterialShaderAuthoring.Fragment(),Engine.Rendering.MaterialShaderAuthoring.Vertex(),Arg(args,"--prepare-scene-material"),Arg(args,"--output"));
                return 0;
            }
            if(args.Contains("--verify-binary-sdk",StringComparer.Ordinal))
            {
                ValidateBinaryArguments(args,["--verify-binary-sdk","--profile","--manifest-sha256","--write-receipt","--use-receipt","--development-cache"]);
                string root=Arg(args,"--verify-binary-sdk");
                string? profile=OptionalArg(args,"--profile"), hash=OptionalArg(args,"--manifest-sha256"), receipt=OptionalArg(args,"--write-receipt");
                string? useReceipt=OptionalArg(args,"--use-receipt");
                string? developmentCache=OptionalArg(args,"--development-cache");
                if(useReceipt is not (null or "1") || (receipt is not null && useReceipt is not null) ||
                    (developmentCache is not null && (receipt is null || profile is null || hash is null))) throw new GameException("SDK_ARGUMENT");
                if(receipt is null && useReceipt == "1" && BinarySdkReceipt.Matches(root,profile,hash))
                    Console.WriteLine("SDK_BINARY_RECEIPT_MATCH");
                else
                {
                    if (developmentCache is not null && OperatingSystem.IsWindows())
                        BinarySdkDevelopmentVerification.Verify(root, profile!, hash!, receipt!, developmentCache);
                    else
                    {
                        var binding=BinarySdkBinding.Load(root,profile,hash);
                        Console.WriteLine("SDK_BINARY_FULL_VERIFICATION");
                        if(receipt is not null) BinarySdkReceipt.Write(receipt,binding.Root,binding.ManifestSha256,profile);
                    }
                }
                return 0;
            }
            string? binary=OptionalArg(args,"--binarySdk");
            if(binary is not null)ValidateBinaryArguments(args,["--binarySdk","--template","--engineRoot","--name","--output"]);
            Generate(Arg(args,"--template"),binary??Arg(args,"--engineRoot"),Arg(args,"--name"),Arg(args,"--output"),binary);
            return 0;
        }
        catch(Exception e){Console.Error.WriteLine(e is GameException g?g.Code:e.ToString());return 1;}
    }
    private static string? OptionalArg(string[] args,string key)=>args.Contains(key,StringComparer.Ordinal)?Arg(args,key):null;
    private static void ValidateBinaryArguments(string[] args,string[] allowed)
    {
        var seen=new HashSet<string>(StringComparer.Ordinal);
        if(args.Length%2!=0)throw new GameException("SDK_ARGUMENT");
        for(int i=0;i<args.Length;i+=2)if(!allowed.Contains(args[i],StringComparer.Ordinal)||!seen.Add(args[i])||string.IsNullOrWhiteSpace(args[i+1]))throw new GameException("SDK_ARGUMENT");
    }
    public static void Generate(string template,string engineRoot,string name,string output)=>Generate(template,engineRoot,name,output,null);
    public static void Generate(string template,string engineRoot,string name,string output,string? binarySdk)
    {
        const string reserved="abstract as base bool break byte case catch char checked class const continue decimal default delegate do double else enum event explicit extern false finally fixed float for foreach goto if implicit in int interface internal is lock long namespace new null object operator out override params private protected public readonly ref return sbyte sealed short sizeof stackalloc static string struct switch this throw true try typeof uint ulong unchecked unsafe ushort using virtual void volatile while Program";
        if(name.Length is <1 or >64 || !char.IsAsciiLetter(name[0]) || name.Any(c=>!char.IsAsciiLetterOrDigit(c)&&c!='_') || reserved.Split(' ').Contains(name,StringComparer.Ordinal))throw new GameException("SDK_GAME_NAME",$"'{name}' is not a valid game name. The name becomes the C# namespace and project name: use 1-64 ASCII letters, digits or '_', starting with a letter, and not a C# keyword or 'Program'. Examples: ThreeP30bScenes, Three_P30b_Scenes. Keep a lower-case folder with -OutputDirectory (for example -Name ThreeP30bScenes -OutputDirectory games\threep30b-scenes).");
        BinarySdkBinding? binary=binarySdk is null?null:BinarySdkBinding.Load(binarySdk);
        template=Path.GetFullPath(template);engineRoot=binary?.Root??Path.GetFullPath(engineRoot);output=Path.GetFullPath(output);if(binary is null)GameFormat.NewDirectory(output);byte[] bytes=File.ReadAllBytes(AssetCache.SafePath(template,"sdk-template.json"));using var strict=GameFormat.ParseStrict(bytes);var descriptor=JsonSerializer.Deserialize(bytes,SdkJson.Default.TemplateDescriptor)??throw new GameException("SDK_TEMPLATE");
        if(descriptor.Variant is not null && (descriptor.SchemaVersion != 36 || descriptor.Variant != "game-three"))
            throw new GameException("SDK_TEMPLATE_VARIANT");
        if(descriptor.Id==PhysicsLargeMutableDevelopmentTemplate.Id){if(binary is not null)throw new GameException("SDK_BINARY_PROFILE");PhysicsLargeMutableDevelopmentTemplate.GenerateInto(descriptor,bytes,template,engineRoot,name,output);return;}
        if(descriptor.SchemaVersion==9){if(binary is not null)throw new GameException("SDK_BINARY_PROFILE");PhysicsControllerDevelopmentTemplate.GenerateInto(descriptor,bytes,template,engineRoot,name,output);return;}
        binary?.SelectProfile(descriptor.Id,descriptor.PublicProjects);
        binary?.PrepareOutput(output);
        if(descriptor.SchemaVersion==10){SceneGameTemplate.GenerateInto(descriptor,bytes,template,engineRoot,name,output,binary);return;}
        if(descriptor.SchemaVersion==36){GameSkeletonTemplate.GenerateInto(descriptor,bytes,template,engineRoot,name,output,binary);return;}
        if(descriptor.SchemaVersion==37){JsTemplate.GenerateInto(descriptor,bytes,template,engineRoot,name,output,binary);return;}
        if(descriptor.SchemaVersion==31){SceneHostTemplate.GenerateInto(descriptor,bytes,template,engineRoot,name,output,binary);return;}
        if(descriptor.SchemaVersion==33){BrowserSceneTemplate.GenerateInto(descriptor,bytes,template,engineRoot,name,output,binary);return;}
        if(descriptor.SchemaVersion==34){BrowserSurfaceTemplate.GenerateInto(descriptor,bytes,template,engineRoot,name,output,binary);return;}
        if(descriptor.SchemaVersion==32){BrowserHostTemplate.GenerateInto(descriptor,bytes,template,engineRoot,name,output,binary);return;}
        if(descriptor.SchemaVersion is >=26 and <=30){SceneG6Template.GenerateInto(descriptor,bytes,template,engineRoot,name,output,binary);return;}
        if(descriptor.SchemaVersion is >=23 and <=25){SceneAnimationTemplate.GenerateInto(descriptor,bytes,template,engineRoot,name,output,binary);return;}
        if(descriptor.SchemaVersion is >=11 and <=22){SceneWindowTemplate.GenerateInto(descriptor,bytes,template,engineRoot,name,output,binary);return;}
        if(descriptor.SchemaVersion==8){PhysicsMutableControllerDevelopmentTemplate.GenerateInto(descriptor,bytes,template,engineRoot,name,output,binary);return;}
        if(descriptor.SchemaVersion is 5 or 6 or 7){PhysicsMutableDevelopmentTemplate.GenerateInto(descriptor,bytes,template,engineRoot,name,output,binary);return;}
        if(descriptor.SchemaVersion==4){PhysicsWalkDevelopmentTemplate.GenerateInto(descriptor,bytes,template,engineRoot,name,output,binary);return;}
        if(descriptor.SchemaVersion==3){PhysicsWalkTemplate.GenerateInto(descriptor,bytes,template,engineRoot,name,output,binary);return;}
        bool development=descriptor.SchemaVersion==2;
        if(descriptor.SchemaVersion is not(1 or 2)||descriptor.TargetFramework!="net10.0"||descriptor.Runtime!="win-x64"||descriptor.SourceFiles is null||!(development?descriptor.SourceFiles.Length is 10 or 11 or 12:descriptor.SourceFiles.Length==5)||descriptor.ContentFiles is not {Length:4}||descriptor.PublicProjects is null||descriptor.PublicProjects.Length!=(development?5:4)||descriptor.ShaderFiles is null||descriptor.ShaderFiles.Length!=(development?12:10))throw new GameException("SDK_TEMPLATE_SCHEMA");
        string[] allowed=development?["Engine.Gameplay","Engine.Gameplay.Windows","Engine.Rendering","Engine.Rendering.Vulkan","Engine.Gameplay.Development"]:["Engine.Gameplay","Engine.Gameplay.Windows","Engine.Rendering","Engine.Rendering.Vulkan"]; if(!descriptor.PublicProjects.SequenceEqual(allowed))throw new GameException("SDK_PUBLIC_API");
        var references=allowed.Select(p=>AssetCache.SafePath(engineRoot,"src/"+p+"/"+p+".csproj")).ToArray();foreach(string path in references)if(binary is null&&!File.Exists(path))throw new GameException("SDK_ENGINE_MISSING");
        foreach(string source in descriptor.SourceFiles){string text=File.ReadAllText(AssetCache.SafePath(template,source));string file=Path.GetFileName(source).Replace(".template","",StringComparison.Ordinal);File.WriteAllText(AssetCache.SafePath(output,file),text.Replace("namespace Samples.GravityGate;","namespace Generated."+name+";",StringComparison.Ordinal),new UTF8Encoding(false));}
        Directory.CreateDirectory(Path.Combine(output,"Content"));foreach(string content in descriptor.ContentFiles){File.WriteAllBytes(AssetCache.SafePath(output,"Content/"+Path.GetFileName(content)),File.ReadAllBytes(AssetCache.SafePath(template,content)));}
        File.WriteAllBytes(AssetCache.SafePath(output,"Content/GravityGateModule.cs"),File.ReadAllBytes(AssetCache.SafePath(output,"GravityGateModule.cs")));
        if(development)File.WriteAllBytes(AssetCache.SafePath(output,"Content/GravityGateGoalRule.cs"),File.ReadAllBytes(AssetCache.SafePath(output,"GravityGateGoalRule.cs")));
        string include=string.Join("",references.Select(path=>"<ProjectReference Include=\""+SecurityElement.Escape(path)+"\" />"));
        string project="""
<Project Sdk="Microsoft.NET.Sdk">
<PropertyGroup><TargetFramework>net10.0</TargetFramework><LangVersion>14.0</LangVersion><Nullable>enable</Nullable><ImplicitUsings>enable</ImplicitUsings><TreatWarningsAsErrors>true</TreatWarningsAsErrors><OutputType>Exe</OutputType><IsAotCompatible>true</IsAotCompatible><Deterministic>true</Deterministic><RestorePackagesWithLockFile>true</RestorePackagesWithLockFile><JsonSerializerIsReflectionEnabledByDefault>false</JsonSerializerIsReflectionEnabledByDefault><WindowsSdkPackageVersion>10.0.26100.9169</WindowsSdkPackageVersion></PropertyGroup>
<ItemGroup>__REFERENCES__</ItemGroup>
<ItemGroup><Compile Remove="Content/**/*.cs" /><Content Include="Content/*"><CopyToOutputDirectory>PreserveNewest</CopyToOutputDirectory><CopyToPublishDirectory>PreserveNewest</CopyToPublishDirectory></Content></ItemGroup>
<PropertyGroup Condition="'$(RuntimeIdentifier)' == 'win-x64' and '$(PublishAot)' == 'true'"><_LockedWindowsSdkRoot>$(NuGetPackageRoot)/microsoft.windows.sdk.cpp.x64/$(WindowsSdkPackageVersion)/c</_LockedWindowsSdkRoot></PropertyGroup>
<ItemGroup Condition="'$(RuntimeIdentifier)' == 'win-x64' and '$(PublishAot)' == 'true'"><AdditionalNativeLibraryDirectories Include="$(_LockedWindowsSdkRoot)/um/x64" /><AdditionalNativeLibraryDirectories Include="$(_LockedWindowsSdkRoot)/ucrt/x64" /></ItemGroup>
<Target Name="CheckLockedWindowsSdk" BeforeTargets="LinkNative" Condition="'$(RuntimeIdentifier)' == 'win-x64' and '$(PublishAot)' == 'true'"><Error Condition="!Exists('$(_LockedWindowsSdkRoot)/um/x64/AdvAPI32.Lib') or !Exists('$(_LockedWindowsSdkRoot)/ucrt/x64/ucrt.lib')" Text="Restore eng/WindowsSdk/WindowsSdk.csproj before NativeAOT publish." /></Target>
</Project>
""";
        project=project.Replace("__REFERENCES__",include,StringComparison.Ordinal);
        if(development)
        {
            string compilerProject=SecurityElement.Escape(AssetCache.SafePath(engineRoot,"src/Engine.Reload.CoreClr/Engine.Reload.CoreClr.csproj"))!;
            string extra="""
<PropertyGroup><EnableGameDevelopment Condition="'$(EnableGameDevelopment)' == ''">true</EnableGameDevelopment></PropertyGroup>
<PropertyGroup Condition="'$(EnableGameDevelopment)' == 'true'"><DefineConstants>$(DefineConstants);ENABLE_GAME_DEVELOPMENT</DefineConstants><NuGetLockFilePath Condition="'$(PublishAot)' != 'true'">packages.development-coreclr.lock.json</NuGetLockFilePath><NuGetLockFilePath Condition="'$(PublishAot)' == 'true'">packages.development-native.lock.json</NuGetLockFilePath></PropertyGroup>
<PropertyGroup Condition="'$(EnableGameDevelopment)' == 'true' and '$(PublishAot)' == 'true'"><DefineConstants>$(DefineConstants);NATIVE_AOT_GAME_DEVELOPMENT</DefineConstants></PropertyGroup>
<ItemGroup Condition="'$(EnableGameDevelopment)' != 'true'"><Compile Remove="Development*.cs;GravityGateGoalRule.cs" /></ItemGroup>
<ItemGroup Condition="'$(PublishAot)' == 'true'"><Compile Remove="DevelopmentCoreClrCodeProvider.cs" /></ItemGroup>
<ItemGroup Condition="'$(EnableGameDevelopment)' == 'true' and '$(PublishAot)' != 'true'"><ProjectReference Include="__COMPILER_PROJECT__" /><Reference Include="Microsoft.CodeAnalysis"><HintPath>$(MSBuildSDKsPath)/../Roslyn/bincore/Microsoft.CodeAnalysis.dll</HintPath><Private>true</Private></Reference><Reference Include="Microsoft.CodeAnalysis.CSharp"><HintPath>$(MSBuildSDKsPath)/../Roslyn/bincore/Microsoft.CodeAnalysis.CSharp.dll</HintPath><Private>true</Private></Reference></ItemGroup>
<Target Name="BindDevelopmentCompiledSource" BeforeTargets="CoreCompile" Condition="'$(EnableGameDevelopment)' == 'true'">
<GetFileHash Files="GravityGateGoalRule.cs" Algorithm="SHA256"><Output TaskParameter="Items" ItemName="_DevGoalHash" /></GetFileHash><GetFileHash Files="GravityGateModule.cs" Algorithm="SHA256"><Output TaskParameter="Items" ItemName="_DevModuleHash" /></GetFileHash>
<PropertyGroup><_DevIdentityPath>$(IntermediateOutputPath)DevelopmentCompiledIdentity.g.cs</_DevIdentityPath><_DevGoalSha>@(_DevGoalHash->'%(FileHash)')</_DevGoalSha><_DevModuleSha>@(_DevModuleHash->'%(FileHash)')</_DevModuleSha></PropertyGroup>
<WriteLinesToFile File="$(_DevIdentityPath)" Lines="namespace Generated.__GAME_NAME__%3B public static class DevelopmentCompiledIdentity { public const string GoalSourceSha256 = &quot;$([System.String]::Copy('$(_DevGoalSha)').ToLowerInvariant())&quot;%3B public const string ModuleSourceSha256 = &quot;$([System.String]::Copy('$(_DevModuleSha)').ToLowerInvariant())&quot;%3B }" Overwrite="true" WriteOnlyWhenDifferent="true" />
<ItemGroup><Compile Include="$(_DevIdentityPath)" /></ItemGroup></Target>
""";
            project=project.Replace("</Project>",extra.Replace("__COMPILER_PROJECT__",compilerProject,StringComparison.Ordinal).Replace("__GAME_NAME__",name,StringComparison.Ordinal)+"\n</Project>",StringComparison.Ordinal);
        }
        if(binary is null)File.WriteAllText(Path.Combine(output,name+".csproj"),project,new UTF8Encoding(false));else binary.WriteProject(output,name,project);
        var files=(binary?.GameFiles(output)??Directory.EnumerateFiles(output,"*",SearchOption.AllDirectories)).Order(StringComparer.Ordinal).Select(path=>new GeneratedFile(Path.GetRelativePath(output,path).Replace('\\','/'),GameFormat.Hash(File.ReadAllBytes(path)),new FileInfo(path).Length)).ToArray();
        GameEvidence.Write(Path.Combine(output,"game-sdk-manifest.json"),new TemplateManifest(descriptor.SchemaVersion,name,descriptor.Id,GameFormat.Hash(bytes),binary is null?engineRoot:"",binary is null?references:[],"Generated."+name+".GameRegistry.GravityGate",descriptor.Serializer,descriptor.SaveMigration,descriptor.ShaderFiles,files,development?"Windows x64 development opt-in public API template; CoreCLR provider excluded from NativeAOT; actual compiled Goal and Module source binding":"Windows x64 public-API template, static factory/JsonTypeInfo/save migration; native shaders must be distributed next to executable by pack tool",binary?.Describe(output)),SdkJson.Default.TemplateManifest);
    }
}
