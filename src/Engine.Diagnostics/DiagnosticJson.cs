using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Engine.Diagnostics;

public sealed class DiagnosticException(string code) : Exception(code) { public string Code { get; }=code; }
public static class DiagnosticFiles
{
    public static readonly UTF8Encoding Utf8=new(false,true);
    public static string Hash(byte[] bytes)=>Convert.ToHexStringLower(SHA256.HashData(bytes));
    public static string Hash(string text)=>Hash(Utf8.GetBytes(text));
    public static bool ValidHash(string? hash)=>hash is {Length:64}&&hash.All(c=>c is >= '0' and <= '9' or >= 'a' and <= 'f');
    public static byte[] Read(string path,int maximum=1_048_576)
    {
        using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(stream.Length>maximum)throw new DiagnosticException("DIAGNOSTIC_SIZE");
        byte[] bytes=new byte[checked((int)stream.Length)];stream.ReadExactly(bytes);return bytes;
    }
    public static void NewOutput(string path)
    {
        if(File.Exists(path)||Directory.Exists(path)&&Directory.EnumerateFileSystemEntries(path).Any())throw new DiagnosticException("OUTPUT_EXISTS");
        Directory.CreateDirectory(path);
    }
    public static JsonDocument Parse(byte[] bytes,int maximum=1_048_576)
    {
        if(bytes.Length>maximum)throw new DiagnosticException("JSON_SIZE");
        try
        {
            _=Utf8.GetString(bytes);
            var document=JsonDocument.Parse(bytes,new(){MaxDepth=24});
            try {Walk(document.RootElement);return document;}catch {document.Dispose();throw;}
        }
        catch(JsonException){throw new DiagnosticException("JSON_INVALID");}
        catch(DecoderFallbackException){throw new DiagnosticException("JSON_UTF8");}
        catch(EncoderFallbackException){throw new DiagnosticException("JSON_UNICODE");}
        catch(InvalidOperationException){throw new DiagnosticException("JSON_UNICODE");}
    }
    private static void Walk(JsonElement element)
    {
        if(element.ValueKind==JsonValueKind.Object)
        {
            var names=new HashSet<string>(StringComparer.Ordinal);
            foreach(var property in element.EnumerateObject()) {if(!names.Add(property.Name))throw new DiagnosticException("JSON_DUPLICATE");_ = Utf8.GetByteCount(property.Name);Walk(property.Value);}
        }
        else if(element.ValueKind==JsonValueKind.Array)foreach(var item in element.EnumerateArray())Walk(item);
        else if(element.ValueKind==JsonValueKind.String)_=Utf8.GetByteCount(element.GetString()!);
    }
    public static void Object(JsonElement value,params string[] allowed)
    {
        if(value.ValueKind!=JsonValueKind.Object)throw new DiagnosticException("JSON_SHAPE");
        if(value.EnumerateObject().Any(p=>!allowed.Contains(p.Name,StringComparer.Ordinal)))throw new DiagnosticException("JSON_UNSUPPORTED");
    }
    public static int Integer(JsonElement root,string name,int min,int max,int? fallback=null)
    {
        if(!root.TryGetProperty(name,out var value)&&fallback.HasValue)return fallback.Value;
        if(value.ValueKind!=JsonValueKind.Number||!value.TryGetInt32(out int number)||number<min||number>max)throw new DiagnosticException("JSON_INTEGER");return number;
    }
    public static string Text(JsonElement root,string name,int maximum=160)
    {
        if(!root.TryGetProperty(name,out var value)||value.ValueKind!=JsonValueKind.String||value.GetString() is not string text||text.Length>maximum)throw new DiagnosticException("JSON_STRING");return text;
    }
    public static string SafeDependency(string assetPath,string uri)
    {
        // Initial subset intentionally accepts only a same-directory ASCII filename, no URI encoding, subdirectories, network or data URI.
        if(string.IsNullOrEmpty(uri)||uri.Length>128||uri.Any(c=>!(char.IsAsciiLetterOrDigit(c)||c is '_' or '-' or '.'))||uri is "." or ".."||uri.Contains("..",StringComparison.Ordinal))throw new DiagnosticException("GLTF_URI");
        string root=Path.GetDirectoryName(Path.GetFullPath(assetPath))!,full=Path.Combine(root,uri);
        var directory=new DirectoryInfo(root);for(var item=directory;item is not null;item=item.Parent)if((item.Attributes&FileAttributes.ReparsePoint)!=0)throw new DiagnosticException("GLTF_PATH_ESCAPE");
        if(File.Exists(full)&&(File.GetAttributes(full)&FileAttributes.ReparsePoint)!=0)throw new DiagnosticException("GLTF_PATH_ESCAPE");return full;
    }
}
