using System.Numerics;
using Engine.Rendering;

namespace Engine.Assets;

public static partial class PrimitiveFactory
{
    /// <summary>Icosahedron with flat faces at detail 0 and radial normals on subdivided faces.</summary>
    public static PrimitiveAsset Icosahedron(string id, float radius = 1, int detail = 0)
    {
        float t = (1 + MathF.Sqrt(5)) * .5f;
        return Polyhedron(id, PrimitiveKind.Icosahedron, radius, detail,
            [new(-1,t,0), new(1,t,0), new(-1,-t,0), new(1,-t,0),
             new(0,-1,t), new(0,1,t), new(0,-1,-t), new(0,1,-t),
             new(t,0,-1), new(t,0,1), new(-t,0,-1), new(-t,0,1)],
            [0,11,5, 0,5,1, 0,1,7, 0,7,10, 0,10,11, 1,5,9, 5,11,4, 11,10,2, 10,7,6, 7,1,8,
             3,9,4, 3,4,2, 3,2,6, 3,6,8, 3,8,9, 4,9,5, 2,4,11, 6,2,10, 8,6,7, 9,8,1]);
    }

    /// <summary>Octahedron centered at the origin.</summary>
    public static PrimitiveAsset Octahedron(string id, float radius = 1, int detail = 0)
        => Polyhedron(id, PrimitiveKind.Octahedron, radius, detail,
            [Vector3.UnitX, -Vector3.UnitX, Vector3.UnitY, -Vector3.UnitY, Vector3.UnitZ, -Vector3.UnitZ],
            [0,2,4, 0,4,3, 0,3,5, 0,5,2, 1,2,5, 1,5,3, 1,3,4, 1,4,2]);

    /// <summary>Tetrahedron centered at the origin.</summary>
    public static PrimitiveAsset Tetrahedron(string id, float radius = 1, int detail = 0)
        => Polyhedron(id, PrimitiveKind.Tetrahedron, radius, detail,
            [new(1,1,1), new(-1,-1,1), new(-1,1,-1), new(1,-1,-1)], [2,1,0, 0,3,2, 1,3,0, 2,3,1]);

    /// <summary>Dodecahedron centered at the origin.</summary>
    public static PrimitiveAsset Dodecahedron(string id, float radius = 1, int detail = 0)
    {
        float t = (1 + MathF.Sqrt(5)) * .5f, r = 1 / t;
        return Polyhedron(id, PrimitiveKind.Dodecahedron, radius, detail,
            [new(-1,-1,-1),new(-1,-1,1),new(-1,1,-1),new(-1,1,1),new(1,-1,-1),new(1,-1,1),new(1,1,-1),new(1,1,1),
             new(0,-r,-t),new(0,-r,t),new(0,r,-t),new(0,r,t),new(-r,-t,0),new(-r,t,0),new(r,-t,0),new(r,t,0),
             new(-t,0,-r),new(t,0,-r),new(-t,0,r),new(t,0,r)],
            [3,11,7, 3,7,15, 3,15,13, 7,19,17, 7,17,6, 7,6,15, 17,4,8, 17,8,10, 17,10,6,
             8,0,16, 8,16,2, 8,2,10, 0,12,1, 0,1,18, 0,18,16, 6,10,2, 6,2,13, 6,13,15,
             2,16,18, 2,18,3, 2,3,13, 18,1,9, 18,9,11, 18,11,3, 4,14,12, 4,12,0, 4,0,8,
             11,9,5, 11,5,19, 11,19,7, 19,5,14, 19,14,4, 19,4,17, 1,12,14, 1,14,5, 1,5,9]);
    }

    private static PrimitiveAsset Polyhedron(string id, PrimitiveKind kind, float radius, int detail, Vector3[] corners, int[] faces)
    {
        CheckDimension(kind, radius, nameof(radius));
        decimal count = faces.Length * (detail + 1m) * (detail + 1m);
        CheckSurface(kind, count, count, detail >= 0);
        int columns = detail + 1, next = 0;
        var vertices = new ForwardVertex[(int)count];
        var indices = new uint[vertices.Length];
        for (int face = 0; face < faces.Length; face += 3)
        {
            Vector3 a = corners[faces[face]], b = corners[faces[face + 1]], c = corners[faces[face + 2]];
            for (int row = 0; row < columns; row++)
            for (int col = 0; col < columns - row; col++)
            {
                Vector3 left = Point(row, col), right = Point(row, col + 1), lower = Point(row + 1, col);
                Face(right, lower, left);
                if (col < columns - row - 1) Face(right, Point(row + 1, col + 1), lower);
            }

            Vector3 Point(int row, int col)
            {
                float u = (float)row / columns;
                Vector3 left = Vector3.Lerp(a, c, u);
                return row == columns ? c : Vector3.Lerp(left, Vector3.Lerp(b, c, u), (float)col / (columns - row));
            }
        }
        return new(id, kind, default, vertices, indices);

        void Face(Vector3 a, Vector3 b, Vector3 c)
        {
            a = Vector3.Normalize(a);
            b = Vector3.Normalize(b);
            c = Vector3.Normalize(c);
            Vector3 faceNormal = Vector3.Normalize(Vector3.Cross(b - a, c - a));
            float azimuth = MathF.Atan2(a.Z + b.Z + c.Z, -a.X - b.X - c.X);
            float u0 = Longitude(a, azimuth), u1 = Longitude(b, azimuth), u2 = Longitude(c, azimuth);
            bool seam = MathF.Max(u0, MathF.Max(u1, u2)) > .9f && MathF.Min(u0, MathF.Min(u1, u2)) < .1f;
            Add(a, u0);
            Add(b, u1);
            Add(c, u2);

            void Add(Vector3 n, float u)
            {
                if (seam && u < .2f) u += 1;
                float v = MathF.Atan2(-n.Y, MathF.Sqrt(n.X * n.X + n.Z * n.Z)) / MathF.PI + .5f;
                vertices[next] = new(n * radius, detail == 0 ? faceNormal : n, new(u, v));
                indices[next] = (uint)next;
                next++;
            }
        }

        static float Longitude(Vector3 n, float azimuth)
        {
            if (n.X == 0 && n.Z == 0) return azimuth / MathF.Tau + .5f;
            float u = MathF.Atan2(n.Z, -n.X) / MathF.Tau + .5f;
            return azimuth < 0 && u == 1 ? 0 : u;
        }
    }
}
