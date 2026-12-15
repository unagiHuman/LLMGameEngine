using Engine.Rendering;
using N = System.Numerics;

namespace Engine.Three;

public static partial class THREE
{
    public sealed class SphereGeometry : BufferGeometry
    {
        public SphereGeometry(double radius = 1, double widthSegments = 32, double heightSegments = 16)
        {
            float r = ToFloat(radius);
            int width = Math.Max(3, FloorToInt(widthSegments)), height = Math.Max(2, FloorToInt(heightSegments));
            long vertices = checked((width + 1L) * (height + 1L));
            long indexCount = checked((long)width * (height - 1) * 6);
            RenderDeclarationBudget.Check(checked(vertices * 32 + indexCount * 4), InputLimit);
            var position = new float[checked((int)(vertices * 3))];
            var normal = new float[position.Length];
            var uv = new float[checked((int)(vertices * 2))];
            var index = new int[checked((int)indexCount)];
            int j = 0;
            for (int y = 0; y <= height; y++)
            for (int x = 0; x <= width; x++)
            {
                int i = y * (width + 1) + x;
                float u = (float)x / width, v = (float)y / height;
                var (sinPhi, cosPhi) = MathF.SinCos(u * MathF.Tau);
                var (sinTheta, cosTheta) = MathF.SinCos(v * MathF.PI);
                normal[i * 3] = -cosPhi * sinTheta;
                normal[i * 3 + 1] = cosTheta;
                normal[i * 3 + 2] = sinPhi * sinTheta;
                for (int component = 0; component < 3; component++)
                    position[i * 3 + component] = r * normal[i * 3 + component];
                uv[i * 2] = u + (y == 0 ? .5f / width : y == height ? -.5f / width : 0);
                uv[i * 2 + 1] = 1 - v;
                if (x == width || y == height) continue;
                int below = i + width + 1;
                if (y != 0) { index[j++] = i + 1; index[j++] = i; index[j++] = below + 1; }
                if (y != height - 1) { index[j++] = i; index[j++] = below; index[j++] = below + 1; }
            }
            setAttribute("position", new Float32BufferAttribute(position, 3));
            setAttribute("normal", new Float32BufferAttribute(normal, 3));
            setAttribute("uv", new Float32BufferAttribute(uv, 2));
            setIndex(index);
        }
    }

    public sealed class IcosahedronGeometry : BufferGeometry
    {
        public IcosahedronGeometry(double radius = 1, double detail = 0)
        {
            float r = ToFloat(radius);
            int subdivisions = Math.Max(0, FloorToInt(detail));
            int divisions = checked(subdivisions + 1);
            long count = checked(60L * divisions * divisions);
            RenderDeclarationBudget.Check(checked(count * 32), InputLimit);
            var position = new float[checked((int)(count * 3))];
            var uv = new float[checked((int)(count * 2))];
            float golden = (1 + MathF.Sqrt(5)) / 2;
            var corners = new List<N.Vector3>(12);
            foreach (float x in new[] { -1f, 1f })
            foreach (float y in new[] { -golden, golden })
            {
                corners.Add(new(x, y, 0));
                corners.Add(new(0, x, y));
                corners.Add(new(y, 0, x));
            }
            int row = 0;
            for (int a = 0; a < corners.Count; a++)
            for (int b = a + 1; b < corners.Count; b++)
            for (int c = b + 1; c < corners.Count; c++)
            {
                var x = corners[a]; var y = corners[b]; var z = corners[c];
                if (N.Vector3.DistanceSquared(x, y) > 4.01f || N.Vector3.DistanceSquared(y, z) > 4.01f ||
                    N.Vector3.DistanceSquared(z, x) > 4.01f) continue;
                if (N.Vector3.Dot(N.Vector3.Cross(y - x, z - x), x) < 0) (y, z) = (z, y);
                N.Vector3 Vertex(int i, int j) => N.Vector3.Normalize((x * (divisions - i - j) + y * i + z * j) / divisions);
                for (int i = 0; i < divisions; i++)
                for (int j = 0; j < divisions - i; j++)
                {
                    Add(Vertex(i, j)); Add(Vertex(i + 1, j)); Add(Vertex(i, j + 1));
                    if (i + j + 1 < divisions)
                    { Add(Vertex(i + 1, j)); Add(Vertex(i + 1, j + 1)); Add(Vertex(i, j + 1)); }
                }
            }
            setAttribute("position", new Float32BufferAttribute(position, 3));
            setAttribute("uv", new Float32BufferAttribute(uv, 2));
            if (subdivisions > 0)
                setAttribute("normal", new Float32BufferAttribute(position.Select(component => r == 0 ? 0 : component / r).ToArray(), 3));
            else computeVertexNormals();

            void Add(N.Vector3 direction)
            {
                var p = direction * r;
                (position[row * 3], position[row * 3 + 1], position[row * 3 + 2]) = (p.X, p.Y, p.Z);
                uv[row * 2] = MathF.Atan2(direction.Z, -direction.X) / MathF.Tau + .5f;
                uv[row * 2 + 1] = MathF.Asin(direction.Y) / MathF.PI + .5f;
                row++;
            }
        }
    }
}
