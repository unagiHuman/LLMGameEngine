using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Engine.Physics.Grains;

if (args.Length != 6 || args[0] != "--input" || args[2] != "--expected" || args[4] != "--output") throw new ArgumentException("--input W09 --expected CURRENT_RUN_DIR --output NEW_DIR");
string input = Path.GetFullPath(args[1]), expectedDir = Path.GetFullPath(args[3]), output = Path.GetFullPath(args[5]);
if (Directory.Exists(output) || File.Exists(output)) throw new ArgumentException("New output required");
Directory.CreateDirectory(output);
byte[] initial = File.ReadAllBytes(input);
var world = RiceGrainWorld.Load(initial);
if (world.CollisionShape != RiceCollisionShape.Sphere || world.SolverMode != RiceSolverMode.SphereAdaptive || world.Count != 1000) throw new ArgumentException("Sphere Adaptive 1000 input only");
if (!world.Save().AsSpan().SequenceEqual(initial)) throw new InvalidOperationException("Original input roundtrip failed");
world.CollectTimings = false; world.CollectCcdSubdivisionDiagnostics = true;
if (!world.Save().AsSpan().SequenceEqual(initial)) throw new InvalidOperationException("Diagnostic setup changed Save");
using var expectedJson = JsonDocument.Parse(File.ReadAllText(Path.Combine(expectedDir, "report.json")));
var expected = expectedJson.RootElement.GetProperty("Measured");
using var trace = new BinaryReader(new GZipStream(File.OpenRead(Path.Combine(expectedDir, "measured-saves.bin.gz")), CompressionMode.Decompress));
var ticks = new List<object>();
var type = typeof(RiceGrainWorld);
const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
var originsField = type.GetField("pairOrigin", flags)!;
var pairsField = type.GetField("pairs", flags)!;
var pairCountField = type.GetField("pairCount", flags)!;
long cell = (long)type.GetField("Cell", BindingFlags.NonPublic | BindingFlags.Static)!.GetRawConstantValue()!;
long Norm(long value)
{
    long quotient = value / 65536, remainder = value % 65536;
    if (remainder > 32768 || remainder == 32768 && (quotient & 1) != 0) quotient++;
    return quotient;
}
int Cell(long value) => checked((int)(value >= 0 ? value / cell : (value + 1) / cell - 1));
for (int tick = 0; tick < 32; tick++)
{
    world.Step(tick == 0);
    byte[] save = world.Save(); int n = trace.ReadInt32(); byte[] original = trace.ReadBytes(n);
    if (n != save.Length || !save.AsSpan().SequenceEqual(original)) throw new InvalidOperationException("Full Save differs at " + tick);
    bool Same<T>(string key, T actual) => JsonSerializer.SerializeToElement(actual).GetRawText() == expected[tick].GetProperty(key).GetRawText();
    // Expected report uses compact source-generated JSON with the same public record property order.
    if (!Same("Statistics", world.LastStatistics) || !Same("AdaptiveWork", world.LastAdaptiveWork)
        || !Same("CoverageWork", world.LastAdaptiveCoverageWork) || !Same("GeometryWork", world.LastAdaptiveGeometryWork))
        throw new InvalidOperationException("Public statistics/work differs at " + tick);
    var origins = (Array)originsField.GetValue(world)!;
    var vectorType = origins.GetType().GetElementType()!;
    var xp = vectorType.GetProperty("XRaw")!; var yp = vectorType.GetProperty("YRaw")!; var zp = vectorType.GetProperty("ZRaw")!;
    var xyz = new (long X, long Y, long Z)[world.Count];
    var cells = new (int X, int Y, int Z)[world.Count];
    var buckets = new Dictionary<(int X,int Y,int Z), List<int>>();
    var grains = world.Grains; int differingAcceptedOrigins = 0;
    for (int i = 0; i < world.Count; i++)
    {
        object v = origins.GetValue(i)!;
        var p = ((long)xp.GetValue(v)!, (long)yp.GetValue(v)!, (long)zp.GetValue(v)!); xyz[i] = p;
        cells[i] = (Cell(p.Item1), Cell(p.Item2), Cell(p.Item3));
        if (!buckets.TryGetValue(cells[i], out var b)) buckets[cells[i]] = b = [];
        b.Add(i);
        if ((grains[i].Position.XRaw >> 16) != p.Item1 || (grains[i].Position.YRaw >> 16) != p.Item2 || (grains[i].Position.ZRaw >> 16) != p.Item3) differingAcceptedOrigins++;
    }
    long eligibleVisits = 0, axisPassed = 0, sphereRejected = 0, eligibleChains = 0, batch4Visits = 0, tailVisits = 0;
    var reconstructed = new List<(int,int)>();
    for (int i = 0; i < world.Count; i++)
    {
        var c = cells[i];
        for (int dz = -1; dz <= 1; dz++) for (int dy = -1; dy <= 1; dy++) for (int dx = -1; dx <= 1; dx++)
        {
            if (!buckets.TryGetValue((c.X+dx,c.Y+dy,c.Z+dz), out var b)) continue;
            int chainCount = b.Count(j => j > i); if (chainCount != 0) eligibleChains++; batch4Visits += chainCount / 4 * 4; tailVisits += chainCount % 4;
            foreach (int j in b)
            {
                if (j <= i) continue; eligibleVisits++;
                var a = xyz[i]; var q = xyz[j]; long x = q.X-a.X, y = q.Y-a.Y, z = q.Z-a.Z;
                if (Math.Abs(x) > cell || Math.Abs(y) > cell || Math.Abs(z) > cell) continue;
                axisPassed++;
                long square = checked(checked(x*x+y*y)+z*z);
                if (Norm(square) > Norm(cell*cell)) { sphereRejected++; continue; }
                reconstructed.Add((i,j));
            }
        }
    }
    int count = (int)pairCountField.GetValue(world)!;
    var actualPairs = ((int,int)[])pairsField.GetValue(world)!;
    if (count != reconstructed.Count || !actualPairs.AsSpan(0,count).SequenceEqual(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(reconstructed)))
        throw new InvalidOperationException("Reconstructed static grid ordered roster differs at " + tick);
    var activeRows = (int[])type.GetField("activePersistent", flags)!.GetValue(world)!;
    int activeCount = (int)type.GetField("activePersistentCount", flags)!.GetValue(world)!;
    var contacts = (Array)type.GetField("workingPersistentContacts", flags)!.GetValue(world)!;
    Type ct = contacts.GetType().GetElementType()!;
    var fa = ct.GetField("A", flags|BindingFlags.Public)!; var fb = ct.GetField("B", flags|BindingFlags.Public)!;
    int[] parent = Enumerable.Range(0,world.Count).ToArray();
    int Root(int body) { while (parent[body] != body) { parent[body] = parent[parent[body]]; body = parent[body]; } return body; }
    void Join(int a,int b) { int x=Root(a), y=Root(b); if(x!=y) parent[y]=x; }
    for(int rank=0;rank<activeCount;rank++) { object contact=contacts.GetValue(activeRows[rank])!; int a=(int)fa.GetValue(contact)!, b=(int)fb.GetValue(contact)!; if(b>=0) Join(a,b); }
    int Largest() => Enumerable.Range(0,world.Count).GroupBy(Root).Max(g=>g.Count());
    int largestPreparedComponent=Largest();
    parent = Enumerable.Range(0,world.Count).ToArray();
    foreach(var (a,b) in reconstructed) Join(a,b);
    int largestStaticCandidateComponent=Largest();
    long certifies=(long)type.GetField("auditReasonCertifies", flags)!.GetValue(world)!;
    long sameCertifies=(long)type.GetField("auditReasonSamePositionCertifies", flags)!.GetValue(world)!;
    var diagnostic = world.LastCcdSubdivisionDiagnostics;
    if (!diagnostic.Collected || diagnostic.TruncatedReasons != 0) throw new InvalidOperationException("Incomplete subdivision reasons");
    ticks.Add(new { RelativeTick=tick, FullSaveSha256=Convert.ToHexStringLower(SHA256.HashData(save)), FullSaveBytesExact=true, PublicStatistics29Work42_17_7Exact=true,
        Subdivision=diagnostic, Separation=new { Certifies=certifies, SameRelativePositionCertifies=sameCertifies }, Components=new { LargestPreparedComponent=largestPreparedComponent, LargestStaticCandidateComponent=largestStaticCandidateComponent, Scope="Accepted-Tick prepared rows / final static candidates; excludes common moving wall as a dynamic body. Does not prove island at a refused attempt or future interval independence." }, Grid=new { EligibleChains=eligibleChains, Batch4CoveredVisits=batch4Visits, TailVisits=tailVisits,  CellRaw=cell, OccupiedCells=buckets.Count, NeighborEligiblePairs=eligibleVisits, AxisPassedPairs=axisPassed, AxisRejectedPairs=eligibleVisits-axisPassed,
            RoundedDistanceRejectedPairs=sphereRejected, OrderedPairs=count, OrderedRosterExact=true, PairOriginDiffersFromAcceptedBodies=differingAcceptedOrigins,
            Scope="Actual last static grid pairOrigin; may precede final repair. Reconstructs exactly the current ordered grid roster. Eligible i<j visits correspond AppendSphereGridPair body pairs; Prefix j<=i is omitted from production eligible work." } });
}
if (trace.BaseStream.ReadByte() != -1) throw new InvalidOperationException("Trailing expected trace");
string physics = typeof(RiceGrainWorld).Assembly.Location;
var result = new { Scope="Observation only, no timing claim; numeric-equivalent diagnostic Physics DLL with private optional Adaptive hooks and separation counters; existing public subdivision diagnostics and readonly final static grid reconstruction. Full Save and all public statistics/work checked against fresh current measurement. No fresh independent oracle or own Replay/Load repeated in this helper; exact Save equality transfers already measured state quality.",
    InputSha256=Convert.ToHexStringLower(SHA256.HashData(initial)), PhysicsSha256=Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(physics))), Ticks=ticks };
var options = new JsonSerializerOptions { WriteIndented=true }; options.Converters.Add(new JsonStringEnumConverter());
File.WriteAllText(Path.Combine(output,"reasons-grid.json"),JsonSerializer.Serialize(result,options));
Console.WriteLine("Passed 32 full Save/public statistics/work and ordered grid comparisons");
