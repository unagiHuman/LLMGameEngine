using System.Diagnostics;
using System.Xml.Linq;
using Engine.Development;

namespace Engine.DebugConsole;

internal static class PhysicsDevelopmentBuild
{
    internal static string Build(string root,string project,string runtime,string output,string? source=null)
    {
        if(runtime is not("CoreCLR" or "NativeAOT"))throw new DevelopmentException("DEVELOPMENT_RUNTIME");
        root=Path.GetFullPath(root);project=Path.GetFullPath(project);Directory.CreateDirectory(output);
        string stage=Path.Combine(output,"source");Directory.CreateDirectory(stage);string parent=Path.GetDirectoryName(project)!;
        foreach(string file in Directory.GetFiles(parent,"*.cs"))File.Copy(file,Path.Combine(stage,Path.GetFileName(file)));
        foreach(string file in Directory.GetFiles(parent,"packages*.lock.json"))File.Copy(file,Path.Combine(stage,Path.GetFileName(file)));
        string logic=File.Exists(Path.Combine(stage,"PhysicsControllerLogic.cs"))?"PhysicsControllerLogic.cs":File.Exists(Path.Combine(stage,"PhysicsMutableControllerLogic.cs"))?"PhysicsMutableControllerLogic.cs":File.Exists(Path.Combine(stage,"PhysicsMutableLogic.cs"))?"PhysicsMutableLogic.cs":"PhysicsWalkLogic.cs";
        if(source is not null)File.WriteAllText(Path.Combine(stage,logic),source,DevelopmentFormat.Utf8);
        var xml=XDocument.Load(project);foreach(var reference in xml.Descendants("ProjectReference")){var attr=reference.Attribute("Include")!;attr.Value=Path.GetFullPath(attr.Value,parent);}
        string staged=Path.Combine(stage,Path.GetFileName(project));xml.Save(staged);
        string dotnet=Path.Combine(root,".tools","dotnet","dotnet.exe"),products=Path.Combine(output,"products"),artifact=Path.Combine(output,"build");
        bool? cached;
        try{cached=ConsoleBuildCache.Build(root,staged,project,runtime,"PrivateOffline",output).GetAwaiter().GetResult();}
        catch(InvalidOperationException error){throw new DevelopmentException(error.Message);}
        if(cached.HasValue)return Path.Combine(products,Path.GetFileNameWithoutExtension(project)+(runtime=="NativeAOT"?".exe":".dll"));
        string aot=runtime=="NativeAOT"?"true":"false";
        string[] privateRestore=["-p:RestorePackagesWithLockFile=false","-p:RestoreLockedMode=false","-p:NuGetLockFilePath="+Path.Combine(artifact,"unused-private.lock.json")];
        Run(dotnet,["restore",staged,"-r","win-x64","-p:EnableGameDevelopment=true","-p:PublishAot="+aot,"-p:NuGetAudit=false",..privateRestore,"--source",Path.Combine(root,".cache","nuget","packages"),"--artifacts-path",artifact,"-m:1","-nodeReuse:false"],root,Path.Combine(output,"restore.log"));
        Run(dotnet,[runtime=="NativeAOT"?"publish":"build",staged,"-c","Release","-r","win-x64","-p:EnableGameDevelopment=true","-p:PublishAot="+aot,..privateRestore,"--no-restore","--artifacts-path",artifact,"-o",products,"-p:UseSharedCompilation=false","-m:1","-nodeReuse:false"],root,Path.Combine(output,"build.log"));
        return Path.Combine(products,Path.GetFileNameWithoutExtension(project)+(runtime=="NativeAOT"?".exe":".dll"));
    }
    internal static void Run(string executable,string[] args,string root,string log)
    {
        var start=new ProcessStartInfo(executable){WorkingDirectory=root,UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};foreach(string a in args)start.ArgumentList.Add(a);
        start.Environment["DOTNET_CLI_HOME"]=Path.Combine(Path.GetDirectoryName(log)!,"dotnet-home");start.Environment["NUGET_PACKAGES"]=Path.Combine(root,".cache","nuget","packages");start.Environment["DOTNET_NOLOGO"]="1";start.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"]="1";start.Environment["DOTNET_ADD_GLOBAL_TOOLS_TO_PATH"]="0";
        using var process=Process.Start(start)!;var stdout=process.StandardOutput.ReadToEndAsync();var stderr=process.StandardError.ReadToEndAsync();process.WaitForExit();File.WriteAllText(log,stdout.GetAwaiter().GetResult()+stderr.GetAwaiter().GetResult());if(process.ExitCode!=0)throw new DevelopmentException("DEVELOPMENT_BUILD_FAILED: "+log);
    }
}
