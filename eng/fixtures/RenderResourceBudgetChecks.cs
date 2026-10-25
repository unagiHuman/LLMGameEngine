using System.Numerics;
using System.Security.Cryptography;
using System.Text.Json;
using Engine.Rendering;
using Engine.Rendering.Vulkan;

/// <summary>Focused CPU-only public budget preflight. args[0]=new output JSON path;
/// optional args[1]=owned DevelopmentPipelinePackage file or a directory of fresh
/// existing PostShaderPackage products. No Cook, renderer or Device.</summary>
internal static class RenderResourceBudgetChecks
{
    private static readonly List<string> Checks = [];
    private static readonly List<RenderResourceBudgetInspection> Reports = [];
    private static void Check(bool condition, string name)
    { if (!condition) throw new InvalidOperationException(name); Checks.Add(name); }
    private static void Reject(string code, Action action)
    {
        try { action(); }
        catch (RenderContractException e) when (e.Code == code) { Checks.Add("reject " + code); return; }
        throw new InvalidOperationException("Expected " + code);
    }
    private static long Size(RenderBufferExtent extent, int width, int height, int stride)
    { var e = extent.Resolve(width, height); return checked((long)e.Width * e.Height * stride); }
    private static void Invariants(RenderResourceBudgetInspection report, string label)
    {
        Check(report.Entries.All(e => e.LogicalBytes >= 0), label + ": nonnegative payloads");
        Check(report.Entries.Select(e => e.Resource).Distinct(StringComparer.Ordinal).Count() == report.Entries.Count,
            label + ": no duplicate ownership aliases in the inventory");
        Check(report.KnownLogicalPayloadBytes == report.Entries.Sum(e => e.LogicalBytes), label + ": total is unique-entry logical sum");
        foreach (var budget in report.Budgets)
        {
            Check(budget.UsedBytes == report.Entries.Where(e => e.BudgetIds.Contains(budget.Id)).Sum(e => e.LogicalBytes), label + ": exact charges for " + budget.Id);
            Check(budget.IsWithinLimit == (budget.UsedBytes <= budget.LimitBytes)
                && budget.ExcessBytes == Math.Max(0, budget.UsedBytes - budget.LimitBytes), label + ": cap/excess " + budget.Id);
        }
        Check(report.Entries.Where(e => e.Category.StartsWith("history-", StringComparison.Ordinal)).All(e => e.BudgetIds.Count == 0), label + ": History is not silently charged to current gates");
        Check(report.Exclusions.Any(e => e.Contains("Not total GPU residency", StringComparison.Ordinal))
            && report.Exclusions.Any(e => e.Contains("padding", StringComparison.Ordinal))
            && report.Exclusions.Any(e => e.Contains("transient", StringComparison.OrdinalIgnoreCase)), label + ": exclusions distinguish allocation/residency/reuse");
        Check(report.IsWithinKnownByteLimits == report.Budgets.All(b => b.IsWithinLimit), label + ": overall means only known byte gates");
    }
    private static void Basic()
    {
        var builder = new ColorPipelineBuilder();
        var history = builder.History("previous", ShaderSemantic.LinearColor, new Vector4(.1f));
        builder.StoreHistory(history, builder.SceneColor);
        var plan = builder.Build(builder.ToneMap("tone", builder.SceneColor));
        string json = ColorPipelineJson.Write(plan);
        foreach (var e in new[] { (1, 1), (3, 5), (17, 9), (1920, 1080) })
        {
            var report = plan.InspectResourceBudget(e.Item1, e.Item2); Reports.Add(report);
            string label = "History plan " + e.Item1 + "x" + e.Item2;
            Invariants(report, label);
            long pixels = (long)e.Item1 * e.Item2;
            Check(report.Entries.Where(i => i.Category.StartsWith("history-", StringComparison.Ordinal)).Sum(i => i.LogicalBytes) == pixels * 32, label + ": two full-precision History sides");
            Check(report.Budgets.Count == 1 && report.Budgets[0].UsedBytes == 0, label + ": no geometry gate and no invented History cap");
            Check(report.KnownLogicalPayloadBytes == pixels * 64, label + ": History plus tone plus extracted counted once");
        }
        Check(ColorPipelineJson.Write(plan) == json, "inspection does not change the authored Plan");
        Check(Reports[^1].KnownLogicalPayloadBytes > plan.StorageBufferBudget && Reports[^1].IsWithinKnownByteLimits,
            "large uncharged History inventory does not replace the storage gate with a new total cap");
        var depth16 = plan.InspectResourceBudget(17, 9, 2);
        Check(depth16.DepthBytes == 2 && depth16.KnownLogicalPayloadBytes == Reports[2].KnownLogicalPayloadBytes,
            "depth-byte option does not alter unrelated Forward payloads");
        Reject("RESOURCE_BUDGET_EXTENT", () => plan.InspectResourceBudget(0, 10));
        Reject("RESOURCE_BUDGET_EXTENT", () => plan.InspectResourceBudget(10, -1));
        Reject("RESOURCE_BUDGET_EXTENT", () => plan.InspectResourceBudget(10, 10, 3));
        Reject("RESOURCE_BUDGET_OVERFLOW", () => plan.InspectResourceBudget(int.MaxValue, int.MaxValue));
        var collection = (IList<RenderResourceBudgetEntry>)Reports[0].Entries;
        try { collection.RemoveAt(0); throw new InvalidOperationException("mutable entry list"); }
        catch (NotSupportedException) { Checks.Add("inspection owns a read-only entry list"); }
    }
    private static void OwnedPackage(string path)
    {
        var package = DevelopmentPipelinePackage.Load(File.ReadAllBytes(path));
        var plan = package.ColorPipeline ?? throw new InvalidOperationException("Color Plan required");
        CheckPlan(plan, package.MaterialPrograms, "owned Plan");
    }
    private static void FreshCookPlan(string directory)
    {
        var manifests = Directory.EnumerateFiles(directory, "package.json", SearchOption.AllDirectories)
            .Where(p => File.Exists(Path.Combine(Path.GetDirectoryName(p)!, "program.ir.json"))).OrderBy(p => p, StringComparer.Ordinal).ToArray();
        var products = manifests.Select(PostShaderPackage.Load).ToArray();
        var geometry = products.Single(p => p.Program.EntryPoint == "diagnosticGeometry");
        var seed = products.Single(p => p.Program.EntryPoint == "fieldSeed");
        Check(geometry.Program.Resources.Length == 0 && seed.Program.Resources.Length == 0, "fresh CPU setup uses existing resource-free Cook products");
        var b = new ColorPipelineBuilder();
        // At 65x37 this cap intentionally sits between the two real gate sums:
        // declared 18,512; Geometry 18,832; image+packing gate 30,800.
        b.StorageBudget(24000);
        var vertices = b.StorageBuffer("vertices", new(6, 3), RenderBufferUsage.All | RenderBufferUsage.VertexRead);
        b.Compute("vertices", geometry, vertices, new Dictionary<string, float[]> { ["mode"] = [0f] });
        b.GeometryVertices("budget-mesh", vertices, new(new Vector3(-2), new Vector3(2)));
        var atlasExtent = RenderBufferExtent.LayeredRows(16, 8, 4);
        var atlas = b.StorageBuffer("atlas", atlasExtent);
        b.Compute("atlas", seed, atlas);
        var history = b.NumericHistory("atlasPrevious", atlasExtent, new Vector4(0, 0, 0, -1));
        b.StoreHistory(history, atlas);
        _ = b.Image("scalar-image", atlas, RenderImageFormat.R32Float);
        _ = b.Image("pair-image", atlas, RenderImageFormat.Rg32Float);
        var temporary = b.StorageBuffer("temporary", RenderBufferExtent.RenderLevel(1), lifetime: RenderResourceLifetime.FrameTransient);
        b.Compute("temporary", seed, temporary);
        var plan = b.Build(b.ToneMap("tone", b.SceneColor));
        CheckPlan(plan, null, "fresh Cook Plan");
        var sample = plan.InspectResourceBudget(65, 37);
        var declaration = sample.Budgets.Single(v => v.Id == ColorPipelinePlan.DeclaredStorageBudgetId);
        var validation = sample.Budgets.Single(v => v.Id == ColorPipelinePlan.GeometryStorageBudgetId);
        Check(declaration.UsedBytes == 30800 && declaration.ExcessBytes == 6800 && !declaration.IsWithinLimit,
            "fresh constructor gate independently reports authored-image excess");
        Check(validation.UsedBytes == 18832 && validation.IsWithinLimit && validation.ExcessBytes == 0,
            "fresh Geometry gate stays within same cap because image pairs are excluded");
        Check(!sample.IsWithinKnownByteLimits, "one failed real gate makes the summary false without allocating or changing caps");
        Check(sample.Entries.Where(e => e.Category.StartsWith("history-", StringComparison.Ordinal)).Sum(e => e.LogicalBytes) == 16384,
            "fresh LayeredRows History keeps two full 16x32 RGBA32 sides");
        Check(sample.Entries.Single(e => e.Resource == temporary.ResourceId).LogicalBytes == 33L * 19 * 16,
            "fresh odd RenderLevel extent is ceil-resolved and transient logical bytes are not subtracted");
        Check(sample.Entries.Where(e => e.Category is "authored-image" or "image-packing").Sum(e => e.LogicalBytes) == 12288,
            "fresh R32/Rg32 images each own matching packed and image payloads");
    }
    private static void CheckPlan(ColorPipelinePlan plan, MaterialProgramLibrary? library, string description)
    {
        var buffers = plan.InspectBuffers(); var images = plan.InspectImages(); var history = plan.InspectHistory();
        var geometry = plan.InspectGeometryInputs(); var passes = plan.Inspect();
        string before = ColorPipelineJson.Write(plan);
        foreach (var extent in new[] { (65, 37, 4), (1920, 1080, 4), (1920, 1080, 2) })
        {
            int width = extent.Item1, height = extent.Item2, depth = extent.Item3;
            string label = description + " " + width + "x" + height + " d" + depth;
            var report = plan.InspectResourceBudget(width, height, depth, library); Reports.Add(report); Invariants(report, label);
            long declared = buffers.Sum(b => Size(b.Extent, width, height, (int)b.Format * 4));
            long imagePairs = images.Sum(i => Size(i.Extent, width, height, (int)i.Format * 8));
            long late = plan.UsesPremultipliedLayer ? (long)width * height * 32 : 0;
            Check(report.Budgets.Single(b => b.Id == ColorPipelinePlan.DeclaredStorageBudgetId).UsedBytes == declared + imagePairs + late,
                label + ": constructor storage gate matches declarations/images/late only");
            Check(report.Entries.Where(e => e.Category.StartsWith("history-", StringComparison.Ordinal)).Sum(e => e.LogicalBytes)
                == history.Sum(h => Size(h.Extent, width, height, 32)), label + ": fixed/relative/layered History resolves to two sides");
            Check(report.Entries.Count(e => e.Category == "authored-image") == images.Length
                && report.Entries.Count(e => e.Category == "image-packing") == images.Length, label + ": image and packing each counted once");
            Check(report.Entries.Where(e => e.Category.StartsWith("late-raster-", StringComparison.Ordinal)).Sum(e => e.LogicalBytes) == late,
                label + ": late image/output separate from borrowed depth and Color aliases");
            if (geometry.Length > 0)
            {
                long safe = geometry.Sum(g => declaredSize(g.ResourceId));
                long fallback = geometry.Where(g => g.PreviousWorld is not null).Select(g => declaredSize(g.PreviousWorld!.ResourceId)).DefaultIfEmpty(0).Max();
                Check(report.Budgets.Single(b => b.Id == ColorPipelinePlan.GeometryStorageBudgetId).UsedBytes == declared + safe + geometry.Length * 32L + fallback,
                    label + ": geometry gate includes safe/+32 and single maximum fallback only");
                Check(report.Entries.Count(e => e.Category == "geometry-safe") == geometry.Length, label + ": safe copy per Mesh binding");
                Check(report.Entries.Where(e => e.Category is "geometry-guard" or "geometry-guard-readback").Sum(e => e.LogicalBytes) == geometry.Length * 32L,
                    label + ": unchanged 16-byte flag and 16-byte readback per Mesh");
                Check(report.Entries.Where(e => e.Category == "geometry-previous-fallback").Sum(e => e.LogicalBytes) == fallback,
                    label + ": previous fallback is maximum rather than sum");
                long declaredSize(string id) => Size(buffers.Single(b => b.Resource == id).Extent, width, height,
                    (int)buffers.Single(b => b.Resource == id).Format * 4);
            }
            if (plan.Deferred is { } deferred)
            {
                bool temporal = plan.UsesTransparentTemporalInputs || library?.Programs.Values.Any(p => MaterialShaderAuthoring.IsTemporal(p.Fragment)) == true;
                bool surface = temporal || passes.Any(p => p.ReadsSurface);
                bool image = temporal || passes.Any(p => p.ShaderCacheKey is not null && RenderSurfaceSampling.RequiresImage(plan.ShaderPackage(p.Id).Program));
                bool lateShadows = plan.UsesPremultipliedLayer && library?.Programs.Values.Any(p => MaterialShaderAuthoring.IsPremultiplied(p.Fragment)
                    && MaterialShaderAuthoring.ShadowResources(p.Fragment).Length > 0) == true;
                long Maps(RenderDirectionalShadow s) => Enumerable.Range(0, s.CascadeCount).Sum(i =>
                { int size = s.IsCascaded ? s.Cascades[i].Size : s.Size; return (long)size * size * depth + 208; });
                long Borrowed(IReadOnlyDictionary<string, RenderGBufferPackage> programs, RenderGBufferLightingBinding binding)
                {
                    if (binding.Shadows.Count == 0 || !(lateShadows || programs.Values.Any(p => MaterialShaderAuthoring.ShadowResources(p.Fragment).Length > 0))) return 0;
                    var s = binding.Shadows.Values.Single();
                    return library?.DeclaredShadows.Values.Any(owner => owner.Id == s.Id && owner.SceneId == s.SceneId
                        && owner.ContentSha256 == s.ContentSha256 && owner.HasSameLayout(s)) == true ? Maps(s) : 0;
                }
                long expected = deferred.LogicalBytes(width, height, depth, surface, image)
                    - Borrowed(deferred.GeometryPrograms, deferred.Binding)
                    - deferred.Layers.Values.Sum(l => Borrowed(l.GeometryPrograms ?? deferred.GeometryPrograms, l.Binding))
                    + (library?.DeclaredShadows.Values.Sum(Maps) ?? 0);
                var budget = report.Budgets.Single(b => b.Id == ColorPipelinePlan.DeferredOwnedBudgetId);
                Check(budget.UsedBytes == expected && budget.LimitBytes == deferred.MemoryBudget,
                    label + ": independent declaration plus exact Material shadow borrowing matches runtime Deferred gate");
                Check(report.Entries.Count(e => e.Category == "deferred-hdr") == 1 + deferred.Outputs.Count + deferred.Layers.Count,
                    label + ": HDR outputs/layers counted once rather than by aliases");
                if (surface && deferred.GuideStorage == RenderDeferredGuideStorage.GBufferImage)
                    Check(!report.Entries.Any(e => e.Category.StartsWith("deferred-guide-", StringComparison.Ordinal)), label + ": direct guides allocate no decoded copy");
            }
        }
        Check(ColorPipelineJson.Write(plan) == before, description + ": preflight leaves all products/values/Plan unchanged");
    }
    public static int Main(string[] args)
    {
        if (args.Length is < 1 or > 2 || File.Exists(args[0]) || Directory.Exists(args[0])) return 2;
        string output = Path.GetFullPath(args[0]); string? failure = null;
        try
        {
            Basic();
            if (args.Length == 2)
            {
                string input = Path.GetFullPath(args[1]);
                if (Directory.Exists(input)) FreshCookPlan(input); else OwnedPackage(input);
            }
        }
        catch (Exception e) { failure = e.ToString(); Console.Error.WriteLine(e); }
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        var product = typeof(ColorPipelinePlan).Assembly.Location;
        File.WriteAllText(output, JsonSerializer.Serialize(new
        {
            status = failure is null ? "passed" : "failed", scope = "CPU-only logical byte preflight; no Cook, GPU, residency or visual-quality assertion.",
            product, productSha256 = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(product))),
            ownedPackageOrFreshCookDirectory = args.Length == 2 ? Path.GetFullPath(args[1]) : null,
            checkCount = Checks.Count, checks = Checks, failure, reports = Reports
        }, new JsonSerializerOptions { WriteIndented = true }) + "\n");
        Console.WriteLine(JsonSerializer.Serialize(new { status = failure is null ? "passed" : "failed", checkCount = Checks.Count, output }));
        return failure is null ? 0 : 1;
    }
}
