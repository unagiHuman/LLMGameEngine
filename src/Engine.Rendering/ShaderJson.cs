using System.Text;
using System.Text.Json;

namespace Engine.Rendering;

/// <summary>Explicit schema writers avoid reflective serialization and dynamic code in CoreCLR and NativeAOT.</summary>
internal static class ShaderJson
{
    private static void WriteComputePair(Utf8JsonWriter writer, ShaderComputePairOutputs pair)
    {
        writer.WriteStartObject("computePairOutputs");
        void Output(string field, ShaderComputeOutputNode output)
        {writer.WriteStartObject(field);writer.WriteString("name",output.Name);writer.WriteNumber("nodeId",output.NodeId);writer.WriteEndObject();}
        Output("first",pair.First);Output("second",pair.Second);
        if (pair.Third is { } third) Output("third", third);
        if (pair.Fourth is { } fourth) Output("fourth", fourth);
        writer.WriteEndObject();
    }
    private static string Json(Action<Utf8JsonWriter> write)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream)) { write(writer); writer.Flush(); }
        return Encoding.UTF8.GetString(stream.GetBuffer(), 0, checked((int)stream.Length));
    }
    private static string WriteEncoding(ShaderProgram program) => program.ColorOutputEncoding==ColorOutputEncoding.SceneLinear?WriteCore(program):Json(writer=>{writer.WriteStartObject();writer.WriteNumber("schemaVersion",37);writer.WriteString("colorOutputEncoding","DisplaySrgb");writer.WritePropertyName("program");writer.WriteRawValue(WriteCore(program));writer.WriteEndObject();});
    internal static string Write(ShaderProgram program)
        => program.ThreeShadowCoverage is { } coverage ? Json(writer =>
        {
            writer.WriteStartObject();
            writer.WriteNumber("schemaVersion", ShaderProgram.ThreeCutoutSchema);
            writer.WritePropertyName("color");
            writer.WriteRawValue(WriteUnpaired(program));
            writer.WritePropertyName("shadow");
            writer.WriteRawValue(coverage.CanonicalJson);
            writer.WriteEndObject();
        }) : WriteUnpaired(program);

    private static string WriteUnpaired(ShaderProgram program)
        => program.SurfaceOutputs?.Raster is { } raster ? Json(writer =>
        {
            writer.WriteStartObject();
            writer.WriteNumber("schemaVersion", ShaderRasterOutputs.Schema);
            WriteRaster(writer, raster);
            writer.WritePropertyName("program");
            writer.WriteRawValue(Write(program.WithRasterOutputs(null)));
            writer.WriteEndObject();
        }) : program.SurfaceOutputs?.ThreePbrFactors is { } factors ? Json(writer =>
        {
            writer.WriteStartObject();
            writer.WriteNumber("schemaVersion", ShaderProgram.ThreePbrFactorsSchema);
            writer.WriteNumber("factors", factors);
            writer.WritePropertyName("program");
            writer.WriteRawValue(WriteUnpaired(program.WithThreePbrFactors(null)));
            writer.WriteEndObject();
        }) : program.SurfaceOutputs?.Physical is { } physical ? Json(writer =>
        {
            writer.WriteStartObject();
            writer.WriteNumber("schemaVersion", ShaderPhysicalSurfaceOutputs.Schema);
            WritePhysical(writer, physical);
            writer.WritePropertyName("program");
            writer.WriteRawValue(WriteNumeric(program));
            writer.WriteEndObject();
        }) : program.SurfaceOutputs?.FragmentDepth is { } depth ? Json(writer =>
        {
            writer.WriteStartObject();
            writer.WriteNumber("schemaVersion", 55);
            writer.WriteNumber("fragmentDepth", depth);
            writer.WritePropertyName("program");
            writer.WriteRawValue(WriteNumeric(program));
            writer.WriteEndObject();
        }) : WriteNumeric(program);

    private static void WriteRaster(Utf8JsonWriter writer, ShaderRasterOutputs raster)
    {
        writer.WriteStartArray("rasterOutputs");
        writer.WriteStringValue(raster.Color);
        foreach (var output in raster.Additional())
        {
            writer.WriteStartObject();
            writer.WriteString("name", output.Name);
            writer.WriteNumber("nodeId", output.NodeId);
            writer.WriteEndObject();
        }
        writer.WriteEndArray();
    }

    private static void WritePhysical(Utf8JsonWriter writer, ShaderPhysicalSurfaceOutputs physical)
    {
        writer.WriteStartObject("physical");
        writer.WriteNumber("coatAnisotropy", physical.CoatAnisotropy);
        writer.WriteNumber("coatNormal", physical.CoatNormal);
        writer.WriteNumber("film", physical.Film);
        writer.WriteNumber("specular", physical.Specular);
        writer.WriteNumber("ior", physical.Ior);
        writer.WriteNumber("sheen", physical.Sheen);
        writer.WriteEndObject();
    }

    private static string WriteNumeric(ShaderProgram program)
    {
        if (!program.UsesGlslTypedNumeric && !program.UsesGlslRuntimeControl) return WriteLegacyFormat(program);
        return Json(writer =>
        {
            writer.WriteStartObject();
            writer.WriteNumber("schemaVersion", program.UsesGlslRuntimeControl ? ShaderGlslControl.SchemaVersion : ShaderGlslTypedNumeric.SchemaVersion);
            writer.WriteString("stage", program.Stage.ToString().ToLowerInvariant());
            writer.WritePropertyName("program");
            writer.WriteRawValue(WriteLegacyFormat(program));
            writer.WriteEndObject();
        });
    }

    private static string WriteLegacyFormat(ShaderProgram program)
    {
        if (!program.UsesNumericTextures && !program.UsesFragmentDerivatives && !program.UsesGlslFragmentDerivatives && !program.UsesImplicitImageSampling) return WriteProgram(program);
        return Json(writer =>
        {
            writer.WriteStartObject();
            writer.WriteNumber("schemaVersion", program.LegacyIrSchemaVersion);
            writer.WriteString("stage", program.Stage.ToString().ToLowerInvariant());
            if (program.NumericTarget.IsExtended)
                WriteNumericLayout(writer, "target", program.NumericTarget);
            writer.WriteStartObject("samplers");
            foreach (var resource in program.ResourceData)
                if (resource.NumericTexture.IsExtended)
                    WriteNumericLayout(writer, resource.Name, resource.NumericTexture);
            writer.WriteEndObject();
            writer.WritePropertyName("program"); writer.WriteRawValue(WriteProgram(program));
            writer.WriteEndObject();
        });
    }
    private static void WriteNumericLayout(Utf8JsonWriter writer, string name, NumericTextureLayout layout)
    {
        writer.WriteStartObject(name);
        writer.WriteBoolean("halfFloat", layout.HalfFloat);
        writer.WriteString("mipFilter", layout.MipFilter.ToString());
        writer.WriteEndObject();
    }

    private static void WriteThreeSampler(Utf8JsonWriter writer, ThreeImageSampler image)
    {
        var sampler = image.Sampler;
        writer.WriteStartObject("threeSampler");
        writer.WriteString("storage", image.Storage.ToString());
        writer.WriteString("min", sampler.MinFilter.ToString());
        writer.WriteString("mag", sampler.MagFilter.ToString());
        writer.WriteString("mip", sampler.MipFilter.ToString());
        writer.WriteString("wrapU", sampler.WrapU.ToString());
        writer.WriteString("wrapV", sampler.WrapV.ToString());
        writer.WriteNumber("anisotropy", sampler.Anisotropy);
        if (image.FlipRows) writer.WriteBoolean("flipRows", true);
        writer.WriteEndObject();
    }

    private static ThreeImageSampler ReadThreeSampler(JsonElement item)
    {
        bool flip = item.TryGetProperty("flipRows", out var rows);
        Keys(item, flip ? ["storage", "min", "mag", "mip", "wrapU", "wrapV", "anisotropy", "flipRows"]
            : ["storage", "min", "mag", "mip", "wrapU", "wrapV", "anisotropy"]);
        var sampler = new TextureSampler(EnumValue<TextureFilter>(item, "min"), EnumValue<TextureFilter>(item, "mag"),
            EnumValue<TextureMipFilter>(item, "mip"), EnumValue<TextureWrap>(item, "wrapU"), EnumValue<TextureWrap>(item, "wrapV"))
            { Anisotropy = item.GetProperty("anisotropy").GetInt32() };
        return new(sampler, EnumValue<ThreeImageStorage>(item, "storage"), flip && rows.GetBoolean());
    }
    private static NumericTextureLayout ReadNumericLayout(JsonElement value)
    {
        Keys(value, "halfFloat", "mipFilter");
        if (!Enum.TryParse<TextureMipFilter>(String(value, "mipFilter"), false, out var filter) || !Enum.IsDefined(filter))
            throw ShaderErrors.Fail("SHADER_NUMERIC_TEXTURE_LAYOUT", "Invalid numerical mip filter.");
        var layout = new NumericTextureLayout(value.GetProperty("halfFloat").GetBoolean(), filter);
        if (!layout.IsExtended)
            throw ShaderErrors.Fail("SHADER_NUMERIC_TEXTURE_LAYOUT", "Expected RGBA16F or a declared mip chain.");
        return layout;
    }
    private static string WriteProgram(ShaderProgram program)
    {
        if (program.UsesGlslPostView) return Json(writer =>
        {
            writer.WriteStartObject();
            writer.WriteNumber("schemaVersion", ShaderGlslPostView.Schema);
            writer.WriteString("stage", "compute");
            writer.WritePropertyName("program"); writer.WriteRawValue(WriteExtent(program));
            writer.WriteEndObject();
        });
        if (program.UsesGlslVertexFields) return WriteVertexInterface(program);
        if (program.GlslPassSource is not {} origin) return WriteExtent(program);
        return Json(writer =>
        {
            writer.WriteStartObject();
            writer.WriteNumber("schemaVersion", program.UsesGlslPassRowCoordinates ? 47 : 45);
            writer.WriteString("stage", "compute");
            writer.WritePropertyName("passSource"); Source(writer, origin);
            writer.WriteStartArray("passLines");
            foreach (var node in program.NodeData)
                if (node.Source.File == origin.File && node.Source.Line > 0)
                {
                    writer.WriteStartArray(); writer.WriteNumberValue(node.Id); writer.WriteNumberValue(node.Source.Line);
                    writer.WriteNumberValue(node.Source.Column); writer.WriteEndArray();
                }
            writer.WriteEndArray();
            writer.WritePropertyName("program"); writer.WriteRawValue(WriteExtent(program));
            writer.WriteEndObject();
        });
    }

    private static string WriteExtent(ShaderProgram program) => !program.UsesBufferExtent ? WriteScene(program) : Json(writer =>
    {
        writer.WriteStartObject();
        writer.WriteNumber("schemaVersion",44);
        writer.WriteString("stage",program.Stage.ToString().ToLowerInvariant());
        writer.WritePropertyName("program");
        writer.WriteRawValue(WriteScene(program));
        writer.WriteEndObject();
    });

    private static string WriteScene(ShaderProgram program)
    {
        if(!MaterialSceneSampling.UsesScene(program))return WriteTranslucent(program);
        return Json(writer=>
        {
            writer.WriteStartObject();
            writer.WriteNumber("schemaVersion",43);
            writer.WriteString("stage","fragment");
            writer.WritePropertyName("program");
            writer.WriteRawValue(WriteTranslucent(program));
            writer.WriteEndObject();
        });
    }

    private static string WriteTranslucent(ShaderProgram program)
    {
        if(!program.HasGlslTranslucentMaterial)return WriteVertexInterface(program);
        var origin=program.GlslTranslucentSource!;
        return Json(writer=>
        {
            writer.WriteStartObject();
            writer.WriteNumber("schemaVersion",42);
            // Prior readers inspect stage before reporting an unsupported schema.
            writer.WriteString("stage","fragment");
            writer.WriteString("numericChecks",program.NumericChecks.ToString());
            writer.WritePropertyName("fragmentSource");Source(writer,origin);
            writer.WriteStartArray("fragmentLines");
            foreach(var node in program.NodeData)
                if(node.Source.File==origin.File&&node.Source.Line>0)
                {
                    writer.WriteStartArray();writer.WriteNumberValue(node.Id);writer.WriteNumberValue(node.Source.Line);
                    writer.WriteNumberValue(node.Source.Column);writer.WriteEndArray();
                }
            writer.WriteEndArray();
            writer.WritePropertyName("program");writer.WriteRawValue(WriteVertexInterface(program));writer.WriteEndObject();
        });
    }

    private static string WriteVertexInterface(ShaderProgram program)
    {
        string inner=WriteLegacy(program);
        if(!program.HasMaterialVertexInterface)return inner;
        return Json(writer=>
        {
            writer.WriteStartObject();
            writer.WriteNumber("schemaVersion",program.UsesGlslVertexFields?46:program.DisplacementBound.HasValue?41:40);
            writer.WriteString("stage",program.Stage.ToString().ToLowerInvariant());
            writer.WriteString("numericChecks",program.HasGlslTranslucentMaterial?"PerNode":program.NumericChecks.ToString());
            writer.WriteBoolean("vertexUniforms",program.MarksVertexUniforms);
            writer.WritePropertyName("vertexSource");Source(writer,program.GlslVertexSource);
            if(program.DisplacementBound is {} bound)writer.WriteNumber("displacementBound",bound);
            writer.WriteStartArray("vertexLines");
            if(program.GlslVertexSource is {} origin)
                foreach(var node in program.NodeData)
                    if(node.Source.File==origin.File&&node.Source.Line>0)
                    {
                        writer.WriteStartArray();writer.WriteNumberValue(node.Id);writer.WriteNumberValue(node.Source.Line);
                        writer.WriteNumberValue(node.Source.Column);writer.WriteEndArray();
                    }
            writer.WriteEndArray();
            writer.WriteStartArray("varyings");
            foreach(var varying in program.GlslVaryingData)
            {
                writer.WriteStartObject();writer.WriteString("name",varying.Name);writer.WriteString("type",varying.Type.ToString());
                if(varying.NodeId is {} node)writer.WriteNumber("nodeId",node);else writer.WriteNull("nodeId");
                if(varying.Flat) writer.WriteBoolean("flat", true);
                if(varying.Centroid) writer.WriteBoolean("centroid", true);
                writer.WritePropertyName("source");Source(writer,varying.Source);writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WritePropertyName("program");writer.WriteRawValue(inner);writer.WriteEndObject();
        });
    }

    private static string WriteLegacy(ShaderProgram program)
    {
        string core = program.NumericChecks!=ShaderNumericChecks.PerNode&&!program.HasGlslVertex&&!program.HasGlslTranslucentMaterial&&(!program.UsesThreeNumericPolicy||!program.HasMaterialVertexInterface) ? Json(writer => {writer.WriteStartObject();writer.WriteNumber("schemaVersion",38);writer.WriteString("numericChecks",program.NumericChecks.ToString());writer.WritePropertyName("program");writer.WriteRawValue(WriteBudget(program));writer.WriteEndObject();}) : WriteBudget(program);
        if (program.GraphFunctionData.Count == 0) return core;
        return Json(writer =>
        {
            writer.WriteStartObject(); writer.WriteNumber("schemaVersion", 39); writer.WriteStartArray("graphFunctions");
            foreach (var function in program.GraphFunctionData)
            {
                writer.WriteStartObject(); writer.WriteString("name", function.Name); writer.WriteString("returnType", function.ReturnType.ToString()); writer.WriteString("returnSemantic", function.ReturnSemantic.ToString()); writer.WriteNumber("outputNodeId", function.OutputNodeId);
                writer.WriteStartArray("parameters"); foreach (var p in function.Parameters) { writer.WriteStartObject(); writer.WriteString("name", p.Name); writer.WriteString("type", p.Type.ToString()); writer.WriteString("semantic", p.Semantic.ToString()); writer.WriteEndObject(); } writer.WriteEndArray();
                writer.WriteStartArray("nodes"); foreach (var n in function.NodeData)
                {
                    writer.WriteStartObject(); writer.WriteNumber("id", n.Id); writer.WriteString("operation", n.Operation.ToString()); writer.WriteString("type", n.Type.ToString()); writer.WriteString("semantic", n.Semantic.ToString());
                    writer.WriteStartArray("arguments"); foreach (int id in n.Arguments) writer.WriteNumberValue(id); writer.WriteEndArray();
                    writer.WriteStartArray("values"); foreach (float value in n.Values) writer.WriteNumberValue(value); writer.WriteEndArray();
                    if (n.Name is null) writer.WriteNull("name"); else writer.WriteString("name", n.Name);
                    writer.WriteStartObject("source"); writer.WriteString("file", n.Source.File); writer.WriteNumber("line", n.Source.Line); writer.WriteNumber("column", n.Source.Column); writer.WriteString("symbol", n.Source.Symbol); writer.WriteEndObject(); writer.WriteEndObject();
                } writer.WriteEndArray(); writer.WriteEndObject();
            }
            writer.WriteEndArray(); writer.WritePropertyName("program"); writer.WriteRawValue(core); writer.WriteEndObject();
        });
    }
    private static string WriteBudget(ShaderProgram program) => program.Capacity==ShaderCapacity.DeviceBudget ? Json(writer => {writer.WriteStartObject();writer.WriteNumber("schemaVersion",program.BudgetSchemaVersion);writer.WriteString("capability",program.UsesDeviceMaterialAbi?MaterialShaderAuthoring.DeviceMaterialCapability:RenderBudgetPolicy.Capability);writer.WriteNumber("inputBudgetBytes",program.InputBudgetBytes);writer.WritePropertyName("program");writer.WriteRawValue(WriteEncoding(program));writer.WriteEndObject();}) : WriteEncoding(program);
    private static string WriteCore(ShaderProgram program) => Json(writer =>
    {
        writer.WriteStartObject(); writer.WriteNumber("schemaVersion", program.SemanticSchemaVersion); writer.WriteString("stage", program.FullscreenFragment ? "fullscreenFragment" : program.Stage.ToString().ToLowerInvariant());
        if(program.UsesOutlinedComputeValidation)writer.WriteString("computeValidation","FunctionCalls");
        if(program.UsesComputeConstantProofs)writer.WriteString("computeConstantProofs","FiniteLiterals");
        if(program.UsesOutlinedComputeNativeFunctions){writer.WriteStartArray("outlinedComputeNativeFunctions");foreach(string name in program.OutlinedComputeNativeFunctions)writer.WriteStringValue(name);writer.WriteEndArray();}
        writer.WriteString("entryPoint", program.EntryPoint); writer.WriteNumber("outputNodeId", program.OutputNodeId);
        if(program.VertexNormalNodeId is {} vertexNormal)writer.WriteNumber("vertexNormalNodeId",vertexNormal);
        if(program.SurfaceOutputs is {} s)
        {writer.WriteStartObject("surfaceOutputs");writer.WriteNumber("baseColor",s.BaseColor);writer.WriteNumber("metallic",s.Metallic);writer.WriteNumber("roughness",s.Roughness);writer.WriteNumber("emission",s.Emission);writer.WriteNumber("normal",s.Normal);if(s.LightingRadiance is {} light)writer.WriteNumber("lightingRadiance",light);if(s.Temporal is {} temporal){writer.WriteStartObject("temporal");writer.WriteNumber("previousWorldPosition",temporal.PreviousWorldPosition);writer.WriteNumber("valid",temporal.Valid);writer.WriteNumber("identity",temporal.Identity);writer.WriteNumber("reactive",temporal.Reactive);writer.WriteEndObject();}writer.WriteEndObject();}
        if(program.ComputePairOutputs is {} pair)WriteComputePair(writer,pair);
        if (program.ResourceData.Length != 0 || program.SemanticSchemaVersion is 7 or 12)
        {
            writer.WriteStartArray("resources");
            foreach (var resource in program.ResourceData)
            {
                writer.WriteStartObject(); writer.WriteString("name", resource.Name); writer.WriteString("kind", resource.Kind);
                writer.WriteString("type", resource.Type.ToString()); writer.WriteString("semantic", resource.Semantic.ToString());
                if (resource.ThreeSampler is { } image) WriteThreeSampler(writer, image);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
        }
        writer.WriteStartArray("nodes");
        foreach (ShaderNode node in program.NodeData)
        {
            writer.WriteStartObject(); writer.WriteNumber("id", node.Id); writer.WriteString("operation", node.Operation.ToString());
            writer.WriteString("type", node.Type.ToString()); writer.WriteString("semantic", node.Semantic.ToString());
            writer.WriteStartArray("arguments"); foreach (int argument in node.Arguments) writer.WriteNumberValue(argument); writer.WriteEndArray();
            writer.WriteStartArray("values"); foreach (float value in node.Values) writer.WriteNumberValue(value); writer.WriteEndArray();
            if (node.Name is null) writer.WriteNull("name"); else writer.WriteString("name", node.Name);
            writer.WriteEndObject();
        }
        writer.WriteEndArray(); writer.WriteStartArray("nativeFunctions");
        foreach (ShaderNativeFunction function in program.NativeData)
        {
            writer.WriteStartObject(); writer.WriteString("name", function.Name); writer.WriteString("returnType", function.ReturnType.ToString());
            writer.WriteString("returnSemantic", function.ReturnSemantic.ToString()); writer.WriteStartArray("parameters");
            foreach (ShaderNativeParameter parameter in function.Parameters)
            { writer.WriteStartObject(); writer.WriteString("name", parameter.Name); writer.WriteString("type", parameter.Type.ToString()); writer.WriteString("semantic", parameter.Semantic.ToString()); writer.WriteEndObject(); }
            writer.WriteEndArray(); writer.WriteString("expression", function.Expression); writer.WriteStartArray("stages");
            foreach (ShaderStage stage in function.Stages.Order()) writer.WriteStringValue(stage.ToString()); writer.WriteEndArray();
            writer.WriteStartArray("requiredCapabilities"); foreach (string capability in function.RequiredCapabilities.Order(StringComparer.Ordinal)) writer.WriteStringValue(capability); writer.WriteEndArray();
            writer.WriteEndObject();
        }
        writer.WriteEndArray(); writer.WriteEndObject();
    });
    private static ShaderSourceSpan ReadGlslSpan(JsonElement source)
    {
        Keys(source,"file","line","column","symbol");
        int line=source.GetProperty("line").GetInt32(),column=source.GetProperty("column").GetInt32();
        if(line<1||column<1)throw ShaderErrors.Fail("SHADER_ASSET_JSON","A GLSL source position must be positive.");
        return new(String(source,"file"),line,column,String(source,"symbol"));
    }

    private static void RestoreGlslLines(JsonElement lines,ShaderNode[] nodes,ShaderSourceSpan? origin)
    {
        Array(lines,0,origin is null?0:nodes.Length);
        int previous=-1;
        foreach(var line in lines.EnumerateArray())
        {
            Array(line,3,3);
            int id=line[0].GetInt32(),row=line[1].GetInt32(),column=line[2].GetInt32();
            if(id<=previous||id>=nodes.Length||row<1||column<1)
                throw ShaderErrors.Fail("SHADER_ASSET_JSON","The GLSL source table requires ordered, unique node IDs and positive positions.");
            nodes[id]=nodes[id] with{Source=new(origin!.File,row,column)};
            previous=id;
        }
    }

    internal static ShaderProgram Read(string json) => Read(json, previouslyValidated: false);

    // Only the material startup cache calls this after matching every saved byte and
    // the exact full validator build. Reconstruct the ordinary portable program.
    internal static ShaderProgram ReadPreviouslyValidated(string json) => Read(json, previouslyValidated: true);

    private static ShaderProgram Read(string json, bool previouslyValidated)
    {
        if (json is null) throw ShaderErrors.Fail("SHADER_ASSET_BOUNDS", "A shader asset is required.");
        int bytes = Encoding.UTF8.GetByteCount(json);
        var program = ReadCore(json, ShaderCapacity.Standard, ShaderProgram.LegacyInputBytes, previouslyValidated, allowSceneEnvelope:true, allowExtentEnvelope:true,
            allowPassEnvelope:true, allowPostViewEnvelope:true, allowNumericEnvelope:true, typedNumericEnvelope: true, topLevel: true);
        if (bytes > program.InputBudgetBytes)
            throw ShaderErrors.Fail("SHADER_ASSET_BOUNDS", $"IR is {bytes} bytes, declared limit is {program.InputBudgetBytes} bytes.");
        return program;
    }
    private static ShaderProgram ReadCore(string json,ShaderCapacity capacity,long inputBudgetBytes,bool previouslyValidated,bool deviceMaterialAbi=false,ShaderGraphFunction[]? graphFunctions=null,bool sceneEnvelope=false,bool allowSceneEnvelope=false,bool extentEnvelope=false,bool allowExtentEnvelope=false,bool allowPassEnvelope=false,bool vertexFieldEnvelope=false,bool allowPostViewEnvelope=false,bool allowNumericEnvelope=false,IReadOnlyDictionary<string,NumericTextureLayout>? numericSamplers=null,bool typedNumericEnvelope=false,bool topLevel=false,bool threeRasterEnvelope=false)
    {
        try
        {
            using var document = JsonDocument.Parse(json, new() { MaxDepth = 32 }); var root = document.RootElement; Unique(root);
            int schema=root.GetProperty("schemaVersion").GetInt32();
            if (schema == ShaderProgram.ThreeCutoutSchema)
            {
                if (!topLevel) throw ShaderErrors.Fail("SHADER_SCHEMA_UNSUPPORTED", "Three cutout variants require their outer schema.");
                Keys(root, "schemaVersion", "color", "shadow");
                ShaderProgram ReadVariant(string name)
                {
                    var payload = root.GetProperty(name);
                    if (payload.GetProperty("schemaVersion").GetInt32() == ShaderProgram.ThreeCutoutSchema)
                        throw ShaderErrors.Fail("SHADER_SCHEMA_UNSUPPORTED", "Nested Three cutout variants are invalid.");
                    return Read(payload.GetRawText(), previouslyValidated);
                }
                var color = ReadVariant("color");
                return color.WithThreeShadowCoverage(ReadVariant("shadow"));
            }
            if (schema == ShaderRasterOutputs.Schema)
            {
                if (!topLevel) throw ShaderErrors.Fail("SHADER_SCHEMA_UNSUPPORTED", "Raster outputs require their outer schema.");
                Keys(root, "schemaVersion", "rasterOutputs", "program");
                var outputs = root.GetProperty("rasterOutputs");
                if (outputs.GetArrayLength() is < 2 or > 4)
                    throw ShaderErrors.Fail("SHADER_GLSL_RASTER_MRT_COUNT", "Declare two to four raster outputs.");
                var payload = root.GetProperty("program");
                if (payload.GetProperty("schemaVersion").GetInt32() == ShaderRasterOutputs.Schema)
                    throw ShaderErrors.Fail("SHADER_SCHEMA_UNSUPPORTED", "Nested raster outputs are invalid.");
                var inner = Read(payload.GetRawText(), previouslyValidated);
                if (inner.SurfaceOutputs is null)
                    throw ShaderErrors.Fail("SHADER_GLSL_RASTER_MRT_ENTRY", "Raster outputs require an opaque Forward surface.");
                var extra = outputs.EnumerateArray().Skip(1).Select(value =>
                {
                    Keys(value, "name", "nodeId");
                    return new ShaderComputeOutputNode(value.GetProperty("name").GetString()!, value.GetProperty("nodeId").GetInt32());
                }).ToArray();
                var program = inner.WithRasterOutputs(new(outputs[0].GetString()!, extra[0], extra.ElementAtOrDefault(1), extra.ElementAtOrDefault(2)));
                if (!previouslyValidated) ShaderValidation.Program(program);
                return program;
            }
            if (schema == ShaderProgram.ThreePbrFactorsSchema)
            {
                if (!topLevel) throw ShaderErrors.Fail("SHADER_SCHEMA_UNSUPPORTED", "Three PBR factors require their outer schema.");
                Keys(root, "schemaVersion", "factors", "program");
                var payload = root.GetProperty("program");
                if (payload.GetProperty("schemaVersion").GetInt32() is ShaderProgram.ThreePbrFactorsSchema or ShaderRasterOutputs.Schema or ShaderProgram.ThreeCutoutSchema)
                    throw ShaderErrors.Fail("SHADER_SCHEMA_UNSUPPORTED", "Invalid nested Three PBR factors.");
                var inner = Read(payload.GetRawText(), previouslyValidated);
                if (!MaterialShaderAuthoring.IsGlslLit(inner))
                    throw ShaderErrors.Fail("SHADER_THREE_PBR_FACTORS", "Three PBR factors require statically bound Forward PBR lighting.");
                var program = inner.WithThreePbrFactors(root.GetProperty("factors").GetInt32());
                if (!previouslyValidated) ShaderValidation.Program(program);
                return program;
            }
            if (schema == ShaderPhysicalSurfaceOutputs.Schema)
            {
                if (!topLevel) throw ShaderErrors.Fail("SHADER_SCHEMA_UNSUPPORTED", "Physical GLSL fields require their outer schema.");
                Keys(root, "schemaVersion", "physical", "program");
                var fields = root.GetProperty("physical");
                Keys(fields, "coatAnisotropy", "coatNormal", "film", "specular", "ior", "sheen");
                int Node(string name) => fields.GetProperty(name).GetInt32();
                var payload = root.GetProperty("program");
                if (payload.GetProperty("schemaVersion").GetInt32() is 55 or ShaderPhysicalSurfaceOutputs.Schema)
                    throw ShaderErrors.Fail("SHADER_SCHEMA_UNSUPPORTED", "Physical GLSL fields cannot wrap another physical or authored depth schema.");
                var inner = Read(payload.GetRawText(), previouslyValidated);
                if (!MaterialShaderAuthoring.IsGlslLit(inner))
                    throw ShaderErrors.Fail("SHADER_GLSL_PHYSICAL_ENTRY", "Physical fields require a lit GLSL Forward Surface.");
                var physical = inner.WithGlslPhysical(new(Node("coatAnisotropy"), Node("coatNormal"), Node("film"),
                    Node("specular"), Node("ior"), Node("sheen")));
                if (!previouslyValidated) ShaderValidation.Program(physical);
                return physical;
            }
            if (schema == 55)
            {
                if (!topLevel) throw ShaderErrors.Fail("SHADER_SCHEMA_UNSUPPORTED", "Authored fragment depth requires its outer schema.");
                Keys(root, "schemaVersion", "fragmentDepth", "program");
                var payload = root.GetProperty("program");
                if (payload.GetProperty("schemaVersion").GetInt32() is 55 or ShaderPhysicalSurfaceOutputs.Schema) throw ShaderErrors.Fail("SHADER_SCHEMA_UNSUPPORTED", "Nested authored fragment depth is invalid.");
                var inner = Read(payload.GetRawText(), previouslyValidated);
                if (inner.Stage != ShaderStage.Fragment || inner.SurfaceOutputs is null || inner.SurfaceOutputs.FragmentDepth is not null)
                    throw ShaderErrors.Fail("SHADER_GLSL_FRAG_DEPTH_ENTRY", "Use authored fragment depth only for an opaque Forward Surface.");
                var depthProgram = inner.WithGlslFragmentDepth(root.GetProperty("fragmentDepth").GetInt32());
                if (!previouslyValidated) ShaderValidation.Program(depthProgram);
                return depthProgram;
            }
            if (schema is ShaderGlslTypedNumeric.SchemaVersion or ShaderGlslControl.SchemaVersion)
            {
                if (!topLevel || !typedNumericEnvelope)
                    throw ShaderErrors.Fail("SHADER_SCHEMA_UNSUPPORTED", "Typed GLSL numeric operations require their outer shader schema.");
                Keys(root, "schemaVersion", "stage", "program");
                var inner = ReadCore(root.GetProperty("program").GetRawText(), capacity, inputBudgetBytes, previouslyValidated,
                    allowSceneEnvelope:true, allowExtentEnvelope:true, allowPassEnvelope:true, allowPostViewEnvelope:true,
                    allowNumericEnvelope:true, typedNumericEnvelope:true);
                if ((schema == ShaderGlslControl.SchemaVersion ? !inner.UsesGlslRuntimeControl : inner.UsesGlslRuntimeControl || !inner.UsesGlslTypedNumeric)
                    || String(root, "stage") != inner.Stage.ToString().ToLowerInvariant())
                    throw ShaderErrors.Fail("SHADER_SCHEMA_UNSUPPORTED", "Typed GLSL numeric operations and the stage must match the outer schema.");
                return inner;
            }
            if (schema is 49 or 50 or 51 or 52)
            {
                if (!allowNumericEnvelope)
                    throw ShaderErrors.Fail("SHADER_SCHEMA_UNSUPPORTED", "Numerical textures require the outer shader schema.");
                bool hasTarget = root.TryGetProperty("target", out var target);
                if (hasTarget) Keys(root, "schemaVersion", "stage", "target", "samplers", "program");
                else Keys(root, "schemaVersion", "stage", "samplers", "program");
                var samplers = root.GetProperty("samplers");
                Unique(samplers);
                var layouts = samplers.EnumerateObject().ToDictionary(entry => entry.Name,
                    entry => ReadNumericLayout(entry.Value), StringComparer.Ordinal);
                var inner = ReadCore(root.GetProperty("program").GetRawText(), capacity, inputBudgetBytes, previouslyValidated,
                    allowSceneEnvelope:true, allowExtentEnvelope:true, allowPassEnvelope:true, allowPostViewEnvelope:true,
                    numericSamplers:layouts,typedNumericEnvelope:typedNumericEnvelope && !topLevel);
                if (String(root, "stage") != inner.Stage.ToString().ToLowerInvariant())
                    throw ShaderErrors.Fail("SHADER_NUMERIC_TEXTURE_LAYOUT", "The numerical texture stage must match the program.");
                var numericResources = inner.Resources;
                if (numericResources.Count(resource => resource.NumericTexture.IsExtended) != layouts.Count)
                    throw ShaderErrors.Fail("SHADER_NUMERIC_TEXTURE_LAYOUT", "Every layout must name a declared storageBuffer.");
                var program = hasTarget ? inner.WithNumericTextures(numericResources, ReadNumericLayout(target)) : inner;
                if (program.LegacyIrSchemaVersion != schema)
                    throw ShaderErrors.Fail("SHADER_SCHEMA_UNSUPPORTED", "Numerical texture and fragment derivative features must match the outer schema.");
                return program;
            }
            if (schema == ShaderGlslPostView.Schema)
            {
                if (!allowPostViewEnvelope || String(root, "stage") != "compute")
                    throw ShaderErrors.Fail("SHADER_SCHEMA_UNSUPPORTED", "GLSL post view inputs require the outer Color shader schema.");
                Keys(root, "schemaVersion", "stage", "program");
                var inner = ReadCore(root.GetProperty("program").GetRawText(), capacity, inputBudgetBytes, previouslyValidated, allowExtentEnvelope:true,numericSamplers:numericSamplers,typedNumericEnvelope:typedNumericEnvelope && !topLevel);
                return inner.WithGlslPostView();
            }
            if (schema is 45 or 47)
            {
                if (!allowPassEnvelope || String(root, "stage") != "compute")
                    throw ShaderErrors.Fail("SHADER_SCHEMA_UNSUPPORTED", "A GLSL pass requires the outer Compute schema.");
                Keys(root, "schemaVersion", "stage", "passSource", "passLines", "program");
                var inner = ReadCore(root.GetProperty("program").GetRawText(), capacity, inputBudgetBytes, previouslyValidated, allowExtentEnvelope:true,numericSamplers:numericSamplers,typedNumericEnvelope:typedNumericEnvelope && !topLevel);
                var origin = ReadGlslSpan(root.GetProperty("passSource"));
                var restoredNodes = inner.NodeData.ToArray();
                RestoreGlslLines(root.GetProperty("passLines"), restoredNodes, origin);
                var program = inner.WithGlslPass(restoredNodes, origin);
                if((program.UsesGlslPassRowCoordinates ? 47 : 45)!=schema)
                    throw ShaderErrors.Fail("SHADER_SCHEMA_UNSUPPORTED","Row-order GLSL pass coordinates require shader schema 47.");
                if (!previouslyValidated) ShaderValidation.Program(program);
                return program;
            }
            if(schema==44)
            {
                if(!allowExtentEnvelope)
                    throw ShaderErrors.Fail("SHADER_SCHEMA_UNSUPPORTED","Buffer extent requires the outer shader schema.");
                Keys(root,"schemaVersion","stage","program");
                var inner=ReadCore(root.GetProperty("program").GetRawText(),capacity,inputBudgetBytes, previouslyValidated,allowSceneEnvelope:true,extentEnvelope:true,numericSamplers:numericSamplers,typedNumericEnvelope:typedNumericEnvelope && !topLevel);
                if(!inner.UsesBufferExtent||String(root,"stage")!=inner.Stage.ToString().ToLowerInvariant())
                    throw ShaderErrors.Fail("SHADER_SCHEMA_UNSUPPORTED","Invalid buffer extent envelope.");
                return inner;
            }
            if(schema==43)
            {
                if(!allowSceneEnvelope||String(root,"stage")!="fragment")
                    throw ShaderErrors.Fail("SHADER_SCHEMA_UNSUPPORTED","The scene material inputs require the outer fragment shader schema.");
                Keys(root,"schemaVersion","stage","program");
                return ReadCore(root.GetProperty("program").GetRawText(),capacity,inputBudgetBytes, previouslyValidated,sceneEnvelope:true,extentEnvelope:extentEnvelope,numericSamplers:numericSamplers,typedNumericEnvelope:typedNumericEnvelope && !topLevel);
            }
            if(schema==42)
            {
                if(capacity!=ShaderCapacity.Standard||graphFunctions is not null)
                    throw ShaderErrors.Fail("SHADER_SCHEMA_UNSUPPORTED","The GLSL translucent material must be the outer shader schema.");
                Keys(root,"schemaVersion","stage","numericChecks","fragmentSource","fragmentLines","program");
                // The fragment graph is validated before the outer Three policy is attached, including nested vertex interfaces.
                var inner=ReadCore(root.GetProperty("program").GetRawText(),capacity,inputBudgetBytes, previouslyValidated,sceneEnvelope:sceneEnvelope,extentEnvelope:extentEnvelope,numericSamplers:numericSamplers,typedNumericEnvelope:typedNumericEnvelope && !topLevel,threeRasterEnvelope:EnumValue<ShaderNumericChecks>(root,"numericChecks")==ShaderNumericChecks.ThreeGpu);
                if(String(root,"stage")!="fragment"||inner.Stage!=ShaderStage.Fragment||inner.HasGlslTranslucentMaterial||inner.NumericChecks!=ShaderNumericChecks.PerNode)
                    throw ShaderErrors.Fail("SHADER_SCHEMA_UNSUPPORTED","Invalid GLSL translucent material envelope.");
                var origin=ReadGlslSpan(root.GetProperty("fragmentSource"));
                var restoredNodes=inner.NodeData.ToArray();
                RestoreGlslLines(root.GetProperty("fragmentLines"),restoredNodes,origin);
                var program=inner.WithGlslTranslucentMaterial(restoredNodes,origin,EnumValue<ShaderNumericChecks>(root,"numericChecks"));
                if (!previouslyValidated) ShaderValidation.Program(program);
                return program;
            }
            if(schema is 40 or 41 or 46)
            {
                if(capacity!=ShaderCapacity.Standard||graphFunctions is not null||vertexFieldEnvelope||
                    schema==46&&(String(root,"stage")!="vertex"||sceneEnvelope))
                    throw ShaderErrors.Fail("SHADER_SCHEMA_UNSUPPORTED","The material vertex interface must be the outer shader schema.");
                string[] keys=["schemaVersion","stage","numericChecks","vertexUniforms","vertexSource","vertexLines","varyings","program"];
                // The writer emits displacementBound only for displaced vertices; schema 46 (vertex field reads) may omit it.
                bool displaced=schema==41||schema==46&&root.TryGetProperty("displacementBound",out _);
                Keys(root,displaced?[..keys,"displacementBound"]:keys);
                var inner=ReadCore(root.GetProperty("program").GetRawText(),capacity,inputBudgetBytes, previouslyValidated,sceneEnvelope:sceneEnvelope,extentEnvelope:extentEnvelope,vertexFieldEnvelope:schema==46,numericSamplers:numericSamplers,typedNumericEnvelope:typedNumericEnvelope && !topLevel,threeRasterEnvelope:threeRasterEnvelope || EnumValue<ShaderNumericChecks>(root,"numericChecks")==ShaderNumericChecks.ThreeGpu);
                if(inner.HasGlslTranslucentMaterial||inner.HasMaterialVertexInterface||String(root,"stage")!=inner.Stage.ToString().ToLowerInvariant()||inner.NumericChecks!=ShaderNumericChecks.PerNode)
                    throw ShaderErrors.Fail("SHADER_SCHEMA_UNSUPPORTED","Invalid material vertex interface envelope.");
                var vertexSource=root.GetProperty("vertexSource");
                var origin=vertexSource.ValueKind==JsonValueKind.Null?null:ReadGlslSpan(vertexSource);
                var restoredNodes=inner.NodeData.ToArray();
                RestoreGlslLines(root.GetProperty("vertexLines"),restoredNodes,origin);
                var array=root.GetProperty("varyings");Array(array,0,int.MaxValue);
                var varyings=new List<ShaderGlslVarying>();
                foreach(var value in array.EnumerateArray())
                {
                    bool flat = value.TryGetProperty("flat", out var interpolation);
                    bool centroid = value.TryGetProperty("centroid", out var sampling);
                    if (flat) Keys(value,"name","type","nodeId","source","flat");
                    else if (centroid) Keys(value,"name","type","nodeId","source","centroid");
                    else Keys(value,"name","type","nodeId","source");
                    var id=value.GetProperty("nodeId");
                    varyings.Add(new(String(value,"name"),EnumValue<ShaderValueType>(value,"type"),
                        id.ValueKind==JsonValueKind.Null?null:id.GetInt32(),ReadGlslSpan(value.GetProperty("source")))
                    { Flat = flat && interpolation.GetBoolean(), Centroid = centroid && sampling.GetBoolean() });
                }
                var program=inner.WithMaterialVertexInterface(restoredNodes,origin,varyings.ToArray(),root.GetProperty("vertexUniforms").GetBoolean(),
                    EnumValue<ShaderNumericChecks>(root,"numericChecks"),displaced?root.GetProperty("displacementBound").GetSingle():null);
                if((schema==46)!=program.UsesGlslVertexFields)
                    throw ShaderErrors.Fail("SHADER_SCHEMA_UNSUPPORTED","GLSL vertex field reads require shader schema 46.");
                if(!program.HasMaterialVertexInterface)
                    throw ShaderErrors.Fail("SHADER_SCHEMA_UNSUPPORTED","Schema 40 requires a material vertex interface.");
                if (!previouslyValidated) ShaderValidation.Program(program, threeRasterEnvelope:threeRasterEnvelope);
                return program;
            }
            if (schema == 39)
            {
                if (graphFunctions is not null || capacity != ShaderCapacity.Standard) throw ShaderErrors.Fail("SHADER_SCHEMA_UNSUPPORTED", "Duplicate graph function envelope.");
                Keys(root, "schemaVersion", "graphFunctions", "program");
                var array = root.GetProperty("graphFunctions"); Array(array, 1, int.MaxValue);
                var parsed = new List<ShaderGraphFunction>();
                foreach (var item in array.EnumerateArray())
                {
                    Keys(item, "name", "returnType", "returnSemantic", "outputNodeId", "parameters", "nodes");
                    var parameterArray = item.GetProperty("parameters"); Array(parameterArray, 0, 16);
                    var parameters = new List<ShaderNativeParameter>();
                    foreach (var p in parameterArray.EnumerateArray()) { Keys(p, "name", "type", "semantic"); parameters.Add(new(String(p, "name"), EnumValue<ShaderValueType>(p, "type"), EnumValue<ShaderSemantic>(p, "semantic"))); }
                    var bodyArray = item.GetProperty("nodes"); Array(bodyArray, 1, int.MaxValue);
                    var bodyNodes = new List<ShaderNode>();
                    foreach (var n in bodyArray.EnumerateArray())
                    {
                        Keys(n, "id", "operation", "type", "semantic", "arguments", "values", "name", "source");
                        var args = n.GetProperty("arguments"); var values = n.GetProperty("values"); Array(args, 0, ArgumentLimit(n)); Array(values, 0, 4);
                        var source = n.GetProperty("source"); Keys(source, "file", "line", "column", "symbol");
                        bodyNodes.Add(new(n.GetProperty("id").GetInt32(), EnumValue<ShaderOperation>(n, "operation"), EnumValue<ShaderValueType>(n, "type"), EnumValue<ShaderSemantic>(n, "semantic"), args.EnumerateArray().Select(x => x.GetInt32()).ToArray(), values.EnumerateArray().Select(x => x.GetSingle()).ToArray(), n.GetProperty("name").ValueKind == JsonValueKind.Null ? null : String(n, "name"), new(String(source, "file"), source.GetProperty("line").GetInt32(), source.GetProperty("column").GetInt32(), String(source, "symbol"))));
                    }
                    parsed.Add(new(String(item, "name"), EnumValue<ShaderValueType>(item, "returnType"), EnumValue<ShaderSemantic>(item, "returnSemantic"), parameters.ToArray(), bodyNodes.ToArray(), item.GetProperty("outputNodeId").GetInt32()));
                }
                return ReadCore(root.GetProperty("program").GetRawText(), capacity, inputBudgetBytes, previouslyValidated, deviceMaterialAbi, parsed.ToArray(),sceneEnvelope,extentEnvelope:extentEnvelope,vertexFieldEnvelope:vertexFieldEnvelope,numericSamplers:numericSamplers,typedNumericEnvelope:typedNumericEnvelope && !topLevel,threeRasterEnvelope:threeRasterEnvelope);
            }
            if(schema==38)
            {
                Keys(root,"schemaVersion","numericChecks","program");
                var checks = EnumValue<ShaderNumericChecks>(root,"numericChecks");
                if(checks == ShaderNumericChecks.PerNode || capacity!=ShaderCapacity.Standard) throw ShaderErrors.Fail("SHADER_SCHEMA_UNSUPPORTED","Invalid numeric checks envelope.");
                var inner=ReadCore(root.GetProperty("program").GetRawText(),capacity,inputBudgetBytes, previouslyValidated,deviceMaterialAbi,graphFunctions,sceneEnvelope,extentEnvelope:extentEnvelope,vertexFieldEnvelope:vertexFieldEnvelope,numericSamplers:numericSamplers,typedNumericEnvelope:typedNumericEnvelope && !topLevel,threeRasterEnvelope:checks==ShaderNumericChecks.ThreeGpu);
                if(inner.NumericChecks!=ShaderNumericChecks.PerNode) throw ShaderErrors.Fail("SHADER_SCHEMA_UNSUPPORTED","Duplicate numeric checks envelope.");
                return inner.WithNumericChecks(checks);
            }
            if(schema==37)
            {
                Keys(root,"schemaVersion","colorOutputEncoding","program");
                if(String(root,"colorOutputEncoding")!="DisplaySrgb")throw new RenderContractException("COLOR_OUTPUT_ENCODING_UNSUPPORTED");
                if(root.GetProperty("program").GetProperty("schemaVersion").GetInt32()==37)throw new RenderContractException("COLOR_OUTPUT_ENCODING_DUPLICATE");
                var inner=ReadCore(root.GetProperty("program").GetRawText(),capacity,inputBudgetBytes, previouslyValidated,deviceMaterialAbi,graphFunctions,sceneEnvelope,extentEnvelope:extentEnvelope,vertexFieldEnvelope:vertexFieldEnvelope,numericSamplers:numericSamplers,typedNumericEnvelope:typedNumericEnvelope && !topLevel,threeRasterEnvelope:threeRasterEnvelope);
                if(inner.ColorOutputEncoding!=ColorOutputEncoding.SceneLinear)throw new RenderContractException("COLOR_OUTPUT_ENCODING_DUPLICATE");
                return inner.WithColorOutputEncoding(ColorOutputEncoding.DisplaySrgb);
            }
            if(schema is 34 or 35 or ShaderProgram.ExtendedBudgetSchema or ShaderProgram.ExtendedMaterialBudgetSchema)
            {
                if(capacity!=ShaderCapacity.Standard)throw new RenderContractException("SHADER_BUDGET_ENVELOPE");
                Keys(root,"schemaVersion","capability","inputBudgetBytes","program");
                bool materialBudget = schema is 35 or ShaderProgram.ExtendedMaterialBudgetSchema;
                if(String(root,"capability")!=(materialBudget?MaterialShaderAuthoring.DeviceMaterialCapability:RenderBudgetPolicy.Capability))throw new RenderContractException("SHADER_BUDGET_CAPABILITY");
                long limit=root.GetProperty("inputBudgetBytes").GetInt64();
                ShaderProgram.ValidateInputBudget(ShaderCapacity.DeviceBudget, limit);
                if ((schema is 34 or 35) != (limit <= ShaderProgram.LegacyInputBytes))
                    throw new RenderContractException("SHADER_INPUT_BUDGET", $"Schema {schema} cannot declare {limit} bytes.");
                RenderDeclarationBudget.Check(Encoding.UTF8.GetByteCount(json),limit);
                return ReadCore(root.GetProperty("program").GetRawText(),ShaderCapacity.DeviceBudget,limit, previouslyValidated,materialBudget,graphFunctions,sceneEnvelope,extentEnvelope:extentEnvelope,vertexFieldEnvelope:vertexFieldEnvelope,numericSamplers:numericSamplers,typedNumericEnvelope:typedNumericEnvelope && !topLevel,threeRasterEnvelope:threeRasterEnvelope);
            }
            string stageText=String(root,"stage");
            bool fullscreenFragment = stageText == "fullscreenFragment";
            if (fullscreenFragment) stageText = "compute";
            if(schema is not(1 or 2 or 3 or 4 or 5 or 6 or 7 or 8 or 9 or 10 or 11 or 12 or 13 or 14 or 15 or 16 or 17 or 18 or 19 or 20 or 21 or 22 or 23 or 24 or 25 or 26 or 27 or 28 or 29 or 30 or 31 or 32 or 33 or 36))throw ShaderErrors.Fail("SHADER_SCHEMA_UNSUPPORTED","Shader schema 1 through 33 and 36 are supported.");
            if(schema==31&&stageText!="compute")throw ShaderErrors.Fail("SHADER_IDENTITY_STAGE","Identity/Depth pairs require Compute.",actual:stageText);
            if(schema==30&&stageText!="compute")throw ShaderErrors.Fail("SHADER_PREVIOUS_VIEW_STAGE","Previous View rays require Compute.",actual:stageText);
            if(schema==29&&stageText!="compute")throw ShaderErrors.Fail("SHADER_FOLD_STAGE","Fold requires Compute.",actual:stageText);
            if(schema==28&&stageText!="compute")throw ShaderErrors.Fail("SHADER_COMPUTE_NATIVE_STAGE","Outlined Native functions require the Compute stage.",actual:stageText);
            if(schema==27&&stageText!="compute")throw ShaderErrors.Fail("SHADER_COMPONENTS_STAGE","Numerical component selection requires the Compute stage.",actual:stageText);
            if(schema is 23 or 24 or 25&&stageText!="compute")throw ShaderErrors.Fail("SHADER_COMPUTE_VALIDATION_STAGE",schema==25?"Projected linear View depth requires the Compute stage.":"Outlined Compute validation requires the Compute stage.",actual:stageText);
            if(schema is not(18 or 19 or 20 or 21 or 22 or 23 or 24 or 25 or 27 or 28 or 29 or 30 or 31 or 32 or 33 or 36)&&stageText=="compute"&&root.TryGetProperty("resources",out var declaredResources)&&declaredResources.ValueKind==JsonValueKind.Array)
            {
                bool HasKind(string kind)=>declaredResources.EnumerateArray().Any(r=>r.ValueKind==JsonValueKind.Object&&r.TryGetProperty("kind",out var value)&&value.ValueKind==JsonValueKind.String&&value.GetString()==kind);
                if(HasKind("textureCube")&&!HasKind(RenderGBufferSampling.Kind))throw ShaderErrors.Fail("SHADER_SCHEMA_UNSUPPORTED","Generic Cube Color and numerical Compute require schema 18.");
            }
            bool outlined=schema==23;
            bool constantProofs=false;
            string[] outlinedNative=[];
            if(schema==26){var keys=new List<string>{"schemaVersion","stage","entryPoint","outputNodeId","surfaceOutputs","nodes","nativeFunctions"};if(root.TryGetProperty("resources",out _))keys.Add("resources");Keys(root,keys.ToArray());}
            else if(schema is 24 or 25 or 27 or 28 or 29 or 30 or 31 or 32 or 33 or 36)
            {
                var keys=new List<string>{"schemaVersion","stage","entryPoint","outputNodeId","nodes","nativeFunctions"};
                if(root.TryGetProperty("vertexNormalNodeId",out _))keys.Add("vertexNormalNodeId");
                if(schema==28||schema is 29 or 30 or 31 or 32 or 33 or 36&&root.TryGetProperty("outlinedComputeNativeFunctions",out _))
                {
                    keys.Add("outlinedComputeNativeFunctions");var names=root.GetProperty("outlinedComputeNativeFunctions");Array(names,1,capacity==ShaderCapacity.DeviceBudget?int.MaxValue:ShaderGraphBuilder.MaximumNativeFunctions);
                    outlinedNative=names.EnumerateArray().Select(name=>name.ValueKind==JsonValueKind.String?name.GetString()!:throw ShaderErrors.Fail("SHADER_COMPUTE_NATIVE_NAMES","An outlined Native identifier must be a string.")).ToArray();
                }
                if(root.TryGetProperty("computeValidation",out var validation))
                {
                    keys.Add("computeValidation");
                    if(validation.ValueKind!=JsonValueKind.String||validation.GetString()!="FunctionCalls")throw ShaderErrors.Fail("SHADER_COMPUTE_VALIDATION_MODE","computeValidation must be FunctionCalls.");
                    outlined=true;
                }
                if(root.TryGetProperty("computeConstantProofs",out var proof))
                {
                    keys.Add("computeConstantProofs");
                    if(proof.ValueKind!=JsonValueKind.String||proof.GetString()!="FiniteLiterals")throw ShaderErrors.Fail("SHADER_COMPUTE_PROOF_MODE","computeConstantProofs must be FiniteLiterals.");
                    constantProofs=true;
                }
                if(root.TryGetProperty("computePairOutputs",out _))keys.Add("computePairOutputs");
                if(schema is 32 or 36&&root.TryGetProperty("surfaceOutputs",out _))keys.Add("surfaceOutputs");
                if(root.TryGetProperty("resources",out _))keys.Add("resources");
                Keys(root,keys.ToArray());
            }
            else if(schema==23)
            {
                var keys=new List<string>{"schemaVersion","stage","computeValidation","entryPoint","outputNodeId","nodes","nativeFunctions"};
                if(root.TryGetProperty("surfaceOutputs",out _))keys.Add("surfaceOutputs");
                else if(root.TryGetProperty("computePairOutputs",out _))keys.Add("computePairOutputs");
                if(root.TryGetProperty("resources",out _))keys.Add("resources");
                Keys(root,keys.ToArray());
                var mode=root.GetProperty("computeValidation");
                if(mode.ValueKind!=JsonValueKind.String||mode.GetString()!="FunctionCalls")throw ShaderErrors.Fail("SHADER_COMPUTE_VALIDATION_MODE","Schema 23 requires computeValidation FunctionCalls.");
            }
            else if(schema==22)
            {
                if(stageText=="fragment")Keys(root,"schemaVersion","stage","entryPoint","outputNodeId","surfaceOutputs","resources","nodes","nativeFunctions");
                else if(root.TryGetProperty("computePairOutputs",out _))Keys(root,"schemaVersion","stage","entryPoint","outputNodeId","computePairOutputs","resources","nodes","nativeFunctions");
                else Keys(root,"schemaVersion","stage","entryPoint","outputNodeId","resources","nodes","nativeFunctions");
            }
            else if(schema is 20 or 21)
            {
                if(root.TryGetProperty("computePairOutputs",out _))Keys(root,"schemaVersion","stage","entryPoint","outputNodeId","computePairOutputs","resources","nodes","nativeFunctions");
                else Keys(root,"schemaVersion","stage","entryPoint","outputNodeId","resources","nodes","nativeFunctions");
            }
            else if(schema==19)
            {
                if(root.TryGetProperty("resources",out _))Keys(root,"schemaVersion","stage","entryPoint","outputNodeId","computePairOutputs","resources","nodes","nativeFunctions");
                else Keys(root,"schemaVersion","stage","entryPoint","outputNodeId","computePairOutputs","nodes","nativeFunctions");
            }
            else if(schema is 5 or 7 or 8 or 13 || schema==15&&stageText=="fragment")Keys(root,"schemaVersion","stage","entryPoint","outputNodeId","surfaceOutputs","resources","nodes","nativeFunctions");
            else if(schema is 4 or 5)Keys(root,"schemaVersion","stage","entryPoint","outputNodeId","surfaceOutputs","nodes","nativeFunctions");
            else if(schema==3&&vertexFieldEnvelope)Keys(root,"schemaVersion","stage","entryPoint","outputNodeId","vertexNormalNodeId","resources","nodes","nativeFunctions");
            else if (schema is 3 or 6 or 10 or 11 or 12 or 14 or 15 or 16 or 17 or 18 || schema==9&&root.TryGetProperty("resources",out _)) Keys(root, "schemaVersion", "stage", "entryPoint", "outputNodeId", "resources", "nodes", "nativeFunctions");
            else if(schema==2&&root.TryGetProperty("vertexNormalNodeId",out _))Keys(root,"schemaVersion","stage","entryPoint","outputNodeId","vertexNormalNodeId","nodes","nativeFunctions");
            else Keys(root, "schemaVersion", "stage", "entryPoint", "outputNodeId", "nodes", "nativeFunctions");
            ShaderStage stage=stageText switch{"compute" when schema is 1 or 3 or 6 or 9 or 10 or 11 or 12 or 14 or 15 or 16 or 17 or 18 or 19 or 20 or 21 or 22 or 23 or 24 or 25 or 27 or 28 or 29 or 30 or 31 or 32 or 33 or 36=>ShaderStage.Compute,"vertex" when schema is 2 or 32 or 36 || schema==3&&vertexFieldEnvelope=>ShaderStage.Vertex,"fragment" when schema is 2 or 4 or 5 or 7 or 8 or 13 or 15 or 22 or 26 or 32 or 33 or 36=>ShaderStage.Fragment,_=>throw ShaderErrors.Fail("SHADER_STAGE_UNSUPPORTED","Shader stage and schema version disagree.")};
            string entry = String(root, "entryPoint");
            // Validate before copying the entry into per-node provenance. A bounded JSON file must not amplify an oversized name by node count.
            if (!ShaderTypes.Identifier(entry)) throw ShaderErrors.Fail("SHADER_IDENTIFIER", "The entry point must be a bounded nonreserved ASCII identifier.", actual: entry.Length > 64 ? "length:" + entry.Length : entry);
            var resources = new List<ShaderResourceBinding>();
            if (schema is 3 or 5 or 6 or 7 or 8 or 10 or 11 or 12 or 13 or 14 or 15 or 16 or 17 or 18 or 20 or 21 or 22 || schema is 9 or 19 or 23 or 24 or 25 or 26 or 27 or 28 or 29 or 30 or 31 or 32 or 33 or 36&&root.TryGetProperty("resources",out _))
            {
                var resourceArray = root.GetProperty("resources"); Array(resourceArray, schema is 7 or 12 or 19 or 23 or 24 or 25 or 27 or 28 or 29 or 30 or 31 or 32 or 33 or 36?0:1, capacity==ShaderCapacity.DeviceBudget?int.MaxValue:ShaderGraphBuilder.MaximumResources);
                foreach (var item in resourceArray.EnumerateArray())
                {
                    bool hasThreeSampler = item.TryGetProperty("threeSampler", out var threeSampler);
                    Keys(item, hasThreeSampler ? ["name", "kind", "type", "semantic", "threeSampler"] : ["name", "kind", "type", "semantic"]);
                    var resource = new ShaderResourceBinding(String(item, "name"), String(item, "kind"),
                        EnumValue<ShaderValueType>(item, "type"), EnumValue<ShaderSemantic>(item, "semantic"))
                    {
                        NumericTexture = numericSamplers?.GetValueOrDefault(String(item,"name")) ?? default,
                        ThreeSampler = hasThreeSampler ? ReadThreeSampler(threeSampler) : null
                    };
                    if (resource.NumericTexture.IsExtended && resource.Kind != "storageBuffer")
                        throw ShaderErrors.Fail("SHADER_NUMERIC_TEXTURE_LAYOUT", "Only storageBuffer accepts an extended numerical layout.", actual:resource.Name);
                    ShaderValidation.Resource(resource);
                    if (RenderSurfaceSampling.IsSurfaceResource(resource.Kind) && schema is not(6 or 9 or 10 or 11 or 12 or 14 or 15 or 16 or 17 or 18 or 19 or 20 or 21 or 22 or 23 or 24 or 25 or 27 or 28 or 29 or 30 or 31 or 32 or 33 or 36)) throw ShaderErrors.Fail("SHADER_SCHEMA_UNSUPPORTED", "Surface sampling requires schema 6 or coordinate/motion/identity schema 9/10/11, buffer/shadow schema 16/17, generic Cube schema 18 or raw buffer schema 20.");
                    resources.Add(resource);
                }
            }
            var nodeArray = root.GetProperty("nodes"); Array(nodeArray, 1, capacity==ShaderCapacity.DeviceBudget?int.MaxValue:ShaderGraphBuilder.MaximumNodes);
            if (schema is not(9 or 10 or 11 or 12 or 14 or 15 or 16 or 17 or 18 or 19 or 20 or 21 or 22 or 23 or 24 or 25 or 27 or 28 or 29 or 30 or 31 or 32 or 33 or 36)&&(schema == 6) != resources.Any(r => RenderSurfaceSampling.IsSurfaceResource(r.Kind)))
                throw ShaderErrors.Fail("SHADER_SCHEMA_UNSUPPORTED", "Schema 6 requires a Forward surface data resource.");
            var nodes = new ShaderNode[nodeArray.GetArrayLength()];
#if SHADER_DEVELOPMENT_WORKER
            // Indexing a JSON array of objects repeatedly walks its preceding elements.
            var nodeReader = nodeArray.EnumerateArray();
#endif
            for (int i = 0; i < nodes.Length; i++)
            {
#if SHADER_DEVELOPMENT_WORKER
                nodeReader.MoveNext();
                var item = nodeReader.Current;
#else
                var item = nodeArray[i];
#endif
                Keys(item, "id", "operation", "type", "semantic", "arguments", "values", "name");
                var arguments = item.GetProperty("arguments"); var values = item.GetProperty("values"); Array(arguments, 0, ArgumentLimit(item)); Array(values, 0, 4);
                var operation = EnumValue<ShaderOperation>(item, "operation");
                int[] ids = arguments.EnumerateArray().Select(value => value.GetInt32()).ToArray();
                float[] literals = values.EnumerateArray().Select(value => operation is ShaderOperation.Components or ShaderOperation.FoldRange ? (float)value.GetInt32() : value.GetSingle()).ToArray();
                if (literals.Any(value => !float.IsFinite(value))) throw ShaderErrors.Fail("SHADER_CONSTANT_NONFINITE", "Constants must be finite float32 values.");
                string? name = item.GetProperty("name").ValueKind == JsonValueKind.Null ? null : String(item, "name");
                nodes[i] = new(item.GetProperty("id").GetInt32(), operation, EnumValue<ShaderValueType>(item, "type"),
                    EnumValue<ShaderSemantic>(item, "semantic"), ids, literals, name, new("<shader-asset>", 0, 0, entry + "/node/" + i));
            }
            var functionArray = root.GetProperty("nativeFunctions"); Array(functionArray, 0, capacity==ShaderCapacity.DeviceBudget?int.MaxValue:ShaderGraphBuilder.MaximumNativeFunctions);
            var functions = new List<ShaderNativeFunction>();
            foreach (JsonElement item in functionArray.EnumerateArray())
            {
                Keys(item, "name", "returnType", "returnSemantic", "parameters", "expression", "stages", "requiredCapabilities");
                var parameters = item.GetProperty("parameters"); var stages = item.GetProperty("stages"); var capabilities = item.GetProperty("requiredCapabilities");
                Array(parameters, 0, 16); Array(stages, 1, 3); Array(capabilities, 0, 32);
                var parsedParameters = new List<ShaderNativeParameter>();
                foreach (JsonElement parameter in parameters.EnumerateArray())
                { Keys(parameter, "name", "type", "semantic"); parsedParameters.Add(new(String(parameter, "name"), EnumValue<ShaderValueType>(parameter, "type"), EnumValue<ShaderSemantic>(parameter, "semantic"))); }
                functions.Add(new(String(item, "name"), EnumValue<ShaderValueType>(item, "returnType"), EnumValue<ShaderSemantic>(item, "returnSemantic"), parsedParameters.ToArray(),
                    String(item, "expression"), stages.EnumerateArray().Select(value => EnumText<ShaderStage>(value.GetString())).ToArray(),
                    capabilities.EnumerateArray().Select(value => value.GetString() ?? throw ShaderErrors.Fail("SHADER_ASSET_JSON", "A capability is not a string.")).ToArray()));
            }
            ShaderSurfaceOutputs? surface=null;
            if(schema is 32 or 36&&root.TryGetProperty("surfaceOutputs",out var numericSurface))
            {
                var fields=new List<string>{"baseColor","metallic","roughness","emission","normal"};
                bool hasLight=numericSurface.TryGetProperty("lightingRadiance",out var lighting),hasTemporal=numericSurface.TryGetProperty("temporal",out var temporal);
                if(hasLight)fields.Add("lightingRadiance");if(hasTemporal)fields.Add("temporal");Keys(numericSurface,fields.ToArray());
                surface=new(numericSurface.GetProperty("baseColor").GetInt32(),numericSurface.GetProperty("metallic").GetInt32(),numericSurface.GetProperty("roughness").GetInt32(),numericSurface.GetProperty("emission").GetInt32(),numericSurface.GetProperty("normal").GetInt32(),hasLight?lighting.GetInt32():null);
                if(hasTemporal)
                {Keys(temporal,"previousWorldPosition","valid","identity","reactive");surface=surface with{Temporal=new(temporal.GetProperty("previousWorldPosition").GetInt32(),temporal.GetProperty("valid").GetInt32(),temporal.GetProperty("identity").GetInt32(),temporal.GetProperty("reactive").GetInt32())};}
            }
            if(schema is 4 or 5 or 7 or 8 or 13 || schema is 15 or 22&&stage==ShaderStage.Fragment || schema is 23 or 26&&root.TryGetProperty("surfaceOutputs",out _)){var s=root.GetProperty("surfaceOutputs");bool hasLight=s.TryGetProperty("lightingRadiance",out var light);if(schema==26){var fields=new List<string>{"baseColor","metallic","roughness","emission","normal","temporal"};if(hasLight)fields.Add("lightingRadiance");Keys(s,fields.ToArray());}else if(schema==7||(schema is 8 or 13 or 15 or 22 or 23)&&hasLight)Keys(s,"baseColor","metallic","roughness","emission","normal","lightingRadiance");else Keys(s,"baseColor","metallic","roughness","emission","normal");surface=new(s.GetProperty("baseColor").GetInt32(),s.GetProperty("metallic").GetInt32(),s.GetProperty("roughness").GetInt32(),s.GetProperty("emission").GetInt32(),s.GetProperty("normal").GetInt32(),hasLight?light.GetInt32():null);if(schema==26){var t=s.GetProperty("temporal");Keys(t,"previousWorldPosition","valid","identity","reactive");surface=surface with{Temporal=new(t.GetProperty("previousWorldPosition").GetInt32(),t.GetProperty("valid").GetInt32(),t.GetProperty("identity").GetInt32(),t.GetProperty("reactive").GetInt32())};}}
            ShaderComputePairOutputs? pair=null;
            if(schema==19||schema is 20 or 21 or 22 or 23 or 24 or 25 or 27 or 28 or 29 or 30 or 31 or 32 or 33 or 36&&root.TryGetProperty("computePairOutputs",out _))
            {
                var p=root.GetProperty("computePairOutputs");
                bool third = p.TryGetProperty("third", out _), fourth = p.TryGetProperty("fourth", out _);
                Keys(p, fourth && third ? ["first", "second", "third", "fourth"] : third ? ["first", "second", "third"] : ["first", "second"]);
                ShaderComputeOutputNode Output(string name)
                {var item=p.GetProperty(name);Keys(item,"name","nodeId");return new(String(item,"name"),item.GetProperty("nodeId").GetInt32());}
                pair=new(Output("first"),Output("second")) { Third = third ? Output("third") : null, Fourth = fourth ? Output("fourth") : null };
            }
            var result = new ShaderProgram(entry, root.GetProperty("outputNodeId").GetInt32(), nodes, functions.OrderBy(function => function.Name, StringComparer.Ordinal).ToArray(),stage,resources.ToArray(),surface,pair,usesOutlinedComputeValidation:outlined,usesComputeConstantProofs:constantProofs,outlinedComputeNativeFunctions:outlinedNative,capacity:capacity,inputBudgetBytes:inputBudgetBytes,usesDeviceMaterialAbi:deviceMaterialAbi,graphFunctions:graphFunctions,vertexNormalNodeId:root.TryGetProperty("vertexNormalNodeId",out var vertexNormal)?vertexNormal.GetInt32():null, fullscreenFragment: fullscreenFragment);
            if(sceneEnvelope!=MaterialSceneSampling.UsesScene(result))
                throw ShaderErrors.Fail("SHADER_SCHEMA_UNSUPPORTED","Schema 43 is required exactly when a material uses opaque scene inputs.");
            if (result.UsesFragmentDerivatives && numericSamplers is null)
                throw ShaderErrors.Fail("SHADER_SCHEMA_UNSUPPORTED", "Fragment derivatives require shader schema 50.");
            if (result.UsesGlslFragmentDerivatives && numericSamplers is null)
                throw ShaderErrors.Fail("SHADER_SCHEMA_UNSUPPORTED", "Explicit GLSL derivatives require shader schema 51.");
            if (result.UsesImplicitImageSampling && numericSamplers is null)
                throw ShaderErrors.Fail("SHADER_SCHEMA_UNSUPPORTED", "Implicit image samples require shader schema 52.");
            if (!previouslyValidated) ShaderValidation.Program(result,vertexFieldEnvelope,threeRasterEnvelope);
            if((schema==36)!=result.UsesTranscendentalExpressions)throw ShaderErrors.Fail("SHADER_SCHEMA_UNSUPPORTED","Typed transcendental operations require schema36.");
            if(schema!=36&&(schema==33)!=RenderViewShader.RequiresDepthBounds(result))throw ShaderErrors.Fail("SHADER_SCHEMA_UNSUPPORTED","Depth bounds require schema33.");
            if(!vertexFieldEnvelope&&result.UsesBufferExtent!=extentEnvelope)
                throw ShaderErrors.Fail("SHADER_SCHEMA_UNSUPPORTED","Buffer extent operations require shader schema 44.");
            if(schema is not(33 or 36)&&(schema==32)!=result.UsesExtendedNumericExpressions)throw ShaderErrors.Fail("SHADER_SCHEMA_UNSUPPORTED","Extended typed numeric expressions require schema32, and schema32 requires that feature.");
            if(schema is not(32 or 33 or 36)&&(schema==31)!=RenderIdentitySampling.RequiresIdentity(result))throw ShaderErrors.Fail("SHADER_SCHEMA_UNSUPPORTED","Identity/Depth pairs require schema31, and schema31 requires an explicit pair.");
            if(schema is not(28 or 29 or 30 or 31 or 32 or 33 or 36)&&(schema==27)!=result.UsesNumericComponents)throw ShaderErrors.Fail("SHADER_SCHEMA_UNSUPPORTED","Numerical component selection requires schema27, and schema27 requires that operation.");
            if(schema is not(29 or 30 or 31 or 32 or 33 or 36)&&(schema==28)!=result.UsesOutlinedComputeNativeFunctions)throw ShaderErrors.Fail("SHADER_SCHEMA_UNSUPPORTED","Outlined Native functions require schema28 and a nonempty named selection.");
            if(schema is not(30 or 31 or 32 or 33 or 36)&&(schema==29)!=result.UsesFoldRanges)throw ShaderErrors.Fail("SHADER_SCHEMA_UNSUPPORTED","Fold requires schema29 and schema29 requires a Fold declaration.");
            if(schema is not(31 or 32 or 33 or 36)&&(schema==30)!=RenderPreviousViewShader.RequiresIncidentDirection(result))throw ShaderErrors.Fail("SHADER_SCHEMA_UNSUPPORTED","Previous View rays require schema30, and schema30 requires that operation.");
            if(schema==26&&!MaterialShaderAuthoring.IsTemporal(result))throw ShaderErrors.Fail("SHADER_SCHEMA_UNSUPPORTED","Schema26 requires explicit premultiplied temporal fields.");
            if(schema is not(27 or 28 or 29 or 30 or 31 or 32 or 33 or 36)&&(schema==25)!=RenderViewShader.RequiresProjectedViewDepth(result))throw ShaderErrors.Fail("SHADER_SCHEMA_UNSUPPORTED","Projected linear View depth requires schema25, and schema25 requires that operation.");
            if(schema==26){var keys=new List<string>{"schemaVersion","stage","entryPoint","outputNodeId","surfaceOutputs","nodes","nativeFunctions"};if(root.TryGetProperty("resources",out _))keys.Add("resources");Keys(root,keys.ToArray());}
            else if(schema is 24 or 25 or 27 or 28 or 29 or 30 or 31 or 32 or 33 or 36)
            {
                if(schema==24&&!result.UsesConditionalRegions&&!result.UsesComputeConstantProofs)throw ShaderErrors.Fail("SHADER_SCHEMA_UNSUPPORTED","Schema24 requires scoped conditionals or explicit constant proofs.");
            }
            else if(result.UsesConditionalRegions||result.UsesComputeConstantProofs)throw ShaderErrors.Fail("SHADER_SCHEMA_UNSUPPORTED","Scoped conditionals and constant proofs require schema24.");
            if(schema is not(23 or 24 or 25 or 26 or 27 or 28 or 29 or 30 or 31 or 32 or 33 or 36))
            {
            if(!extentEnvelope&&schema is not(21 or 22)&&(schema==20)!=result.NodeData.ToArray().Any(n=>n.Operation==ShaderOperation.SampleBufferTexel))throw ShaderErrors.Fail("SHADER_SCHEMA_UNSUPPORTED","Raw buffer texel loads require schema 20, and schema 20 requires a raw buffer texel load.");
            if(schema is not(19 or 20 or 21 or 22)&&(schema==RenderCubeSampling.IrSchemaVersion)!=RenderCubeSampling.IsGeneric(result))throw ShaderErrors.Fail("SHADER_SCHEMA_UNSUPPORTED","Generic Cube Color and numerical Compute require schema 18 with a Cube resource and no G-buffer or Surface output.");
            if(schema is not(17 or 18 or 19 or 20 or 21 or 22)&&(schema==15)!=RenderShadowSampling.RequiresCascades(result))throw ShaderErrors.Fail("SHADER_SCHEMA_UNSUPPORTED","Directional cascades require schema 15.");
            if(schema is not(14 or 15 or 17 or 18 or 19 or 20 or 21 or 22)&&(schema==13)!=RenderShadowSampling.RequiresShadow(result))throw ShaderErrors.Fail("SHADER_SCHEMA_UNSUPPORTED","Directional shadow resources require schema 13, G-buffer schema 14 or cascades schema 15.");
            if(schema is not(15 or 17 or 18 or 19 or 20 or 21 or 22)&&(schema==14)!=RenderGBufferSampling.RequiresGBuffer(result))throw ShaderErrors.Fail("SHADER_SCHEMA_UNSUPPORTED","G-buffer Surface resources require schema 14 or cascade schema 15.");
            if(schema is not(12 or 16 or 17 or 18 or 19 or 20 or 21 or 22)&&(schema==11)!=RenderMotionSampling.RequiresSurfaceIdentity(result))throw ShaderErrors.Fail("SHADER_SCHEMA_UNSUPPORTED","Surface identity operations require schema 11.");
            if(schema is not(12 or 16 or 17 or 18 or 19 or 20 or 21 or 22)&&(schema is 10 or 11)!=RenderMotionSampling.RequiresMotion(result))throw ShaderErrors.Fail("SHADER_SCHEMA_UNSUPPORTED","Motion resources require schema 10 or 11 or 12.");
            if(schema is not(10 or 11 or 12 or 16 or 17 or 18 or 19 or 20 or 21 or 22)&&(schema==9)!=RenderViewShader.RequiresCoordinates(result))throw ShaderErrors.Fail("SHADER_SCHEMA_UNSUPPORTED","Coordinate View operations require schema 9.");
            if(schema is not(16 or 17 or 18 or 19 or 20 or 21 or 22)&&(schema==12)!=result.NodeData.ToArray().Any(n=>n.Operation is ShaderOperation.Sample2DWhen or ShaderOperation.ViewDepthMonotonic))throw ShaderErrors.Fail("SHADER_SCHEMA_UNSUPPORTED","Conditional sampling and depth monotonicity require schema 12.");
            if(schema is not(17 or 18 or 19 or 20 or 21 or 22)&&(schema==16)!=RenderSurfaceSampling.RequiresBuffer(result))throw ShaderErrors.Fail("SHADER_SCHEMA_UNSUPPORTED","Buffer Surface guides require schema 16.");
            if(schema is not(18 or 19 or 20 or 21 or 22)&&(schema==17)!=RenderShadowSampling.IsGeneric(result))throw ShaderErrors.Fail("SHADER_SCHEMA_UNSUPPORTED","Generic Shadow Compute requires schema 17.");
            if(schema!=22&&(schema==21)!=RenderPreviousViewShader.RequiresPreviousView(result))throw ShaderErrors.Fail("SHADER_SCHEMA_UNSUPPORTED","Previous completed View projection requires schema 21, and schema 21 requires that operation.");
            if((schema==22)!=RenderShadowSampling.RequiresInterpolated(result))throw ShaderErrors.Fail("SHADER_SCHEMA_UNSUPPORTED","Interpolated shadow resources require schema 22, and schema 22 requires an interpolated shadow resource.");
            }
            if ((result.UsesGlslTypedNumeric || result.UsesGlslRuntimeControl) && (!typedNumericEnvelope || topLevel))
                throw ShaderErrors.Fail("SHADER_SCHEMA_UNSUPPORTED", "Typed GLSL numeric and control operations require their outer shader schema.");
            return result;
        }
        catch (ShaderBuildException) { throw; }
        catch (Exception error) when (error is JsonException or InvalidOperationException or KeyNotFoundException or FormatException or OverflowException or ArgumentException)
        { throw ShaderErrors.Fail("SHADER_ASSET_JSON", "The shader asset does not match its declared schema: " + error.Message); }
    }
    internal static string Manifest(ShaderPackageManifest manifest) => Json(writer =>
    {
        writer.WriteStartObject(); writer.WriteNumber("schemaVersion", manifest.SchemaVersion); writer.WriteString("irSha256", manifest.IrSha256);
        writer.WriteString("sourceSha256", manifest.SourceSha256); writer.WriteString("cacheKey", manifest.CacheKey); writer.WriteString("compilerId", manifest.CompilerId);
        writer.WriteString("backend", manifest.Backend); writer.WriteString("profile", manifest.Profile); writer.WriteString("bindingAbi", manifest.BindingAbi);
        writer.WriteString("entryPoint", manifest.EntryPoint); writer.WriteString("stage", manifest.Stage); writer.WriteString("outputSemantic", manifest.OutputSemantic.ToString());
        if(manifest.SurfaceOutputs is {} s){writer.WriteStartObject("surfaceOutputs");writer.WriteNumber("baseColor",s.BaseColor);writer.WriteNumber("metallic",s.Metallic);writer.WriteNumber("roughness",s.Roughness);writer.WriteNumber("emission",s.Emission);writer.WriteNumber("normal",s.Normal);if(s.LightingRadiance is {} light)writer.WriteNumber("lightingRadiance",light);if(s.Temporal is {} temporal){writer.WriteStartObject("temporal");writer.WriteNumber("previousWorldPosition",temporal.PreviousWorldPosition);writer.WriteNumber("valid",temporal.Valid);writer.WriteNumber("identity",temporal.Identity);writer.WriteNumber("reactive",temporal.Reactive);writer.WriteEndObject();}if(s.FragmentDepth is {} depth)writer.WriteNumber("fragmentDepth",depth);if(s.ThreePbrFactors is {} factors)writer.WriteNumber("threePbrFactors",factors);if(s.Physical is {} physical)WritePhysical(writer,physical);if(s.Raster is {} raster)WriteRaster(writer,raster);writer.WriteEndObject();}
        if(manifest.ComputePairOutputs is {} pair)WriteComputePair(writer,pair);
        writer.WriteStartArray("parameters"); foreach (ShaderParameter parameter in manifest.Parameters)
        { writer.WriteStartObject(); writer.WriteString("name", parameter.Name); writer.WriteString("type", parameter.Type.ToString()); writer.WriteString("semantic", parameter.Semantic.ToString()); writer.WriteString("kind", parameter.Kind); writer.WriteEndObject(); }
        writer.WriteEndArray(); writer.WriteStartArray("capabilities"); foreach (string capability in manifest.Capabilities) writer.WriteStringValue(capability); writer.WriteEndArray(); writer.WriteEndObject();
    });
    internal static string Diagnostics(ShaderDiagnostic[] diagnostics) => Json(writer =>
    {
        writer.WriteStartArray(); foreach (ShaderDiagnostic diagnostic in diagnostics)
        {
            writer.WriteStartObject(); writer.WriteString("code", diagnostic.Code); writer.WriteString("severity", diagnostic.Severity); writer.WriteString("message", diagnostic.Message);
            if (diagnostic.NodeId.HasValue) writer.WriteNumber("nodeId", diagnostic.NodeId.Value); else writer.WriteNull("nodeId");
            writer.WritePropertyName("source"); Source(writer, diagnostic.Source); writer.WriteString("expected", diagnostic.Expected); writer.WriteString("actual", diagnostic.Actual); writer.WriteString("hint", diagnostic.Hint); writer.WriteEndObject();
        }
        writer.WriteEndArray();
    });
    internal static string SourceMap(ShaderSourceMapEntry[] map) => Json(writer =>
    {
        writer.WriteStartArray(); foreach (ShaderSourceMapEntry item in map)
        { writer.WriteStartObject(); writer.WriteNumber("generatedLineStart", item.GeneratedLineStart); writer.WriteNumber("generatedLineEnd", item.GeneratedLineEnd); if (item.NodeId.HasValue) writer.WriteNumber("nodeId", item.NodeId.Value); else writer.WriteNull("nodeId"); writer.WritePropertyName("source"); Source(writer, item.Source); writer.WriteEndObject(); }
        writer.WriteEndArray();
    });
    private static void Source(Utf8JsonWriter writer, ShaderSourceSpan? source)
    {
        if (source is null) { writer.WriteNullValue(); return; }
        writer.WriteStartObject(); writer.WriteString("file", source.File); writer.WriteNumber("line", source.Line); writer.WriteNumber("column", source.Column); writer.WriteString("symbol", source.Symbol); writer.WriteEndObject();
    }
    private static string String(JsonElement item, string name) => item.GetProperty(name).GetString() ?? throw ShaderErrors.Fail("SHADER_ASSET_JSON", "A required field is not a string.", actual: name);
    private static T EnumValue<T>(JsonElement item, string name) where T : struct, Enum => EnumText<T>(String(item, name));
    private static T EnumText<T>(string? text) where T : struct, Enum => text is not null && Enum.TryParse(text, false, out T value) && Enum.IsDefined(value) && value.ToString() == text
        ? value : throw ShaderErrors.Fail("SHADER_ENUM", "An enum value is unknown.", actual: text);
    private static int ArgumentLimit(JsonElement node) =>
        node.GetProperty("operation").ValueEquals("GlslTypedNumeric") &&
        node.GetProperty("name").GetString() is "localIndex" or "localIndexU"
            ? ShaderGlslSyntax.MaximumArrayLength + 1 : 16;

    private static void Array(JsonElement element, int minimum, int maximum)
    { if (element.ValueKind != JsonValueKind.Array || element.GetArrayLength() < minimum || element.GetArrayLength() > maximum) throw ShaderErrors.Fail("SHADER_ASSET_BOUNDS", "An array exceeds its schema bounds."); }
    private static void Keys(JsonElement element, params string[] names)
    {
        if (element.ValueKind != JsonValueKind.Object) throw ShaderErrors.Fail("SHADER_ASSET_JSON", "Expected an object.");
        var actual = element.EnumerateObject().Select(property => property.Name).ToArray();
        if (actual.Length != names.Length || actual.Any(name => !names.Contains(name, StringComparer.Ordinal))) throw ShaderErrors.Fail("SHADER_ASSET_FIELD", "Missing or unknown shader asset field.");
    }
    private static void Unique(JsonElement element)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (JsonProperty property in element.EnumerateObject())
            { if (!names.Add(property.Name)) throw ShaderErrors.Fail("SHADER_ASSET_DUPLICATE", "Duplicate shader asset fields are not allowed.", actual: property.Name); Unique(property.Value); }
        }
        else if (element.ValueKind == JsonValueKind.Array) foreach (JsonElement value in element.EnumerateArray()) Unique(value);
    }
}
