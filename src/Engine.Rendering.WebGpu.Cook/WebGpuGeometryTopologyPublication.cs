using System.Text.Json;

namespace Engine.Rendering.WebGpu.Cook;

public static partial class WebGpuRenderAuthoring
{
    private sealed record TopologyPublication(WebGpuGeometryTopologyLodProducts Products, WebGpuShaderCliReceipt Selected, WebGpuShaderCliReceipt Reference);
    private sealed record TopologyReaderPublication(WebGpuGeometryTopologyReaderProduct Product, WebGpuShaderCliReceipt Receipt);

    private static void WriteTopologyArtifact(Utf8JsonWriter writer,string name,WebGpuShaderResult product,WebGpuShaderCliReceipt receipt)
    {
        var m=product.Manifest;
        writer.WriteStartObject(name);
        writer.WriteString("wgsl",Path.GetFileName(receipt.WgslPath));writer.WriteString("reflection",Path.GetFileName(receipt.ReflectionPath));
        writer.WriteString("manifest",Path.GetFileName(receipt.ManifestPath));writer.WriteString("cacheKey",m.CacheKey);
        writer.WriteString("wgslSha256",m.WgslSha256);writer.WriteString("sourceBindingAbi",m.BindingAbi);
        writer.WriteString("entryPoint",m.EntryPoint);writer.WriteString("stage",m.Stage);
        writer.WriteStartArray("bindings");
        foreach(var b in m.Bindings)
        {
            writer.WriteStartObject();writer.WriteString("name",b.Name);writer.WriteNumber("group",b.Group);writer.WriteNumber("binding",b.Binding);
            writer.WriteString("kind",b.Kind);writer.WriteString("wgslType",b.WgslType);writer.WriteNumber("minBindingSize",b.MinBindingSize);writer.WriteEndObject();
        }
        writer.WriteEndArray();writer.WriteStartObject("requiredLimits");var l=m.RequiredLimits;
        writer.WriteNumber("bindGroups",l.BindGroups);writer.WriteNumber("storageBuffersPerStage",l.StorageBuffersPerStage);
        writer.WriteNumber("uniformBuffersPerStage",l.UniformBuffersPerStage);writer.WriteNumber("sampledTexturesPerStage",l.SampledTexturesPerStage);
        writer.WriteNumber("samplersPerStage",l.SamplersPerStage);writer.WriteNumber("vertexAttributes",l.VertexAttributes);
        writer.WriteNumber("workgroupX",l.WorkgroupX);writer.WriteNumber("workgroupY",l.WorkgroupY);writer.WriteNumber("workgroupZ",l.WorkgroupZ);
        writer.WriteEndObject();writer.WriteEndObject();
    }
    private static void WriteTopologyMetadata(Utf8JsonWriter writer,TopologyPublication p)
    {
        writer.WriteStartObject("geometryTopologyLod");
        writer.WritePropertyName("proof");JsonSerializer.Serialize(writer,p.Products.Proof,WebGpuShaderJson.Default.WebGpuGeometryTopologyLodProof);
        WriteTopologyArtifact(writer,"selected",p.Products.Selected,p.Selected);
        WriteTopologyArtifact(writer,"reference",p.Products.Reference,p.Reference);
        writer.WriteEndObject();
    }
    private static void WriteTopologyReaderMetadata(Utf8JsonWriter writer,TopologyReaderPublication p)
    {
        writer.WriteStartArray("geometryTopologyReaders");writer.WriteStartObject();
        writer.WriteString("role",p.Product.Role);writer.WriteString("resource",p.Product.Resource);writer.WriteString("sourceGeometryMeshId",p.Product.SourceGeometryMeshId);
        writer.WritePropertyName("proof");JsonSerializer.Serialize(writer,p.Product.Proof,WebGpuShaderJson.Default.WebGpuGeometryTopologyReaderProof);
        WriteTopologyArtifact(writer,"artifact",p.Product.Artifact,p.Receipt);
        writer.WriteEndObject();writer.WriteEndArray();
    }
}
