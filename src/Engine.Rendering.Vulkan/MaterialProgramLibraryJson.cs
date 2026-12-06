using System.Text;
using System.Text.Json;
using Engine.Rendering;
namespace Engine.Rendering.Vulkan;

/// <summary>Authoring import or owned-reference serialization for the same public Material Program library.</summary>
public static class MaterialProgramLibraryJson
{
    private const int AuthorCompositionVersion = 9;
    public static MaterialProgramLibrary Load(string path)
    {
        path=Path.GetFullPath(path);var info=new FileInfo(path);if(!info.Exists||info.Length is <=0 or >1048576)throw new RenderContractException("MATERIAL_LIBRARY_SIZE");
        return Read(File.ReadAllBytes(path),Path.GetDirectoryName(path)!);
    }
    public static MaterialProgramLibrary Load(string path,RenderBudgetPolicy budget)
    {
        ArgumentNullException.ThrowIfNull(budget);path=Path.GetFullPath(path);budget.ValidateInput(new FileInfo(path).Length);
        return Read(File.ReadAllBytes(path),Path.GetDirectoryName(path)!,budget:budget);
    }
    internal static MaterialProgramLibrary Read(byte[] bytes,string baseDirectory,Func<string,MaterialShaderPackage>? programResolver=null,Func<string,Texture2DAsset>? textureResolver=null,Func<string,TextureCubeAsset>? cubeResolver=null,RenderBudgetPolicy? budget=null,bool extended=false,bool materialAbi=false,bool authorComposition=false,RenderBudgetPolicy? authorFieldBudget=null)
    {
        programResolver??=p=>MaterialShaderPackage.Load(Path.GetFullPath(p,baseDirectory));textureResolver??=p=>{var info=new FileInfo(Path.GetFullPath(p,baseDirectory));if(!info.Exists||info.Length is <=0 or >1048576)throw new RenderContractException("MATERIAL_TEXTURE_SIZE");return ForwardTexturePayload.Decode(File.ReadAllBytes(info.FullName));};
        cubeResolver??=p=>{var info=new FileInfo(Path.GetFullPath(p,baseDirectory));if(!info.Exists||info.Length is <=0 or >CubePayload.MaximumBytes)throw new RenderContractException("MATERIAL_CUBE_SIZE");return CubePayload.Decode(File.ReadAllBytes(info.FullName));};
        try
        {
            budget?.ValidateInput(bytes.Length);
            using var doc=JsonDocument.Parse(bytes,new(){MaxDepth=14});var root=doc.RootElement;int version=root.GetProperty("schemaVersion").GetInt32();
            if (version == AuthorCompositionVersion && !extended && !authorComposition)
            {
                Keys(root, "schemaVersion", "library");
                return Read(Encoding.UTF8.GetBytes(root.GetProperty("library").GetRawText()), baseDirectory,
                    programResolver, textureResolver, cubeResolver, budget: authorFieldBudget,
                    extended: authorFieldBudget is not null, authorComposition: true, authorFieldBudget: authorFieldBudget);
            }
            if((version is 7 or 8) && !authorComposition)
            {
                if(budget is null)throw new RenderContractException("MATERIAL_LIBRARY_BUDGET_REQUIRED");Keys(root,"schemaVersion","capability","budget","library");
                if(root.GetProperty("capability").GetString()!=(version==8?MaterialShaderAuthoring.DeviceMaterialCapability:RenderSceneBudget.Capability))throw new RenderContractException("MATERIAL_LIBRARY_VERSION");
                var policy=RenderBudgetPolicy.Read(root.GetProperty("budget"));if(policy.InputBytes>budget.InputBytes||policy.NativeBytes>budget.NativeBytes)throw new RenderContractException("MATERIAL_LIBRARY_READER_BUDGET");
                return Read(Encoding.UTF8.GetBytes(root.GetProperty("library").GetRawText()),baseDirectory,programResolver,textureResolver,cubeResolver,policy,true,version==8);
            }
            if(!extended)budget=null;
            if(version is <1 or >6)throw new RenderContractException("MATERIAL_LIBRARY_VERSION");
            Keys(root,version>=4?["schemaVersion","programs","defaults","shadows"]:["schemaVersion","programs","defaults"]);
            var shadows=new Dictionary<string,RenderDirectionalShadow>(StringComparer.Ordinal);
            if(version>=4){var maps=root.GetProperty("shadows");Object(maps,1);foreach(var p in maps.EnumerateObject()){var map=RenderDirectionalShadow.ParseJson(p.Value.GetRawText());if(map.Id!=p.Name)throw new RenderContractException("RENDER_SHADOW_ID");shadows.Add(p.Name,map);}}
            var programs=new Dictionary<string,MaterialShaderPackage>(StringComparer.Ordinal);var entries=root.GetProperty("programs");Object(entries,materialAbi || authorComposition && budget is not null
                ? (int)Math.Min(budget!.InputBytes / MaterialProgramLibrary.DeclarationBytes, int.MaxValue) : MaterialProgramLibrary.MaximumPrograms);
            foreach(var p in entries.EnumerateObject())programs.Add(p.Name,programResolver(p.Value.GetString()??throw new RenderContractException("MATERIAL_LIBRARY_REFERENCE")));
            var defaults=new Dictionary<string,MaterialProgramBinding>(StringComparer.Ordinal);var assignments=root.GetProperty("defaults");Object(assignments,budget is null?128:(int)Math.Min(budget.InputBytes/256,int.MaxValue));
            foreach(var assignment in assignments.EnumerateObject())
            {
                var value=assignment.Value;bool hasLighting=value.TryGetProperty("lighting",out var lightingValue),hasCubes=value.TryGetProperty("cubes",out var cubeValues),hasShadows=value.TryGetProperty("shadows",out var shadowValues),hasFields=value.TryGetProperty("fields",out var fieldValues);
                if(hasLighting&&version<2||hasCubes&&version<3||hasShadows&&version<4||hasFields&&version<5)throw new RenderContractException("MATERIAL_LIBRARY_VERSION");
                var keys=new List<string>{"program","uniforms","textures"};if(hasLighting)keys.Add("lighting");if(hasCubes)keys.Add("cubes");if(hasShadows)keys.Add("shadows");if(hasFields)keys.Add("fields");Keys(value,keys.ToArray());
                var uniformValues=value.GetProperty("uniforms");var textureValues=value.GetProperty("textures");string programId=value.GetProperty("program").GetString()!;
                var bindingBudget=(materialAbi||authorComposition)&&programs.TryGetValue(programId,out var package)&&MaterialShaderAuthoring.UsesDeviceAbi(package.Fragment)
                    ? budget ?? throw new RenderContractException("MATERIAL_LIBRARY_BUDGET_REQUIRED") : null;
                int limit=bindingBudget is null?0:(int)Math.Min(bindingBudget.InputBytes/96,int.MaxValue);Object(uniformValues,bindingBudget is null?16:limit);Object(textureValues,bindingBudget is null?4:limit);
                var uniforms=new Dictionary<string,float[]>(StringComparer.Ordinal);foreach(var u in uniformValues.EnumerateObject()){if(u.Value.ValueKind!=JsonValueKind.Array||u.Value.GetArrayLength() is <1 or >4)throw new RenderContractException("MATERIAL_UNIFORM_TYPE");uniforms.Add(u.Name,u.Value.EnumerateArray().Select(v=>v.GetSingle()).ToArray());}
                var textures=new Dictionary<string,Texture2DAsset>(StringComparer.Ordinal);foreach(var t in textureValues.EnumerateObject()){Keys(t.Value,"path","hash");var asset=textureResolver(t.Value.GetProperty("path").GetString()!);if(asset.ContentSha256!=t.Value.GetProperty("hash").GetString())throw new RenderContractException("MATERIAL_TEXTURE_HASH");textures.Add(t.Name,asset);}
                var cubes=new Dictionary<string,TextureCubeAsset>(StringComparer.Ordinal);
                if(hasCubes){Object(cubeValues,bindingBudget is null?4:limit);foreach(var c in cubeValues.EnumerateObject()){Keys(c.Value,"path","hash");var asset=cubeResolver(c.Value.GetProperty("path").GetString()!);if(asset.ContentSha256!=c.Value.GetProperty("hash").GetString())throw new RenderContractException("MATERIAL_CUBE_HASH");cubes.Add(c.Name,asset);}}
                var bindings=new Dictionary<string,RenderDirectionalShadow>(StringComparer.Ordinal);
                if(hasShadows){Object(shadowValues,1);foreach(var s in shadowValues.EnumerateObject()){Keys(s.Value,"id","hash");if(!shadows.TryGetValue(s.Value.GetProperty("id").GetString()!,out var map)||map.ContentSha256!=s.Value.GetProperty("hash").GetString())throw new RenderContractException("RENDER_SHADOW_PRODUCER_REQUIRED");bindings.Add(s.Name,map);}}
                var fields=new Dictionary<string,RenderMaterialFieldBinding>(StringComparer.Ordinal);
                if(hasFields){Object(fieldValues,bindingBudget is null?4:limit);foreach(var f in fieldValues.EnumerateObject())
                {
                    bool hasRows=f.Value.TryGetProperty("layerRows",out var layerRows),hasHeight=f.Value.TryGetProperty("sliceHeight",out var sliceHeight);
                    if(hasRows!=hasHeight||hasRows&&(version<6||layerRows.GetInt32()==0))throw new RenderContractException("MATERIAL_FIELD_LAYERED_ROWS_JSON_SCHEMA");
                    Keys(f.Value,hasRows?["resource","width","height","filter","address","layerRows","sliceHeight"]:["resource","width","height","filter","address"]);
                    if(!Enum.TryParse<TextureFilter>(f.Value.GetProperty("filter").GetString(),false,out var filter)||!Enum.IsDefined(filter)
                        ||!Enum.TryParse<TextureAddress>(f.Value.GetProperty("address").GetString(),false,out var address)||!Enum.IsDefined(address))throw new RenderContractException("MATERIAL_FIELD_SAMPLER");
                    fields.Add(f.Name,new(f.Value.GetProperty("resource").GetString()??"",f.Value.GetProperty("width").GetInt32(),f.Value.GetProperty("height").GetInt32(),filter,address){LayerRows=hasRows?layerRows.GetInt32():0,SliceHeight=hasHeight?sliceHeight.GetInt32():0});
                }}
                defaults.Add(assignment.Name,new(value.GetProperty("program").GetString()!,uniforms,textures,hasLighting?RenderLighting.ParseJson(lightingValue.GetRawText(),bindingBudget):null,cubes,bindings,fields,bindingBudget,authorComposition ? authorFieldBudget : bindingBudget));
            }
            return new(programs,defaults,shadows,budget,authorComposition);
        }catch(Exception e)when(e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException or ArgumentException){throw new RenderContractException("MATERIAL_LIBRARY_SCHEMA");}
    }
    public static string Write(MaterialProgramLibrary library)=>Write(library,p=>p.PackagePath,_=>throw new RenderContractException("MATERIAL_TEXTURE_EXPORT_REQUIRED"));
    public static string Write(MaterialProgramLibrary library,Func<MaterialShaderPackage,string> programReference,Func<Texture2DAsset,string> textureReference,Func<TextureCubeAsset,string>? cubeReference=null)
    {
        if (library.IsAuthorComposition)
        {
            using var stream = new MemoryStream();
            using (var writer = new Utf8JsonWriter(stream))
            {
                writer.WriteStartObject();
                writer.WriteNumber("schemaVersion", AuthorCompositionVersion);
                writer.WritePropertyName("library");
                writer.WriteRawValue(WriteCore(library, programReference, textureReference, cubeReference));
                writer.WriteEndObject();
            }
            return Encoding.UTF8.GetString(stream.ToArray());
        }
        return library.DeviceBudget is {} policy
            ? RenderLibraryBudgetJson(library,policy,programReference,textureReference,cubeReference)
            : WriteCore(library,programReference,textureReference,cubeReference);
    }
    private static string RenderLibraryBudgetJson(MaterialProgramLibrary library,RenderBudgetPolicy policy,Func<MaterialShaderPackage,string> programs,Func<Texture2DAsset,string> textures,Func<TextureCubeAsset,string>? cubes)
    {
        using var stream=new MemoryStream();using(var writer=new Utf8JsonWriter(stream)){writer.WriteStartObject();bool materialAbi=library.Programs.Count>8||library.Programs.Values.Any(p=>MaterialShaderAuthoring.UsesDeviceAbi(p.Fragment));writer.WriteNumber("schemaVersion",materialAbi?8:7);writer.WriteString("capability",materialAbi?MaterialShaderAuthoring.DeviceMaterialCapability:RenderSceneBudget.Capability);writer.WritePropertyName("budget");policy.WriteTo(writer);writer.WritePropertyName("library");writer.WriteRawValue(WriteCore(library,programs,textures,cubes));writer.WriteEndObject();}
        policy.ValidateInput(stream.Length);return Encoding.UTF8.GetString(stream.ToArray());
    }
    private static string WriteCore(MaterialProgramLibrary library,Func<MaterialShaderPackage,string> programReference,Func<Texture2DAsset,string> textureReference,Func<TextureCubeAsset,string>? cubeReference)
    {
        cubeReference??=_=>throw new RenderContractException("MATERIAL_CUBE_EXPORT_REQUIRED");
        using var stream=new MemoryStream();using(var w=new Utf8JsonWriter(stream))
        {
            w.WriteStartObject();w.WriteNumber("schemaVersion",library.Defaults.Values.Any(b=>b.Fields.Values.Any(f=>f.LayerRows!=0))?6:library.Defaults.Values.Any(b=>b.Fields.Count>0)?5:library.DeclaredShadows.Count>0?4:library.Defaults.Values.Any(b=>b.Cubes.Count>0)?3:library.Defaults.Values.Any(b=>b.Lighting is not null)?2:1);w.WriteStartObject("programs");foreach(var p in library.Programs.OrderBy(p=>p.Key,StringComparer.Ordinal))w.WriteString(p.Key,programReference(p.Value));w.WriteEndObject();w.WriteStartObject("defaults");
            foreach(var p in library.Defaults.OrderBy(p=>p.Key,StringComparer.Ordinal))
            {
                w.WriteStartObject(p.Key);w.WriteString("program",p.Value.ProgramId);w.WriteStartObject("uniforms");foreach(var u in p.Value.Uniforms.OrderBy(p=>p.Key,StringComparer.Ordinal)){w.WriteStartArray(u.Key);foreach(float f in u.Value)w.WriteNumberValue(f);w.WriteEndArray();}w.WriteEndObject();w.WriteStartObject("textures");foreach(var t in p.Value.Textures.OrderBy(p=>p.Key,StringComparer.Ordinal)){w.WriteStartObject(t.Key);w.WriteString("path",textureReference(t.Value));w.WriteString("hash",t.Value.ContentSha256);w.WriteEndObject();}w.WriteEndObject();if(p.Value.Lighting is {} lighting){w.WritePropertyName("lighting");lighting.WriteTo(w);}
                if(p.Value.Cubes.Count>0){w.WriteStartObject("cubes");foreach(var c in p.Value.Cubes.OrderBy(c=>c.Key,StringComparer.Ordinal)){w.WriteStartObject(c.Key);w.WriteString("path",cubeReference(c.Value));w.WriteString("hash",c.Value.ContentSha256);w.WriteEndObject();}w.WriteEndObject();}
                if(p.Value.Shadows.Count>0){w.WriteStartObject("shadows");foreach(var s in p.Value.Shadows.OrderBy(s=>s.Key,StringComparer.Ordinal)){w.WriteStartObject(s.Key);w.WriteString("id",s.Value.Id);w.WriteString("hash",s.Value.ContentSha256);w.WriteEndObject();}w.WriteEndObject();}
                if(p.Value.Fields.Count>0){w.WriteStartObject("fields");foreach(var f in p.Value.Fields.OrderBy(p=>p.Key,StringComparer.Ordinal))
                {w.WriteStartObject(f.Key);w.WriteString("resource",f.Value.ResourceId);w.WriteNumber("width",f.Value.Width);w.WriteNumber("height",f.Value.Height);w.WriteString("filter",f.Value.Filter.ToString());w.WriteString("address",f.Value.Address.ToString());if(f.Value.LayerRows!=0){w.WriteNumber("layerRows",f.Value.LayerRows);w.WriteNumber("sliceHeight",f.Value.SliceHeight);}w.WriteEndObject();}w.WriteEndObject();}w.WriteEndObject();
            }
            w.WriteEndObject();if(library.Defaults.Values.Any(b=>b.Fields.Count>0)||library.DeclaredShadows.Count>0){w.WriteStartObject("shadows");foreach(var s in library.DeclaredShadows.OrderBy(s=>s.Key,StringComparer.Ordinal)){w.WritePropertyName(s.Key);s.Value.WriteTo(w);}w.WriteEndObject();}w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(stream.ToArray());
    }
    private static void Object(JsonElement v,int maximum){if(v.ValueKind!=JsonValueKind.Object||v.EnumerateObject().Count()>maximum||v.EnumerateObject().Select(p=>p.Name).Distinct(StringComparer.Ordinal).Count()!=v.EnumerateObject().Count())throw new RenderContractException("MATERIAL_LIBRARY_SCHEMA");}
    private static void Keys(JsonElement v,params string[] keys){Object(v,keys.Length);if(v.EnumerateObject().Count()!=keys.Length||v.EnumerateObject().Any(p=>!keys.Contains(p.Name,StringComparer.Ordinal)))throw new RenderContractException("MATERIAL_LIBRARY_SCHEMA");}
}
