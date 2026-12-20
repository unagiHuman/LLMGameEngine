using Engine.Physics.SoftStep;

namespace Engine.Physics.SoftStep.Probe;

// J24d: static meshes (height fields and triangle meshes).
internal static partial class SelfTests
{
    private static readonly SoftMaterial MeshMat = new(0.5f, 0f);

    // A flat triangle mesh of cells × cells squares of size 'cell' centred on the origin at height y (normals up).
    internal static SoftMeshShape FlatGrid(int cells, float cell, float y = 0f)
    {
        var v = new List<SoftVector3>();
        var ix = new List<int>();
        float half = cells * cell * 0.5f;
        for (int i = 0; i <= cells; i++)
            for (int j = 0; j <= cells; j++) v.Add(new(i * cell - half, y, j * cell - half));
        for (int i = 0; i < cells; i++)
            for (int j = 0; j < cells; j++)
            {
                int a = i * (cells + 1) + j, b = a + cells + 1, c = a + 1, d = b + 1;
                // counter-clockwise seen from +y: a, c, b and c, d, b
                ix.AddRange([a, c, b, c, d, b]);
            }
        return SoftMeshShape.CreateTrimesh(v.ToArray(), ix.ToArray());
    }

    // A height field rotated so that its local +z is world +y (cannon-es: a body turned -90° about x).
    internal static SoftMesh Terrain(uint id, int size, float element, Func<int, int, float> height)
    {
        var h = new float[size * size];
        for (int x = 0; x < size; x++) for (int y = 0; y < size; y++) h[x * size + y] = height(x, y);
        var shape = SoftMeshShape.CreateHeightfield(h, size, size, element);
        float half = (size - 1) * element * 0.5f;
        var q = SoftQuaternion.FromAxisAngle(new(1f, 0f, 0f), -MathF.PI / 2f);
        // local (x, y, z) → world (x, -z?, ...): turning -90° about x sends local +y to world -z and local +z to world +y.
        return new SoftMesh(id, shape, new(-half, 0f, half), q, MeshMat);
    }

    // The largest meshes (the limits): time and memory to build them and to add them to a world (informational, not timed
    // against a limit: SOFT_MESH_* in spec/physics-softstep-world-v1.md §17 gives the reasons).
    private static void MeshLimits()
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        long a0 = GC.GetAllocatedBytesForCurrentThread();
        int side = 363;   // 362 × 362 cells × 2 = 262,088 triangles (MaxTriangles 262,144)
        var h = new float[side * side];
        for (int x = 0; x < side; x++) for (int y = 0; y < side; y++) h[x * side + y] = MathF.Sin(x * 0.1f) * MathF.Cos(y * 0.13f);
        var field = SoftMeshShape.CreateHeightfield(h, side, side, 0.5f);
        double fieldMs = sw.Elapsed.TotalMilliseconds; long fieldBytes = GC.GetAllocatedBytesForCurrentThread() - a0;
        sw.Restart(); a0 = GC.GetAllocatedBytesForCurrentThread();
        var grid = FlatGrid(362, 0.5f);
        double gridMs = sw.Elapsed.TotalMilliseconds; long gridBytes = GC.GetAllocatedBytesForCurrentThread() - a0;
        sw.Restart(); a0 = GC.GetAllocatedBytesForCurrentThread();
        var w = MeshWorld();
        w.AddMesh(new SoftMesh(1, field, default, SoftQuaternion.Identity, MeshMat));
        w.AddMesh(new SoftMesh(2, grid, new(0f, 5f, 0f), SoftQuaternion.Identity, MeshMat));
        double addMs = sw.Elapsed.TotalMilliseconds; long addBytes = GC.GetAllocatedBytesForCurrentThread() - a0;
        Console.WriteLine($"INFO mesh-limits heightfield {field.TriangleCount} triangles {fieldMs:F0} ms {fieldBytes / 1048576.0:F1} MB; " +
            $"trimesh {grid.TriangleCount} triangles {gridMs:F0} ms {gridBytes / 1048576.0:F1} MB; add both {addMs:F0} ms {addBytes / 1048576.0:F1} MB");
    }

    private static SoftWorld MeshWorld(int rate = 64) => new(new SoftWorldSettings { Gravity = new(0f, -9.82f, 0f), TickRate = rate });

    private static void Meshes()
    {
        MeshLimits();
        // Input checks.
        SoftVector3[] tri = [new(0f, 0f, 0f), new(1f, 0f, 0f), new(0f, 0f, 1f)];
        Expect("mesh-index", "SOFT_MESH_INDEX", () => SoftMeshShape.CreateTrimesh(tri, [0, 1, 3]));
        Expect("mesh-index-count", "SOFT_MESH_TRIANGLE_COUNT", () => SoftMeshShape.CreateTrimesh(tri, [0, 1]));
        Expect("mesh-degenerate", "SOFT_MESH_DEGENERATE", () => SoftMeshShape.CreateTrimesh(tri, [0, 1, 1]));
        Expect("mesh-vertex-count", "SOFT_MESH_VERTEX_COUNT", () => SoftMeshShape.CreateTrimesh(tri[..2], [0, 1, 0]));
        Expect("mesh-not-finite", "SOFT_INPUT_NOT_FINITE", () => SoftMeshShape.CreateTrimesh([tri[0], tri[1], new(float.NaN, 0f, 0f)], [0, 1, 2]));
        Expect("heightfield-size", "SOFT_MESH_VERTEX_COUNT", () => SoftMeshShape.CreateHeightfield(new float[5], 1, 5, 1f));
        Expect("heightfield-element", "SOFT_SHAPE_RANGE", () => SoftMeshShape.CreateHeightfield(new float[4], 2, 2, 0f));
        Expect("heightfield-triangles", "SOFT_MESH_TRIANGLE_COUNT", () => SoftMeshShape.CreateHeightfield(new float[400 * 400], 400, 400, 1f));
        Expect("heightfield-count", "SOFT_MESH_VERTEX_COUNT", () => SoftMeshShape.CreateHeightfield(new float[5], 2, 2, 1f));
        var withDegenerate = SoftMeshShape.CreateTrimesh([.. tri, new(1f, 0f, 1f)], [0, 2, 1, 0, 0, 3, 1, 2, 3]);
        Check("mesh-drops-degenerate", withDegenerate.TriangleCount == 2 && withDegenerate.InputTriangleCount == 3, $"triangles {withDegenerate.TriangleCount}/{withDegenerate.InputTriangleCount}");

        // Ids: the triangle range is reserved once a mesh is in the world; meshes are static and never sensors.
        var flat = FlatGrid(4, 2f);
        var w0 = MeshWorld();
        w0.AddBody(SoftBodyDefinition.Box(SoftWorld.MeshTriangleIds + 1, new(0.5f, 0.5f, 0.5f), 1f, MeshMat), new SoftBodyState(new(0f, 3f, 0f), SoftQuaternion.Identity));
        Expect("mesh-id-reserved-existing", "SOFT_BODY_ID_RESERVED", () => w0.AddMesh(new SoftMesh(1, flat, default, SoftQuaternion.Identity, MeshMat)));
        var w1 = MeshWorld();
        w1.AddMesh(new SoftMesh(1, flat, default, SoftQuaternion.Identity, MeshMat));
        Expect("mesh-id-reserved-body", "SOFT_BODY_ID_RESERVED", () => w1.AddBody(SoftBodyDefinition.Box(SoftWorld.MeshTriangleIds, new(0.5f, 0.5f, 0.5f), 1f, MeshMat), new SoftBodyState(new(0f, 3f, 0f), SoftQuaternion.Identity)));
        Expect("mesh-id-duplicate", "SOFT_BODY_DUPLICATE", () => w1.AddBody(SoftBodyDefinition.Box(1, new(0.5f, 0.5f, 0.5f), 1f, MeshMat), new SoftBodyState(new(0f, 3f, 0f), SoftQuaternion.Identity)));
        Expect("mesh-id-duplicate-plane", "SOFT_BODY_DUPLICATE", () => w1.AddPlane(new SoftPlane(1, SoftVector3.UnitY, -5f, MeshMat)));
        Expect("mesh-static", "SOFT_BODY_STATIC", () => w1.SetPose(1, new SoftPose(new(0f, 1f, 0f), SoftQuaternion.Identity)));
        Expect("mesh-sensor", "SOFT_MESH_SENSOR", () => w1.SetCollision(1, 1u, uint.MaxValue, true));

        // A box at rest on a flat mesh of many triangles: the same height as on a plane, asleep.
        var (meshY, meshSleep) = RestBox(w => w.AddMesh(new SoftMesh(1, FlatGrid(8, 1f), default, SoftQuaternion.Identity, MeshMat)));
        var (planeY, planeSleep) = RestBox(w => w.AddPlane(new SoftPlane(1, SoftVector3.UnitY, 0f, MeshMat)));
        Check("mesh-box-rests", Math.Abs(meshY - planeY) < 0.002f && meshSleep > 0, $"y {meshY:F4} (plane {planeY:F4}), asleep at tick {meshSleep} (plane {planeSleep})");

        // A box and a cylinder sliding over the joins of a tessellated floor go as far as on a plane (no catch on the joins).
        foreach (string kind in new[] { "box", "cylinder", "rock" })
        {
            var (meshX, meshRise) = Slide(kind, w => w.AddMesh(new SoftMesh(1, FlatGrid(40, 0.5f), default, SoftQuaternion.Identity, MeshMat)));
            var (planeX, _) = Slide(kind, w => w.AddPlane(new SoftPlane(1, SoftVector3.UnitY, 0f, MeshMat)));
            Check($"mesh-slide-{kind}", Math.Abs(meshX - planeX) < 0.02f * Math.Abs(planeX) + 0.01f && meshRise < 0.02f,
                $"slid {meshX:F3} m (plane {planeX:F3} m), largest rise {meshRise:F4} m");
        }

        // The outer walls of a height field: a ball, a box and a cylinder rolling or sliding on the ground into the side of a
        // field 1 m high stop at its wall (they do not go in and pop up on top), as at a static box of the same size.
        foreach (string kind in new[] { "ball", "box", "cylinder" })
        {
            (float Most, float High) Run(bool field)
            {
                var w = MeshWorld();
                w.AddPlane(new SoftPlane(1, SoftVector3.UnitY, 0f, MeshMat));
                if (field) w.AddMesh(Terrain(2, 9, 0.5f, (x, y) => 1f));   // x and z in [-2, 2]
                else w.AddBody(SoftBodyDefinition.StaticBox(2, new(2f, 0.5f, 2f), MeshMat), new SoftBodyState(new(0f, 0.5f, 0f), SoftQuaternion.Identity));
                var d = kind switch
                {
                    "ball" => SoftBodyDefinition.Sphere(3, 0.3f, 1f, MeshMat),
                    "box" => SoftBodyDefinition.Box(3, new(0.3f, 0.3f, 0.3f), 1f, MeshMat),
                    _ => SoftBodyDefinition.Cylinder(3, 0.3f, 0.3f, 0.6f, 16, 1f, MeshMat),
                };
                w.AddBody(d, new SoftBodyState(new(-4f, 0.3f, 0.3f), SoftQuaternion.Identity, new(6f, 0f, 0f), default));
                float most = float.MinValue, high = 0f;
                for (int t = 0; t < 120; t++)
                {
                    w.Step();
                    var p = w.GetPose(3).Position;
                    most = Math.Max(most, p.X); high = Math.Max(high, p.Y);
                }
                return (most, high);
            }
            var (fm, fh) = Run(true);
            var (bm, bh) = Run(false);
            Check($"heightfield-wall-{kind}", fm < -2.3f + 0.02f && Math.Abs(fm - bm) < 0.02f && Math.Abs(fh - bh) < 0.05f,
                $"nearest x {fm:F4} (box wall {bm:F4}; wall -2, body 0.3), highest y {fh:F4} (box wall {bh:F4})");
        }

        // Rolling on a height field: a ball rolls down a slope into a bowl and stays on the surface (never below it).
        {
            var w = MeshWorld();
            w.AddMesh(Terrain(1, 33, 0.5f, (x, y) => 0.02f * ((x - 16) * (x - 16) + (y - 16) * (y - 16)) * 0.25f));
            w.AddBody(SoftBodyDefinition.Sphere(2, 0.3f, 1f, new SoftMaterial(0.6f, 0f)), new SoftBodyState(new(-6f, 3f, -1f), SoftQuaternion.Identity));
            float lowest = float.MaxValue, maxSpeed = 0f, nearest = float.MaxValue, farthest = 0f; int asleep = 0;
            for (int t = 1; t <= 1200 && asleep == 0; t++)
            {
                w.Step();
                var p = w.GetPose(2).Position;
                float gx = p.X / 0.5f, gz = -p.Z / 0.5f;   // world z = -local y
                float ground = 0.02f * (gx * gx + gz * gz) * 0.25f;   // the bowl (cells are flat between grid points: a bound)
                lowest = Math.Min(lowest, p.Y - 0.3f - ground);
                maxSpeed = Math.Max(maxSpeed, w.GetVelocity(2).Linear.Length());
                float r = MathF.Sqrt(p.X * p.X + p.Z * p.Z);
                nearest = Math.Min(nearest, r); farthest = Math.Max(farthest, r);
                if (w.AwakeBodyCount == 0) asleep = t;
            }
            Check("heightfield-ball-rolls", maxSpeed > 2f && lowest > -0.05f && nearest < 1f && farthest < 7.5f,
                $"top speed {maxSpeed:F2} m/s, lowest gap {lowest:F3} m, nearest the centre {nearest:F2} m, farthest {farthest:F2} m");
        }

        // Stacking on a triangle mesh: three boxes and a cylinder on a tilted-in floor fall asleep.
        {
            var w = MeshWorld();
            w.AddMesh(new SoftMesh(1, FlatGrid(6, 1f), default, SoftQuaternion.FromAxisAngle(new(0f, 0f, 1f), 0.05f), MeshMat));
            for (uint k = 0; k < 3; k++)
                w.AddBody(SoftBodyDefinition.Box(2 + k, new(0.4f, 0.25f, 0.4f), 1f, MeshMat), new SoftBodyState(new(0.02f * k, 0.3f + 0.55f * k, 0f), SoftQuaternion.Identity));
            w.AddBody(SoftBodyDefinition.Cylinder(9, 0.3f, 0.3f, 0.5f, 16, 1f, MeshMat), new SoftBodyState(new(1.5f, 0.4f, 1f), SoftQuaternion.Identity));
            int asleep = 0;
            for (int t = 1; t <= 900 && asleep == 0; t++) { w.Step(); if (w.AwakeBodyCount == 0) asleep = t; }
            float top = w.GetPose(4).Position.Y;
            Check("mesh-stack-sleeps", asleep > 0 && top > 1.15f, $"asleep at tick {asleep}, top box at y {top:F3}");
        }

        // A heap of rocks on a height field falls asleep.
        {
            var w = Pile.Build("rock", 40, out var pileIds);
            var onTerrain = MeshWorld();
            onTerrain.AddMesh(Terrain(1, 21, 0.5f, (x, y) => 0.03f * MathF.Sin(x * 0.7f) * MathF.Cos(y * 0.5f)));
            uint id = 2;
            foreach (var b in RockBodies(w, pileIds)) onTerrain.AddBody(b.Def with { Id = id++ }, b.State);
            int asleep = 0;
            for (int t = 1; t <= 1500 && asleep == 0; t++) { onTerrain.Step(); if (onTerrain.AwakeBodyCount == 0) asleep = t; }
            Check("heightfield-rocks-sleep", asleep > 0, $"all 40 asleep at tick {(asleep > 0 ? asleep : -1)} (awake {onTerrain.AwakeBodyCount})");
        }

        // One touching pair per mesh and body; rays hit the mesh; removing the mesh wakes and drops the body.
        {
            var w = MeshWorld();
            w.AddMesh(new SoftMesh(5, FlatGrid(4, 0.5f), default, SoftQuaternion.Identity, MeshMat));
            w.AddBody(SoftBodyDefinition.Box(2, new(0.6f, 0.2f, 0.6f), 1f, MeshMat), new SoftBodyState(new(0.1f, 0.25f, 0.1f), SoftQuaternion.Identity));
            for (int t = 0; t < 60; t++) w.Step();
            var pairs = new SoftTouchingPair[4];
            int raw = w.CopyTouchingPairs(pairs);   // one pair per triangle until the span holds them all
            if (raw > pairs.Length) pairs = new SoftTouchingPair[raw];
            int n = w.CopyTouchingPairs(pairs);
            Check("mesh-touching-one-pair", raw > 4 && n == 1 && pairs[0].IdA == 5 && pairs[0].IdB == 2 && pairs[0].Points >= 4, $"triangle pairs {raw}, pairs {n}, first {(n > 0 ? pairs[0].IdA + "/" + pairs[0].IdB + " points " + pairs[0].Points : "-")}");
            var hits = new SoftRayHit[4];
            int h = w.Raycast(new(0.85f, 2f, 0.85f), new(0.85f, -2f, 0.85f), hits);
            Check("mesh-ray", h == 1 && hits[0].Id == 5 && Math.Abs(hits[0].Fraction - 0.5f) < 1e-5f && hits[0].Normal.Y > 0.999f, $"hits {h}");
            int h2 = w.Raycast(new(0.85f, -2f, 0.85f), new(0.85f, 2f, 0.85f), hits);
            Check("mesh-ray-back", h2 == 1 && hits[0].Normal.Y < -0.999f, $"hits {h2}");
            for (int t = 0; t < 120; t++) w.Step();
            bool slept = w.AwakeBodyCount == 0;
            w.RemoveMesh(5);
            for (int t = 0; t < 30; t++) w.Step();
            Check("mesh-remove-wakes", slept && w.GetPose(2).Position.Y < 0f && w.CopyTouchingPairs(pairs) == 0, $"slept {slept}, y {w.GetPose(2).Position.Y:F2}");
        }

        // Save and load: PHYSOFT4 with the meshes; the loaded world and a fork continue with the same bytes; workers agree.
        {
            var w = MeshScene();
            for (int t = 0; t < 90; t++) w.Step();
            byte[] save = w.Save();
            var loaded = SoftWorld.Load(save);
            var fork = w.Fork();
            for (int t = 0; t < 90; t++) { w.Step(); loaded.Step(); fork.Step(); }
            byte[] a = w.Save(), b = loaded.Save(), c = fork.Save();
            Check("mesh-save-magic", System.Text.Encoding.ASCII.GetString(save, 0, 8) == "PHYSOFT4" && loaded.Meshes.Count == 2);
            Check("mesh-save-continue", a.AsSpan().SequenceEqual(b) && a.AsSpan().SequenceEqual(c), $"bytes {a.Length}");
            var damaged = w1.Save();   // no planes, no convex shapes: the first mesh's first triangle id is at 138..141
            Check("mesh-save-only", SoftWorld.Load(damaged).Save().AsSpan().SequenceEqual(damaged));
            damaged[141] ^= 0x80;
            try { SoftWorld.Load(damaged); Check("mesh-save-damaged", false, "loaded"); }
            catch (SoftPhysicsException e) { Check("mesh-save-damaged", e.Code is "SOFT_SAVE_INVALID" or "SOFT_SAVE_TRUNCATED", e.Code); }
            var one = MeshScene();
            var six = MeshScene();
            using var jobs = new Engine.Core.Jobs.JobScheduler(6);
            six.Scheduler = jobs;
            for (int t = 0; t < 240; t++) { one.Step(); six.Step(); }
            Check("mesh-workers", one.Save().AsSpan().SequenceEqual(six.Save()));
        }
    }

    // A height field and a triangle mesh side by side with boxes, spheres, cylinders and rocks falling on them.
    internal static SoftWorld MeshScene()
    {
        var w = MeshWorld();
        w.AddMesh(Terrain(1, 17, 0.5f, (x, y) => 0.15f * MathF.Sin(x * 0.6f) + 0.1f * MathF.Cos(y * 0.8f)));
        w.AddMesh(new SoftMesh(2, FlatGrid(6, 0.5f, 0.2f), new(7f, 0f, 0f), SoftQuaternion.FromAxisAngle(new(0f, 0f, 1f), 0.1f), MeshMat));
        var rock = SoftConvexShape.Create(RockPoints(24, 7u, new(0.4f, 0.3f, 0.35f)), HullFaces(RockPoints(24, 7u, new(0.4f, 0.3f, 0.35f))));
        uint id = 10;
        for (int k = 0; k < 24; k++)
        {
            float x = (k % 6) * 1.2f - 3f + (k / 12) * 7f, z = (k / 6 % 2) * 1.1f - 0.5f, y = 1.5f + 0.4f * (k % 3);
            var q = SoftQuaternion.FromAxisAngle(new SoftVector3(k % 3 - 1f, 1f, k % 2).NormalizeOr(SoftVector3.UnitY), 0.7f * k);
            var def = (k % 4) switch
            {
                0 => SoftBodyDefinition.Box(id, new(0.3f, 0.2f, 0.25f), 1f, MeshMat),
                1 => SoftBodyDefinition.Sphere(id, 0.25f, 1f, MeshMat),
                2 => SoftBodyDefinition.Cylinder(id, 0.25f, 0.25f, 0.4f, 12, 1f, MeshMat),
                _ => SoftBodyDefinition.ConvexHull(id, rock, 1f, MeshMat),
            };
            w.AddBody(def, new SoftBodyState(new(x, y, z), q, new(0.5f, 0f, 0f)));
            id++;
        }
        return w;
    }

    private static IEnumerable<(SoftBodyDefinition Def, SoftBodyState State)> RockBodies(SoftWorld pile, uint[] ids)
    {
        var rock = SoftConvexShape.Create(RockPoints(24, 7u, new(0.5f, 0.35f, 0.4f)), HullFaces(RockPoints(24, 7u, new(0.5f, 0.35f, 0.4f))));
        foreach (uint id in ids)
        {
            var pose = pile.GetPose(id);
            yield return (SoftBodyDefinition.ConvexHull(id, rock, 2f, MeshMat), new SoftBodyState(pose.Position + new SoftVector3(0f, 0.3f, 0f), pose.Rotation));
        }
    }

    private static (float Y, int Asleep) RestBox(Action<SoftWorld> floor)
    {
        var w = MeshWorld();
        floor(w);
        w.AddBody(SoftBodyDefinition.Box(2, new(0.5f, 0.3f, 0.4f), 1f, MeshMat), new SoftBodyState(new(0.37f, 0.6f, -0.21f), SoftQuaternion.Identity));
        int asleep = 0;
        for (int t = 1; t <= 600 && asleep == 0; t++) { w.Step(); if (w.AwakeBodyCount == 0) asleep = t; }
        return (w.GetPose(2).Position.Y, asleep);
    }

    private static (float X, float Rise) Slide(string kind, Action<SoftWorld> floor)
    {
        var w = MeshWorld();
        floor(w);
        var m = new SoftMaterial(0.2f, 0f);
        SoftBodyDefinition def; float rest;
        if (kind == "box") { def = SoftBodyDefinition.Box(2, new(0.3f, 0.15f, 0.2f), 1f, m); rest = 0.15f; }
        else if (kind == "cylinder") { def = SoftBodyDefinition.Cylinder(2, 0.3f, 0.3f, 0.3f, 16, 1f, m); rest = 0.15f; }
        else
        {
            // a flat-bottomed slab given as a convex polyhedron (a box's corners)
            def = SoftBodyDefinition.ConvexHull(2, SoftConvexShape.Create(CubeV.Select(v => new SoftVector3(v.X * 0.6f, v.Y * 0.3f, v.Z * 0.4f)).ToArray(), CubeF), 1f, m);
            rest = 0.15f;
        }
        var q = SoftQuaternion.FromAxisAngle(SoftVector3.UnitY, 0.3f);
        w.AddBody(def, new SoftBodyState(new(-6.1f, rest - 0.001f, 0.13f), q, new(5f, 0f, 0.4f)));
        float rise = 0f;
        for (int t = 0; t < 240; t++)
        {
            w.Step();
            rise = Math.Max(rise, w.GetPose(2).Position.Y - rest);
        }
        return (w.GetPose(2).Position.X, rise);
    }
}
