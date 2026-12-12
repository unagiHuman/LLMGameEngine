using System.Numerics;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

namespace Engine.Rendering.PipelineProbe;

internal static partial class Program
{
    private sealed class MaterialHashContextFixture(RenderDirectionalShadow declared):IRenderMaterialHashContext
    {
        internal object? CurrentShadow;
        internal object? FieldOwner=new object();
        internal bool FailBuild,FailFieldSnapshot;
        internal const string PackageHash="aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        private readonly Func<RenderDirectionalShadow,string> declaredHash=_=>declared.ContentSha256;
        public object DeclaredShadowToken(RenderDirectionalShadow source)=>declared;
        public object CurrentShadowToken(RenderDirectionalShadow source,object original,RenderDirectionalShadow? pending)
            =>pending is not null&&pending.Id==source.Id?pending:CurrentShadow??original;
        public object? CurrentFieldToken(RenderMaterialFieldBinding field)
            =>FailFieldSnapshot?throw new RenderContractException("VERIFY_HASH_FIELD_FAILURE"):FieldOwner;
        public string BuildHash(ForwardMaterial material,MaterialProgramBinding? binding)
            =>FailBuild?throw new RenderContractException("VERIFY_HASH_BUILD_FAILURE")
                :RenderMaterialHashCache.BuildLegacy(material,binding,PackageHash,declaredHash);
    }

    private sealed record MaterialHashFixture(ForwardMaterial Material,MaterialProgramBinding Binding,
        Texture2DAsset Texture,TextureCubeAsset Cube,RenderDirectionalShadow Shadow,RenderMaterialFieldBinding Field,
        object Package,MaterialHashContextFixture Context);

    private static int RenderMaterialHashApiRun()
    {
        var report=new PipelineReport{GpuStatus="not-requested",Runtime=RuntimeFeature.IsDynamicCodeSupported?"CoreCLR":"NativeAOT"};
        try{RenderMaterialHashChecks();report.Status="passed";}
        catch(Exception error){report.Status="failed";report.Failure=error.ToString();}
        report.Checks=Checks.ToArray();Console.WriteLine(JsonSerializer.Serialize(report,PipelineJson.Default.PipelineReport));
        return report.Status=="passed"?0:1;
    }

    private static MaterialHashFixture MaterialHashData()
    {
        var texture=new Texture2DAsset(1,1,[83,117,151,255]);
        var cube=new TextureCubeAsset(1,Enumerable.Range(0,6).Select(face=>new float[]{face*.1f,.2f,.3f,1}).ToArray());
        var light=RenderLight.Directional("hashSun",-Vector3.UnitZ,Vector3.One,2,true);
        var shadow=new RenderDirectionalShadow("hashShadow","hashScene",light,Matrix4x4.Identity,16);
        var field=new RenderMaterialFieldBinding("hash-retained-field",8,4,TextureFilter.Nearest,TextureAddress.Repeat);
        var binding=new MaterialProgramBinding("hashProgram",new Dictionary<string,float[]>{{"gainValue",[.25f]}},
            new Dictionary<string,Texture2DAsset>{{"imageValue",texture}},new RenderLighting([light]),
            new Dictionary<string,TextureCubeAsset>{{"environmentValue",cube}},
            new Dictionary<string,RenderDirectionalShadow>{{"shadowValue",shadow}},
            new Dictionary<string,RenderMaterialFieldBinding>{{"fieldValue",field}});
        var material=new ForwardMaterial("hashMaterial",Vector4.One,0,.5f,[31,63,127,255],new string('b',64),"hash-material-fixture")
            {ProgramBinding=binding};
        material.Validate();
        return new(material,binding,texture,cube,shadow,field,new object(),new(shadow));
    }

    private static string MaterialHashGet(RenderMaterialHashCache cache,MaterialHashFixture data,
        ForwardMaterial? material=null,MaterialProgramBinding? binding=null,object? package=null,
        MaterialProgramBinding? normalized=null,RenderDirectionalShadow? pending=null)
    {
        var source=binding??data.Binding;
        return cache.GetOrCompute(material??data.Material,source,package??data.Package,normalized??source,pending,data.Context);
    }

    private static void MaterialHashReject(string name,string code,Action action)
    {
        try{action();}
        catch(RenderContractException error)when(error.Code==code){Check(name,true,code);return;}
        throw new RenderContractException("VERIFY_"+name);
    }

    private static void RenderMaterialHashChecks()
    {
        var data=MaterialHashData();
        AuthorUniformIdentityChecks(data);
        MaterialHashPolicyChecks(data);
        MaterialHashIdentityChecks(data);
        MaterialHashFailureChecks(MaterialHashData());
        MaterialHashBoundChecks(MaterialHashData());
        MaterialHashAllocationChecks(MaterialHashData());
    }

    private static void AuthorUniformIdentityChecks(MaterialHashFixture data)
    {
        var values = new Dictionary<string,float[]> { ["z"] = [1, -0f], ["a"] = [-2.5f] };
        var source = new MaterialProgramBinding("test", values);
        var layout = data.Binding.WithUniforms(values);
        values["a"][0] = 0.5f;
        var update = source.WithAuthorUniforms(values);
        var view = layout.WithAuthorUniforms(update);
        Check("author-uniform-content-identity",
            update.ContentSha256 == ShaderTypes.Hash("test\na=3f000000\nz=3f800000,80000000\n") &&
            view.ContentSha256 == layout.WithUniforms(values).ContentSha256 &&
            view.StaticContentSha256 == layout.StaticContentSha256 &&
            ReferenceEquals(view.AuthorUniformLayout, layout) &&
            ReferenceEquals(source.WithAuthorUniforms(update), update),
            "Value updates keep the exact sorted identity and the receiving sampler layout.");
        values["a"][0] = float.NaN;
        MaterialHashReject("author-uniform-nonfinite", "MATERIAL_UNIFORM_VALUE", () => view.WithAuthorUniforms(values));
        values["a"] = [0, 1];
        var resized = view.WithAuthorUniforms(values);
        Check("author-uniform-layout-change",
            !ReferenceEquals(view.AuthorUniformLayout, resized.AuthorUniformLayout) &&
            view.AuthorUniformValue("a")[0] == 0.5f && source.AuthorUniformValue("a")[0] == -2.5f,
            "A resized uniform requires validation and rejected edits preserve owned values.");
        var changes = new Dictionary<string, float[]> { ["z"] = [-0f, 2f] };
        var first = view.WithAuthorUniformChanges(changes);
        changes["z"][1] = 7;
        var second = first.WithAuthorUniformChanges(new() { ["a"] = [float.Epsilon] });
        Check("author-uniform-patch", first.AuthorUniformValue("z")[1] == 2 &&
            second.ContentSha256 == layout.WithUniforms(new Dictionary<string, float[]>
                { ["a"] = [float.Epsilon], ["z"] = [-0f, 2f] }).ContentSha256 &&
            first.AuthorUniformValue("a")[0] == .5f && view.AuthorUniformValue("z")[0] == 1,
            "Successive disjoint edits retain earlier values and own all submitted arrays.");
        MaterialHashReject("author-patch-shape", "MATERIAL_UNIFORM_VALUE", () =>
            second.WithAuthorUniformChanges(new() { ["a"] = [1, 2] }));
        MaterialHashReject("author-patch-nonfinite", "MATERIAL_UNIFORM_VALUE", () =>
            second.WithAuthorUniformChanges(new() { ["z"] = [0, float.PositiveInfinity] }));
        var many = Enumerable.Range(0, 96).ToDictionary(i => $"param{i}", i => new[] { (float)i, 0f, -1f, .5f });
        var large = new MaterialProgramBinding("large", many, null, null, null, null, null, new RenderBudgetPolicy());
        var patched = large.WithAuthorUniformChanges(new() { ["param9"] = [float.MaxValue, -0f, 1f, -1f] });
        many["param9"] = [float.MaxValue, -0f, 1f, -1f];
        Check("author-uniform-long-identity", patched.ContentSha256 == large.WithUniforms(many).ContentSha256 &&
            new MaterialProgramBinding("empty").ContentSha256 == ShaderTypes.Hash("empty\n\n"),
            "Empty and pooled identities preserve separators, ordinal names and all component bits.");
    }

    private static void MaterialHashPolicyChecks(MaterialHashFixture data)
    {
        const string variable="ENGINE_RENDER_LEGACY_MATERIAL_HASHES";
        string? previous=Environment.GetEnvironmentVariable(variable);
        try
        {
            Environment.SetEnvironmentVariable(variable,"1");var legacy=new RenderMaterialHashCache();
            Environment.SetEnvironmentVariable(variable,"0");var cached=new RenderMaterialHashCache();
            Environment.SetEnvironmentVariable(variable,"1");
            string before=MaterialHashGet(cached,data),expected=MaterialHashGet(legacy,data);
            _=MaterialHashGet(cached,data);_=MaterialHashGet(legacy,data);
            var current=cached.Inspect(Environment.CurrentManagedThreadId);var old=legacy.Inspect(Environment.CurrentManagedThreadId);
            Check("material-hash-policy-fixed",current.Mode=="exact-input-cache"&&old.Mode=="legacy-hash"
                &&current.Hits==1&&old.Hits==0&&old.Count==0&&old.Builds==2,
                "The constructor fixes the policy; later environment changes neither switch owners nor enable legacy retention.");
            Check("material-hash-policy-identical",before==expected&&current.OwnerThreadId==Environment.CurrentManagedThreadId,
                "Both policies return the authoritative legacy native identity on the same immutable declaration.");
        }
        finally{Environment.SetEnvironmentVariable(variable,previous);}
    }

    private static void MaterialHashIdentityChecks(MaterialHashFixture data)
    {
        var cache=new RenderMaterialHashCache(false);string hash=MaterialHashGet(cache,data);
        string texture=Convert.ToHexStringLower(SHA256.HashData(data.Material.BaseColorSrgbRgba));
        string independent=texture+"\nhashProgram\n"+MaterialHashContextFixture.PackageHash+"\nimageValue="+data.Texture.ContentSha256
            +"\ncubes=environmentValue="+data.Cube.ContentSha256+"\nshadows=shadowValue="+data.Shadow.ContentSha256
            +"\nfields=fieldValue=hash-retained-field|8|4|Nearest|Repeat";
        Check("material-hash-reference-bytes",hash==Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(independent))),
            "Fallback, program, package, Texture2D, cube, original Shadow and field descriptor preserve the existing newline-delimited hash.");
        Check("material-hash-exact-hit",MaterialHashGet(cache,data)==hash&&cache.Inspect(1).Hits==1&&cache.Inspect(1).Builds==1,
            "An exact binding/package/dependency hit bypasses exports, text construction and SHA without adopting GPU state.");

        data.Binding.Uniforms["gainValue"][0]=float.NaN;
        ((Dictionary<string,Texture2DAsset>)data.Binding.Textures).Clear();
        ((Dictionary<string,TextureCubeAsset>)data.Binding.Cubes).Clear();
        ((Dictionary<string,RenderDirectionalShadow>)data.Binding.Shadows).Clear();
        ((Dictionary<string,RenderMaterialFieldBinding>)data.Binding.Fields).Clear();data.Texture.Rgba[0]=0;
        Check("material-hash-public-exports-isolated",MaterialHashGet(cache,data)==hash&&data.Binding.Uniforms["gainValue"][0]==.25f
            &&data.Binding.Textures.Count==1&&data.Texture.Rgba[0]==83,
            "Editing every exported resource dictionary, Uniform array and Texture bytes leaves the owned declaration and its hash intact.");

        data.Material.BaseColorSrgbRgba[0]++;
        string mutated=MaterialHashGet(cache,data);
        Check("material-hash-mutable-rgba",mutated!=hash&&mutated==data.Context.BuildHash(data.Material,data.Binding),
            "The same public material/array reference with changed RGBA is recomputed rather than assumed immutable.");
        data.Material.BaseColorSrgbRgba[0]--;
        Check("material-hash-rgba-restored",MaterialHashGet(cache,data)==hash,
            "Restoring public fallback bytes returns the original authoritative hash after replacing the changed memo.");

        long builds=cache.Inspect(1).Builds;
        var uniformChanged=data.Binding.WithUniforms(new Dictionary<string,float[]>{{"gainValue",[.75f]}});
        Check("material-hash-value-only-binding",MaterialHashGet(cache,data,binding:uniformChanged)==hash
            &&uniformChanged.ContentSha256!=data.Binding.ContentSha256&&cache.Inspect(1).Builds==builds+1,
            "A new immutable binding is checked even when native resources match; numerical Uniform identity stays in the separate value route.");
        var lightChanged=data.Binding.WithLighting(new RenderLighting([RenderLight.Directional("hashSun",-Vector3.UnitZ,Vector3.One,5,true)]));
        Check("material-hash-light-value-separate",MaterialHashGet(cache,data,binding:lightChanged)==hash
            &&lightChanged.ContentSha256!=data.Binding.ContentSha256,
            "Lighting value changes do not alter legacy native allocation identity; they still create a different value binding.");

        _=MaterialHashGet(cache,data);builds=cache.Inspect(1).Builds;
        Check("material-hash-package-reference",MaterialHashGet(cache,data,package:new object())==hash&&cache.Inspect(1).Builds==builds+1,
            "Equivalent package content with a different immutable package reference cannot hit the prior owner memo.");
        var baseMaterial=data.Material with{BaseTexture=data.Texture};
        string baseHash=MaterialHashGet(cache,data,baseMaterial);
        var replacement=new Texture2DAsset(1,1,[83,117,151,255]);builds=cache.Inspect(1).Builds;
        Check("material-hash-base-texture-reference",MaterialHashGet(cache,data,baseMaterial with{BaseTexture=replacement})==baseHash
            &&cache.Inspect(1).Builds==builds+1&&baseHash!=hash,
            "A replacement base Texture object triggers exact comparison despite equivalent owned bytes.");
        var changedField=data.Binding.WithFields(new Dictionary<string,RenderMaterialFieldBinding>{{"fieldValue",data.Field with{Address=TextureAddress.Clamp}}});
        Check("material-hash-field-descriptor",MaterialHashGet(cache,data,binding:changedField)!=hash,
            "Changing field sampling metadata creates the same different hash as legacy computation.");

        _=MaterialHashGet(cache,data);builds=cache.Inspect(1).Builds;data.Context.FieldOwner=new object();
        Check("material-hash-field-owner-generation",MaterialHashGet(cache,data)==hash&&cache.Inspect(1).Builds==builds+1,
            "Replacing the current native field owner invalidates the memo; dynamic pixel values remain outside native descriptor identity.");
        var shifted=Matrix4x4.Identity;shifted.M41=.125f;var current=data.Shadow.WithProjection(shifted,.002f);
        builds=cache.Inspect(1).Builds;data.Context.CurrentShadow=current;
        var normalized=data.Binding.WithShadows(new Dictionary<string,RenderDirectionalShadow>{{"shadowValue",current}});
        Check("material-hash-shadow-current-values",MaterialHashGet(cache,data,normalized:normalized)==hash&&cache.Inspect(1).Builds==builds+1,
            "The current Shadow token invalidates reuse while the legacy native hash continues to name the original declared producer.");
        shifted.M42=.25f;var pending=data.Shadow.WithProjection(shifted,.003f);builds=cache.Inspect(1).Builds;
        string candidate=MaterialHashGet(cache,data,normalized:normalized,pending:pending);
        string applied=MaterialHashGet(cache,data,normalized:normalized);
        Check("material-hash-pending-shadow-separated",candidate==hash&&applied==hash&&cache.Inspect(1).Builds==builds+2,
            "Pending and accepted current Shadow identities cannot reuse each other's memo; authorization remains the renderer's preceding check.");
    }

    private static void MaterialHashFailureChecks(MaterialHashFixture data)
    {
        var cache=new RenderMaterialHashCache(false);string hash=MaterialHashGet(cache,data);
        var replacement=data.Binding.WithUniforms(new Dictionary<string,float[]>{{"gainValue",[.5f]}});
        data.Context.FailBuild=true;
        MaterialHashReject("material-hash-build-failure","VERIFY_HASH_BUILD_FAILURE",()=>MaterialHashGet(cache,data,binding:replacement));
        data.Context.FailBuild=false;
        Check("material-hash-build-failure-old-memo",MaterialHashGet(cache,data)==hash&&cache.Inspect(1).Count==1
            &&cache.Inspect(1).Hits==1&&cache.Inspect(1).Failures==1,
            "A throwing candidate hash does not replace the last exact memo or claim a GPU/native commit.");
        data.Context.FailFieldSnapshot=true;
        MaterialHashReject("material-hash-snapshot-failure","VERIFY_HASH_FIELD_FAILURE",()=>MaterialHashGet(cache,data,binding:replacement));
        data.Context.FailFieldSnapshot=false;
        Check("material-hash-snapshot-failure-old-memo",MaterialHashGet(cache,data)==hash&&cache.Inspect(1).Count==1
            &&cache.Inspect(1).Hits==2&&cache.Inspect(1).Failures==2,
            "A dependency snapshot failure after a successful hash also leaves the prior complete entry intact.");
    }

    private static void MaterialHashBoundChecks(MaterialHashFixture data)
    {
        var cache=new RenderMaterialHashCache(false);var ids=new HashSet<string>(StringComparer.Ordinal);
        for(int i=0;i<RenderMaterialHashCache.MaximumEntries;i++)
        {string id="hashBound"+i;ids.Add(id);_=MaterialHashGet(cache,data,data.Material with{Id=id});}
        var full=cache.Inspect(1);var extra=data.Material with{Id="hashExtra"};
        string hash=MaterialHashGet(cache,data,extra);
        Check("material-hash-capacity-128",full.Count==128&&full.StorageBytes==512&&cache.Inspect(1).Count==128
            &&cache.Inspect(1).CapacityFallbacks==1&&hash==data.Context.BuildHash(extra,data.Binding),
            "A new ID at capacity computes the authoritative hash without retaining a 129th entry or arbitrary mutable payload.");
        var retained=data.Material with{Id="hashBound0"};long hits=cache.Inspect(1).Hits;
        Check("material-hash-capacity-keeps-existing",MaterialHashGet(cache,data,retained)==data.Context.BuildHash(retained,data.Binding)
            &&cache.Inspect(1).Hits==hits+1,
            "Capacity fallback does not evict an existing exact owner entry.");
        cache.Prune(new HashSet<string>(StringComparer.Ordinal){"hashBound0"});
        Check("material-hash-successful-scene-prune",cache.Inspect(1).Count==1&&cache.Inspect(1).Pruned==127
            &&cache.Inspect(1).StorageBytes==4,
            "Successful-scene pruning releases removed CPU dependencies; renderer validation calls this only after its usual checks succeed.");
        _=MaterialHashGet(cache,data,extra);
        Check("material-hash-after-prune-admission",cache.Inspect(1).Count==2,
            "Removing old scene IDs permits retention for a later material without increasing the 128-entry bound.");
        var malformed=data.Material with{Id="hashMalformed",BaseColorSrgbRgba=[1,2,3,4,5]};
        string malformedHash=MaterialHashGet(cache,data,malformed);
        Check("material-hash-invalid-public-payload-not-retained",malformedHash==data.Context.BuildHash(malformed,data.Binding)
            &&cache.Inspect(1).Count==2&&cache.Inspect(1).StorageBytes==8,
            "The private helper never retains a non-four-byte fallback; public material validation still rejects it before runtime use.");
        var before=cache.Inspect(1);cache.Clear();var retired=cache.Inspect(1);
        Check("material-hash-retirement-clear",retired.Count==0&&retired.StorageBytes==0&&retired.Closed
            &&retired.Hits==before.Hits&&retired.Misses==before.Misses&&retired.Builds==before.Builds,
            "Normal retirement drops every retained dependency and preserves scalar counters; unsafe native retirement retains owner resources instead.");
        MaterialHashReject("material-hash-retired-reject","MATERIAL_HASH_CACHE_CLOSED",()=>MaterialHashGet(cache,data));
        MaterialHashReject("material-hash-retired-prune-reject","MATERIAL_HASH_CACHE_CLOSED",()=>cache.Prune(ids));
    }

    private static void MaterialHashAllocationChecks(MaterialHashFixture data)
    {
        const int iterations=512;
        var legacy=new RenderMaterialHashCache(true);var cached=new RenderMaterialHashCache(false);
        var baseMaterial=data.Material with{Id="hashTextureMaterial",BaseTexture=data.Texture};
        string expectedFallback=data.Context.BuildHash(data.Material,data.Binding),expectedTexture=data.Context.BuildHash(baseMaterial,data.Binding);
        void Run(RenderMaterialHashCache cache)
        {
            for(int i=0;i<iterations;i++)
                if(MaterialHashGet(cache,data)!=expectedFallback||MaterialHashGet(cache,data,baseMaterial)!=expectedTexture)
                    throw new RenderContractException("VERIFY_HASH_ALLOCATION_IDENTITY");
        }
        for(int i=0;i<4;i++){Run(legacy);Run(cached);}
        long begin=GC.GetAllocatedBytesForCurrentThread();Run(legacy);long oldBytes=GC.GetAllocatedBytesForCurrentThread()-begin;
        begin=GC.GetAllocatedBytesForCurrentThread();Run(cached);long newBytes=GC.GetAllocatedBytesForCurrentThread()-begin;
        Check("material-hash-warm-allocation-identical",cached.Inspect(1).Count==2&&cached.Inspect(1).Builds==2
            &&legacy.Inspect(1).Builds==iterations*2*5,
            "The measured 512 fallback and 512 Texture updates return exactly the legacy hash with the same bound resource set.");
        Check("material-hash-warm-allocation-reduced",oldBytes>0&&newBytes<oldBytes/10,
            "Warm same-thread hash-only allocation for "+(iterations*2)+" lookups: legacy="+oldBytes+" bytes, cache="+newBytes
            +" bytes. Fixture/declaration/export and whole-frame costs are outside this CPU boundary.");
    }
}
