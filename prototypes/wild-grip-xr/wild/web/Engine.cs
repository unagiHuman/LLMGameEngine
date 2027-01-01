// The names of the engine that the game uses, with just enough behind them for a page. Drawing goes to web/draw.js.
using System.Runtime.InteropServices;
using Engine.Rendering;
#pragma warning disable CA1050, CS0067, CS9113

// One thread: what the Mac does beside the picture is done here after it. These names win over System.Threading, like those of Flat.cs.
public static class Parallel
{
    public static void For(int from, int to, Action<int> work) { for (int n = from; n < to; n++) work(n); }
    public static void For(int from, int to, ParallelOptions how, Action<int> work) => For(from, to, work);
    public static void Invoke(params Action[] all) { foreach (var one in all) one(); }
}
public class ParallelOptions { public int MaxDegreeOfParallelism; }
public class Task(Action work)
{
    private static readonly List<Task> later = []; private Action? work = work;
    public static Task Run(Action work) { var t = new Task(work); later.Add(t); return t; }
    public static Task<T> Run<T>(Func<T> work) => new(work);
    public virtual void Wait() { var now = work; work = null; now?.Invoke(); }
    /// <summary>After the picture was handed over.</summary>
    public static void Catch() { while (later.Count > 0) { var t = later[0]; later.RemoveAt(0); t.Wait(); } }
}
public sealed class Task<T>(Func<T> work) : Task(() => { }) { private T? made; private bool done; public T Result { get { Wait(); return made!; } } public override void Wait() { if (!done) { done = true; made = work(); } } }
public sealed class ManualResetEventSlim { public void Set() { } public void Wait() { } }

namespace Engine.Core { }
namespace Engine.Platform.Ios { internal static class IosGameHost { public static string BundleDirectory => "/"; public static string SaveDirectory => "/save"; } }

namespace Engine.Gameplay
{
    public enum InputSource { Keyboard, Mouse, Gamepad, Touch }
    public enum PointerEventKind { Move, Down, Up, Cancel, CancelAll }
    public enum PointerButton { Primary, Secondary, Middle }
    public readonly record struct PointerKey(InputSource Source, string Device, int Id = 0);
    public readonly record struct PointerSample(long Sequence, PointerKey Pointer, PointerEventKind Kind, Vector2 Position, PointerButton Button = PointerButton.Primary, int SurfaceWidth = 0, int SurfaceHeight = 0);
    public sealed record InputActionBinding(string Action, InputSource Source, string Control);
    public readonly record struct InputActionState(bool Active, bool Pressed, bool Released);
    public sealed class InputActionSnapshot(Dictionary<string, InputActionState> all) { public InputActionState this[string action] => all.GetValueOrDefault(action); }
    public sealed class InputActionMap(IEnumerable<InputActionBinding> bindings)
    {
        private readonly InputActionBinding[] bindings = [.. bindings]; private readonly HashSet<string> held = [], pressed = [], released = [];
        public void Key(string control, bool down) { foreach (var b in bindings) if (b.Control == control) { if (down ? held.Add(b.Action) : held.Remove(b.Action)) (down ? pressed : released).Add(b.Action); } }
        public InputActionSnapshot TakeSnapshot() { var all = new Dictionary<string, InputActionState>(); foreach (var b in bindings) all[b.Action] = new(held.Contains(b.Action), pressed.Contains(b.Action), released.Contains(b.Action)); pressed.Clear(); released.Clear(); return new(all); }
    }
}

namespace Engine.Assets
{
    public enum TextAlignment { Leading, Trailing, Center, Justified }
    public sealed record TextCookOptions(float FontSize = 32, int Width = 512, int Height = 128, bool Wrap = true, TextAlignment Alignment = TextAlignment.Leading, int Weight = 400);
    public sealed class TextAsset(Texture2DAsset texture) { public Texture2DAsset Texture => texture; }
    /// <summary>The page draws the letters with its own fonts.</summary>
    public static unsafe class WindowsTextRasterizer
    {
        public static TextAsset Cook(string text, TextCookOptions how)
        {
            var made = new Texture2DAsset(how.Width, how.Height); fixed (char* s = text) Page.Text(made.Number, s, text.Length, how.FontSize, how.Width, how.Height, how.Alignment == TextAlignment.Center ? 1 : 0, how.Weight); return new(made);
        }
    }
}

namespace Engine.Rendering
{
    [StructLayout(LayoutKind.Sequential)] public struct ForwardVertex(Vector3 position, Vector3 normal, Vector2 uv) { public Vector3 Position = position, Normal = normal; public Vector2 Uv = uv; }
    public sealed record ForwardMesh(string Id, ForwardVertex[] Vertices, uint[] Indices, string AssetSha256, string SourceSymbol)
    {
        private ForwardVertex[] storage = Vertices;
        public Vector4[]? VertexColors { get; init; }
        internal FurFrame? Fur { get; init; }
        // Frame-local buffers have spare capacity. CPU consumers use a
        // compact snapshot and the presenter uploads only the active range.
        internal (int Vertices, int Indices)? ActiveRange { get; init; }
        internal int IndexCount => ActiveRange?.Indices ?? Procedural?.Count ?? Indices.Length;
        // A CPU split, packing operation or diagnostic can still request real
        // vertices. A newly assigned vertex array always describes a plain mesh.
        public ForwardVertex[] Vertices
        {
            get => Fur?.Expanded ?? storage;
            init { storage = value; Fur = null; ActiveRange = null; }
        }
        internal int VertexCount => ActiveRange?.Vertices ?? Fur?.Count ?? storage.Length;
        internal FurFrame? Procedural => Fur is { } f && ReferenceEquals(f.Indices, Indices) ? f : null;
    }
    public sealed record ForwardInstance(uint ObjectId, int MeshIndex, int MaterialIndex, Matrix4x4 World, bool CastShadow, string SourceEntityId);
    public enum ForwardMaterialBlend { Opaque, Premultiplied }
    public sealed record ForwardMaterialProgramBinding(string Program, Dictionary<string, Texture2DAsset>? textures = null) { public Dictionary<string, Texture2DAsset> Textures => textures ?? []; }
    public sealed record ForwardMaterial(string Id, Vector4 BaseColorLinear, float Metallic, float Roughness, byte[] BaseColorSrgbRgba, string AssetSha256, string SourceSymbol) { public ForwardMaterialProgramBinding? ProgramBinding { get; init; } public ForwardMaterialBlend Blend { get; init; } public bool AuthorOrderedPremultiplied { get; init; } }
    public sealed record ForwardCamera(Matrix4x4 ViewProjection, Vector3 Eye, Vector3 ViewDirection, bool Orthographic, Matrix4x4 LightViewProjection, Vector3 DirectionToLight, Vector3 LightColor, float LightIntensity, float Ambient, float Exposure);
    public sealed record ForwardScene(ForwardMesh[] Meshes, ForwardMaterial[] Materials, ForwardInstance[] Instances, ForwardCamera Camera) { public ForwardEnvironment? Environment { get; init; } public ForwardSceneLighting? Lighting { get; init; } }
    public sealed record ForwardBinding(string World, string WorldHash, string State, string StateHash, string Assets, long Tick, int A, int B);
    public sealed record ForwardFrameInput(ForwardBinding Binding, ForwardScene Scene, string Profile, bool ShadowEnabled, bool Instanced, UiQuad[] Ui) { public UiLayer? Overlay { get; init; } public bool DepthPrepass { get; init; } }

    public sealed record RenderLight(string Id, Vector3 Position, Vector3 Color, float Power, float Range) { public static RenderLight Point(string id, Vector3 position, Vector3 color, float power, float range) => new(id, position, color, power, range); }
    public sealed record RenderLighting(IReadOnlyList<RenderLight> Lights);
    public sealed record ForwardSceneLighting(RenderLighting Direct);
    /// <summary>The page carries the finished light of both surroundings, worked out by the engine; see web/bake.</summary>
    public sealed record ForwardEnvironment(EnvironmentLighting Lighting);
    public sealed record EnvironmentCookOptions(int SpecularSize = 64);
    public sealed record EnvironmentCookResult(EnvironmentLighting Lighting);
    public sealed class EnvironmentLighting(bool night) { public bool Night => night; public static EnvironmentCookResult Cook(TextureCubeAsset source, EnvironmentCookOptions? how = null) => new(new(source.FromBelow)); }
    public sealed class TextureCubeAsset(int size, float[][] faces) { public bool FromBelow { get { float Red(int face) { float all = 0; for (int n = 0; n < size * size; n++) all += faces[face][n * 4]; return all; } return Red(3) > Red(2); } } /* by the fire the light comes from below, in the room from above */ }

    public enum TextureColorSpace { Srgb, Data }
    public enum TextureFilter { Nearest, Linear }
    public enum TextureAddress { Clamp, Repeat }
    public sealed unsafe class Texture2DAsset
    {
        private static int count; public readonly int Number = ++count; public int Width { get; } public int Height { get; } public byte[] Rgba { get; } = [];
        internal Texture2DAsset(int width, int height) => (Width, Height) = (width, height);
        public Texture2DAsset(int width, int height, byte[] rgba, TextureColorSpace space = TextureColorSpace.Srgb, TextureFilter filter = TextureFilter.Linear, TextureAddress address = TextureAddress.Clamp, bool generateMips = false) : this(width, height)
        { Rgba = rgba; fixed (byte* p = rgba) Page.Texture(Number, width, height, p, space == TextureColorSpace.Srgb ? 1 : 0, generateMips ? 1 : 0, address == TextureAddress.Repeat ? 1 : 0); }
        ~Texture2DAsset() => Drop(Number);
        private static readonly List<int> gone = []; private static void Drop(int n) { lock (gone) gone.Add(n); }
        internal static void Sweep() { lock (gone) { foreach (int n in gone) Page.FreeTexture(n); gone.Clear(); } }
    }

    public readonly record struct UiBounds(float X, float Y, float Width, float Height);
    public readonly record struct UiQuadCorners(Vector2 P0, Vector2 P1, Vector2 P2, Vector2 P3);
    public sealed record UiQuad(float X, float Y, float Width, float Height, Vector4 ColorLinear);
    [StructLayout(LayoutKind.Sequential)] public struct UiCorner { public Vector2 At, Uv; public Vector4 Color; }
    public sealed class UiLayer(int width, int height, List<(Texture2DAsset? Image, UiCorner A, UiCorner B, UiCorner C, UiCorner D)> quads)
    {
        internal List<(Texture2DAsset? Image, UiCorner A, UiCorner B, UiCorner C, UiCorner D)> Quads => quads; public int Width => width; public int Height => height;
        public static UiLayer Compose(params UiLayer[] layers) => new(layers[0].Width, layers[0].Height, [.. layers.SelectMany(l => l.Quads)]);
    }
    public sealed class UiCanvas(int width, int height)
    {
        private readonly List<(Texture2DAsset?, UiCorner, UiCorner, UiCorner, UiCorner)> quads = [];
        public UiCanvas AddPanel(UiBounds r, Vector4 color) => Add(null, r, color);
        public UiCanvas AddImage(Texture2DAsset image, UiBounds r, Vector4? color = null) => Add(image, r, color ?? Vector4.One);
        private UiCanvas Add(Texture2DAsset? image, UiBounds r, Vector4 color) => AddImageQuad(image, new(new(r.X, r.Y), new(r.X + r.Width, r.Y), new(r.X + r.Width, r.Y + r.Height), new(r.X, r.Y + r.Height)), color);
        public UiCanvas AddImageQuad(Texture2DAsset? image, UiQuadCorners q, Vector4? color = null)
        {
            var c = color ?? Vector4.One; if (c.W == 0) return this; UiCorner At(Vector2 p, float u, float v) => new() { At = new(2 * p.X / width - 1, 2 * p.Y / height - 1), Uv = new(u, v), Color = c };
            quads.Add((image, At(q.P0, 0, 0), At(q.P1, 1, 0), At(q.P2, 1, 1), At(q.P3, 0, 1))); return this;
        }
        public UiLayer Build() => new(width, height, quads);
    }

    // The game writes its materials as GLSL and hands them to a compiler. Here the text itself is the material.
    public enum ShaderSemantic { None, LinearColor }
    public enum ShaderCapacity { DeviceBudget }
    public enum ShaderNumericChecks { FinalOutput, ThreeGpu }
    public sealed record ShaderProgram(string Name, string Glsl, bool Lit);
    public sealed record ShaderMaterialSurface(string Glsl, bool Lit) { public object? LightingRadiance { get; init; } }
    public sealed class ShaderGraphBuilder(ShaderCapacity capacity, ShaderNumericChecks checks)
    {
        public object Constant(object value, ShaderSemantic of = ShaderSemantic.None) => value; public object Texture2D(string name, ShaderSemantic of) => name; public ShaderProgram BuildSurface(string name, ShaderMaterialSurface s) => new(name, s.Glsl, s.Lit);
    }
    public sealed class GlslCompiler { public void BindResource(string name, object what) { } public ShaderMaterialSurface CompileLitMaterial(string source, string file) => new(source, true); public string CompileTranslucentMaterial(string source, string file) => source; }
    public static class GlslInputs { public static GlslCompiler Material(ShaderGraphBuilder graph, object time, bool vertexColors = false) => new(); }
    public static class GlslOutputs { public static ShaderMaterialSurface TranslucentMaterial(ShaderGraphBuilder graph, string source) => new(source, false); }
    public static class MaterialShaderAuthoring { public static ShaderProgram SurfaceFragment() => new("standard", "", true); }
}

namespace Engine.Rendering.Vulkan
{
    public sealed record MaterialShaderPackage(ShaderProgram Program, bool SceneLighting);
    public sealed record CookedMaterial(MaterialShaderPackage Package);
    public sealed class ShaderDevelopmentCooker { public CookedMaterial CookMaterial(ShaderProgram program, CancellationToken stop = default, bool sceneLighting = false) => new(new(program, sceneLighting)); }
    public sealed record MaterialProgramLibrary(Dictionary<string, MaterialShaderPackage> Programs);
    public sealed record ForwardShaderPaths(string A, string B, string C, string D, string E, string F) { public MaterialShaderPackage? MaterialPackage { get; init; } public MaterialProgramLibrary? MaterialPrograms { get; init; } public (string, string) OverlayShaders { get; init; } }
    public enum RenderHdrColorFormat { Rgba32Float, Rgba16Float }
    public enum RenderPresentMode { Fifo, Immediate }
    public sealed record RenderPipelineSettings(int RenderWidth, int RenderHeight, int OutputWidth, int OutputHeight, float Exposure = 1, float Contrast = 1, float Saturation = 1, bool Fxaa = false) { public RenderHdrColorFormat HdrColor { get; init; } }
    public sealed record RenderPipelineShaderPaths(string Effects);
    public sealed record WindowPass(string PassId, double? GpuMilliseconds);
    public sealed record WindowFrameTimings(double ProducerPreparationMs, double ProducerFenceMs, double PresentMs, WindowPass[] Passes);
    public sealed record WindowFramePacing(double OwnerFenceWaitMilliseconds, string? FallbackReason) { public long SubmittedFrames => 0; public (string Reason, int Count, double Milliseconds)[]? OwnerFenceWaitReasons => null; }

    public sealed class ForwardRenderer(ForwardShaderPaths paths, RenderPipelineSettings tones, RenderPipelineShaderPaths finish, bool gpuPresentation = false) : IDisposable
    {
        public static ForwardRenderer CreateWindowPipeline(ForwardShaderPaths paths, RenderPipelineSettings tones, RenderPipelineShaderPaths finish) => new(paths, tones, finish);
        public ForwardWindowPresenter CreateWindowPresenter(nint window, RenderPresentMode mode = RenderPresentMode.Fifo) => new(paths.MaterialPrograms!, tones);
        public (string Name, int None) DeviceInfo => ("WebGL 2", 0); public (int Live, int Bytes) Resources() => (0, 0); public void Dispose() { }
    }

    /// <summary>Sends to the page what changed since the last picture, and the list of what to draw.</summary>
    public sealed unsafe class ForwardWindowPresenter : IDisposable
    {
        private sealed class Slot
        {
            public int Number;
            public ForwardMesh? Mesh;
            public uint[]? Indices;
            public Vector4[]? Colors;
            public long Used;
            // The game writes into the same arrays. A reference alone cannot
            // establish that their contents still match the GPU buffer.
            public byte[]? LastVertices;
        }
        private static readonly Dictionary<string, Slot> slots = []; private static int numbers; private static long picture;
        [StructLayout(LayoutKind.Sequential)] private struct Item { public int Slot, Material, Count, Shadow; public Matrix4x4 World; }
        [StructLayout(LayoutKind.Sequential)] private struct Lamp { public Vector4 At, Color; }
        [StructLayout(LayoutKind.Sequential)] private struct View { public Matrix4x4 Eye, Sun; public Vector4 At, Way, ToSun, SunColor, Tone, Depth; }
        [StructLayout(LayoutKind.Sequential)] private struct Run { public int Image, From, Count; }
        private readonly RenderPipelineSettings tones; private ForwardMaterial[]? told; private Item[] items = []; private readonly List<UiCorner> corners = []; private readonly List<Run> runs = [];

        internal ForwardWindowPresenter(MaterialProgramLibrary programs, RenderPipelineSettings tones)
        {
            this.tones = tones; foreach (var (name, p) in programs.Programs) fixed (char* n = name) fixed (char* s = p.Program.Glsl) Page.Program(n, name.Length, s, p.Program.Glsl.Length, p.Program.Lit ? 1 : 0, p.SceneLighting ? 1 : 0);
        }

        internal static int MeshSlot(string id) => slots.TryGetValue(id, out var s) ? s.Number : 0;
        internal static void Forget() { foreach (var s in slots.Values) (s.Mesh, s.Indices, s.Colors) = (null, null, null); }
        private static int Send(ForwardMesh mesh)
        {
            string id = mesh.Id; Slot? s; for (int n = 2; slots.TryGetValue(id, out s) && s.Used == picture && !ReferenceEquals(s.Mesh, mesh); n++) id = mesh.Id + "#" + n;
            if (s is null) slots[id] = s = new() { Number = ++numbers }; s.Used = picture; if (ReferenceEquals(s.Mesh, mesh)) return s.Number;
            if (mesh.Procedural is { } fur)
            {
                fixed (Vector4* poses = fur.Poses)
                fixed (Vector4* guides = fur.Guides)
                    Page.Fur(s.Number, poses, fur.Poses.Length / 8,
                        ReferenceEquals(s.Colors, fur.Guides) ? null : guides, fur.Density);
                // A later ordinary mesh using the same hunt slot must send indices again.
                (s.Mesh, s.Indices, s.Colors, s.LastVertices) = (mesh, null, fur.Guides, null);
                return s.Number;
            }
            if (mesh.ActiveRange is { } used)
            {
                fixed (ForwardVertex* v = mesh.Vertices) fixed (uint* i = mesh.Indices) fixed (Vector4* c = mesh.VertexColors)
                    Page.Mesh(s.Number, v, used.Vertices, i, used.Indices, c, 1, 0);
                (s.Mesh, s.Indices, s.Colors, s.LastVertices) = (mesh, null, null, null);
                return s.Number;
            }
            bool list = !ReferenceEquals(s.Indices, mesh.Indices), tint = !ReferenceEquals(s.Colors, mesh.VertexColors);
            bool recolor = false;
            // Cache the initial coloured mesh too. Cutting replaces the mesh
            // objects of many neighbouring parts even though those parts
            // still match the first upload. Always send a changed index list.
            if (mesh.Vertices.Length < 1024 || (list && mesh.VertexColors is null)) s.LastVertices = null;
            else
            {
                var bytes = MemoryMarshal.AsBytes(mesh.Vertices.AsSpan());
                if (!list && s.LastVertices is { } last && bytes.SequenceEqual(last))
                {
                    if (!tint) { s.Mesh = mesh; return s.Number; }
                    // Exact byte comparison includes normals and UVs. Only
                    // the colour attribute needs to cross the worker boundary.
                    recolor = mesh.VertexColors is { Length: > 0 };
                }
                else
                {
                    if (s.LastVertices?.Length != bytes.Length) s.LastVertices = new byte[bytes.Length];
                    bytes.CopyTo(s.LastVertices);
                }
            }
            fixed (ForwardVertex* v = mesh.Vertices) fixed (uint* i = mesh.Indices) fixed (Vector4* c = mesh.VertexColors)
                Page.Mesh(s.Number, v, mesh.Vertices.Length, list ? i : null, mesh.Indices.Length, tint ? c : null, mesh.VertexColors is null ? 0 : 1, recolor ? 1 : 0);
            (s.Mesh, s.Indices, s.Colors) = (mesh, mesh.Indices, mesh.VertexColors); return s.Number;
        }

        public void BeginPresent(ForwardFrameInput frame)
        {
            var scene = frame.Scene; picture++;
            if (!ReferenceEquals(told, scene.Materials))
            {
                told = scene.Materials; for (int n = 0; n < told.Length; n++) { var m = told[n]; var own = m.ProgramBinding!; string line = own.Program + string.Concat(own.Textures.Select(t => $" {t.Key}={t.Value.Number}")); fixed (char* s = line) Page.Material(n, s, line.Length, m.Blend == ForwardMaterialBlend.Premultiplied ? 1 : 0); }
            }
            if (items.Length < scene.Instances.Length) items = new Item[scene.Instances.Length * 2]; int many = 0;
            foreach (var one in scene.Instances) { var mesh = scene.Meshes[one.MeshIndex]; if (mesh.Indices.Length > 0) items[many++] = new() { Slot = Send(mesh), Material = one.MaterialIndex, Count = mesh.IndexCount, Shadow = one.CastShadow ? 1 : 0, World = one.World }; }
            foreach (var (id, s) in slots) if (s.Used < picture - 240) { Page.FreeMesh(s.Number); slots.Remove(id); }
            var k = scene.Camera; var view = new View { Eye = k.ViewProjection, Sun = k.LightViewProjection, At = new(k.Eye, k.Exposure), Way = new(k.ViewDirection, scene.Environment?.Lighting.Night == true ? 1 : 0), ToSun = new(k.DirectionToLight, k.LightIntensity), SunColor = new(k.LightColor, k.Ambient), Tone = new(tones.Exposure, tones.Contrast, tones.Saturation, tones.Fxaa ? 1 : 0) }; var q = k.ViewProjection; float da = -(q.M13 * q.M14 + q.M23 * q.M24 + q.M33 * q.M34); /* distance = B / (depth + A) */
            var lights = scene.Lighting?.Direct.Lights ?? []; var lamps = stackalloc Lamp[16]; int lit = Math.Min(16, lights.Count); for (int n = 0; n < lit; n++) lamps[n] = new() { At = new(lights[n].Position, lights[n].Range), Color = new(lights[n].Color * lights[n].Power, 2) }; view.Depth = new(da, q.M43 + da * q.M44, lit, MeatVolumePrototype.MeatScene.XrFocus);
            corners.Clear(); runs.Clear(); if (frame.Overlay is { } over) foreach (var (image, a, b, c, d) in over.Quads)
            {
                int own = image?.Number ?? 0; if (runs.Count == 0 || runs[^1].Image != own) runs.Add(new() { Image = own, From = corners.Count }); corners.AddRange([a, b, c, a, c, d]); var last = runs[^1]; last.Count += 6; runs[^1] = last;
            }
            fixed (Item* i = items) fixed (UiCorner* u = CollectionsMarshal.AsSpan(corners)) fixed (Run* r = CollectionsMarshal.AsSpan(runs)) Page.Draw(&view, i, many, lamps, lit, u, corners.Count, r, runs.Count);
            Texture2DAsset.Sweep();
        }
        public void Present(ForwardFrameInput frame, bool read = false) => BeginPresent(frame);
        public void EndPresent(bool read = false) { }
        public void PreserveOutputAspect() { }
        public byte[] CaptureDiagnosticRgba() { var all = new byte[1920 * 1080 * 4]; fixed (byte* p = all) Page.Read(p); return all; }
        public WindowFrameTimings PresentWithTimings(ForwardFrameInput frame) => throw new NotSupportedException();
        public WindowFramePacing InspectFramePacing() => new(0, null);
        public void Dispose() { }
    }
}

namespace Engine.Rendering
{
    /// <summary>What draw.js offers. Text goes over as UTF-16.</summary>
    internal static unsafe partial class Page
    {
        [DllImport("__Internal", EntryPoint = "web_program")] internal static extern void Program(char* name, int length, char* glsl, int size, int lit, int lamps);
        [DllImport("__Internal", EntryPoint = "web_material")] internal static extern void Material(int number, char* line, int length, int clear);
        [DllImport("__Internal", EntryPoint = "web_texture")] internal static extern void Texture(int number, int width, int height, byte* rgba, int srgb, int mips, int repeat);
        [DllImport("__Internal", EntryPoint = "web_free_texture")] internal static extern void FreeTexture(int number);
        [DllImport("__Internal", EntryPoint = "web_text")] internal static extern void Text(int number, char* text, int length, float size, int width, int height, int middle, int weight);
        [DllImport("__Internal", EntryPoint = "web_mesh")] internal static extern void Mesh(int slot, void* vertices, int count, uint* indices, int many, void* colors, int tinted, int recolor);
        [DllImport("__Internal", EntryPoint = "web_fur_ready")] internal static extern int FurReady();
        [DllImport("__Internal", EntryPoint = "web_fur")] internal static extern void Fur(int slot, void* poses, int faces, void* guides, int density);
        [DllImport("__Internal", EntryPoint = "web_free_mesh")] internal static extern void FreeMesh(int slot);
        [DllImport("__Internal", EntryPoint = "web_draw")] internal static extern void Draw(void* view, void* items, int many, void* lamps, int lit, void* corners, int points, void* runs, int count);
        [DllImport("__Internal", EntryPoint = "web_read")] internal static extern void Read(byte* rgba);
        [DllImport("__Internal", EntryPoint = "web_photo")] internal static extern void Photo(char* text, int length);
        [DllImport("__Internal", EntryPoint = "web_album")] internal static extern void Album();
        [DllImport("__Internal", EntryPoint = "web_run")] internal static extern void Run(delegate* unmanaged<int> frame, delegate* unmanaged<int, int, float, float, void> pointer, delegate* unmanaged<int, int, void> key, delegate* unmanaged<float, void> wheel, delegate* unmanaged<void> renew, delegate* unmanaged<int, short*> hear, delegate* unmanaged<int, int> command);
        [DllImport("__Internal", EntryPoint = "web_files")] internal static extern void Files(char* folder, int length);
    }
}

