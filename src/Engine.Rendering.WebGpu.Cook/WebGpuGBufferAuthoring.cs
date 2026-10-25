using System.Text.Json;
using Engine.Rendering;

namespace Engine.Rendering.WebGpu.Cook;

public static partial class WebGpuRenderAuthoring
{
    private static async Task<Dictionary<string, (WebGpuShaderResult Result, WebGpuShaderCliReceipt Receipt)>> CookGBufferMaterials(
        RenderAuthoringPlan plan, WebGpuShaderCooker cooker, string directory, WebGpuMaterialShaderSources sources, CancellationToken token)
    {
        var products = await CookGBufferLayout(plan, plan.InspectGBuffer()!.Layout, cooker, directory, sources, token).ConfigureAwait(false);
        foreach (var layer in plan.InspectLayers().Where(l => l.Layout is not null))
        {
            var own = await CookGBufferLayout(plan, layer.Layout!, cooker, directory, sources, token).ConfigureAwait(false);
            foreach (var item in own) products.Add(":layer-" + layer.Id + ":" + item.Key, item.Value);
        }
        return products;
    }
    private static async Task<Dictionary<string, (WebGpuShaderResult Result, WebGpuShaderCliReceipt Receipt)>> CookGBufferLayout(
        RenderAuthoringPlan plan, RenderGBufferLayout layout, WebGpuShaderCooker cooker, string directory, WebGpuMaterialShaderSources sources, CancellationToken token)
    {
        bool split = layout.UsesSurfaceUv;
        var products = new Dictionary<string, (WebGpuShaderResult, WebGpuShaderCliReceipt)>(StringComparer.Ordinal);
        var defaultFragment = MaterialShaderAuthoring.SurfaceFragment(); var defaultVertex = MaterialShaderAuthoring.Vertex();
        bool grass=plan.InspectMaterialPrograms().Any(p=>RenderGrassWind.IsMaterial(p.Fragment));
        if(plan.InspectMaterialPrograms().Any(p=>RenderGrassPopulation.IsMaterial(p.Fragment)&&!RenderGrassPopulation.IsIdentityVertex(p.Vertex)))throw new RenderContractException("GRASS_POPULATION_VERTEX");
        string vertexSource = WebGpuGBufferShader.RasterSource(defaultFragment, defaultVertex, sources, layout)
            + "\n[shader(\"vertex\")] VertexOutput commonMaterialVertexMain(VertexInput i) { VertexOutput o=vertexMain(i);o.position.y=-o.position.y;return o; }\n";
        if(grass)vertexSource=RenderGrassWind.WrapVertex(vertexSource,plan.InspectMaterialPrograms().Any(p=>RenderGrassPopulationShader.IsQualityWind(p.Fragment)));
        var vertex = await cooker.CookAsync(new(vertexSource, "commonMaterialVertexMain", ShaderStage.Vertex)
        { BindingAbi = WebGpuGBufferShader.VertexAbi + ":" + layout.ContentSha256+(grass?RenderGrassWind.VertexAbiSuffix:"") }, token).ConfigureAwait(false);
        if (vertex.Manifest.VertexAttributes.Length != (layout.UsesDeformationMotion ? 14 : 13) || vertex.Manifest.Stage != "vertex"
            || vertex.Manifest.VertexAttributes.Where((a, i) => a.Location != i).Any())
            throw new WebGpuShaderCookException("WEBGPU_GBUFFER_VERTEX_ABI", "The common G-buffer must retain the stock common Surface vertex interface.");
        // Slang's WGSL target uses TEXCOORD semantic indices for varyings, independently
        // of vk::location. Check the actual emitted interface against WebGPU's baseline.
        foreach (System.Text.RegularExpressions.Match location in System.Text.RegularExpressions.Regex.Matches(vertex.Wgsl, @"@location\s*\(\s*(\d+)\s*\)", System.Text.RegularExpressions.RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2)))
            if (int.Parse(location.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) >= 16)
                throw new WebGpuShaderCookException("WEBGPU_GBUFFER_VARYING_LOCATION", "The emitted common G-buffer vertex interface exceeds the baseline WebGPU location range.");
        products.Add(":vertex", (vertex, WebGpuShaderArtifacts.Write(vertex, directory, "gbuffer-vertex-" + vertex.Manifest.CacheKey)));
        if(plan.InspectMaterialPrograms().Any(p=>RenderGrassPopulation.IsMaterial(p.Fragment))){foreach(var (key,entry) in new[]{(":grass-place","grassPlaceMain"),(":grass-compact","grassCompactMain")}){
            var compute=await cooker.CookAsync(new(RenderGrassPopulationShader.For(plan.InspectMaterialPrograms().First(p=>RenderGrassPopulation.IsMaterial(p.Fragment)).Fragment),entry,ShaderStage.Compute){BindingAbi=RenderGrassPopulationShader.Abi},token).ConfigureAwait(false);
            products.Add(key,(compute,WebGpuShaderArtifacts.Write(compute,directory,key[1..]+"-"+compute.Manifest.CacheKey)));
        }}
        foreach (var material in new[] { new RenderAuthoringMaterialProgram(":default", defaultFragment, defaultVertex) }.Concat(plan.InspectMaterialPrograms().Where(p=>!MaterialShaderAuthoring.IsStraightAlpha(p.Fragment))))
        {
            string source = split ? WebGpuGBufferShader.SplitRasterSource(material.Fragment, material.Vertex, sources, layout)
                : WebGpuGBufferShader.RasterSource(material.Fragment, material.Vertex, sources, layout);
            var result = await cooker.CookAsync(new(source, split ? WebGpuGBufferShader.BaseFragmentEntry : MaterialShaderAuthoring.GBufferFragmentEntry, ShaderStage.Fragment)
            { BindingAbi = WebGpuGBufferShader.RasterAbi + ":" + layout.ContentSha256 + ":" + MaterialShaderAuthoring.AbiFor(material.Fragment) }, token).ConfigureAwait(false);
            ValidateGBufferRaster(result, material.Fragment, split ? WebGpuGBufferShader.BaseFragmentEntry : MaterialShaderAuthoring.GBufferFragmentEntry, false);
            string name = material.Id == ":default" ? "gbuffer-default" : "gbuffer-material-" + material.Id;
            products.Add(material.Id, (result, WebGpuShaderArtifacts.Write(result, directory, name + "-" + result.Manifest.CacheKey)));
            if(MaterialShaderAuthoring.CastsMaskedShadow(material.Fragment)){
                // The shared Surface guard and coverage discard are retained before depth is written.
                _=MaterialShaderAuthoring.WrapMaskedShadow(MaterialShaderAuthoring.Wrap(material.Fragment,material.Vertex,sources.ForwardSource,sources.HdrSource),material.Fragment);
                string shadowSource=WebGpuGBufferShader.MaskedShadowSource(material.Fragment,material.Vertex,sources,layout);
                var shadow=await cooker.CookAsync(new(shadowSource,"maskedShadowDepthMain",ShaderStage.Fragment){BindingAbi="engine-webgpu-masked-shadow-v1:"+layout.ContentSha256+":"+material.Fragment.IrSha256},token).ConfigureAwait(false);
                products.Add(material.Id+":masked-shadow",(shadow,WebGpuShaderArtifacts.Write(shadow,directory,name+"-masked-shadow-"+shadow.Manifest.CacheKey)));
            }
            if (split)
            {
                var full = await cooker.CookAsync(new(WebGpuGBufferShader.RasterSource(material.Fragment, material.Vertex, sources, layout), MaterialShaderAuthoring.GBufferFragmentEntry, ShaderStage.Fragment)
                { BindingAbi = WebGpuGBufferShader.FullRasterAbi + ":" + layout.ContentSha256 + ":" + MaterialShaderAuthoring.AbiFor(material.Fragment) }, token).ConfigureAwait(false);
                ValidateGBufferRaster(full, material.Fragment, MaterialShaderAuthoring.GBufferFragmentEntry, false, fullLayout: layout);
                products.Add(material.Id + ":full", (full, WebGpuShaderArtifacts.Write(full, directory, name + "-full-" + full.Manifest.CacheKey)));
            }
            if (split && !layout.UsesDeformationMotion)
            {
                var uv = await cooker.CookAsync(new(source, WebGpuGBufferShader.SurfaceUvFragmentEntry, ShaderStage.Fragment)
                { BindingAbi = WebGpuGBufferShader.SurfaceUvRasterAbi + ":" + layout.ContentSha256 + ":" + MaterialShaderAuthoring.AbiFor(material.Fragment) }, token).ConfigureAwait(false);
                ValidateGBufferRaster(uv, material.Fragment, WebGpuGBufferShader.SurfaceUvFragmentEntry, true);
                products.Add(material.Id + ":surface-uv", (uv, WebGpuShaderArtifacts.Write(uv, directory, name + "-surface-uv-" + uv.Manifest.CacheKey)));
            }
            if (layout.UsesDeformationMotion)
            {
                var auxiliary = await cooker.CookAsync(new(source, WebGpuGBufferShader.AuxiliaryFragmentEntry, ShaderStage.Fragment)
                { BindingAbi = WebGpuGBufferShader.AuxiliaryRasterAbi + ":" + layout.ContentSha256 + ":" + MaterialShaderAuthoring.AbiFor(material.Fragment) }, token).ConfigureAwait(false);
                ValidateGBufferRaster(auxiliary, material.Fragment, WebGpuGBufferShader.AuxiliaryFragmentEntry, false, auxiliary: true);
                products.Add(material.Id + ":auxiliary", (auxiliary, WebGpuShaderArtifacts.Write(auxiliary, directory, name + "-auxiliary-" + auxiliary.Manifest.CacheKey)));
            }
        }
        if (layout.UsesDeformationMotion)
        {
            var previous = await WebGpuGBufferShader.CookDeformationAsync(cooker, layout, token).ConfigureAwait(false);
            WebGpuGBufferShader.ValidateLighting(previous, WebGpuGBufferShader.GuidesProgram(), layout);
            products.Add(":deformation", (previous, WebGpuShaderArtifacts.Write(previous, directory, "gbuffer-deformation-" + previous.Manifest.CacheKey)));
        }
        var guidesProgram = WebGpuGBufferShader.GuidesProgram();
        var guides = await WebGpuGBufferShader.CookLightingAsync(cooker, guidesProgram, layout, true, token).ConfigureAwait(false);
        WebGpuGBufferShader.ValidateLighting(guides, guidesProgram, layout);
        products.Add(":guides", (guides, WebGpuShaderArtifacts.Write(guides, directory, "gbuffer-guides-" + guides.Manifest.CacheKey)));
        if (split)
        {
            var program = WebGpuGBufferShader.SurfaceUvProgram();
            var uv = await WebGpuGBufferShader.CookLightingAsync(cooker, program, layout, token: token, surfaceUv: true).ConfigureAwait(false);
            WebGpuGBufferShader.ValidateLighting(uv, program, layout);
            products.Add(":surface-uv", (uv, WebGpuShaderArtifacts.Write(uv, directory, "gbuffer-surface-uv-" + uv.Manifest.CacheKey)));
        }
        if (plan.InspectLayers().Length > 0)
        {
            var depth = await WebGpuLayerShader.CookDepthAsync(cooker, layout, token).ConfigureAwait(false);
            WebGpuGBufferShader.ValidateLighting(depth, WebGpuLayerShader.DepthProgram(), layout);
            products.Add(":layer-depth", (depth, WebGpuShaderArtifacts.Write(depth, directory, "gbuffer-layer-depth-" + depth.Manifest.CacheKey)));
        }
        return products;
    }

    private static void ValidateGBufferRaster(WebGpuShaderResult result, ShaderProgram fragment, string entryPoint, bool surfaceUv, bool deformation = false, bool auxiliary = false, RenderGBufferLayout? fullLayout = null)
    {
        if (result.Manifest.Stage != "fragment" || result.Manifest.EntryPoint != entryPoint)
            throw new WebGpuShaderCookException("WEBGPU_GBUFFER_RASTER_ABI", "Unexpected Surface raster entry.");
        foreach (System.Text.RegularExpressions.Match structure in System.Text.RegularExpressions.Regex.Matches(result.Wgsl, @"\bstruct\s+(\w+)\s*\{([^}]*)\}", System.Text.RegularExpressions.RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2)))
        {
            var locations = System.Text.RegularExpressions.Regex.Matches(structure.Groups[2].Value, @"@location\((\d+)\)", System.Text.RegularExpressions.RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2))
                .Select(location => location.Groups[1].Value).ToArray();
            if (locations.Distinct(StringComparer.Ordinal).Count() != locations.Length)
                throw new WebGpuShaderCookException("WEBGPU_GBUFFER_RASTER_ABI", "Duplicate WGSL output locations in " + structure.Groups[1].Value + ".");
            foreach (System.Text.RegularExpressions.Match field in System.Text.RegularExpressions.Regex.Matches(structure.Groups[2].Value, @"(?<attributes>(?:\s*@\w+\([^)]*\)\s*)+)(?=\w+\s*:)", System.Text.RegularExpressions.RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2)))
                if (field.Value.Contains("@interpolate(", StringComparison.Ordinal) && !field.Value.Contains("@location(", StringComparison.Ordinal))
                    throw new WebGpuShaderCookException("WEBGPU_GBUFFER_RASTER_ABI", "Interpolation without a WGSL location in " + structure.Groups[1].Value + ".");
        }
        int textures = MaterialShaderAuthoring.TextureResources(fragment).Length;
        foreach (var b in result.Manifest.Bindings)
        {
            bool valid = b.Group switch
            {
                0 => b.Binding == 0 && b.Kind == "uniform-buffer" && b.MinBindingSize == 208,
                1 => b.Binding == 0 && b.Kind == "sampled-texture" || b.Binding == 1 && b.Kind == "sampler",
                2 => b.Binding == 0 && b.Kind == "uniform-buffer" && b.MinBindingSize == MaterialShaderAuthoring.UniformByteCount(fragment)
                    || b.Binding >= 1 && b.Binding <= textures && b.Kind == "sampled-texture"
                    || b.Binding >= 12 && b.Binding < 12 + MaterialShaderAuthoring.FieldResources(fragment).Length && b.Kind == "read-only-storage-buffer"
                    || RenderShadowSampling.RequiresShadow(fragment) && (b.Binding == 7 && b.Kind == "uniform-buffer" && b.MinBindingSize == RenderShadowSampling.ParameterBytes(fragment)
                        || b.Binding == 8 && b.Kind == "sampled-texture" && b.WgslType == "texture_2d_array<f32>"),
                3 => (surfaceUv || deformation || auxiliary) && b.Binding == 0 && b.Kind == "sampled-texture" && b.WgslType == "texture_2d<u32>",
                _ => false
            };
            if (!valid) throw new WebGpuShaderCookException("WEBGPU_GBUFFER_RASTER_ABI", "Unexpected raster binding " + b.Group + "/" + b.Binding + ".");
        }
        var outputs = result.Manifest.FragmentOutputs;
        bool exactOutputs = fullLayout is not null ? outputs.Length == fullLayout.ColorAttachmentCount + 1 && outputs.Select((o, i) => o.Location == i && o.Format == (i == fullLayout.ObjectIdLocation ? "uint32" : "float32x4")).All(valid => valid)
            : auxiliary ? outputs.Length == 2 && outputs[0].Location == 0 && outputs[0].Format == "float32x2" && outputs[1].Location == 1 && outputs[1].Format == "float32x4"
            : deformation ? outputs.Length == 1 && outputs[0].Location == 0 && outputs[0].Format == "float32x4" : surfaceUv ? outputs.Length == 1 && outputs[0].Location == 0 && outputs[0].Format == "float32x2"
            : outputs.Length == 4 && outputs.Select((o, i) => o.Location == i && o.Format == (i == 3 ? "uint32" : "float32x4")).All(valid => valid);
        if (!exactOutputs || (surfaceUv || deformation || auxiliary) && !result.Manifest.Bindings.Any(b => b.Group == 3 && b.Binding == 0))
            throw new WebGpuShaderCookException("WEBGPU_GBUFFER_RASTER_ABI", "The split Surface raster must retain exact projected MRT and current uint Identity.");
    }

    private static void WriteGBufferMetadata(Utf8JsonWriter writer, RenderAuthoringGBufferInspection surface,
        Dictionary<string, (WebGpuShaderResult Result, WebGpuShaderCliReceipt Receipt)> products)
    {
        writer.WriteStartObject("gbuffer"); writer.WriteString("id", surface.Id); writer.WriteString("layoutSha256", surface.Layout.ContentSha256);
        writer.WriteString("layoutCanonicalJson", surface.Layout.CanonicalJson); writer.WritePropertyName("layout"); surface.Layout.WriteTo(writer);
        writer.WriteString("guidesResourceId", surface.GuidesResourceId);
        if(products.TryGetValue(":grass-place",out var grassPlace)){writer.WritePropertyName("grassPlacementArtifact");WebGpuGBufferShader.WriteArtifact(writer,grassPlace.Result,grassPlace.Receipt);var compact=products[":grass-compact"];writer.WritePropertyName("grassCompactionArtifact");WebGpuGBufferShader.WriteArtifact(writer,compact.Result,compact.Receipt);}
        if (surface.Layout.UsesSurfaceUv)
        {
            writer.WriteString("rasterAbi", surface.Layout.UsesDeformationMotion ? WebGpuGBufferShader.AuxiliaryLayoutAbi : WebGpuGBufferShader.SplitRasterAbi);
            writer.WriteString("surfaceUvResourceId", surface.SurfaceUvResourceId);
            writer.WritePropertyName("defaultFullArtifact"); var full = products[":default:full"]; WebGpuGBufferShader.WriteArtifact(writer, full.Result, full.Receipt);
            foreach (var (name, key) in surface.Layout.UsesDeformationMotion ? new[] { ("surfaceUvArtifact", ":surface-uv") } : new[] { ("surfaceUvArtifact", ":surface-uv"), ("defaultSurfaceUvArtifact", ":default:surface-uv") })
            { writer.WritePropertyName(name); var product = products[key]; WebGpuGBufferShader.WriteArtifact(writer, product.Result, product.Receipt); }
        }
        if (surface.Layout.UsesDeformationMotion)
        {
            writer.WriteString("deformationResourceId", surface.DeformationResourceId);
            foreach (var (name, key) in new[] { ("deformationArtifact", ":deformation"), ("defaultAuxiliaryArtifact", ":default:auxiliary") })
            { writer.WritePropertyName(name); var product = products[key]; WebGpuGBufferShader.WriteArtifact(writer, product.Result, product.Receipt); }
        }
        foreach (var (name, key) in new[] { ("vertexArtifact", ":vertex"), ("defaultArtifact", ":default"), ("guidesArtifact", ":guides") })
        {
            writer.WritePropertyName(name); var product = products[key];
            WebGpuGBufferShader.WriteArtifact(writer, product.Result, product.Receipt, includeVertexAttributes: name == "vertexArtifact");
        }
        writer.WriteEndObject();
    }
}
