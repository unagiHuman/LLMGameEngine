using System.Diagnostics;
using System.Text.Json;
using Engine.Gameplay;
using Engine.Gameplay.Development;

namespace Engine.DebugConsole;

internal sealed partial class DevelopmentBuild
{
    private DevelopmentBuildAttempt? fixedProducts;

    // Only the focused render-thread probe can set BuiltRunner. This is a private
    // copy of an already built product, not evidence of compiling the current Source.
    // Play and Restart retain the usual Source inventory and complete Product checks.
    private DevelopmentBuildAttempt FixedProducts(string? goalSource)
    {
        if(goalSource is not null)throw new GameException("DEV_FIXED_PRODUCTS_SOURCE_OVERRIDE");
        if(config.Runtime!="CoreCLR"||config.Cpu||!config.GpuDisplay)throw new GameException("DEV_FIXED_PRODUCTS_SCOPE");
        long started=Stopwatch.GetTimestamp();
        if(fixedProducts is{} existing)
        {
            if(!SourcesMatch(existing))throw new GameException("DEV_FIXED_PRODUCTS_SOURCE_CHANGED");
            if(!VerifyCached(existing))throw new GameException("DEV_FIXED_PRODUCTS_CHANGED");
            var reused=existing with{CacheHit=true,Started=started,Completed=Stopwatch.GetTimestamp()};
            Attempts.Add(reused);Save();return reused;
        }
        string original=Path.GetFullPath(config.BuiltRunner!);
        if(!File.Exists(original)||Path.GetExtension(original)!=".dll")throw new GameException("DEV_FIXED_PRODUCTS_RUNNER");
        string originalDirectory=Path.GetDirectoryName(original)!;
        var sources=SourceFiles(config.Root,Path.GetDirectoryName(config.Project)!);
        var originalFiles=ProductFiles(originalDirectory);
        string output=Path.Combine(config.Output,"build-"+(++ordinal).ToString("D4",System.Globalization.CultureInfo.InvariantCulture));
        GameFormat.NewDirectory(output);string products=Path.Combine(output,"products");Directory.CreateDirectory(products);
        foreach(var file in originalFiles)
        {
            string destination=Path.Combine(products,file.Path);Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(Path.Combine(originalDirectory,file.Path),destination,false);
        }
        if(!originalFiles.SequenceEqual(ProductFiles(originalDirectory))||!originalFiles.SequenceEqual(ProductFiles(products)))
            throw new GameException("DEV_FIXED_PRODUCTS_COPY_CHANGED");
        if(!sources.SequenceEqual(SourceFiles(config.Root,Path.GetDirectoryName(config.Project)!)))throw new GameException("DEV_FIXED_PRODUCTS_SOURCE_CHANGED");
        File.WriteAllText(Path.Combine(output,"products-manifest.json"),JsonSerializer.Serialize(originalFiles,DevelopmentConsoleJson.Default.DevelopmentSourceFileArray)+"\n",DevelopmentFormat.Utf8);
        string goal=Path.Combine(products,"Content","GravityGateGoalRule.cs");
        if(!File.Exists(goal))throw new GameException("DEV_FIXED_PRODUCTS_GOAL_SOURCE");
        string scopeHash=GameFormat.Hash(string.Join("\n",sources.Select(f=>f.Path+"="+f.Sha256)));
        var attempt=new DevelopmentBuildAttempt("passed",config.Runtime,config.Project,Path.Combine(products,Path.GetFileName(original)),
            scopeHash,GameFormat.Hash(File.ReadAllBytes(goal)),sources,false,-1,-1,started,Stopwatch.GetTimestamp(),Stopwatch.Frequency,
            "Focused probe: privately copied fixed built products; no Restore/Build. Current Source inventory is a change guard, not compiled-Source attribution.");
        if(!VerifyCached(attempt))throw new GameException("DEV_FIXED_PRODUCTS_MANIFEST");
        fixedProducts=attempt;Attempts.Add(attempt);Save();
        File.WriteAllText(Path.Combine(output,"receipt.json"),JsonSerializer.Serialize(attempt,DevelopmentConsoleJson.Default.DevelopmentBuildAttempt)+"\n",DevelopmentFormat.Utf8);
        using var stream=File.Create(Path.Combine(output,"fixed-products.json"));using var writer=new Utf8JsonWriter(stream,new(){Indented=true});
        writer.WriteStartObject();writer.WriteString("scope","Explicit render-thread Console probe only; prebuilt CoreCLR product identity is verified by the actual Runner; current Source is inventoried for mutation detection only.");
        writer.WriteString("originalRunner",original);writer.WriteString("privateRunner",attempt.Runner);writer.WriteBoolean("buildInvoked",false);writer.WriteBoolean("restoreInvoked",false);
        writer.WriteBoolean("compiledCurrentSourceClaim",false);writer.WriteString("productManifest","products-manifest.json");writer.WriteString("sourceScopeSha256",scopeHash);writer.WriteEndObject();
        return attempt;
    }

    private static DevelopmentSourceFile[] ProductFiles(string directory)=>Directory.EnumerateFiles(directory,"*",SearchOption.AllDirectories)
        .Select(p=>new DevelopmentSourceFile(Path.GetRelativePath(directory,p),GameFormat.Hash(File.ReadAllBytes(p)),new FileInfo(p).Length))
        .OrderBy(f=>f.Path,StringComparer.Ordinal).ToArray();
}
