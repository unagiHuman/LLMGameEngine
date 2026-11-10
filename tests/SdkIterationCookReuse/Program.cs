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
static string Hash(byte[] b)=>Convert.ToHexStringLower(SHA256.HashData(b));
string[] names=["native/surface.dpv","packet.json","plan.json","scene.json","web/plan/authoring.manifest.json"];
string old=Path.Combine(root,"accepted");Directory.CreateDirectory(old);
var files=new List<object>();var lines=new List<string>();var hashes=new Dictionary<string,string>();
foreach(string name in names){string path=Path.Combine(old,name);Directory.CreateDirectory(Path.GetDirectoryName(path)!);byte[] bytes=Encoding.UTF8.GetBytes("fixture:"+name);File.WriteAllBytes(path,bytes);string hash=Hash(bytes);hashes.Add(name,hash);files.Add(new {path=name,bytes=bytes.Length,sha256=hash});lines.Add($"{name}|{bytes.Length}|{hash}");}
byte[] reload=JsonSerializer.SerializeToUtf8Bytes(new {schemaVersion=1,contract="game-render-reload-v1",generation=Hash(Encoding.UTF8.GetBytes(string.Join('\n',lines))),planSha256=hashes["plan.json"],sceneSha256=hashes["scene.json"],files});File.WriteAllBytes(Path.Combine(old,"reload.json"),reload);
string key=new string('a',64);File.WriteAllText(old+".cook-reuse.json",JsonSerializer.Serialize(new {SchemaVersion=1,Key=key,ReloadSha256=Hash(reload)}));
bool Run(string src,string dest,string k)=> (bool)method.Invoke(null,[src,dest,k,hashes["plan.json"],hashes["scene.json"]])!;
if(!Run(old,Path.Combine(root,"reuse"),key))throw new Exception("valid candidate not reused");
if(Run(old,Path.Combine(root,"mismatch"),new string('b',64)))throw new Exception("mismatch reused");
string copy=Path.Combine(root,"corrupt");Directory.CreateDirectory(copy);foreach(string f in Directory.GetFiles(old,"*",SearchOption.AllDirectories)){string n=Path.GetRelativePath(old,f),d=Path.Combine(copy,n);Directory.CreateDirectory(Path.GetDirectoryName(d)!);File.Copy(f,d);}File.Copy(old+".cook-reuse.json",copy+".cook-reuse.json");File.AppendAllText(Path.Combine(copy,"native/surface.dpv"),"corrupt");
if(Run(copy,Path.Combine(root,"bad-output"),key))throw new Exception("corruption reused");
if(Hash(File.ReadAllBytes(Path.Combine(old,"reload.json")))!=Hash(reload)||!File.Exists(Path.Combine(root,"reuse","native/surface.dpv")))throw new Exception("accepted generation changed");
Console.WriteLine("PASS valid reuse, mismatch rejection, corruption rejection and accepted generation preservation");

return 0;
} catch(Exception e) { Console.Error.WriteLine(e); return 1; }
