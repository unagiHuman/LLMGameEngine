using System.Security.Cryptography;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Engine.Rendering;

namespace Engine.Assets;

/// <summary>World-space em size, depth and optional bevel for a shaped horizontal title.</summary>
public sealed record TextExtrudeOptions(string FontFamily = "Arial", float Size = 1, float Depth = .2f,
    float BevelSize = 0, float BevelThickness = 0, int BevelSegments = 3, int CurveSegments = 8);

public static unsafe partial class WindowsTextRasterizer
{
    private const float OutlineEm = 100;
    private const int MaximumOutlinePoints = 4096;
    private static readonly Guid SimplifiedGeometrySinkId = new("2cd9069e-12e2-11dc-9fed-001143a055f9");

    /// <summary>Shape installed Windows font glyphs and extrude the outlines in XY along +Z. Origin is the layout's baseline.</summary>
    public static ForwardMesh Extrude(string id, string text, TextExtrudeOptions? options = null, RenderBudgetPolicy? budget = null)
    {
        options ??= new();
        if (!TextAsset.ValidString(id, 128, false) || string.IsNullOrWhiteSpace(id))
            throw new TextAssetException("TEXT_EXTRUDE_ID");
        if (!TextAsset.ValidString(text, 128, false) || string.IsNullOrWhiteSpace(text))
            throw new TextAssetException("TEXT_EXTRUDE_STRING", "Supply a single line of up to 128 UTF-16 code units.");
        if (!TextAsset.ValidString(options.FontFamily, 128, false) || string.IsNullOrWhiteSpace(options.FontFamily) ||
            !float.IsFinite(options.Size) || options.Size is < .0001f or > 10000 ||
            !float.IsFinite(options.Depth) || options.Depth is < .0001f or > 10000 ||
            !float.IsFinite(options.BevelSize) || options.BevelSize < 0 || options.BevelSize > options.Size * .1f ||
            !float.IsFinite(options.BevelThickness) || options.BevelThickness < 0 || options.BevelThickness > options.Size * .1f ||
            (options.BevelSize > 0) != (options.BevelThickness > 0) ||
            options.BevelSegments is < 1 or > 8 || options.CurveSegments is < 2 or > 24)
            throw new TextAssetException("TEXT_EXTRUDE_OPTIONS");
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("TEXT_COOK_WINDOWS");

        var context = new OutlineContext(id, options, budget);
        nint factory = 0, collection = 0, format = 0, layout = 0;
        try
        {
            Guid iid = Factory2Id;
            Check(CreateFactory(0, &iid, &factory)); Own(factory);
            Check(((delegate* unmanaged[Stdcall]<nint, nint*, int, int>)Table(factory)[3])(factory, &collection, 0)); Own(collection);
            fixed (char* family = options.FontFamily, locale = "en-US")
            {
                uint index = 0; int exists = 0;
                Check(((delegate* unmanaged[Stdcall]<nint, char*, uint*, int*, int>)Table(collection)[5])(collection, family, &index, &exists));
                if (exists == 0) throw new TextAssetException("TEXT_FONT_FAMILY_NOT_FOUND", options.FontFamily);
                Check(((delegate* unmanaged[Stdcall]<nint, char*, nint, uint, uint, uint, float, char*, nint*, int>)Table(factory)[15])(
                    factory, family, collection, 400, 0, 5, OutlineEm, locale, &format));
            }
            Own(format);
            Check(((delegate* unmanaged[Stdcall]<nint, uint, int>)Table(format)[5])(format, 1));
            fixed (char* content = text)
                Check(((delegate* unmanaged[Stdcall]<nint, char*, uint, nint, float, float, nint*, int>)Table(factory)[18])(
                    factory, content, (uint)text.Length, format, 40000, 800, &layout));
            Own(layout);
            DrawLayout(layout, context, 0, 0, &DrawOutlines);
        }
        finally { Close(layout); Close(format); Close(collection); Close(factory); }
        return context.Build();
    }

    private sealed class OutlineContext(string id, TextExtrudeOptions options, RenderBudgetPolicy? budget) : LayoutDrawContext
    {
        private readonly List<ForwardVertex> vertices = [];
        private readonly List<uint> indices = [];
        private float? baseline;
        internal readonly int CurveSegments = options.CurveSegments;
        internal int Points;

        internal void AddGlyph(OutlineSinkContext glyph, float x, float y)
        {
            baseline ??= y;
            if (y != baseline.Value) throw new TextAssetException("TEXT_EXTRUDE_STRING", "Supply a single horizontal line.");
            var rings = glyph.Rings;
            int count = rings.Count;
            if (count == 0) return;
            var areas = rings.Select(SignedArea).ToArray();
            var parents = new int[count];
            var winding = new int[count];
            System.Array.Fill(parents, -1);
            foreach (int i in Enumerable.Range(0, count).OrderByDescending(i => Math.Abs(areas[i])))
            {
                for (int j = 0; j < count; j++)
                    if (Math.Abs(areas[j]) > Math.Abs(areas[i]) &&
                        (parents[i] < 0 || Math.Abs(areas[j]) < Math.Abs(areas[parents[i]])) &&
                        Contains(rings[j], rings[i][0]))
                        parents[i] = j;
                int outside = parents[i] < 0 ? 0 : winding[parents[i]];
                winding[i] = glyph.Winding ? outside + Math.Sign(areas[i]) : 1 - outside;
            }

            int Outside(int i) => parents[i] < 0 ? 0 : winding[parents[i]];
            for (int i = 0; i < count; i++)
            {
                if (Outside(i) != 0 || winding[i] == 0) continue;
                var holes = new List<IReadOnlyList<Vector2>>();
                for (int j = 0; j < count; j++)
                {
                    if (winding[j] != 0 || Outside(j) == 0) continue;
                    int owner = parents[j];
                    while (Outside(owner) != 0) owner = parents[owner];
                    if (owner == i) holes.Add(rings[j]);
                }

                PrimitiveAsset part;
                try
                {
                    // Extrude in normalized em units, then position and scale the completed geometry.
                    part = PrimitiveFactory.Extrude(id, rings[i], holes, options.Depth / options.Size,
                        options.BevelSize > 0, options.BevelThickness / options.Size,
                        options.BevelSize / options.Size, options.BevelSegments);
                }
                catch (AssetImportException error) { throw new TextAssetException("TEXT_EXTRUDE_GEOMETRY", error.Message); }
                long vertexCount = (long)vertices.Count + part.VertexCount, indexCount = (long)indices.Count + part.IndexCount;
                if (vertexCount > 65536 || indexCount > 196608)
                    throw new TextAssetException("TEXT_EXTRUDE_MESH_CAPACITY");
                budget?.ValidateInput(vertexCount * 32 + indexCount * 4);
                var mesh = part.Mesh;
                uint offset = (uint)vertices.Count;
                Vector3 translation = new(x / OutlineEm * options.Size, 0, 0);
                foreach (var source in mesh.Vertices)
                {
                    var vertex = source;
                    vertex.Position = translation + options.Size * source.Position;
                    vertices.Add(vertex);
                }
                foreach (uint index in mesh.Indices) indices.Add(offset + index);
            }
        }

        internal ForwardMesh Build()
        {
            if (vertices.Count == 0)
                throw new TextAssetException("TEXT_EXTRUDE_EMPTY", "The selected text contains no drawable glyph outlines.");
            var vertexData = vertices.ToArray();
            var indexData = indices.ToArray();
            using var hash = IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
            hash.AppendData(MemoryMarshal.AsBytes(vertexData.AsSpan()));
            hash.AppendData(MemoryMarshal.AsBytes(indexData.AsSpan()));
            var mesh = new ForwardMesh(id, vertexData, indexData, Convert.ToHexStringLower(hash.GetHashAndReset()), "WindowsTextRasterizer.Extrude");
            mesh.Validate(budget);
            return mesh;
        }

        private static double SignedArea(List<Vector2> ring)
        {
            double twice = 0;
            for (int i = 0; i < ring.Count; i++)
            {
                Vector2 p = ring[i], q = ring[(i + 1) % ring.Count];
                twice += (double)p.X * q.Y - (double)p.Y * q.X;
            }
            return twice;
        }

        private static bool Contains(List<Vector2> ring, Vector2 p)
        {
            bool inside = false;
            for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++)
            {
                Vector2 a = ring[i], b = ring[j];
                if ((a.Y > p.Y) != (b.Y > p.Y) && p.X < a.X + (b.X - a.X) * (p.Y - a.Y) / (b.Y - a.Y))
                    inside = !inside;
            }
            return inside;
        }
    }

    private sealed class OutlineSinkContext(OutlineContext target)
    {
        internal readonly List<List<Vector2>> Rings = [];
        internal List<Vector2>? Ring;
        internal bool Winding = true;
        internal int Segments => target.CurveSegments;
        internal Exception? Error;
        internal void Add(Vector2 raw)
        {
            var point = new Vector2(raw.X, -raw.Y) / OutlineEm;
            if (!float.IsFinite(point.X) || !float.IsFinite(point.Y) || Ring is null)
                throw new TextAssetException("TEXT_EXTRUDE_GEOMETRY");
            if (Ring.Count != 0 && Ring[^1] == point) return;
            if (++target.Points > MaximumOutlinePoints) throw new TextAssetException("TEXT_EXTRUDE_OUTLINE_CAPACITY");
            Ring.Add(point);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct OutlineSink { internal nint* Vtable; internal nint Context; internal int References; }
    [StructLayout(LayoutKind.Sequential)]
    private struct Cubic { internal Vector2 Control1, Control2, End; }
    [StructLayout(LayoutKind.Sequential)]
    private struct GlyphOffset { internal float Advance, Ascender; }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int DrawOutlines(Renderer* self, nint _, float x, float y, uint measuring, GlyphRun* run, nint description, nint effect)
    {
        var context = (OutlineContext)GCHandle.FromIntPtr(self->Context).Target!;
        try
        {
            if (run == null || run->Count > 256 || run->Sideways != 0 || run->FontFace == 0 ||
                run->Indices == 0 || run->Advances == 0 || !float.IsFinite(x) || !float.IsFinite(y))
                throw new TextAssetException("TEXT_EXTRUDE_GLYPH_RUN");
            var glyph = new OutlineSinkContext(context);
            var handle = GCHandle.Alloc(glyph);
            try
            {
                nint* vtable = stackalloc nint[10]
                {
                    (nint)(delegate* unmanaged[Stdcall]<OutlineSink*, Guid*, nint*, int>)&SinkQuery,
                    (nint)(delegate* unmanaged[Stdcall]<OutlineSink*, uint>)&SinkAddRef,
                    (nint)(delegate* unmanaged[Stdcall]<OutlineSink*, uint>)&SinkRelease,
                    (nint)(delegate* unmanaged[Stdcall]<OutlineSink*, uint, void>)&SinkFillMode,
                    (nint)(delegate* unmanaged[Stdcall]<OutlineSink*, uint, void>)&SinkSegmentFlags,
                    (nint)(delegate* unmanaged[Stdcall]<OutlineSink*, Vector2, uint, void>)&SinkBegin,
                    (nint)(delegate* unmanaged[Stdcall]<OutlineSink*, Vector2*, uint, void>)&SinkLines,
                    (nint)(delegate* unmanaged[Stdcall]<OutlineSink*, Cubic*, uint, void>)&SinkBeziers,
                    (nint)(delegate* unmanaged[Stdcall]<OutlineSink*, uint, void>)&SinkEnd,
                    (nint)(delegate* unmanaged[Stdcall]<OutlineSink*, int>)&SinkClose
                };
                var sink = new OutlineSink { Vtable = vtable, Context = GCHandle.ToIntPtr(handle), References = 1 };
                var outline = (delegate* unmanaged[Stdcall]<nint, float, ushort*, float*, GlyphOffset*, uint, int, int, OutlineSink*, int>)Table(run->FontFace)[14];
                int rtl = (int)(run->BidiLevel & 1);
                for (int i = 0; i < run->Count; i++)
                {
                    glyph.Rings.Clear();
                    glyph.Winding = true;
                    var indices = (ushort*)run->Indices;
                    var advances = (float*)run->Advances;
                    var offsets = (GlyphOffset*)run->Offsets;
                    if (indices[i] == 0) throw new TextAssetException("TEXT_EXTRUDE_GLYPH_MISSING");
                    int result = outline(run->FontFace, run->FontEmSize, indices + i, advances + i,
                        offsets == null ? null : offsets + i, 1, 0, rtl, &sink);
                    if (glyph.Error is not null) throw glyph.Error;
                    Check(result);
                    if (sink.References != 1 || glyph.Ring is not null) throw new TextAssetException("TEXT_CALLBACK_REFERENCE_BALANCE");
                    context.AddGlyph(glyph, x, y);
                    x += rtl == 0 ? advances[i] : -advances[i];
                }
            }
            finally { handle.Free(); }
            return 0;
        }
        catch (Exception error) { context.Error ??= error; return unchecked((int)0x80004005); }
    }

    private static OutlineSinkContext SinkContext(OutlineSink* self) => (OutlineSinkContext)GCHandle.FromIntPtr(self->Context).Target!;
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int SinkQuery(OutlineSink* self, Guid* iid, nint* output)
    {
        if (iid == null || output == null) return unchecked((int)0x80004003);
        *output = 0;
        if (*iid != UnknownId && *iid != SimplifiedGeometrySinkId) return unchecked((int)0x80004002);
        Interlocked.Increment(ref self->References);
        *output = (nint)self;
        return 0;
    }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint SinkAddRef(OutlineSink* self) => (uint)Interlocked.Increment(ref self->References);
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static uint SinkRelease(OutlineSink* self) => (uint)Interlocked.Decrement(ref self->References);
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static void SinkFillMode(OutlineSink* self, uint mode) => SinkContext(self).Winding = mode == 1;
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static void SinkSegmentFlags(OutlineSink* self, uint flags) { }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static void SinkBegin(OutlineSink* self, Vector2 point, uint mode)
    {
        var glyph = SinkContext(self);
        if (glyph.Error is not null) return;
        try
        {
            if (glyph.Ring is not null || mode != 0) throw new TextAssetException("TEXT_EXTRUDE_GEOMETRY");
            glyph.Ring = [];
            glyph.Add(point);
        }
        catch (Exception error) { glyph.Error = error; }
    }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static void SinkLines(OutlineSink* self, Vector2* points, uint count)
    {
        var glyph = SinkContext(self);
        if (glyph.Error is not null) return;
        try { for (int i = 0; i < count; i++) glyph.Add(points[i]); }
        catch (Exception error) { glyph.Error = error; }
    }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static void SinkBeziers(OutlineSink* self, Cubic* curves, uint count)
    {
        var glyph = SinkContext(self);
        if (glyph.Error is not null) return;
        try
        {
            for (int i = 0; i < count; i++)
            {
                Vector2 last = glyph.Ring![^1] * OutlineEm;
                var start = new Vector2(last.X, -last.Y);
                Cubic curve = curves[i];
                for (int j = 1; j <= glyph.Segments; j++)
                {
                    float t = (float)j / glyph.Segments, s = 1 - t;
                    glyph.Add(s * s * s * start + 3 * s * s * t * curve.Control1 +
                        3 * s * t * t * curve.Control2 + t * t * t * curve.End);
                }
            }
        }
        catch (Exception error) { glyph.Error = error; }
    }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static void SinkEnd(OutlineSink* self, uint end)
    {
        var glyph = SinkContext(self);
        if (glyph.Error is not null) return;
        try
        {
            var ring = glyph.Ring ?? throw new TextAssetException("TEXT_EXTRUDE_GEOMETRY");
            glyph.Ring = null;
            if (ring.Count > 1 && ring[0] == ring[^1]) ring.RemoveAt(ring.Count - 1);
            if (ring.Count >= 3) glyph.Rings.Add(ring);
        }
        catch (Exception error) { glyph.Error = error; }
    }
    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static int SinkClose(OutlineSink* self) => SinkContext(self).Error is null ? 0 : unchecked((int)0x80004005);
}
