using System.Globalization;
using System.Text.Json;
using Engine.Authoring;
using Engine.Contracts;
using Engine.Course;
using Engine.Repository;

namespace Engine.Repository.Indexer;

internal static class RepositoryDomain
{
    internal static void Build(RepositoryIndex index)
    {
        var files = index.Files.ToDictionary(f => f.Path, StringComparer.Ordinal); var nodes = new Dictionary<string, RepositoryGraphNode>(StringComparer.Ordinal);
        var edges = new List<RepositoryGraphEdge>(); var unresolved = index.Unresolved.ToList();
        RepositoryLocation Whole(RepositoryFile file) => RepositoryFiles.Location(file, 0, file.Text.Length);
        void Node(string id, string kind, string name, RepositoryLocation? location) { if (!nodes.TryAdd(id, new(id, kind, name, location)) && nodes[id].Kind != kind) throw new RepositoryException("INDEXER_DOMAIN_ID", id); }
        void Edge(string from, string to, string kind, string provenance, RepositoryLocation? location) => edges.Add(new(from, to, kind, provenance, location));
        RepositoryFile File(string path) => files.GetValueOrDefault(RepositoryFiles.Relative(path)) ?? throw new RepositoryException("INDEXER_DOMAIN_MISSING", path);
        RepositoryLocation Line(RepositoryFile file, int line)
        {
            if (line < 1) throw new RepositoryException("INDEXER_SOURCE_MAP_LINE", file.Path);
            int start = 0; for (int n = 1; n < line; n++) { int next = file.Text.IndexOf('\n', start); if (next < 0) throw new RepositoryException("INDEXER_SOURCE_MAP_LINE", file.Path); start = next + 1; }
            int end = file.Text.IndexOf('\n', start); if (end < 0) end = file.Text.Length;
            return RepositoryFiles.Location(file, start, end - start);
        }
        foreach (string mapPath in index.Profile.SourceMaps.Order(StringComparer.Ordinal))
        {
            var mapFile = File(mapPath); using var document = RepositoryFiles.StrictJson(RepositoryFiles.StrictUtf8.GetBytes(mapFile.Text)); var map = document.RootElement;
            string[] expectedKeys = ["schemaVersion", "suiteVersion", "sourceFile", "definitionSha256", "generatedFile", "generatedCanonicalHash", "schemaFile", "schemaSha256", "componentId", "definitionLine", "fields"];
            if (!map.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal).SequenceEqual(expectedKeys.Order(StringComparer.Ordinal)) || map.GetProperty("schemaVersion").GetInt32() != 1 || map.GetProperty("suiteVersion").GetString() != "w9-component-generator-v1") throw new RepositoryException("INDEXER_SOURCE_MAP", mapPath);
            string componentId = map.GetProperty("componentId").GetString()!;
            if (componentId != SceneSchema.MotionComponentId.ToString()) throw new RepositoryException("INDEXER_SOURCE_MAP_COMPONENT", mapPath);
            var source = File(map.GetProperty("sourceFile").GetString()!); string parent = Path.GetDirectoryName(mapPath)?.Replace('\\', '/') ?? "";
            string prefix = parent.Length > 0 ? parent + "/" : "";
            var generated = File(prefix + map.GetProperty("generatedFile").GetString()); var schema = File(prefix + map.GetProperty("schemaFile").GetString());
            if (source.Sha256 != map.GetProperty("definitionSha256").GetString() || generated.Sha256 != map.GetProperty("generatedCanonicalHash").GetString() || schema.Sha256 != map.GetProperty("schemaSha256").GetString()) throw new RepositoryException("INDEXER_SOURCE_MAP_HASH", mapPath);
            string component = "component:" + componentId; var componentLocation = Line(source, map.GetProperty("definitionLine").GetInt32());
            if (!source.Text.Substring(componentLocation.Start, componentLocation.Length).Contains(componentId, StringComparison.Ordinal)) throw new RepositoryException("INDEXER_SOURCE_MAP_LINE", mapPath);
            Node(component, "component", SceneSchema.Motion.Name, componentLocation);
            Node("schema:" + schema.Path, "schema", schema.Path, Whole(schema)); Edge(component, "schema:" + schema.Path, "schema", "W9 source-map hashes", Whole(mapFile));
            Node("generated:" + generated.Path, "generated", generated.Path, Whole(generated)); Edge("generated:" + generated.Path, component, "origin", "W9 source-map hashes", Whole(mapFile));
            var fields = map.GetProperty("fields").EnumerateArray().ToArray(); if (fields.Length != SceneSchema.Motion.Fields.Count) throw new RepositoryException("INDEXER_SOURCE_MAP_FIELDS", mapPath);
            using var schemaDocument = RepositoryFiles.StrictJson(RepositoryFiles.StrictUtf8.GetBytes(schema.Text)); var properties = schemaDocument.RootElement.GetProperty("properties");
            for (int i = 0; i < fields.Length; i++)
            {
                var mapping = fields[i]; var descriptor = SceneSchema.Motion.Fields[i]; string fieldId = descriptor.Id.ToString();
                string[] propertyNames = ["PositionRaw", "VelocityRaw", "RadiusRaw", "Reference", "Name"];
                if (mapping.EnumerateObject().Count() != 5 || mapping.GetProperty("property").GetString() != propertyNames[i] || mapping.GetProperty("fieldId").GetString() != fieldId || mapping.GetProperty("generatedSymbol").GetString() != "MotionComponentContract.Descriptor.Fields[" + i.ToString(CultureInfo.InvariantCulture) + "]" ||
                    properties.GetProperty(descriptor.Name).GetProperty("x-fieldId").GetString() != fieldId) throw new RepositoryException("INDEXER_SOURCE_MAP_FIELDS", mapPath);
                var location = Line(source, mapping.GetProperty("definitionLine").GetInt32()); var outputLocation = Line(generated, mapping.GetProperty("generatedLine").GetInt32());
                if (!source.Text.Substring(location.Start, location.Length).Contains(fieldId, StringComparison.Ordinal) || !generated.Text.Substring(outputLocation.Start, outputLocation.Length).Contains(fieldId, StringComparison.Ordinal)) throw new RepositoryException("INDEXER_SOURCE_MAP_LINE", mapPath);
                Node("field:" + fieldId, "field", descriptor.Name + " [" + descriptor.Unit + "]", location); Edge("field:" + fieldId, component, "member-of", "validated descriptor + W9 source-map", location);
            }
        }
        void Scene(string id, RepositoryFile file, string source, RepositoryLocation location)
        {
            bool course = false;
            try { using var parsed = JsonDocument.Parse(source, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true, MaxDepth = 16 }); course = parsed.RootElement.ValueKind == JsonValueKind.Object && parsed.RootElement.TryGetProperty("format", out var value) && value.GetString() == CourseSchema.Format; }
            catch (Exception error) when (error is JsonException or InvalidOperationException) { /* compiler below produces the typed diagnostic */ }
            if (course)
            {
                try
                {
                    var compiled = CourseCompiler.RequireScene(source); Node(id, "course-3d-handwritten", compiled.SceneId.ToString(), location);
                    Node("course-rule:" + CourseSchema.Rule, "course-rule", CourseSchema.Rule, null); Edge(id, "course-rule:" + CourseSchema.Rule, "rule", "validated course-3d-v1 input; not MotionComponent", location);
                    Edge("course-rule:" + CourseSchema.Rule, id, "source-scene", "validated course-3d-v1 input; not MotionComponent", location);
                }
                catch (CourseValidationException error) { Node(id, "course-invalid", file.Path, location); unresolved.Add(new("course", id, error.Code, location)); }
                return;
            }
            var result = SceneCompiler.Compile(source);
            if (!result.Success) { Node(id, "scene-invalid", file.Path, location); unresolved.Add(new("scene", id, string.Join(",", result.Diagnostics.Select(d => d.Code).Distinct().Take(8)), location)); return; }
            Node(id, "scene-v1-motion", result.Scene!.SceneId, location);
            string component = "component:" + SceneSchema.MotionComponentId;
            if (nodes.ContainsKey(component) && result.Scene.Entities.Count > 0) Edge(component, id, "used-by-scene", "SceneCompiler accepted v1 implicit Motion descriptor", location);
            foreach (var entity in result.Scene.Entities)
            {
                string entityId = "entity:" + id + ":" + entity.Id; Node(entityId, "authoring-entity", entity.Name, location); Edge(id, entityId, "contains", "validated Scene IR; identity scoped to source scene", location);
                if (entity.Reference is { } reference) Edge(entityId, "entity:" + id + ":" + reference, "entity-reference", "validated Scene reference", location);
            }
        }
        foreach (var file in index.Files.Where(f => index.Profile.SceneRoots.Any(d => f.Path.StartsWith(d.TrimEnd('/') + "/", StringComparison.Ordinal)) && f.Path.EndsWith(".jsonc", StringComparison.Ordinal))) Scene("scene:" + file.Path, file, file.Text, Whole(file));
        foreach (string manifestPath in index.Profile.ScenarioManifests.Order(StringComparer.Ordinal))
        {
            var file = File(manifestPath); using var parsed = RepositoryFiles.StrictJson(RepositoryFiles.StrictUtf8.GetBytes(file.Text)); var root = parsed.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("schemaVersion", out var version) || version.GetInt32() != 1) throw new RepositoryException("INDEXER_SCENARIO", manifestPath);
            string parent = Path.GetDirectoryName(manifestPath)?.Replace('\\', '/') ?? ""; string scenario = "scenario:" + manifestPath; Node(scenario, "scenario-manifest", manifestPath, Whole(file));
            if (root.TryGetProperty("sceneJsonc", out var embedded))
            {
                string id = "scene-embedded:" + manifestPath; Scene(id, file, embedded.GetString()!, Whole(file)); Edge(id, scenario, "tested-by", "typed ECS manifest /sceneJsonc", Whole(file));
            }
            if (root.TryGetProperty("scene", out var sceneName)) Link(sceneName.GetString()!, "scene");
            if (root.TryGetProperty("input", out var inputName)) Link(inputName.GetString()!, "input");
            if (root.TryGetProperty("cases", out var cases))
            {
                if (cases.ValueKind != JsonValueKind.Array || cases.GetArrayLength() > 1024) throw new RepositoryException("INDEXER_SCENARIO", manifestPath);
                foreach (var test in cases.EnumerateArray()) if (test.TryGetProperty("file", out var name)) Link(name.GetString()!, "scene");
            }
            void Link(string relative, string kind)
            {
                string path = RepositoryFiles.Relative((parent.Length == 0 ? "" : parent + "/") + relative);
                if (!files.TryGetValue(path, out var dependency)) { unresolved.Add(new("scenario", scenario, "missing declared dependency: " + path, Whole(file))); return; }
                string id = kind == "scene" ? "scene:" + path : "input:" + path;
                if (!nodes.ContainsKey(id)) { if (kind == "scene") Scene(id, dependency, dependency.Text, Whole(dependency)); else Node(id, "input", path, Whole(dependency)); }
                Edge(id, scenario, "tested-by", "typed manifest declared " + kind + " path", Whole(file)); Edge(scenario, id, "test-input", "typed manifest declared " + kind + " path", Whole(file));
            }
        }
        foreach (var binding in index.Profile.DomainBindings)
        {
            if (binding.Kind is not ("component-system" or "course-rule-code")) throw new RepositoryException("INDEXER_DOMAIN_BINDING");
            var matches = index.Symbols.Where(s => s.ProjectId == binding.ProjectId && s.QualifiedName == binding.QualifiedSymbol).ToArray();
            if (matches.Length != 1) { unresolved.Add(new("domain-binding", binding.DomainId, matches.Length == 0 ? "declared semantic symbol not found" : "declared symbol ambiguous", null)); continue; }
            if (!nodes.ContainsKey(binding.DomainId)) { unresolved.Add(new("domain-binding", binding.DomainId, "domain root missing", matches[0].Location)); continue; }
            var symbol = matches[0]; Node(symbol.Id, "code", symbol.Signature, symbol.Location); Edge(binding.DomainId, symbol.Id, "declared-system-code", "typed profile declaration + exact semantic symbol", symbol.Location);
        }
        unresolved.Add(new("prefab", "prefab", "Prefab format/import is not implemented; no inferred relationship", null));
        index.Nodes = nodes.Values.OrderBy(n => n.Id, StringComparer.Ordinal).ThenBy(n => n.Kind, StringComparer.Ordinal).ThenBy(n => n.Name, StringComparer.Ordinal)
            .ThenBy(n => RepositorySemantics.LocationOrderKey(n.Location), StringComparer.Ordinal).ToArray();
        index.Edges = edges.Distinct().OrderBy(e => e.From, StringComparer.Ordinal).ThenBy(e => e.To, StringComparer.Ordinal).ThenBy(e => e.Kind, StringComparer.Ordinal)
            .ThenBy(e => e.Provenance, StringComparer.Ordinal).ThenBy(e => RepositorySemantics.LocationOrderKey(e.Location), StringComparer.Ordinal).ToArray();
        index.Unresolved = unresolved.OrderBy(u => u.Kind, StringComparer.Ordinal).ThenBy(u => u.Id, StringComparer.Ordinal).ThenBy(u => u.Reason, StringComparer.Ordinal)
            .ThenBy(u => RepositorySemantics.LocationOrderKey(u.Location), StringComparer.Ordinal).ToArray();
    }
}
