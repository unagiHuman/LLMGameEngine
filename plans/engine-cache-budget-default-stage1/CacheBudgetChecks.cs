using System.Reflection;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

#pragma warning disable IL2075 // CPU-only reflection fixture; it is not trimmed or published.
static class CacheBudgetChecks
{
    static void Check(bool value,string label) { if(!value) throw new Exception(label); }
    static ShaderProgram Program(ShaderCapacity capacity,long bytes=2097152)
    {
        var graph=new ShaderGraphBuilder(capacity,bytes); var x=graph.Constant(0.5f);
        return graph.Build("probe",graph.Compose(graph.Broadcast(x),x));
    }
    public static void Main(string[] args)
    {
        string sdk=args[0],root=args[1]; Directory.CreateDirectory(root);
        var type=typeof(ShaderDevelopmentCooker);
        var select=type.GetMethod("ProductCacheFileBytes",BindingFlags.NonPublic|BindingFlags.Instance)!;
        var publish=type.GetMethod("PublishProductPersistent",BindingFlags.NonPublic|BindingFlags.Instance)!;
        if(args.Length>2 && args[2]=="cap")
        {
            using var capOwner=new ShaderDevelopmentCooker(sdk,Path.Combine(root,"cap-out"),Path.Combine(root,"cap-cache"));
            var huge=new Dictionary<string,byte[]>{{"post.comp.spv",new byte[33554433]},{"package.json",[123,125]}};
            var previousError=Console.Error;using var captured=new StringWriter();Console.SetError(captured);
            try {publish.Invoke(capOwner,["post",new string('e',64),huge,33554432]);publish.Invoke(capOwner,["post",new string('f',64),huge,33554432]);}
            finally {Console.SetError(previousError);}
            Check(capOwner.PersistentCacheOversizeWrites==2&&captured.ToString().Split("AUTHORING_PERSISTENT_CACHE_FILE_LIMIT").Length-1==1,"cap notice once");
            Console.WriteLine("PASS synthetic 33554433-byte file exceeds 33554432 cap; publication skipped; notice once");return;
        }
        int Limit(ShaderDevelopmentCooker owner,params ShaderProgram[] p)=>(int)select.Invoke(owner,[p])!;
        var legacy=Program(ShaderCapacity.Standard); var device=Program(ShaderCapacity.DeviceBudget);
        var tiny=Program(ShaderCapacity.DeviceBudget,1200000);
        var b=ShaderCookCacheBudget.Compatibility;
        using var owner=new ShaderDevelopmentCooker(sdk,Path.Combine(root,"out"),Path.Combine(root,"cache"));
        Check(Limit(owner,legacy)==1048576,"legacy"); Check(Limit(owner,device)==2097152,"device"); Check(Limit(owner,tiny)==1200000,"device custom");
        var explicitBudget=new ShaderCookCacheBudget(1048576,b.EntryBytes,b.MemoryBytes,b.PersistentBytes,b.MemoryEntries,b.PersistentEntries);
        try { _=new ShaderCookCacheBudget(0,b.EntryBytes,b.MemoryBytes,b.PersistentBytes,b.MemoryEntries,b.PersistentEntries);throw new Exception("invalid budget accepted"); }
        catch(RenderContractException e) when(e.Code=="AUTHORING_CACHE_BUDGET_POLICY") { }
        using var explicitOwner=new ShaderDevelopmentCooker(sdk,Path.Combine(root,"out-explicit"),Path.Combine(root,"cache-explicit"),ShaderCookReflectionEncoding.CompilerJson,explicitBudget);
        Check(Limit(explicitOwner,device)==1048576,"explicit wins");
        string key=new string('a',64);
        var files=new Dictionary<string,byte[]>{{"post.comp.spv",new byte[1177884]},{"package.json",[123,125]}};
        publish.Invoke(owner,["post",key,files,Limit(owner,device)]); Check(owner.PersistentCacheWrites==1,"publish");
        var cache=type.GetField("persistentCache",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(owner)!;
        var read=cache.GetType().GetMethod("Read",BindingFlags.NonPublic|BindingFlags.Instance)!;
        var hit=(Dictionary<string,byte[]>)read.Invoke(cache,["post",key,Limit(owner,device)])!; Check(hit["post.comp.spv"].Length==1177884,"read hit");
        try { read.Invoke(cache,["post",key,Limit(owner,legacy)]); throw new Exception("lower limit accepted"); }
        catch(TargetInvocationException e) when(e.InnerException is RenderContractException) { }
        string binary=Path.Combine(root,"cache","post-"+key,"post.comp.spv"); using(var stream=new FileStream(binary,FileMode.Open,FileAccess.Write)) stream.WriteByte(1);
        try { read.Invoke(cache,["post",key,Limit(owner,device)]); throw new Exception("corrupt hash accepted"); }
        catch(TargetInvocationException e) when(e.InnerException is RenderContractException) { }
        var previous=Console.Error;using var errors=new StringWriter();Console.SetError(errors);
        try { publish.Invoke(owner,["post",new string('b',64),files,Limit(owner,legacy)]); publish.Invoke(explicitOwner,["post",new string('c',64),files,Limit(explicitOwner,device)]); }
        finally { Console.SetError(previous); }
        Check(errors.ToString().Split("AUTHORING_PERSISTENT_CACHE_FILE_LIMIT").Length-1==1,"once per process");
        Check(owner.PersistentCacheOversizeWrites==1&&explicitOwner.PersistentCacheOversizeWrites==1,"oversize retained");
        Console.WriteLine("PASS legacy=1048576 device=2097152 device-custom=1200000 explicit=1048576 synthetic-size=1177884 persisted-and-read lower-limit-rejected corrupted-hash-rejected notice-once");
    }
}
