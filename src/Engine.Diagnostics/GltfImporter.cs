using System.Buffers.Binary;
using System.Text.Json;

namespace Engine.Diagnostics;

public sealed record AssetDependency(string Name,string Sha256,int Bytes);
public sealed record CookedMesh(float[] Positions,uint[] Indices,float[] BaseColor);
public sealed record AssetCook(string ImporterVersion,string Settings,string SourceSha256,AssetDependency[] Dependencies,string AssetHash,
    string MeshJson,string MeshSha256,string Scope);

/// <summary>Bounded .gltf mesh/material data cooker. No mesh rendering, node traversal, textures, skinning or Simulation mutation.</summary>
public static class GltfImporter
{
    public const string Version="gltf-mesh-material-v1";
    public const string Settings="one-buffer-two-views-two-accessors-one-indexed-triangle-primitive;vertices<=4096;indices<=12288;buffer<=1048576;opaque-baseColor;no-nodes";
    public static AssetCook Cook(string path)
    {
        try {return CookCore(path);}
        catch(KeyNotFoundException){throw new DiagnosticException("GLTF_SCHEMA");}
        catch(InvalidOperationException){throw new DiagnosticException("GLTF_SCHEMA");}
        catch(OverflowException){throw new DiagnosticException("GLTF_BOUNDS");}
        catch(IOException){throw new DiagnosticException("GLTF_READ_FAILED");}
        catch(UnauthorizedAccessException){throw new DiagnosticException("GLTF_READ_FAILED");}
    }
    private static AssetCook CookCore(string path)
    {
        _=DiagnosticFiles.SafeDependency(path,Path.GetFileName(path));
        byte[] source=DiagnosticFiles.Read(path,65536);using JsonDocument document=DiagnosticFiles.Parse(source,65536);var root=document.RootElement;
        Shape(root,"asset","buffers","bufferViews","accessors","meshes","materials");
        var asset=root.GetProperty("asset");Shape(asset,"version","generator");if(DiagnosticFiles.Text(asset,"version")!="2.0")throw new DiagnosticException("GLTF_VERSION");
        if(asset.TryGetProperty("generator",out _))_=DiagnosticFiles.Text(asset,"generator");
        var buffers=Array(root,"buffers",1,1);Shape(buffers[0],"uri","byteLength");
        string uri=DiagnosticFiles.Text(buffers[0],"uri",128);byte[] binary=DiagnosticFiles.Read(DiagnosticFiles.SafeDependency(path,uri));
        int bufferLength=DiagnosticFiles.Integer(buffers[0],"byteLength",1,1_048_576);if(binary.Length!=bufferLength)throw new DiagnosticException("GLTF_BUFFER_LENGTH");
        var views=Array(root,"bufferViews",2,2);var accessors=Array(root,"accessors",2,2);var meshes=Array(root,"meshes",1,1);
        foreach(var view in views.EnumerateArray())
        {
            Shape(view,"buffer","byteOffset","byteLength","byteStride","target");if(DiagnosticFiles.Integer(view,"buffer",0,0)!=0)throw new DiagnosticException("GLTF_BUFFER");
            int offset=DiagnosticFiles.Integer(view,"byteOffset",0,bufferLength,0),length=DiagnosticFiles.Integer(view,"byteLength",1,bufferLength);
            if((long)offset+length>binary.Length)throw new DiagnosticException("GLTF_BOUNDS");
            if(view.TryGetProperty("target",out _)) {int target=DiagnosticFiles.Integer(view,"target",34962,34963);if(target is not(34962 or 34963))throw new DiagnosticException("GLTF_TARGET");}
        }
        foreach(var accessor in accessors.EnumerateArray())
        {
            Shape(accessor,"bufferView","byteOffset","componentType","count","type","min","max","normalized");
            if(accessor.TryGetProperty("normalized",out var normalized)&&normalized.ValueKind!=JsonValueKind.False)throw new DiagnosticException("GLTF_UNSUPPORTED");
        }
        Shape(meshes[0],"primitives","name");if(meshes[0].TryGetProperty("name",out _))_=DiagnosticFiles.Text(meshes[0],"name");
        var primitives=Array(meshes[0],"primitives",1,1);var primitive=primitives[0];Shape(primitive,"attributes","indices","material","mode");
        if(DiagnosticFiles.Integer(primitive,"mode",4,4,4)!=4)throw new DiagnosticException("GLTF_MODE");
        var attributes=primitive.GetProperty("attributes");Shape(attributes,"POSITION");int positionIndex=DiagnosticFiles.Integer(attributes,"POSITION",0,1),indexIndex=DiagnosticFiles.Integer(primitive,"indices",0,1);
        if(positionIndex==indexIndex)throw new DiagnosticException("GLTF_ACCESSOR");
        var position=accessors[positionIndex];var indices=accessors[indexIndex];
        if(DiagnosticFiles.Integer(position,"componentType",5126,5126)!=5126||DiagnosticFiles.Text(position,"type")!="VEC3")throw new DiagnosticException("GLTF_POSITION");
        int vertices=DiagnosticFiles.Integer(position,"count",3,4096);int components=DiagnosticFiles.Integer(indices,"componentType",5121,5125);
        int componentBytes=components switch{5121=>1,5123=>2,5125=>4,_=>throw new DiagnosticException("GLTF_INDICES_TYPE")};
        if(DiagnosticFiles.Text(indices,"type")!="SCALAR")throw new DiagnosticException("GLTF_INDICES_TYPE");
        int indexCount=DiagnosticFiles.Integer(indices,"count",3,12288);if(indexCount%3!=0)throw new DiagnosticException("GLTF_TRIANGLES");
        int positionView=DiagnosticFiles.Integer(position,"bufferView",0,1),indicesView=DiagnosticFiles.Integer(indices,"bufferView",0,1);
        if(positionView==indicesView)throw new DiagnosticException("GLTF_VIEW_USAGE");
        (int positionOffset,int stride)=Layout(position,views[positionView],vertices,4,12,true);
        (int indexOffset,int indexStride)=Layout(indices,views[indicesView],indexCount,componentBytes,componentBytes,false);
        float[] data=new float[vertices*3];uint[] indexData=new uint[indexCount];
        float[] minimum=Floats(position.GetProperty("min"),3,false),maximum=Floats(position.GetProperty("max"),3,false);
        float[] actualMin=[float.PositiveInfinity,float.PositiveInfinity,float.PositiveInfinity],actualMax=[float.NegativeInfinity,float.NegativeInfinity,float.NegativeInfinity];
        for(int i=0;i<vertices;i++)for(int axis=0;axis<3;axis++)
        {
            float value=BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(binary.AsSpan(positionOffset+i*stride+axis*4,4)));
            if(!float.IsFinite(value))throw new DiagnosticException("GLTF_NONFINITE");data[i*3+axis]=value;actualMin[axis]=Math.Min(actualMin[axis],value);actualMax[axis]=Math.Max(actualMax[axis],value);
        }
        if(!minimum.SequenceEqual(actualMin)||!maximum.SequenceEqual(actualMax))throw new DiagnosticException("GLTF_MINMAX");
        for(int i=0;i<indexCount;i++)
        {
            ReadOnlySpan<byte> value=binary.AsSpan(indexOffset+i*indexStride,componentBytes);
            uint index=componentBytes switch{1=>value[0],2=>BinaryPrimitives.ReadUInt16LittleEndian(value),_=>BinaryPrimitives.ReadUInt32LittleEndian(value)};
            if(index>=vertices||index==((components==5121)?byte.MaxValue:(components==5123)?ushort.MaxValue:uint.MaxValue))throw new DiagnosticException("GLTF_INDEX_RANGE");indexData[i]=index;
        }
        foreach(string bound in new[]{"min","max"})if(indices.TryGetProperty(bound,out var property))
        {
            if(property.ValueKind!=JsonValueKind.Array||property.GetArrayLength()!=1||property[0].ValueKind!=JsonValueKind.Number||!property[0].TryGetUInt32(out uint declared)||declared!=(bound=="min"?indexData.Min():indexData.Max()))throw new DiagnosticException("GLTF_MINMAX");
        }
        float[] color=[1,1,1,1];
        if(root.TryGetProperty("materials",out _))
        {
            var materials=Array(root,"materials",1,1);if(DiagnosticFiles.Integer(primitive,"material",0,0)!=0)throw new DiagnosticException("GLTF_MATERIAL");
            var material=materials[0];Shape(material,"pbrMetallicRoughness","name","alphaMode","doubleSided");
            if(material.TryGetProperty("name",out _))_=DiagnosticFiles.Text(material,"name");
            if(material.TryGetProperty("alphaMode",out _)&&DiagnosticFiles.Text(material,"alphaMode")!="OPAQUE")throw new DiagnosticException("GLTF_UNSUPPORTED");
            if(material.TryGetProperty("doubleSided",out var sided)&&sided.ValueKind!=JsonValueKind.False)throw new DiagnosticException("GLTF_UNSUPPORTED");
            if(material.TryGetProperty("pbrMetallicRoughness",out var pbr)){Shape(pbr,"baseColorFactor");if(pbr.TryGetProperty("baseColorFactor",out var factor))color=Floats(factor,4,true);}
        }
        else if(primitive.TryGetProperty("material",out _))throw new DiagnosticException("GLTF_MATERIAL");
        if(color[3]!=1)throw new DiagnosticException("GLTF_UNSUPPORTED");
        string mesh=JsonSerializer.Serialize(new CookedMesh(data,indexData,color),DiagnosticJsonContext.Default.CookedMesh);
        var dependency=new AssetDependency(uri,DiagnosticFiles.Hash(binary),binary.Length);string sourceHash=DiagnosticFiles.Hash(source);
        string assetHash=DiagnosticFiles.Hash(Version+"\n"+Settings+"\n"+sourceHash+"\n"+dependency.Name+"="+dependency.Sha256+"\n");
        return new(Version,Settings,sourceHash,[dependency],assetHash,mesh,DiagnosticFiles.Hash(mesh),"Mesh/material data only. Imported glTF is not displayed by the separate course box renderer; all floats remain presentation data.");
    }
    private static void Shape(JsonElement element,params string[] names)
    {if(element.ValueKind!=JsonValueKind.Object)throw new DiagnosticException("GLTF_SCHEMA");if(element.EnumerateObject().Any(p=>!names.Contains(p.Name,StringComparer.Ordinal)))throw new DiagnosticException("GLTF_UNSUPPORTED");}
    private static JsonElement Array(JsonElement root,string name,int min,int max)
    {if(!root.TryGetProperty(name,out var value)||value.ValueKind!=JsonValueKind.Array||value.GetArrayLength()<min||value.GetArrayLength()>max)throw new DiagnosticException("GLTF_COUNT");return value;}
    private static float[] Floats(JsonElement values,int count,bool unit)
    {
        if(values.ValueKind!=JsonValueKind.Array||values.GetArrayLength()!=count)throw new DiagnosticException("GLTF_NUMBER");
        var result=new float[count];for(int i=0;i<count;i++)if(values[i].ValueKind!=JsonValueKind.Number||!values[i].TryGetSingle(out result[i])||!float.IsFinite(result[i])||unit&&(result[i]<0||result[i]>1))throw new DiagnosticException("GLTF_NUMBER");return result;
    }
    private static (int Offset,int Stride) Layout(JsonElement accessor,JsonElement view,int count,int component,int element,bool vertex)
    {
        int viewOffset=DiagnosticFiles.Integer(view,"byteOffset",0,1_048_576,0),viewLength=DiagnosticFiles.Integer(view,"byteLength",1,1_048_576),offset=DiagnosticFiles.Integer(accessor,"byteOffset",0,1_048_576,0);
        int stride=DiagnosticFiles.Integer(view,"byteStride",4,252,element);
        if(!vertex&&view.TryGetProperty("byteStride",out _))throw new DiagnosticException("GLTF_STRIDE");
        if(stride<element||stride%component!=0||vertex&&(stride%4!=0||offset%4!=0)||offset%component!=0||(viewOffset+offset)%component!=0)throw new DiagnosticException("GLTF_ALIGNMENT");
        if((long)offset+(long)stride*(count-1)+element>viewLength)throw new DiagnosticException("GLTF_BOUNDS");
        if(view.TryGetProperty("target",out _)&&DiagnosticFiles.Integer(view,"target",34962,34963)!=(vertex?34962:34963))throw new DiagnosticException("GLTF_TARGET");return(viewOffset+offset,stride);
    }
}
