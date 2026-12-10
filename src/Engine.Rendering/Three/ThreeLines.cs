using Engine.Rendering;
using N = System.Numerics;

namespace Engine.Three;

// Lines are drawn as screen-space quads: every segment becomes two triangles whose
// corners are pushed apart perpendicular to the projected segment by linewidth/2 pixels.
// The quads use the normal ShaderMaterial program path (Cook, budget, depth, blending).
public static partial class THREE
{
    public class LineBasicMaterialParameters : MaterialBlendingParameters
    {
        public Color color { get; init; } = new(0xffffff);
        public double opacity { get; init; } = 1;
        public bool transparent { get; init; }
        /// <summary>Width in pixels. WebGL draws every line 1 pixel wide; this engine keeps that default and also accepts wider lines.</summary>
        public double linewidth { get; init; } = 1;
        public bool vertexColors { get; init; }
        public bool depthTest { get; init; } = true;
        public bool depthWrite { get; init; } = true;
        public bool visible { get; init; } = true;
        public string linecap { get; init; } = "round";
        public string linejoin { get; init; } = "round";
    }

    public sealed class LineDashedMaterialParameters : LineBasicMaterialParameters
    {
        public double dashSize { get; init; } = 3;
        public double gapSize { get; init; } = 1;
        public double scale { get; init; } = 1;
    }

    /// <summary>Unlit line color. Used by Line, LineSegments and LineLoop.</summary>
    public class LineBasicMaterial : Material
    {
        public LineBasicMaterial(LineBasicMaterialParameters? parameters = null) : this(parameters ?? new(), null) { }

        private protected LineBasicMaterial(LineBasicMaterialParameters parameters, LineDashedMaterialParameters? dashed)
        {
            color = parameters.color.clone();
            (opacity, transparent, linewidth, vertexColors, depthTest, depthWrite, visible) = (parameters.opacity, parameters.transparent,
                parameters.linewidth, parameters.vertexColors, parameters.depthTest, parameters.depthWrite, parameters.visible);
            (linecap, linejoin) = (parameters.linecap, parameters.linejoin);
            var uniforms = new Uniforms
            {
                ["lineColor"] = new(color),
                ["lineOpacity"] = new(opacity),
                ["lineWidth"] = new(linewidth)
            };
            if (dashed is not null)
            {
                uniforms.Add("lineDashSize", new(dashed.dashSize));
                uniforms.Add("lineGapSize", new(dashed.gapSize));
                uniforms.Add("lineDashScale", new(dashed.scale));
            }
            Program = new ShaderMaterial(new ShaderMaterialParameters
            {
                uniforms = uniforms,
                vertexShader = LineVertex(vertexColors, dashed is not null),
                fragmentShader = LineFragment(vertexColors, dashed is not null),
                side = DoubleSide,
                transparent = transparent,
                depthTest = depthTest,
                depthWrite = depthWrite,
                blending = parameters.blending,
                blendSrc = parameters.blendSrc,
                blendDst = parameters.blendDst,
                blendEquation = parameters.blendEquation,
                premultipliedAlpha = parameters.premultipliedAlpha
            }, register: true)
            { name = GetType().Name, ViewportExtent = true, BeforeRead = Sync };
        }

        public Color color { get; set; }
        public double linewidth { get; set; }
        public bool vertexColors { get; }
        public bool depthTest { get; }
        public bool depthWrite { get; }
        public string linecap { get; set; }
        public string linejoin { get; set; }
        internal ShaderMaterial Program { get; }

        private protected virtual void Sync()
        {
            var uniforms = Program.uniforms;
            if (!ReferenceEquals(uniforms["lineColor"].rawValue, color)) uniforms["lineColor"].rawValue = color;
            if (!double.IsFinite(opacity) || opacity < 0 || opacity > 1)
                throw new RenderContractException("THREE_LINE_MATERIAL", $"{GetType().Name}.opacity requires a finite value from 0 to 1.");
            if (!double.IsFinite(linewidth) || linewidth <= 0 || linewidth > 64)
                throw new RenderContractException("THREE_LINE_MATERIAL", $"{GetType().Name}.linewidth requires a pixel width greater than 0 and at most 64.");
            if (transparent != Program.transparent)
                throw ThreeContract.Unsupported(GetType().Name + ".transparent changed after Cook", "Create one line material per transparency in ThreeScene.Create().");
            uniforms["lineOpacity"].rawValue = opacity;
            uniforms["lineWidth"].rawValue = linewidth;
            if (Program.visible != visible) Program.visible = visible;
        }

        private static string LineVertex(bool colors, bool dashed) =>
            (colors ? "attribute vec3 lineTint;\nvarying vec3 vLineTint;\n" : "") +
            (dashed ? "varying float vLineDistance;\n" : "") + """
            attribute vec3 lineOther;
            attribute vec3 lineInfo;
            uniform float lineWidth;
            void main() {
                vec4 here = projectionMatrix * modelViewMatrix * vec4(position, 1.0);
                vec4 there = projectionMatrix * modelViewMatrix * vec4(lineOther, 1.0);
                vec2 a = here.xy / here.w * enginePointViewport;
                vec2 b = there.xy / there.w * enginePointViewport;
                vec2 along = (b - a) * (1.0 - 2.0 * lineInfo.y);
                vec2 dir = along / max(length(along), 0.000001);
                vec2 across = vec2(-dir.y, dir.x);
                here.xy += across * (lineInfo.x * lineWidth * here.w) / enginePointViewport;
                gl_Position = here;
            """ + (colors ? "    vLineTint = lineTint;\n" : "") + (dashed ? "    vLineDistance = lineInfo.z;\n" : "") + "}\n";

        private static string LineFragment(bool colors, bool dashed) =>
            (colors ? "varying vec3 vLineTint;\n" : "") +
            (dashed ? "varying float vLineDistance;\nuniform float lineDashSize;\nuniform float lineGapSize;\nuniform float lineDashScale;\n" : "") + """
            uniform vec3 lineColor;
            uniform float lineOpacity;
            void main() {
            """ + (dashed ? "    if (mod(vLineDistance * lineDashScale, lineDashSize + lineGapSize) > lineDashSize) discard;\n" : "") +
            "    gl_FragColor = vec4(lineColor" + (colors ? " * vLineTint" : "") + ", lineOpacity);\n}\n";
    }

    /// <summary>Dashes by the 'lineDistance' attribute written by line.computeLineDistances().</summary>
    public sealed class LineDashedMaterial : LineBasicMaterial
    {
        public LineDashedMaterial(LineDashedMaterialParameters? parameters = null) : base(parameters ??= new(), parameters)
            => (dashSize, gapSize, scale) = (parameters.dashSize, parameters.gapSize, parameters.scale);

        public double dashSize { get; set; }
        public double gapSize { get; set; }
        public double scale { get; set; }

        private protected override void Sync()
        {
            base.Sync();
            if (!double.IsFinite(dashSize) || !double.IsFinite(gapSize) || !double.IsFinite(scale) || dashSize <= 0 || gapSize < 0 || scale <= 0)
                throw new RenderContractException("THREE_LINE_MATERIAL", "LineDashedMaterial requires dashSize > 0, gapSize ≥ 0 and scale > 0.");
            Program.uniforms["lineDashSize"].rawValue = dashSize;
            Program.uniforms["lineGapSize"].rawValue = gapSize;
            Program.uniforms["lineDashScale"].rawValue = scale;
        }
    }

    internal enum LineMode { Strip, Segments, Loop }

    /// <summary>A polyline through consecutive vertices (or index entries).</summary>
    public class Line : Mesh
    {
        private LineBasicMaterial lineMaterial;
        private BufferGeometry? source, expanded;
        private (BufferAttribute Attribute, int Version)[] snapshot = [];
        private int revision;

        public Line(BufferGeometry geometry, Material? material = null)
            : base(geometry, Program(material ??= new LineBasicMaterial()))
            => lineMaterial = (LineBasicMaterial)material;

        internal virtual LineMode Mode => LineMode.Strip;
        public bool isLine => true;

        public new Material material
        {
            get => lineMaterial;
            set
            {
                base.material = Program(value);
                lineMaterial = (LineBasicMaterial)value;
            }
        }

        private static ShaderMaterial Program(Material material) => material switch
        {
            LineBasicMaterial line => line.Program,
            null => throw new ArgumentNullException(nameof(material)),
            _ => throw ThreeContract.Unsupported($"{material.GetType().Name} on a Line", "Use LineBasicMaterial or LineDashedMaterial on Line, LineSegments and LineLoop.")
        };

        /// <summary>Writes the 'lineDistance' attribute: the distance along the line from its first vertex.</summary>
        public Line computeLineDistances()
        {
            var positions = geometry.attributes.position;
            if (geometry.RayIndices is not null)
                throw ThreeContract.Unsupported("computeLineDistances on indexed line geometry", "Use non-indexed positions for dashed lines.");
            var distances = new float[positions.count];
            for (int i = 1; i < distances.Length; i++)
            {
                bool restart = Mode == LineMode.Segments && i % 2 == 0;
                distances[i] = distances[i - 1] + (restart ? 0 : N.Vector3.Distance(Point(positions, i - 1), Point(positions, i)));
            }
            var existing = geometry.getAttribute("lineDistance");
            if (existing is not null && existing.count == distances.Length && existing.itemSize == 1)
            {
                distances.CopyTo(existing.array, 0);
                existing.needsUpdate = true;
            }
            else geometry.setAttribute("lineDistance", new Float32BufferAttribute(distances, 1));
            return this;
        }

        private static N.Vector3 Point(BufferAttribute positions, int i)
            => new(positions.array[i * 3], positions.array[i * 3 + 1], positions.array[i * 3 + 2]);

        /// <summary>Two triangles per segment. The vertex shader widens them to linewidth pixels.</summary>
        internal BufferGeometry Quads(RenderBudgetPolicy budget)
        {
            var input = geometry;
            input.CheckAlive();
            if (input == source && input.Revision == revision && !snapshot.Any(item => item.Attribute.Version != item.Version)) return expanded!;

            var positions = input.attributes.position;
            var order = input.RayIndices;
            int count = order?.Length ?? positions.count;
            int segments = Mode switch
            {
                LineMode.Segments => count / 2,
                LineMode.Loop => count >= 2 ? count : 0,
                _ => Math.Max(0, count - 1)
            };
            int vertices = checked(segments * 4), indexCount = checked(segments * 6);
            RenderSceneBudget.Mesh(Math.Max(vertices, 1), indexCount, budget);
            budget.ValidateInput(checked(vertices * (32L + 36L) + indexCount * 4L));
            var colors = lineMaterial.vertexColors ? input.getAttribute("color") : null;
            var distances = input.getAttribute("lineDistance");
            if (colors is not null && (colors.count != positions.count || colors.itemSize is not (3 or 4)))
                throw new RenderContractException("THREE_LINE_ATTRIBUTE", "Line 'color' requires one RGB item per position.");
            if (distances is not null && (distances.count != positions.count || distances.itemSize != 1))
                throw new RenderContractException("THREE_LINE_ATTRIBUTE", "Line 'lineDistance' requires one value per position.");

            var here = new float[vertices * 3];
            var other = new float[vertices * 3];
            var info = new float[vertices * 3];
            var tint = lineMaterial.vertexColors ? new float[vertices * 3] : null;
            var normals = new float[vertices * 3];
            var uv = new float[vertices * 2];
            var indices = new int[indexCount];
            float total = 0;
            for (int s = 0; s < segments; s++)
            {
                int i0 = Mode == LineMode.Segments ? 2 * s : s, i1 = Mode == LineMode.Segments ? 2 * s + 1 : (s + 1) % count;
                int a = order is null ? i0 : (int)order[i0], b = order is null ? i1 : (int)order[i1];
                if ((uint)a >= positions.count || (uint)b >= positions.count)
                    throw new RenderContractException("THREE_LINE_INDEX", "A line index refers outside the position attribute.");
                float da = distances?.array[a] ?? 0, db = distances?.array[b] ?? 0;
                if (Mode == LineMode.Loop && i1 == 0)
                {
                    // The closing segment continues from the last distance.
                    da = distances?.array[a] ?? 0;
                    db = da + N.Vector3.Distance(Point(positions, a), Point(positions, b));
                }
                total = Math.Max(total, db);
                for (int corner = 0; corner < 4; corner++)
                {
                    int v = s * 4 + corner;
                    bool end = corner >= 2;
                    int self = end ? b : a, far = end ? a : b;
                    Array.Copy(positions.array, self * 3, here, v * 3, 3);
                    Array.Copy(positions.array, far * 3, other, v * 3, 3);
                    info[v * 3] = (corner & 1) == 0 ? 1 : -1;
                    info[v * 3 + 1] = end ? 1 : 0;
                    info[v * 3 + 2] = end ? db : da;
                    normals[v * 3 + 2] = 1;
                    uv[v * 2] = end ? 1 : 0;
                    uv[v * 2 + 1] = corner & 1;
                    if (tint is not null)
                    {
                        if (colors is null) tint.AsSpan(v * 3, 3).Fill(1);
                        else Array.Copy(colors.array, self * colors.itemSize, tint, v * 3, 3);
                    }
                }
                int k = s * 6, o = s * 4;
                (indices[k], indices[k + 1], indices[k + 2], indices[k + 3], indices[k + 4], indices[k + 5]) = (o, o + 2, o + 1, o + 1, o + 2, o + 3);
            }
            var result = new BufferGeometry();
            result.setAttribute("position", new Float32BufferAttribute(here, 3))
                .setAttribute("normal", new Float32BufferAttribute(normals, 3))
                .setAttribute("uv", new Float32BufferAttribute(uv, 2))
                .setAttribute("lineOther", new Float32BufferAttribute(other, 3))
                .setAttribute("lineInfo", new Float32BufferAttribute(info, 3));
            if (tint is not null) result.setAttribute("lineTint", new Float32BufferAttribute(tint, 3));
            result.setIndex(indices);
            snapshot = input.AttributeInputs.Values.Select(attribute => (attribute, attribute.Version)).ToArray();
            (source, revision, expanded) = (input, input.Revision, result);
            return result;
        }
    }

    public sealed partial class Raycaster
    {
        /// <summary>Hits every segment whose closest approach to the ray is within threshold (world units).</summary>
        private static void IntersectLine(Line line, N.Vector3 origin, N.Vector3 direction, double near, double far, float threshold,
            List<RaycastIntersection> hits)
        {
            if (!float.IsFinite(threshold) || threshold < 0)
                throw new RenderContractException("THREE_RAYCAST_THRESHOLD", "Raycaster.params.Line.threshold must be finite and nonnegative.");
            var positions = line.geometry.attributes.position;
            var order = line.geometry.RayIndices;
            int count = order?.Length ?? positions.count;
            int segments = line.Mode switch { LineMode.Segments => count / 2, LineMode.Loop => count >= 2 ? count : 0, _ => Math.Max(0, count - 1) };
            var world = line.World;
            for (int s = 0; s < segments; s++)
            {
                int i0 = line.Mode == LineMode.Segments ? 2 * s : s, i1 = line.Mode == LineMode.Segments ? 2 * s + 1 : (s + 1) % count;
                int a = order is null ? i0 : (int)order[i0], b = order is null ? i1 : (int)order[i1];
                if ((uint)a >= positions.count || (uint)b >= positions.count)
                    throw new RenderContractException("THREE_RAYCAST_GEOMETRY", "A line index references a position outside the geometry.");
                var p0 = N.Vector3.Transform(positions.XYZ(a), world);
                var u = N.Vector3.Transform(positions.XYZ(b), world) - p0;
                var w0 = origin - p0;
                // Closest points of the ray o + t·d (|d| = 1) and the segment p0 + s·u, s in [0, 1].
                float bu = N.Vector3.Dot(direction, u), cu = N.Vector3.Dot(u, u), dw = N.Vector3.Dot(direction, w0), ew = N.Vector3.Dot(u, w0);
                float denominator = cu - bu * bu;
                float along = denominator > 1e-12f ? Math.Clamp((ew - bu * dw) / denominator, 0, 1) : 0;
                float t = Math.Max(0, along * bu - dw);
                if (t < near || t > far) continue;
                var onRay = origin + direction * t;
                var onSegment = p0 + u * along;
                float gap = N.Vector3.Distance(onRay, onSegment);
                if (gap > threshold) continue;
                hits.Add(new(t, new Vector3().set(onSegment), null, null, line, null, null) { index = a, distanceToRay = gap });
            }
        }
    }

    /// <summary>Independent segments: vertices (0,1), (2,3), ...</summary>
    public class LineSegments(BufferGeometry geometry, Material? material = null) : Line(geometry, material)
    {
        internal override LineMode Mode => LineMode.Segments;
        public bool isLineSegments => true;
    }

    /// <summary>A closed polyline: the last vertex connects back to the first.</summary>
    public sealed class LineLoop(BufferGeometry geometry, Material? material = null) : Line(geometry, material)
    {
        internal override LineMode Mode => LineMode.Loop;
        public bool isLineLoop => true;
    }

    public partial class BufferGeometry
    {
        /// <summary>Replaces 'position' with the given points (z = 0 for Vector2).</summary>
        public BufferGeometry setFromPoints(IReadOnlyList<Vector3> points)
        {
            ArgumentNullException.ThrowIfNull(points);
            var values = new float[points.Count * 3];
            for (int i = 0; i < points.Count; i++)
                (values[i * 3], values[i * 3 + 1], values[i * 3 + 2]) = (ToFloat(points[i].x), ToFloat(points[i].y), ToFloat(points[i].z));
            return setAttribute("position", new Float32BufferAttribute(values, 3));
        }

        public BufferGeometry setFromPoints(IReadOnlyList<Vector2> points)
        {
            ArgumentNullException.ThrowIfNull(points);
            var values = new float[points.Count * 3];
            for (int i = 0; i < points.Count; i++)
                (values[i * 3], values[i * 3 + 1]) = (ToFloat(points[i].x), ToFloat(points[i].y));
            return setAttribute("position", new Float32BufferAttribute(values, 3));
        }

        internal static N.Vector3 Corner(float[] positions, int i) => new(positions[i * 3], positions[i * 3 + 1], positions[i * 3 + 2]);

        internal int[] TriangleOrder()
        {
            var positions = attributes.position;
            if (RayIndices is { } index) return index.Select(i => checked((int)i)).ToArray();
            return Enumerable.Range(0, positions.count - positions.count % 3).ToArray();
        }
    }

    /// <summary>Segments along the edges whose two faces meet at more than thresholdAngle degrees (and along open borders).</summary>
    public sealed class EdgesGeometry : BufferGeometry
    {
        public EdgesGeometry(BufferGeometry geometry, double thresholdAngle = 1)
        {
            ArgumentNullException.ThrowIfNull(geometry);
            if (!double.IsFinite(thresholdAngle)) throw new RenderContractException("THREE_EDGES_ANGLE", "EdgesGeometry requires a finite thresholdAngle.");
            var p = geometry.attributes.position.array;
            var order = geometry.TriangleOrder();
            double limit = Math.Cos(thresholdAngle * Math.PI / 180);
            // Weld vertices by position so split corners (hard normals) still share edges.
            var weld = new Dictionary<(long, long, long), int>();
            int Key(int vertex)
            {
                var c = Corner(p, vertex);
                var key = ((long)Math.Round(c.X * 1e4), (long)Math.Round(c.Y * 1e4), (long)Math.Round(c.Z * 1e4));
                if (!weld.TryGetValue(key, out int id)) weld.Add(key, id = weld.Count);
                return id;
            }
            var edges = new Dictionary<(int, int), (int A, int B, N.Vector3 Normal, int Faces, bool Keep)>();
            for (int t = 0; t + 2 < order.Length; t += 3)
            {
                int[] v = [order[t], order[t + 1], order[t + 2]];
                var normal = N.Vector3.Cross(Corner(p, v[1]) - Corner(p, v[0]), Corner(p, v[2]) - Corner(p, v[0]));
                if (normal.LengthSquared() == 0) continue;
                normal = N.Vector3.Normalize(normal);
                int[] k = [Key(v[0]), Key(v[1]), Key(v[2])];
                for (int e = 0; e < 3; e++)
                {
                    int ka = k[e], kb = k[(e + 1) % 3];
                    if (ka == kb) continue;
                    var id = ka < kb ? (ka, kb) : (kb, ka);
                    if (edges.TryGetValue(id, out var edge))
                        edges[id] = edge with { Faces = edge.Faces + 1, Keep = edge.Keep || N.Vector3.Dot(edge.Normal, normal) <= limit };
                    else edges.Add(id, (v[e], v[(e + 1) % 3], normal, 1, false));
                }
            }
            var values = new List<float>();
            foreach (var edge in edges.Values)
                if (edge.Keep || edge.Faces == 1)
                {
                    values.AddRange(p.AsSpan(edge.A * 3, 3).ToArray());
                    values.AddRange(p.AsSpan(edge.B * 3, 3).ToArray());
                }
            setAttribute("position", new Float32BufferAttribute(values.ToArray(), 3));
        }
    }

    /// <summary>One segment per distinct triangle edge.</summary>
    public sealed class WireframeGeometry : BufferGeometry
    {
        public WireframeGeometry(BufferGeometry geometry)
        {
            ArgumentNullException.ThrowIfNull(geometry);
            setAttribute("position", new Float32BufferAttribute(Edges(geometry), 3));
        }

        internal static float[] Edges(BufferGeometry geometry)
        {
            var p = geometry.attributes.position.array;
            var order = geometry.TriangleOrder();
            var seen = new HashSet<(int, int)>();
            var values = new List<float>(order.Length * 6);
            for (int t = 0; t + 2 < order.Length; t += 3)
                for (int e = 0; e < 3; e++)
                {
                    int a = order[t + e], b = order[t + (e + 1) % 3];
                    if (!seen.Add(a < b ? (a, b) : (b, a))) continue;
                    values.AddRange(p.AsSpan(a * 3, 3).ToArray());
                    values.AddRange(p.AsSpan(b * 3, 3).ToArray());
                }
            return values.ToArray();
        }
    }

    /// <summary>Red, green and blue segments along +X, +Y and +Z.</summary>
    public sealed class AxesHelper : LineSegments
    {
        public AxesHelper(double size = 1) : base(Build(size), new LineBasicMaterial(new() { vertexColors = true })) { }

        private static BufferGeometry Build(double size)
        {
            float s = ToFloat(size);
            var geometry = new BufferGeometry();
            geometry.setAttribute("position", new Float32BufferAttribute(new float[] { 0, 0, 0, s, 0, 0, 0, 0, 0, 0, s, 0, 0, 0, 0, 0, 0, s }, 3));
            var r = new Color(1, 0, 0).value; var g = new Color(0, 1, 0).value; var b = new Color(0, 0, 1).value;
            geometry.setAttribute("color", new Float32BufferAttribute(new[] { r, r, g, g, b, b }.SelectMany(c => new[] { c.X, c.Y, c.Z }).ToArray(), 3));
            return geometry;
        }
    }

    /// <summary>A square grid on the XZ plane; the center lines use color1.</summary>
    public sealed class GridHelper : LineSegments
    {
        public GridHelper(double size = 10, int divisions = 10, Color? color1 = null, Color? color2 = null)
            : base(Build(size, divisions, color1 ?? new Color(0x444444), color2 ?? new Color(0x888888)), new LineBasicMaterial(new() { vertexColors = true })) { }

        public GridHelper(double size, int divisions, int color1, int color2) : this(size, divisions, new Color(color1), new Color(color2)) { }

        private static BufferGeometry Build(double size, int divisions, Color center, Color grid)
        {
            if (divisions < 1 || !double.IsFinite(size)) throw new RenderContractException("THREE_GRID_HELPER", "GridHelper requires a finite size and divisions ≥ 1.");
            float half = ToFloat(size / 2), step = ToFloat(size / divisions);
            var positions = new List<float>();
            var colors = new List<N.Vector3>();
            for (int i = 0; i <= divisions; i++)
            {
                float k = -half + i * step;
                positions.AddRange([-half, 0, k, half, 0, k, k, 0, -half, k, 0, half]);
                var c = i * 2 == divisions ? center.value : grid.value;
                colors.AddRange([c, c, c, c]);
            }
            var geometry = new BufferGeometry();
            geometry.setAttribute("position", new Float32BufferAttribute(positions.ToArray(), 3));
            geometry.setAttribute("color", new Float32BufferAttribute(colors.SelectMany(c => new[] { c.X, c.Y, c.Z }).ToArray(), 3));
            return geometry;
        }
    }

    /// <summary>The 12 edges of an object's world bounding box. Call update() after the object moves.</summary>
    public sealed class BoxHelper : LineSegments
    {
        private Object3D? target;

        public BoxHelper(Object3D? @object = null, Color? color = null)
            : base(Empty(), new LineBasicMaterial(new() { color = color ?? new Color(0xffff00) }))
        {
            target = @object;
            update();
        }

        public BoxHelper(Object3D? @object, int color) : this(@object, new Color(color)) { }

        public BoxHelper setFromObject(Object3D @object)
        {
            target = @object;
            update();
            return this;
        }

        public void update()
        {
            var values = geometry.attributes.position.array;
            if (target is null) { Array.Clear(values); geometry.attributes.position.needsUpdate = true; return; }
            var box = new Box3().setFromObject(target);
            if (box.isEmpty()) { Array.Clear(values); geometry.attributes.position.needsUpdate = true; return; }
            var min = box.min; var max = box.max;
            float[] x = [ToFloat(min.x), ToFloat(max.x)], y = [ToFloat(min.y), ToFloat(max.y)], z = [ToFloat(min.z), ToFloat(max.z)];
            int n = 0;
            void Put(int i, int j, int k) { values[n++] = x[i]; values[n++] = y[j]; values[n++] = z[k]; }
            for (int a = 0; a < 2; a++)
                for (int b = 0; b < 2; b++)
                {
                    Put(0, a, b); Put(1, a, b);
                    Put(a, 0, b); Put(a, 1, b);
                    Put(a, b, 0); Put(a, b, 1);
                }
            geometry.attributes.position.needsUpdate = true;
        }

        private static BufferGeometry Empty()
        {
            var geometry = new BufferGeometry();
            geometry.setAttribute("position", new Float32BufferAttribute(new float[24 * 3], 3));
            return geometry;
        }
    }
}
