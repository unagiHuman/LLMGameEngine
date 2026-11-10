using System.Reflection;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
try {
string toolDir=Path.GetFullPath(args[0]), root=Path.GetFullPath(args[1]);
Directory.CreateDirectory(root);
AssemblyLoadContext.Default.Resolving += (_,name) => {string path=Path.Combine(toolDir,name.Name+".dll");return File.Exists(path)?AssemblyLoadContext.Default.LoadFromAssemblyPath(path):null;};
var asm=AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.Combine(toolDir,"Engine.Rendering.WebGpu.Tool.dll"));
var method=asm.GetType("SurfaceCookReuse",true)!.GetMethod("TryCopy",BindingFlags.Static|BindingFlags.NonPublic)!;
var keyMethod=asm.GetType("SurfaceCookReuse",true)!.GetMethod("Key",BindingFlags.Static|BindingFlags.NonPublic)!;
var keyType=asm.GetType("SurfaceCookKeyInputs",true)!;
static string Hash(byte[] b)=>Convert.ToHexStringLower(SHA256.HashData(b));
string[] names=["native/surface.dpv","packet.json","plan.json","scene.json","web/plan/authoring.manifest.json"];
string old=Path.Combine(root,"accepted");Directory.CreateDirectory(old);
var files=new List<object>();var lines=new List<string>();var hashes=new Dictionary<string,string>();
foreach(string name in names){string path=Path.Combine(old,name);Directory.CreateDirectory(Path.GetDirectoryName(path)!);byte[] bytes=Encoding.UTF8.GetBytes("fixture:"+name);File.WriteAllBytes(path,bytes);string hash=Hash(bytes);hashes.Add(name,hash);files.Add(new {path=name,bytes=bytes.Length,sha256=hash});lines.Add($"{name}|{bytes.Length}|{hash}");}
byte[] reload=JsonSerializer.SerializeToUtf8Bytes(new {schemaVersion=1,contract="game-render-reload-v1",generation=Hash(Encoding.UTF8.GetBytes(string.Join('\n',lines))),planSha256=hashes["plan.json"],sceneSha256=hashes["scene.json"],files});File.WriteAllBytes(Path.Combine(old,"reload.json"),reload);
object Inputs(string scene)=>Activator.CreateInstance(keyType,[hashes["plan.json"],scene,new string('a',64),new string('b',64),new string('c',64),new string('d',64),new string('e',64),new string('f',64),new string('1',64),new string('2',64),new string('3',64),new string('4',64)])!;
object inputs=Inputs(hashes["scene.json"]);string key=(string)keyMethod.Invoke(null,[inputs])!;
File.WriteAllText(old+".cook-reuse.json",JsonSerializer.Serialize(new {SchemaVersion=2,Key=key,ReloadSha256=Hash(reload),Components=inputs}));
bool Run(string src,string dest,object k)=> (bool)method.Invoke(null,[src,dest,k,hashes["plan.json"],hashes["scene.json"]])!;
if(!Run(old,Path.Combine(root,"reuse"),inputs))throw new Exception("valid candidate not reused");
var capture=new StringWriter();var stderr=Console.Error;Console.SetError(capture);
try {if(Run(old,Path.Combine(root,"mismatch"),Inputs(new string('9',64))))throw new Exception("mismatch reused");}finally{Console.SetError(stderr);}
string diagnostic=capture.ToString();if(!diagnostic.Contains("GAME_COOK_REUSE_KEY: Scene previous="+hashes["scene.json"]+" current="+new string('9',64)))throw new Exception("scene hash diagnostic missing: "+diagnostic);
Console.WriteLine(diagnostic.Trim());
string legacy=Path.Combine(root,"legacy");Directory.CreateDirectory(legacy);
File.WriteAllText(legacy+".cook-reuse.json",JsonSerializer.Serialize(new {SchemaVersion=1,Key=key,ReloadSha256=Hash(reload)}));
capture=new StringWriter();Console.SetError(capture);
try {if(Run(legacy,Path.Combine(root,"legacy-output"),inputs))throw new Exception("legacy receipt reused");}finally{Console.SetError(stderr);}
if(!capture.ToString().Contains("component hashes unavailable"))throw new Exception("legacy receipt diagnostic missing");
string copy=Path.Combine(root,"corrupt");Directory.CreateDirectory(copy);foreach(string f in Directory.GetFiles(old,"*",SearchOption.AllDirectories)){string n=Path.GetRelativePath(old,f),d=Path.Combine(copy,n);Directory.CreateDirectory(Path.GetDirectoryName(d)!);File.Copy(f,d);}File.Copy(old+".cook-reuse.json",copy+".cook-reuse.json");File.AppendAllText(Path.Combine(copy,"native/surface.dpv"),"corrupt");
if(Run(copy,Path.Combine(root,"bad-output"),inputs))throw new Exception("corruption reused");
if(Hash(File.ReadAllBytes(Path.Combine(old,"reload.json")))!=Hash(reload)||!File.Exists(Path.Combine(root,"reuse","native/surface.dpv")))throw new Exception("accepted generation changed");
Console.WriteLine("PASS valid reuse, mismatch rejection, corruption rejection and accepted generation preservation");
if(args.Length>=4)
{
    var vk=AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.Combine(toolDir,"Engine.Rendering.Vulkan.dll"));
    var packageType=vk.GetType("Engine.Rendering.Vulkan.DevelopmentPipelinePackage",true)!;
    var budgetType=vk.GetType("Engine.Rendering.Vulkan.PipelineArchiveBudget",true)!;
    var budget=budgetType.GetMethod("FromInputBytes")!.Invoke(null,[256L<<20]);
    var load=packageType.GetMethod("Load",[typeof(byte[]),budgetType])!;
    var json=vk.GetType("Engine.Rendering.Vulkan.ColorPipelineJson",true)!;
    var planType=vk.GetType("Engine.Rendering.Vulkan.ColorPipelinePlan",true)!;
    var write=json.GetMethods(BindingFlags.NonPublic|BindingFlags.Static).Single(m=>m.Name=="Write"&&m.GetParameters().Length==4);
    var parameters=write.GetParameters();
    var postType=vk.GetType("Engine.Rendering.Vulkan.PostShaderPackage",true)!;var sampleType=vk.GetType("Engine.Rendering.Vulkan.ColorSampleBinding",true)!;
    var postArg=System.Linq.Expressions.Expression.Parameter(postType,"p");
    var postKey=System.Linq.Expressions.Expression.Property(System.Linq.Expressions.Expression.Property(postArg,"Manifest"),"CacheKey");
    var postRef=System.Linq.Expressions.Expression.Lambda(parameters[1].ParameterType,postKey,postArg).Compile();
    var sampleArg=System.Linq.Expressions.Expression.Parameter(sampleType,"s");
    var sampleRef=System.Linq.Expressions.Expression.Lambda(parameters[2].ParameterType,System.Linq.Expressions.Expression.Constant("owned-texture"),sampleArg).Compile();
    string PlanHash(string path){var package=load.Invoke(null,[File.ReadAllBytes(path),budget])!;var plan=packageType.GetProperty("ColorPipeline")!.GetValue(package)!;return Hash(Encoding.UTF8.GetBytes((string)write.Invoke(null,[plan,postRef,sampleRef,null])!));}
    var bOld=PlanHash(args[2]);var bNew=PlanHash(args[3]);
    if(bOld==bNew)throw new Exception("B package declarations unexpectedly match");
    object BInputs(string plan)=>Activator.CreateInstance(keyType,[plan,hashes["scene.json"],new string('a',64),new string('b',64),new string('c',64),new string('d',64),new string('e',64),new string('f',64),new string('1',64),new string('2',64),new string('3',64),new string('4',64)])!;
    var bPrevious=BInputs(bOld);var bCurrent=BInputs(bNew);string folder=Path.Combine(root,"b-key-comparison");Directory.CreateDirectory(folder);
    File.WriteAllText(folder+".cook-reuse.json",JsonSerializer.Serialize(new{SchemaVersion=2,Key=(string)keyMethod.Invoke(null,[bPrevious])!,ReloadSha256=Hash(reload),Components=bPrevious}));
    capture=new StringWriter();Console.SetError(capture);try{if(Run(folder,Path.Combine(root,"b-reuse"),bCurrent))throw new Exception("different B declaration reused");}finally{Console.SetError(stderr);}
    if(!capture.ToString().Contains("GAME_COOK_REUSE_KEY: Plan previous="+bOld+" current="+bNew))throw new Exception("B plan hash diagnostic missing");
    Console.WriteLine("B actual cooked plan comparison: "+capture.ToString().Trim());
}

return 0;
} catch(Exception e) { Console.Error.WriteLine(e); return 1; }
