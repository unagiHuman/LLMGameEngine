using System.Numerics;
using System.Text;
using System.Text.Json.Nodes;

internal static class Fixtures
{
    internal static byte[] Json(JsonNode value) => Encoding.UTF8.GetBytes(value.ToJsonString());

    internal static JsonObject BudgetedModel()
    {
        var model = Model(inverse: false);
        var nodes = model["nodes"]!.AsArray();
        var children = nodes[0]!["children"]!.AsArray();
        var skin = model["skins"]![0]!["joints"]!.AsArray();
        for (int i = 3; i <= 33; i++)
        {
            nodes.Add((JsonNode)(i == 33 ? new JsonObject { ["translation"] = new JsonArray(8, 0, 0) } : new JsonObject()));
            children.Add((JsonNode)i);
            skin.Add((JsonNode)i);
        }

        const string prefix = "data:application/octet-stream;base64,";
        var buffer = model["buffers"]![0]!;
        using var bytes = new MemoryStream();
        bytes.Write(Convert.FromBase64String(buffer["uri"]!.GetValue<string>()[prefix.Length..]));
        var views = model["bufferViews"]!.AsArray();
        var accessors = model["accessors"]!.AsArray();
        var attributes = model["meshes"]![0]!["primitives"]![0]!["attributes"]!;
        void Append(string name, byte[] data, int componentType)
        {
            int offset = (int)bytes.Length;
            bytes.Write(data);
            attributes[name] = accessors.Count;
            accessors.Add((JsonNode)new JsonObject { ["bufferView"] = views.Count, ["componentType"] = componentType, ["count"] = 3, ["type"] = "VEC4" });
            views.Add((JsonNode)new JsonObject { ["buffer"] = 0, ["byteOffset"] = offset, ["byteLength"] = data.Length });
        }
        Append("JOINTS_0", [0, 1, 2, 3, 0, 1, 2, 3, 0, 1, 2, 3], 5121);
        Append("JOINTS_1", [4, 5, 6, 32, 4, 5, 6, 32, 4, 5, 6, 32], 5121);
        var weights = Enumerable.Repeat(.125f, 12).ToArray();
        var packed = new byte[weights.Length * sizeof(float)];
        Buffer.BlockCopy(weights, 0, packed, 0, packed.Length);
        Append("WEIGHTS_0", packed, 5126);
        Append("WEIGHTS_1", packed, 5126);
        buffer["uri"] = prefix + Convert.ToBase64String(bytes.ToArray());
        buffer["byteLength"] = bytes.Length;
        return model;
    }
    internal static JsonObject Model(string interpolation = "LINEAR", string path = "rotation", bool integer = false, bool single = false, bool inverse = true)
    {
        using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream); var views = new JsonArray(); var accessors = new JsonArray();
        int Add(float[] values, int components, string type)
        {
            int start = (int)stream.Length; foreach (float value in values) writer.Write(value);
            int view = views.Count; views.Add((JsonNode)new JsonObject { ["buffer"] = 0, ["byteOffset"] = start, ["byteLength"] = (int)stream.Length - start });
            int accessor = accessors.Count; accessors.Add((JsonNode)new JsonObject { ["bufferView"] = view, ["componentType"] = 5126, ["count"] = values.Length / components, ["type"] = type }); return accessor;
        }
        int position = Add([0,0,0, 0,1,0, 1,1,0],3,"VEC3"), normal = Add([0,0,1, 0,0,1, 0,0,1],3,"VEC3");
        int start = (int)stream.Length; foreach (byte b in single ? new byte[12] : new byte[] {0,1,0,0, 0,1,0,0, 0,1,0,0}) writer.Write(b);
        int jointView = views.Count; views.Add((JsonNode)new JsonObject { ["buffer"] = 0, ["byteOffset"] = start, ["byteLength"] = 12 });
        int joints = accessors.Count; accessors.Add((JsonNode)new JsonObject { ["bufferView"] = jointView, ["componentType"] = 5121, ["count"] = 3, ["type"] = "VEC4" });
        int weights;
        if (integer)
        {
            start = (int)stream.Length; foreach (byte b in new byte[] {255,0,0,0, 128,127,0,0, 0,255,0,0}) writer.Write(b);
            int view = views.Count; views.Add((JsonNode)new JsonObject { ["buffer"] = 0, ["byteOffset"] = start, ["byteLength"] = 12 });
            weights = accessors.Count; accessors.Add((JsonNode)new JsonObject { ["bufferView"] = view, ["componentType"] = 5121, ["normalized"] = true, ["count"] = 3, ["type"] = "VEC4" });
        }
        else weights = Add(single ? [1,0,0,0, 1,0,0,0, 1,0,0,0] : [1,0,0,0, .5f,.5f,0,0, 0,1,0,0],4,"VEC4");
        while (stream.Length % 4 != 0) writer.Write((byte)0);
        int ibm = Add([1,0,0,0,0,1,0,0,0,0,1,0,0,0,0,1, 1,0,0,0,0,1,0,0,0,0,1,0,0,-1,0,1],16,"MAT4");
        int times = Add([0,2],1,"SCALAR"); var output = new List<float>(); int components = path == "rotation" ? 4 : 3;
        float[] first = path == "rotation" ? [0,0,0,1] : [0,0,0], last = path == "rotation" ? [0,0,MathF.Sqrt(.5f),MathF.Sqrt(.5f)] : [0,2,0];
        if (interpolation == "CUBICSPLINE") { output.AddRange(new float[components]); output.AddRange(first); output.AddRange(path == "rotation" ? new float[4] : [0,2,0]); output.AddRange(new float[components]); output.AddRange(last); output.AddRange(new float[components]); }
        else { output.AddRange(first); output.AddRange(last); }
        int values = Add(output.ToArray(),components,components==4?"VEC4":"VEC3");
        var skin = new JsonObject { ["joints"] = single ? new JsonArray(0) : new JsonArray(0,1), ["skeleton"] = 0 }; if(inverse)skin["inverseBindMatrices"] = ibm;
        var model = new JsonObject {
            ["asset"]=new JsonObject{["version"]="2.0"}, ["buffers"]=new JsonArray(new JsonObject{["byteLength"]=(int)stream.Length,["uri"]="data:application/octet-stream;base64,"+Convert.ToBase64String(stream.ToArray())}),
            ["bufferViews"]=views,["accessors"]=accessors,["meshes"]=new JsonArray(new JsonObject{["primitives"]=new JsonArray(new JsonObject{["attributes"]=new JsonObject{["POSITION"]=position,["NORMAL"]=normal,["JOINTS_0"]=joints,["WEIGHTS_0"]=weights}})}),
            ["nodes"]=new JsonArray(new JsonObject{["children"]=new JsonArray(1,2)},new JsonObject{["translation"]=new JsonArray(0,1,0)},new JsonObject{["mesh"]=0,["skin"]=0,["translation"]=new JsonArray(99,0,0)}),
            ["skins"]=new JsonArray(skin),["animations"]=new JsonArray(new JsonObject{["name"]="turn",["samplers"]=new JsonArray(new JsonObject{["input"]=times,["output"]=values,["interpolation"]=interpolation}),["channels"]=new JsonArray(new JsonObject{["sampler"]=0,["target"]=new JsonObject{["node"]=1,["path"]=path}})}),["scenes"]=new JsonArray(new JsonObject{["nodes"]=new JsonArray(0)}),["scene"]=0 };
        return model;
    }
}
