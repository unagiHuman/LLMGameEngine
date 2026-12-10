using Engine.Rendering;
using System.Text;
using N = System.Numerics;
using THREE = Engine.Three.THREE;

namespace Engine.Three.Addons;

/// <summary>
/// A font for TextGeometry. Glyph outlines come from the TrueType font bundled with the engine (Lato Regular);
/// quadratic outline curves are flattened to straight segments.
/// </summary>
public sealed class Font
{
    private readonly THREE.TrueTypeFont face;
    internal Font(THREE.TrueTypeFont face) => this.face = face;

    public string family => "Lato";

    /// <summary>
    /// One Shape per filled region of the text, in the XY plane with the first baseline at y = 0 and size the em
    /// height. Lines break at '\n'; glyph advances are used without kerning.
    /// </summary>
    public THREE.Shape[] generateShapes(string text, double size = 100) => Shapes(text, size, 12);

    internal THREE.Shape[] Shapes(string text, double size, int curveSegments)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (!double.IsFinite(size) || size <= 0)
            throw new RenderContractException("THREE_TEXT_SIZE", "TextGeometry/generateShapes: size must be a positive finite number.");
        float scale = (float)size / face.UnitsPerEm;
        float lineHeight = (face.Ascender - face.Descender) * scale;
        float tolerance = (float)size / (Math.Max(1, curveSegments) * 30f);
        var shapes = new List<THREE.Shape>();
        float x = 0, y = 0;
        foreach (var rune in text.EnumerateRunes())
        {
            if (rune.Value == '\n')
            {
                x = 0;
                y -= lineHeight;
                continue;
            }
            if (rune.Value == '\r') continue;
            int glyph = face.Glyph(rune.Value);
            if (glyph == 0 && Rune.IsWhiteSpace(rune)) glyph = face.Glyph(' ');
            else if (glyph == 0)
                throw new RenderContractException("THREE_TEXT_GLYPH",
                    $"TextGeometry: U+{rune.Value:X4} is not in the bundled Lato font (Latin, Greek and Cyrillic are).");
            var contours = new List<List<N.Vector2>>();
            face.Outline(glyph, N.Matrix3x2.CreateScale(scale) * N.Matrix3x2.CreateTranslation(x, y), contours, tolerance);
            AddGlyph(shapes, contours);
            x += face.Advance(glyph) * scale;
        }
        return shapes.ToArray();
    }

    /// <summary>Contours inside an even number of others are outlines; the rest are holes of their innermost outline.</summary>
    private static void AddGlyph(List<THREE.Shape> shapes, List<List<N.Vector2>> contours)
    {
        contours.RemoveAll(c => c.Count < 3 || Math.Abs(Triangulator.Area(c)) < 1e-12);
        int count = contours.Count;
        var depth = new int[count];
        var parent = new int[count];
        var area = contours.Select(c => Math.Abs(Triangulator.Area(c))).ToArray();
        for (int i = 0; i < count; i++)
        {
            parent[i] = -1;
            var probe = contours[i][0];
            for (int j = 0; j < count; j++)
            {
                if (i == j || area[j] <= area[i] || !Contains(contours[j], probe)) continue;
                depth[i]++;
                if (parent[i] < 0 || area[j] < area[parent[i]]) parent[i] = j;
            }
        }
        var outlines = new Dictionary<int, THREE.Shape>();
        for (int i = 0; i < count; i++)
            if (depth[i] % 2 == 0)
            {
                var shape = new THREE.Shape(Points(contours[i]));
                outlines[i] = shape;
                shapes.Add(shape);
            }
        for (int i = 0; i < count; i++)
            if (depth[i] % 2 == 1 && parent[i] >= 0 && outlines.TryGetValue(parent[i], out var owner))
                owner.holes.Add(new THREE.Path(Points(contours[i])));
    }

    private static THREE.Vector2[] Points(List<N.Vector2> contour) => contour.Select(p => new THREE.Vector2(p.X, p.Y)).ToArray();

    private static bool Contains(List<N.Vector2> polygon, N.Vector2 p)
    {
        bool inside = false;
        for (int i = 0, j = polygon.Count - 1; i < polygon.Count; j = i++)
        {
            N.Vector2 a = polygon[i], b = polygon[j];
            if (a.Y > p.Y != b.Y > p.Y && p.X < (b.X - a.X) * (p.Y - a.Y) / (b.Y - a.Y) + a.X) inside = !inside;
        }
        return inside;
    }
}

/// <summary>
/// Loads fonts for TextGeometry. Only the engine's bundled Lato Regular outlines are available: pass FontLoader.Lato.
/// Typeface JSON and game font files are rejected with THREE_FONT_UNSUPPORTED rather than replaced silently.
/// </summary>
public sealed class FontLoader
{
    /// <summary>The URL naming the bundled Lato Regular font.</summary>
    public const string Lato = "engine:fonts/Lato-Regular.ttf";

    public Font? load(string url, Action<Font>? onLoad = null, Action<object>? onProgress = null, Action<Exception>? onError = null)
    {
        ArgumentNullException.ThrowIfNull(url);
        if (url != Lato && !url.Equals("Lato", StringComparison.OrdinalIgnoreCase))
        {
            var error = new RenderContractException("THREE_FONT_UNSUPPORTED",
                $"FontLoader '{url}': typeface JSON and game font files are not loaded. " +
                "Use the bundled font: new FontLoader().load(FontLoader.Lato, font => ...).");
            if (onError is null) throw error;
            onError(error);
            return null;
        }
        var font = new Font(THREE.TrueTypeFont.Lato);
        onLoad?.Invoke(font);
        return font;
    }

    public Task<Font> loadAsync(string url)
    {
        try { return Task.FromResult(load(url)!); }
        catch (RenderContractException error) { return Task.FromException<Font>(error); }
    }
}

/// <summary>TextGeometry parameters: Three.js names and defaults (size 100, depth 50, bevel off).</summary>
public sealed class TextGeometryParameters : THREE.ExtrudeGeometryOptions
{
    public Font? font { get; set; }
    public double size { get; set; } = 100;

    public TextGeometryParameters()
    {
        depth = 50;
        bevelEnabled = false;
        bevelThickness = 10;
        bevelSize = 8;
    }
}

/// <summary>Text extruded from a Font's glyph outlines with ExtrudeGeometry.</summary>
public sealed class TextGeometry(string text, TextGeometryParameters parameters)
    : THREE.ExtrudeGeometry(Shapes(text, parameters), parameters)
{
    private static THREE.Shape[] Shapes(string text, TextGeometryParameters parameters)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        var font = parameters.font ?? throw new RenderContractException("THREE_TEXT_FONT",
            "TextGeometry needs parameters.font; load it with new FontLoader().load(FontLoader.Lato, font => ...).");
        return font.Shapes(text, parameters.size, Math.Max(1, (int)Math.Floor(parameters.curveSegments)));
    }
}
