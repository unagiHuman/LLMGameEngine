using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Engine.Rendering;
using N = System.Numerics;

namespace Engine.Three;

public static partial class THREE
{
    public const Side FrontSide = Side.FrontSide;
    public const Side BackSide = Side.BackSide;
    public const Side DoubleSide = Side.DoubleSide;

    public enum Side { FrontSide = 0, BackSide = 1, DoubleSide = 2 }

    /// <summary>A reference shared by any number of ShaderMaterial uniforms dictionaries.</summary>
    public sealed class Uniform(object? value)
    {
        private UniformValue current = UniformValue.From(value);

        [System.Diagnostics.CodeAnalysis.AllowNull]
        public UniformValue value { get => current; set => current = value ?? UniformValue.Empty; }

        /// <summary>Read or assign a value already stored in an object variable.</summary>
        public object? rawValue { get => current.RawValue; set => current = UniformValue.From(value); }
    }

    public sealed class Uniforms : Dictionary<string, Uniform>
    {
        public Uniforms() : base(StringComparer.Ordinal) { }
    }

    public sealed class ShaderMaterialParameters : MaterialBlendingParameters
    {
        public Uniforms uniforms { get; init; } = new();
        public Dictionary<string, object?> defines { get; init; } = new(StringComparer.Ordinal);
        public string? vertexShader { get; init; }
        public string? fragmentShader { get; init; }
        public Side side { get; init; } = Side.FrontSide;
        public bool transparent { get; init; }
        public bool depthWrite { get; init; } = true;
        public bool depthTest { get; init; } = true;
        public bool forceSinglePass { get; init; } = true;
        public bool lights { get; init; }
        public bool fog { get; init; }
        public bool visible { get; init; } = true;
        public double opacity { get; init; } = 1;
        public bool toneMapped { get; init; } = true;
        public Dictionary<string, bool> extensions { get; init; } = new(StringComparer.Ordinal);
        /// <summary>null or THREE.GLSL1 for GLSL ES 1.00 spelling; THREE.GLSL3 for in/out and up to four located vec4 outputs.</summary>
        public string? glslVersion { get; init; }

        /// <summary>Optional engine bound in local mesh units for culling displaced vertices. Omit to use the original geometry bounds.</summary>
        public float? displacementBound { get; init; }
    }

    /// <summary>Author-provided shaders using the same typed GLSL subset and raster state as ShaderMaterial.</summary>
    public sealed class RawShaderMaterial(ShaderMaterialParameters? parameters = null,
        [CallerFilePath] string file = "", [CallerLineNumber] int line = 0) : ShaderMaterial(parameters, file, line);

    /// <summary>A named Forward shader recipe. Source and pipeline state are selected at Cook time.</summary>
    public partial class ShaderMaterial : Material
    {
        public Uniforms uniforms { get; }
        public Dictionary<string, object?> defines { get; }
#if SHADER_DEVELOPMENT_WORKER
        public string vertexShader { get; private set; }
        public string fragmentShader { get; private set; }
        internal ShaderMaterial DevelopmentCopy(string vertex, string fragment)
        {
            var copy = (ShaderMaterial)MemberwiseClone();
            copy.vertexShader = vertex;
            copy.fragmentShader = fragment;
            return copy;
        }
#else
        public string vertexShader { get; private set; }
        public string fragmentShader { get; private set; }
#endif
        public string? glslVersion { get; }
        /// <summary>depthWrite and depthTest can change until the end of ThreeScene.Create(), when Cook builds the pipeline.</summary>
        public bool depthWrite { get => writesDepth; set => writesDepth = BeforeCook(writesDepth, value, "depthWrite"); }
        public bool depthTest { get => testsDepth; set => testsDepth = BeforeCook(testsDepth, value, "depthTest"); }
        private bool writesDepth, testsDepth;
        private bool BeforeCook(bool current, bool value, string name) => value == current || !definesCooked ? value
            : throw ThreeContract.Unsupported($"ShaderMaterial.{name} changed after Create()", "Set it before the end of Create(), or create one material per state and switch mesh.material.");
        public bool forceSinglePass { get; }
        public bool fog { get; set; }
        public bool toneMapped { get; }
        public float? displacementBound { get; }
        internal (string Name, string Binding, ShaderValueType Type)[] UniformLayout { get; private set; }
        private (string Name, string[] Columns)[] matrixLayout;
        private UniformArray[] arrayLayout;
        // The uniforms entries (names and value kinds) that the layout was captured from.
        private string layoutSource;
        private int inactiveSamplers;
        public IReadOnlyDictionary<string, Texture> Samplers { get; private set; }
        internal string[] SamplerNames { get; private set; }
        internal bool UsedAsQuad { get; set; }
        internal bool CustomVertexShader { get; }
        /// <summary>Binds enginePointViewport (target pixels) for screen-space vertex expansion (lines).</summary>
        internal bool ViewportExtent { get; init; }
        /// <summary>Copies owner material values into uniforms before they are read (LineBasicMaterial).</summary>
        internal Action? BeforeRead { get; init; }

        private Side cookedSide;
        private bool cookedTransparent;
        private readonly string sourceFile;
        private readonly int sourceLine;
        private string definePrefix;
        private int defineLines;
        private readonly bool activeSamplersOnly;
        // Declared sampler2D uniforms without a texture (value null or no uniforms entry). WebGL samples an empty
        // texture there; Cook binds a 1x1 transparent black DataTexture unless a texture is assigned first.
        private HashSet<string> defaultSamplers = new(StringComparer.Ordinal);
        private int missingSamplers;
        private int checkedDefineRevision;
        private bool definesCooked;

        public ShaderMaterial(ShaderMaterialParameters? parameters) : this(parameters, register: true) { }

        [OverloadResolutionPriority(1)]
        public ShaderMaterial(ShaderMaterialParameters? parameters = null,
            [CallerFilePath] string file = "", [CallerLineNumber] int line = 0) : this(parameters, true, file, line) { }

        internal ShaderMaterial(ShaderMaterialParameters? parameters, bool register, string file = "", int line = 0)
        {
            (sourceFile, sourceLine) = (file, line);
            parameters ??= new();
            if (parameters.extensions.Count != 0)
                throw ThreeContract.Unsupported("ShaderMaterial.extensions." + parameters.extensions.Keys.First());
            if (parameters.lights)
                throw ThreeContract.Unsupported("ShaderMaterial.lights = true", "Supply lighting through uniforms and your fragmentShader in P0.");
            if (parameters.fog)
                throw UnsupportedProperty("ShaderMaterial.fog", "Apply fog in fragmentShader or use MeshStandardMaterial.");
            if (!Enum.IsDefined(parameters.side)) throw ThreeContract.Unsupported("ShaderMaterial.side");
            if (parameters.displacementBound is { } bound) ShaderGlslCompiler.ValidateDisplacementBound(bound, null);
            uniforms = parameters.uniforms;
            defines = parameters.defines;
            (definePrefix, defineLines) = FormatDefines(defines);
            CustomVertexShader = parameters.vertexShader is not null;
            vertexShader = parameters.vertexShader ?? "void main() { gl_Position = projectionMatrix * modelViewMatrix * vec4(position, 1.0); }";
            fragmentShader = parameters.fragmentShader ?? "void main() { gl_FragColor = vec4(1.0, 0.0, 0.0, 1.0); }";
            glslVersion = parameters.glslVersion;
            if (glslVersion is not (null or GLSL1 or GLSL3))
                throw ThreeContract.Unsupported($"ShaderMaterial.glslVersion '{glslVersion}'", "Use THREE.GLSL1 or THREE.GLSL3.");
            if (glslVersion == GLSL3)
            {
                vertexShader = ThreeGlsl3.Vertex(vertexShader);
                OutputNames = ThreeGlsl3.MultipleOutputs(fragmentShader);
                fragmentShader = OutputNames.Length == 0 ? ThreeGlsl3.Fragment(fragmentShader) : ThreeGlsl3.MultipleFragment(fragmentShader);
            }
            (vertexShader, fragmentShader) = (IntUniforms(vertexShader), IntUniforms(fragmentShader));
            (side, transparent, depthWrite, forceSinglePass, displacementBound) =
                (parameters.side, parameters.transparent, parameters.depthWrite, parameters.forceSinglePass, parameters.displacementBound);
            depthTest = parameters.depthTest;
            InitializeBlend(parameters);
            (cookedSide, cookedTransparent, visible, opacity) = (side, transparent, parameters.visible, parameters.opacity);
            toneMapped = parameters.toneMapped;
            CheckUniformNames();
            // Sources with #include keep every texture uniform, since an included chunk may name it.
            activeSamplersOnly = register && parameters.fragmentShader is not null &&
                !vertexShader.Contains("#include", StringComparison.Ordinal) && !fragmentShader.Contains("#include", StringComparison.Ordinal);
            (Samplers, SamplerNames) = SelectSamplers();
            (matrixLayout, arrayLayout, UniformLayout, layoutSource) = CaptureUniformLayout();
            if (register) resourceRegistration?.Materials.Add(this);
        }

        private void CheckUniformNames()
        {
            foreach (string name in uniforms.Keys)
            {
                if (!ShaderTypes.Identifier(name) || name.StartsWith("engineThree", StringComparison.Ordinal) || name.StartsWith("gl_", StringComparison.Ordinal) ||
                    name is "position" or "normal" or "uv" or "instanceMatrix" or "instanceColor" or "modelMatrix" or "modelViewMatrix" or "projectionMatrix" or
                        "viewMatrix" or "normalMatrix" or "cameraPosition" or "worldNormal" or "worldPosition" or
                        "sampled" or "factor" or "metallic" or "roughness" or "worldTangent" or "worldBitangent" or "worldViewDirection")
                    throw new RenderContractException("THREE_SHADER_UNIFORM_NAME", $"ShaderMaterial.uniforms['{name}'] conflicts with a built-in or is not a GLSL identifier.");
            }
        }

        private ((string Name, string[] Columns)[], UniformArray[], (string Name, string Binding, ShaderValueType Type)[], string) CaptureUniformLayout()
        {
            var matrices = uniforms.Where(pair => pair.Value?.rawValue is Matrix3 or Matrix4)
                .Select(pair => (pair.Key, Enumerable.Range(0, pair.Value.rawValue is Matrix3 ? 3 : 4)
                    .Select(i => MatrixColumn(pair.Key, i)).ToArray())).ToArray();
            var arrays = uniforms.Where(pair => pair.Value?.rawValue is System.Collections.IList)
                .Select(pair => UniformArray.Capture(pair.Key, (System.Collections.IList)pair.Value.rawValue!)).ToArray();
            // A null value that no sampler declaration claims is ignored, as WebGL ignores an inactive uniform.
            var values = uniforms.Where(pair => !Samplers.ContainsKey(pair.Key) && pair.Value is not { rawValue: null } &&
                    pair.Value?.rawValue is not (Texture or Matrix3 or Matrix4 or System.Collections.IList))
                .Select(pair => (pair.Key, UniformBinding(pair.Key), ReadUniform(pair.Key, pair.Value).Type)).ToArray();
            return (matrices, arrays, values, LayoutSource());
        }

        private string LayoutSource()
        {
            var text = new System.Text.StringBuilder();
            foreach (var (name, uniform) in uniforms)
                text.Append(name).Append('=').Append(uniform?.rawValue switch
                {
                    null => "null",
                    Texture => "texture",
                    Array array => array.GetType().Name + "[" + array.Length.ToString(System.Globalization.CultureInfo.InvariantCulture) + "]",
                    System.Collections.IList list => list.GetType().ToString() + "[" + list.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) + "]",
                    var value => value.GetType().Name
                }).Append(';');
            return text.ToString();
        }

        /// <summary>
        /// WebGL compiles a program at its first draw with the uniforms the material holds then. Entries added to the
        /// uniforms dictionary (often one shared by several materials) after construction and before the end of
        /// ThreeScene.Create() are part of the cooked layout. Later layout changes are still rejected by CheckLayout.
        /// </summary>
        private void RefreshCookLayout()
        {
            if (LayoutSource() == layoutSource) return;
            CheckUniformNames();
            (vertexShader, fragmentShader) = (IntUniforms(vertexShader), IntUniforms(fragmentShader));
            passUnnamed = null;
            (Samplers, SamplerNames) = SelectSamplers();
            (matrixLayout, arrayLayout, UniformLayout, layoutSource) = CaptureUniformLayout();
        }

        // As in WebGL, a texture uniform that the GLSL never names is not an active sampler: it is neither bound
        // nor a read of its target (a depth material that shares uniforms with its shadow receiver stays in the shadow view).
        private (IReadOnlyDictionary<string, Texture>, string[]) SelectSamplers()
        {
            bool activeOnly = activeSamplersOnly;
            // A name counts only where main() can reach it after the material's defines select #ifdef branches
            // (WebGL drops uniforms of dead functions and removed branches from the active set too).
            string? liveVertex = activeOnly ? ThreeGlslActiveNames.ActiveText(vertexShader, defines) ?? vertexShader : null;
            string? liveFragment = activeOnly ? ThreeGlslActiveNames.ActiveText(fragmentShader, defines) ?? fragmentShader : null;
            bool Named(string name) => !activeOnly || Regex.IsMatch(liveVertex!, @"\b" + Regex.Escape(name) + @"\b") ||
                Regex.IsMatch(liveFragment!, @"\b" + Regex.Escape(name) + @"\b");
            var declared = DeclaredSamplers();
            var selected = new Dictionary<string, Texture>(StringComparer.Ordinal);
            var defaults = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (name, uniform) in uniforms)
            {
                if (uniform?.rawValue is Texture texture) { if (Named(name)) selected.Add(name, texture); }
                else if (uniform is { rawValue: null } && declared.TryGetValue(name, out var kind) &&
                    (kind != "sampler2D" || Named(name) || Regex.IsMatch(fragmentShader, @"\buniform\s+sampler2D\s+" + Regex.Escape(name) + @"\s*;")))
                {
                    selected.Add(name, UnboundSampler);
                    if (kind == "sampler2D") defaults.Add(name);
                }
            }
            int missing = 0;
            foreach (var (name, kind) in declared)
                // A missing name binds the default even where the active-name scan misses a use: it reads no target.
                if (kind == "sampler2D" && !uniforms.ContainsKey(name))
                {
                    selected.Add(name, UnboundSampler);
                    defaults.Add(name);
                    missing++;
                }
            (defaultSamplers, missingSamplers) = (defaults, missing);
            inactiveSamplers = uniforms.Count(pair => pair.Value?.rawValue is Texture && !selected.ContainsKey(pair.Key));
            return (new System.Collections.ObjectModel.ReadOnlyDictionary<string, Texture>(selected), selected.Keys.ToArray());
        }

        /// <summary>Sampler uniforms declared at file scope of either stage, by name, with their GLSL type.</summary>
        private Dictionary<string, string> DeclaredSamplers()
        {
            var declared = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string source in new[] { fragmentShader, vertexShader })
                foreach (Match declaration in Regex.Matches(source,
                    @"\buniform\s+(?:(?:lowp|mediump|highp)\s+)?(sampler2D|sampler2DShadow|samplerCube)\s+([^;{}()]*);"))
                    foreach (string part in declaration.Groups[2].Value.Split(','))
                        if (Regex.Match(part, @"^\s*([A-Za-z_]\w*)\s*$") is { Success: true } name)
                            declared.TryAdd(name.Groups[1].Value, declaration.Groups[1].Value);
            return declared;
        }

        /// <summary>
        /// Cook reads defines as WebGL compiles a program at its first draw: a change made after construction and
        /// before the end of ThreeScene.Create() is used. Later changes need needsUpdate and a new Cook (see CheckLayout).
        /// Declared sampler2D uniforms that still have no texture then read a 1x1 transparent black DataTexture.
        /// </summary>
        internal void RefreshCookDefinesAndDefaults(Action<DataTexture> register)
        {
            RefreshCookLayout();
            if (!definesCooked) (cookedSide, cookedTransparent) = (side, transparent);
            definesCooked = true;
            checkedDefineRevision = Revision;
            var (source, lines) = FormatDefines(defines);
            if (source != definePrefix)
            {
                (definePrefix, defineLines) = (source, lines);
                passUnnamed = null;
                (Samplers, SamplerNames) = SelectSamplers();
            }
            Dictionary<string, Texture>? next = null;
            foreach (string name in defaultSamplers)
                if (Samplers[name] == UnboundSampler && uniforms.GetValueOrDefault(name)?.rawValue is null)
                {
                    var empty = new DataTexture(new byte[4], 1, 1);
                    register(empty);
                    (next ??= new(Samplers, StringComparer.Ordinal))[name] = empty;
                }
            if (next is not null) Samplers = new System.Collections.ObjectModel.ReadOnlyDictionary<string, Texture>(next);
        }

        internal string DiagnosticLabel(string id) => !string.IsNullOrWhiteSpace(name)
            ? $"material '{name}' ({id})"
            : sourceFile.Length != 0 ? $"ShaderMaterial at {sourceFile}:{sourceLine} ({id})" : $"ShaderMaterial '{id}'";

        internal RenderContractException GlslDiagnostic(string id, string stage, ShaderBuildException error, int prefixLines = 0)
        {
            var diagnostic = error.Diagnostic;
            var at = diagnostic.Source is { Line: > 0 } origin ? origin : new ShaderSourceSpan(stage, 1, 1);
            if (at.File == stage && prefixLines != 0)
                at = at with { Line = Math.Max(1, at.Line - prefixLines) };
            string symbol = diagnostic.Actual ?? at.Symbol;
            string detail = symbol.Length == 0 ? "" : $" [{symbol}]";
            return new RenderContractException("THREE_SHADER_GLSL",
                $"{DiagnosticLabel(id)}, GLSL {at.File}:{at.Line}:{at.Column}{detail}: {error.Message}", at, diagnostic.NodeId)
            {
                Hint = diagnostic.Code == "SHADER_GLSL_SYMBOL"
                    ? $"Declare '{symbol}' before use. For GLSL3 set glslVersion = THREE.GLSL3 and match vertex out to fragment in by type and name. For a uniform, declare it in GLSL and set uniforms[\"{symbol}\"]. {diagnostic.Hint}".TrimEnd()
                    : diagnostic.Hint ?? "Check the named GLSL expression and its declaration at the reported location."
            };
        }

        /// <summary>Declares the texture uniforms that main() never reaches (see Samplers) so that dead functions still resolve.</summary>
        internal void BindInactiveSamplers(ShaderGlslCompiler compiler, string source)
        {
            if (inactiveSamplers == 0) return;
            foreach (Match declaration in Regex.Matches(source, @"\buniform\s+(?:(?:lowp|mediump|highp)\s+)?(sampler2D|sampler2DShadow|samplerCube)\s+([^;]*);"))
                foreach (string part in declaration.Groups[2].Value.Split(','))
                {
                    string name = part.Trim();
                    if (uniforms.TryGetValue(name, out var uniform) && uniform?.rawValue is Texture && !Samplers.ContainsKey(name))
                        compiler.BindInactiveSampler(name, declaration.Groups[1].Value, $"ShaderMaterial '{this.name}'");
                }
        }

        internal ShaderExpr<ShaderFloat4> CompileThreePass(ShaderGlslCompiler compiler, string source, string id)
        {
            BindInactiveSamplers(compiler, source);
            compiler.ThreeControlFlow = true;
            string stage = id + ".frag";
            try { return compiler.CompilePass(source, stage); }
            catch (ShaderBuildException error) { throw GlslDiagnostic(id, stage, error, defineLines); }
        }

        private static readonly Texture UnboundSampler = new();

        /// <summary>
        /// Cook reads each sampler's texture at the end of ThreeScene.Create(), as WebGL reads the uniform
        /// value at the first draw. A uniform assigned another Texture after the material was constructed
        /// (for example a placeholder replaced by a baked DataTexture) is bound as that texture. The sampler
        /// names stay fixed; after Cook a changed texture is still checked against the cooked producer.
        /// </summary>
        internal void RefreshCookSamplers(Func<Texture, Texture, bool>? accept = null)
        {
            Dictionary<string, Texture>? next = null;
            foreach (var (name, texture) in Samplers)
                if (uniforms.TryGetValue(name, out var uniform) && uniform?.rawValue is Texture current && current != texture &&
                    (accept is null || accept(texture, current)))
                    (next ??= new(Samplers, StringComparer.Ordinal))[name] = current;
            if (next is not null) Samplers = new System.Collections.ObjectModel.ReadOnlyDictionary<string, Texture>(next);
        }

        /// <summary>
        /// WebGL reads a sampler uniform at each draw. A declared sampler2D that was still null at the end of
        /// ThreeScene.Create() (cooked as the 1x1 default) but holds a texture when the recording frame draws
        /// is bound to that texture. <paramref name="recorded"/> returns the value at the first draw (or null).
        /// Returns the defaults that no longer bind this material's sampler. After this, setting the uniform
        /// back to null is rejected: the cooked binding reads the recorded texture, not an empty one.
        /// </summary>
        internal List<Texture>? BindRecordedSamplers(Func<string, Texture?> recorded)
        {
            List<Texture>? released = null;
            List<string>? bound = null;
            Dictionary<string, Texture>? next = null;
            foreach (string name in defaultSamplers)
            {
                if (!uniforms.ContainsKey(name) || Samplers[name] is not DataTexture cooked) continue;
                if (recorded(name) is not { } value || value == cooked || value == UnboundSampler) continue;
                (next ??= new(Samplers, StringComparer.Ordinal))[name] = value;
                (released ??= []).Add(cooked);
                (bound ??= []).Add(name);
            }
            if (next is null) return null;
            foreach (string name in bound!) defaultSamplers.Remove(name);
            Samplers = new System.Collections.ObjectModel.ReadOnlyDictionary<string, Texture>(next);
            return released;
        }

        /// <summary>The current texture of a sampler uniform, or null when it holds none.</summary>
        internal Texture? CurrentTexture(string name)
            => uniforms.TryGetValue(name, out var uniform) && uniform?.rawValue is Texture texture ? texture : null;

        /// <summary>Fixed storage for the values one fullscreen draw call reads (see WebGLRenderer.QuadCall).</summary>
        internal sealed class PassValueSink(ThreeUniformValue[] values)
        {
            internal readonly ThreeUniformValue[] Values = values;
            internal int Count;
        }

        /// <summary>Copy the values a fullscreen pass binds, in <see cref="ReadValues"/> order, without allocating.</summary>
        internal void CapturePassValues(PassValueSink sink)
        {
            sink.Count = 0;
            SubmitValues<PassValueSink>(null, sink, static (target, _, _, value) =>
            {
                if (target.Count == target.Values.Length)
                    throw ThreeContract.Unsupported("ShaderMaterial.uniforms layout changed",
                        "Add or remove uniforms entries before the end of Create(); Cook reads the uniforms dictionary then, like WebGL's first compile.");
                target.Values[target.Count++] = value;
            }, pass: true);
            if (sink.Count != sink.Values.Length)
                throw ThreeContract.Unsupported("ShaderMaterial.uniforms layout changed",
                    "Add or remove uniforms entries before the end of Create(); Cook reads the uniforms dictionary then, like WebGL's first compile.");
        }

        internal Texture SamplerValue(string name)
            => uniforms.TryGetValue(name, out var uniform) && uniform?.rawValue is Texture texture ? texture
                : defaultSamplers.Contains(name) && uniform?.rawValue is null ? Samplers[name]
                : throw new RenderContractException("THREE_SHADER_UNIFORM_TYPE", $"ShaderMaterial.uniforms['{name}'].value requires a Texture.");

        internal void CheckLayout()
        {
            _ = CaptureBlend();
            if (definesCooked && checkedDefineRevision != Revision)
            {
                if (FormatDefines(defines).Source != definePrefix)
                    throw new RenderContractException("THREE_SHADER_DEFINES_CHANGED",
                        "ShaderMaterial.defines changed after Cook and needsUpdate was set. Cook reads defines at the end of ThreeScene.Create(), " +
                        "like WebGL's first compile, and a product cannot compile a new variant at run time.")
                    { Hint = "Set defines before the end of Create(), or create one material per define set and switch mesh.material." };
                checkedDefineRevision = Revision;
            }
            if (fog) throw UnsupportedProperty("ShaderMaterial.fog", "Apply fog in fragmentShader or use MeshStandardMaterial.");
            if (!definesCooked) (cookedSide, cookedTransparent) = (side, transparent);
            if (side != cookedSide || transparent != cookedTransparent || opacity != 1)
                throw ThreeContract.Unsupported("ShaderMaterial.side, transparent or opacity changed", "Set side and transparent before the end of Create() and write alpha in fragmentShader.");
            if (uniforms.Count != UniformLayout.Length + matrixLayout.Length + arrayLayout.Length + Samplers.Count - missingSamplers + inactiveSamplers +
                IgnoredNullUniforms())
                throw ThreeContract.Unsupported("ShaderMaterial.uniforms layout changed",
                    "Add or remove uniforms entries before the end of Create(); Cook reads the uniforms dictionary then, like WebGL's first compile.");
        }

        private int IgnoredNullUniforms()
        {
            int count = 0;
            foreach (var (name, uniform) in uniforms)
                if (uniform is { rawValue: null } && !Samplers.ContainsKey(name)) count++;
            return count;
        }

        public IReadOnlyDictionary<string, float[]> InitialValues(ShaderProgram program)
            => ReadValues(pass: true).Where(input => program.Parameters.Any(p => p.Kind == "uniform" && p.Name == input.Name))
                .ToDictionary(input => input.Name, input => input.Value.Components(), StringComparer.Ordinal);

        public void BindValues(ShaderGraphBuilder graph, ShaderGlslCompiler glsl) => BindValues(graph, glsl, pass: false);

        /// <summary>
        /// A fullscreen pass declares only the uniforms its GLSL names. As in WebGL, a uniforms entry that the
        /// pass source never names is not an active uniform: it is neither bound, cooked nor read per frame.
        /// </summary>
        internal void BindPassValues(ShaderGraphBuilder graph, ShaderGlslCompiler glsl) => BindValues(graph, glsl, pass: true);

        private HashSet<string>? passUnnamed;

        /// <summary>Uniform names (not bindings) that the pass source never names. Empty with #include, which may name any.</summary>
        private HashSet<string> PassUnnamed => passUnnamed ??= FindPassUnnamed();

        private HashSet<string> FindPassUnnamed()
        {
            var unnamed = new HashSet<string>(StringComparer.Ordinal);
            string text = definePrefix + fragmentShader + (CustomVertexShader ? "\n" + vertexShader : "");
            if (text.Contains("#include", StringComparison.Ordinal)) return unnamed;
            foreach (string name in UniformLayout.Select(input => input.Name).Concat(matrixLayout.Select(matrix => matrix.Name))
                         .Concat(arrayLayout.Select(array => array.Name)))
                if (!Regex.IsMatch(text, @"\b" + Regex.Escape(name) + @"\b")) unnamed.Add(name);
            return unnamed;
        }

        private bool Skips(bool pass, string name) => pass && PassUnnamed.Contains(name);

        private void BindValues(ShaderGraphBuilder graph, ShaderGlslCompiler glsl, bool pass)
        {
            foreach (var (name, binding, type) in UniformLayout)
            {
                if (Skips(pass, name)) continue;
                // Compute parameters are numeric. Preserve the declared bool in GLSL
                // and the existing 0/1 component used by InitialValues and snapshots.
                if (glsl.ThreeComputeUniforms && type == ShaderValueType.Bool)
                    glsl.Bind(GlslUniformName(name), graph.Less(graph.Constant(0f), graph.Uniform<ShaderFloat>(binding)));
                else
                    ThreeMaterialRecipe.BindUniform(graph, glsl, GlslUniformName(name), binding, type);
            }
            foreach (var (name, columns) in matrixLayout)
                if (Skips(pass, name)) continue;
                else if (columns.Length == 3)
                    glsl.BindMatrix(name, columns.Select(column => graph.Uniform<ShaderFloat3>(column)).ToArray());
                else
                    glsl.BindMatrix(name, columns.Select(column => graph.Uniform<ShaderFloat4>(column)).ToArray());
            foreach (var array in arrayLayout)
                if (!Skips(pass, array.Name)) array.Bind(graph, glsl);
        }

        internal void SubmitValues(string id, Action<string, string, ThreeUniformValue> submit)
            => SubmitValues(id, submit, static (callback, pass, name, value) => callback(pass!, name, value));

        internal void SubmitPostValues(string? id, bool compute, Action<string?, string, ThreeUniformValue> submit)
            => SubmitValues(id, (submit, compute), static (state, pass, name, value) => state.submit(pass, name, value.ForPost(state.compute)), pass: true);

        private void SubmitValues<T>(string? id, T state, Action<T, string?, string, ThreeUniformValue> submit, bool pass = false)
        {
            BeforeRead?.Invoke();
            foreach (var (name, binding, type) in UniformLayout)
                if (!Skips(pass, name)) submit(state, id, binding, Read(name, type));
            foreach (var (name, columns) in matrixLayout)
            {
                if (Skips(pass, name)) continue;
                var matrix = ReadMatrix(name, columns.Length);
                for (int i = 0; i < columns.Length; i++)
                    submit(state, id, columns[i], MatrixValue(name, matrix, i));
            }
            foreach (var array in arrayLayout)
            {
                if (Skips(pass, array.Name)) continue;
                foreach (var (name, value) in array.Values(uniforms.GetValueOrDefault(array.Name)?.rawValue))
                    submit(state, id, name, value);
            }
        }

        private object ReadMatrix(string name, int size)
        {
            var matrix = uniforms.GetValueOrDefault(name)?.rawValue;
            if (size == 3 && matrix is not Matrix3 || size == 4 && matrix is not Matrix4)
                throw new RenderContractException("THREE_SHADER_UNIFORM_TYPE", $"ShaderMaterial.uniforms['{name}'].value requires Matrix{size}.");
            return matrix!;
        }

        private static ThreeUniformValue MatrixValue(string name, object matrix, int i) => matrix is Matrix3 mat3
            ? FiniteUniform(name, ShaderValueType.Float3, new(mat3.Column(i), 0))
            : FiniteUniform(name, ShaderValueType.Float4, ((Matrix4)matrix).Column(i));

        /// <summary>Read every uniform value. With pass, only the uniforms that a fullscreen pass binds (see BindPassValues).</summary>
        internal IEnumerable<(string Name, ThreeUniformValue Value)> ReadValues(bool pass = false)
        {
            BeforeRead?.Invoke();
            foreach (var (name, binding, type) in UniformLayout)
                if (!Skips(pass, name)) yield return (binding, Read(name, type));
            foreach (var (name, columns) in matrixLayout)
            {
                if (Skips(pass, name)) continue;
                int size = columns.Length;
                var matrix = ReadMatrix(name, size);
                for (int i = 0; i < size; i++) yield return (columns[i], MatrixValue(name, matrix, i));
            }
            foreach (var array in arrayLayout)
            {
                if (Skips(pass, array.Name)) continue;
                foreach (var value in array.Values(uniforms.GetValueOrDefault(array.Name)?.rawValue))
                    yield return value;
            }
        }

        private static string MatrixColumn(string name, int i)
            => "engineThreeMatrix" + i.ToString(CultureInfo.InvariantCulture) + "_" + name;

        internal string UniformSignature() => string.Join("\n",
            UniformLayout.Select(input => input.Name + ":" + input.Type)
                .Concat(matrixLayout.Select(matrix => matrix.Columns.Length == 4 ? matrix.Name : matrix.Name + ":mat3"))
                .Concat(arrayLayout.Select(array => FormattableString.Invariant($"{array.Name}:{array.ElementType.Name}[]:{array.Length}"))));

        private static (string Source, int Lines) FormatDefines(Dictionary<string, object?> defines)
        {
            if (defines.Count == 0) return ("", 0);
            var source = new System.Text.StringBuilder();
            int lines = 0;
            foreach (var (name, value) in defines)
            {
                if (!ShaderTypes.Identifier(name))
                    throw new RenderContractException("THREE_SHADER_DEFINE", $"ShaderMaterial.defines['{name}'] requires a GLSL identifier.");
                if (value is false) continue;
                string text = value switch
                {
                    null => "null",
                    true => "true",
                    IFormattable number => number.ToString(null, CultureInfo.InvariantCulture),
                    _ => value.ToString() ?? ""
                };
                if (text.IndexOfAny(['\r', '\n']) >= 0 || text.TrimEnd().EndsWith('\\'))
                    throw new RenderContractException("THREE_SHADER_DEFINE", $"ShaderMaterial.defines['{name}'] must fit on one GLSL line.");
                source.Append("#define ").Append(name).Append(' ').Append(text).Append('\n');
                lines++;
            }
            return (source.ToString(), lines);
        }

        // 'uniform int name;' reads a number uniform (Three.js uniform1i). Uniforms are stored as floats, so the declaration
        // line becomes a macro that converts the float uniform engineThreeInt<name>; the line count stays the same.
        private const string IntUniformPrefix = "engineThreeInt";
        private readonly HashSet<string> intUniforms = new(StringComparer.Ordinal);

        private string IntUniforms(string source)
            => Regex.Replace(source, @"^[ \t]*uniform[ \t]+(?:(?:highp|mediump|lowp)[ \t]+)?int[ \t]+(\w+)[ \t]*;[ \t]*$", match =>
            {
                string name = match.Groups[1].Value;
                if (uniforms.GetValueOrDefault(name)?.rawValue is not (int or double or float)) return match.Value;
                intUniforms.Add(name);
                return $"#define {name} int({IntUniformPrefix}{name})";
            }, RegexOptions.Multiline);

        private string GlslUniformName(string name) => intUniforms.Contains(name) ? IntUniformPrefix + name : name;

        internal string[] OutputNames { get; } = [];
        internal string CookVertexSource => definePrefix + vertexShader;
        /// <summary>Vertex source of a built-in material on instances: it applies instanceMatrix as the Three.js material does.</summary>
        internal virtual string? InstancedVertexShader => null;
        internal string? CookInstancedVertexSource => InstancedVertexShader is { } source ? definePrefix + source : null;
        internal int DefineLines => defineLines;
        internal bool InvertFrontFacing => cookedSide == BackSide && (fragmentShader.Contains("gl_FrontFacing", StringComparison.Ordinal)
            || definePrefix.Contains("gl_FrontFacing", StringComparison.Ordinal));

        /// <summary>Expand the supported Three chunks for a linear target or the final display pass.</summary>
        public string FragmentSource(bool encodeForDisplay = false) => ExpandFragmentChunks(encodeForDisplay, useDisplaySettings: false);

        internal string ThreeFragmentSource(bool screen) => ExpandFragmentChunks(screen, useDisplaySettings: true);

        private string ExpandFragmentChunks(bool screen, bool useDisplaySettings)
        {
            const string colorChunk = @"^[ \t]*#[ \t]*include[ \t]+<colorspace_fragment>[ \t]*\r?$";
            const string toneChunk = @"^[ \t]*#[ \t]*include[ \t]+<tonemapping_fragment>[ \t]*\r?$";
            const string packingChunk = @"^[ \t]*#[ \t]*include[ \t]+<packing>[ \t]*\r?$";
            const string encode = "gl_FragColor = vec4(mix(12.92 * gl_FragColor.rgb, " +
                "1.055 * pow(max(gl_FragColor.rgb, vec3(0.0)), vec3(1.0 / 2.4)) - 0.055, " +
                "step(vec3(0.0031308), gl_FragColor.rgb)), gl_FragColor.a);";
            const string encodeChunk = "gl_FragColor.rgb = engineThreeColorChunk(gl_FragColor.rgb);";
            const string mapChunk = "gl_FragColor.rgb = engineThreeToneChunk(gl_FragColor.rgb);";
            var source = Regex.Replace(fragmentShader, colorChunk, screen ? useDisplaySettings ? encodeChunk : encode : "", RegexOptions.Multiline);
            source = Regex.Replace(source, toneChunk, screen && useDisplaySettings ? mapChunk : "", RegexOptions.Multiline);
            return definePrefix + Regex.Replace(source, packingChunk,
                "float perspectiveDepthToViewZ(float depth, float nearPlane, float farPlane) { return nearPlane*farPlane / ((farPlane-nearPlane)*depth-farPlane); }",
                RegexOptions.Multiline);
        }

        internal bool UsesFullscreenVertex() => FullscreenVarying is not null;

        // The common screen-plane vertex shader: one vec2 varying set to uv (or to the same value
        // from the position) and gl_Position = vec4(position.xy, 0, 1). It ignores the mesh and camera
        // matrices, so a 2x2 PlaneGeometry covers the target exactly as a fullscreen pass.
        private const string ScreenUv = @"(?:uv|(?<position>position\.xy\*0?\.50*\+(?:0?\.50*|vec2\(0?\.50*\))|0?\.50*\*position\.xy\+(?:0?\.50*|vec2\(0?\.50*\))))";
        private const string ScreenPosition = @"gl_Position=vec4\(position\.xy,0?(?:\.0*)?,1(?:\.0*)?\);";
        private static readonly Regex ScreenPlaneVertex = new(
            @"^varyingvec2(?<name>[A-Za-z_][A-Za-z0-9_]*);voidmain\(\)\{(?:\k<name>=" + ScreenUv + ";" + ScreenPosition +
            "|" + ScreenPosition + @"\k<name>=" + ScreenUv + @";)\}$",
            RegexOptions.CultureInvariant);
        private (string Source, string? Varying, bool FromPosition)? screenVertex;

        private (string Source, string? Varying, bool FromPosition) ScreenVertex
        {
            get
            {
                if (screenVertex is { } known && ReferenceEquals(known.Source, vertexShader)) return known;
                var match = ScreenPlaneVertex.Match(Regex.Replace(vertexShader, @"\s+", ""));
                screenVertex = (vertexShader, match.Success ? match.Groups["name"].Value : null, match.Groups["position"].Success);
                return screenVertex.Value;
            }
        }

        /// <summary>The fragment varying that carries the fullscreen uv, or null when the vertex shader is not a fullscreen one.</summary>
        internal string? FullscreenVarying
            => !CustomVertexShader ? "vUv" : ScreenVertex.Varying;

        /// <summary>The fullscreen uv comes from the position, so the geometry needs no uv attribute.</summary>
        internal bool FullscreenFromPosition => CustomVertexShader && ScreenVertex.FromPosition;

        internal float FullscreenDepth => CustomVertexShader && UsesFullscreenVertex() ? .5f : 0f;

        internal ThreeUniformValue Read(string name, ShaderValueType expected)
        {
            if (!uniforms.TryGetValue(name, out var uniform))
                throw ThreeContract.Unsupported($"ShaderMaterial.uniforms['{name}'] removed after construction", "Cook the new uniform layout.");
            var result = ReadUniform(name, uniform);
            if (result.Type != expected)
                throw new RenderContractException("THREE_SHADER_UNIFORM_TYPE", $"ShaderMaterial.uniforms['{name}'].value requires {expected}, received {result.Type}.");
            return result;
        }

        private static ThreeUniformValue ReadUniform(string name, Uniform? uniform)
        {
            var result = uniform?.rawValue switch
            {
                float n => new ThreeUniformValue(ShaderValueType.Float, new(n, 0, 0, 0)),
                double n => new ThreeUniformValue(ShaderValueType.Float, new(ToFloat(n), 0, 0, 0)),
                int n => new ThreeUniformValue(ShaderValueType.Float, new(n, 0, 0, 0)),
                bool b => new ThreeUniformValue(ShaderValueType.Bool, new(b ? 1 : 0, 0, 0, 0)),
                Vector2 v => new ThreeUniformValue(ShaderValueType.Float2, new(v.value, 0, 0)),
                Vector3 v => new ThreeUniformValue(ShaderValueType.Float3, new(v.value, 0)),
                Vector4 v => new ThreeUniformValue(ShaderValueType.Float4, v.value),
                Color c => new ThreeUniformValue(ShaderValueType.Float3, new(c.value, 0)),
                N.Vector2 v => new ThreeUniformValue(ShaderValueType.Float2, new(v, 0, 0)),
                N.Vector4 v => new ThreeUniformValue(ShaderValueType.Float4, v),
                _ => throw ThreeContract.Unsupported($"ShaderMaterial.uniforms['{name}'].value ({uniform?.rawValue?.GetType().Name ?? "null"})",
                    "Use a scalar, bool, THREE.Vector2, THREE.Vector3, THREE.Vector4, Matrix4, Color, System.Numerics.Vector2 or System.Numerics.Vector4.")
            };
            return FiniteUniform(name, result.Type, result.Value);
        }

        internal ForwardMaterial Forward(string id, bool attributeOffsets = false)
            => new(id, N.Vector4.One, 0, 1, [255, 255, 255, 255], new string('0', 64), "THREE.ShaderMaterial")
        {
            CullWithVertexDisplacement = displacementBound.HasValue,
            UsePremultipliedAttributeOffsets = attributeOffsets && UsesTranslucentProgram,
            RasterState = new()
            {
                Side = side switch { Side.FrontSide => ForwardSide.Front, Side.BackSide => ForwardSide.Back, _ => ForwardSide.Double },
                DepthCompare = ForwardDepthCompare.LessOrEqual,
                DepthTest = depthTest ? null : false,
                DepthWrite = depthWrite,
                ForceSinglePass = forceSinglePass,
                ThreeAlphaToCoverage = alphaToCoverage,
                ColorBlend = CaptureBlend(),
                SortBackToFront = UsesTranslucentProgram
            }
        };
    }

    public readonly record struct ThreeUniformValue(ShaderValueType Type, N.Vector4 Value)
    {
        internal ThreeUniformValue ForPost(bool compute) =>
            compute && Type == ShaderValueType.Bool ? this with { Type = ShaderValueType.Float } : this;

        internal float[] Components() => Type switch
        {
            ShaderValueType.Float or ShaderValueType.Bool => [Value.X],
            ShaderValueType.Float2 => [Value.X, Value.Y],
            ShaderValueType.Float3 => [Value.X, Value.Y, Value.Z],
            _ => [Value.X, Value.Y, Value.Z, Value.W]
        };
    }

    /// <summary>Bridge for ISkeletonMaterialPrograms. Compile only in the Cook or shader development host.</summary>
    public sealed class ThreeMaterialRecipe(string id, ShaderMaterial material)
    {
        public string Id { get; } = id;
#if SHADER_DEVELOPMENT_WORKER
        public ShaderMaterial Material { get; private set; } = material;

        // The worker owns this declaration. Reuse its sampler/attribute bindings
        // without mutating the cached graphs or reading live animation values.
        public (ShaderProgram Fragment, ShaderProgram Vertex) DevelopmentShaders(string vertex, string fragment)
        {
            if (Standard is not null || Billboard is not null || SharedProgram is not null)
                throw new RenderContractException("THREE_DEVELOPMENT_SHARED_PROGRAM");
            var copy = (ThreeMaterialRecipe)MemberwiseClone();
            copy.Material = Material.DevelopmentCopy(vertex, fragment);
            copy.shaders = null;
            copy.vertexAttributeLayout = null;
            return copy.CookShaders();
        }
#else
        public ShaderMaterial Material { get; } = material;
#endif
        private readonly RenderBudgetPolicy? declarationBudget = CurrentDataBudget;
        internal Func<string, ShaderGraphBuilder, ShaderSampled2D>? Sample { get; init; }
        internal InstancedMesh? Instanced { get; init; }
        internal bool PointQuad { get; init; }
        internal BillboardMaterial? Billboard { get; init; }
        internal bool DecodeBillboardMap { get; init; }
        internal bool BillboardAlphaTest { get; init; }
        internal bool PerViewCamera { get; init; }
        /// <summary>A per-view camera of this Cook has an off-center perspective (filmOffset / setViewOffset).</summary>
        internal bool OffCenterCamera { get; init; }
        internal ThreeDisplay? ScreenOutput { get; init; }
        internal IReadOnlyDictionary<string, ShaderValueType> InstanceAttributes { get; init; } = new Dictionary<string, ShaderValueType>();
        internal ThreeMaterialRecipe? SharedProgram { get; set; }
        internal ThreeForwardMaterial? Standard { get; init; }
        internal ThreeForwardMaterial.Values InitialForwardValues { get; set; }
        public bool CookFacingNormals => Standard?.Material is MeshLitMaterial;
        private (ShaderProgram Fragment, ShaderProgram Vertex)? shaders;
        private MaterialAttribute[]? vertexAttributeLayout;

        private MaterialAttribute[] VertexAttributeLayout()
            => vertexAttributeLayout ??= Standard is { } standard ? standard.UsesSecondaryUv ? [new("uv1", ShaderValueType.Float2, false)] : [] :
                (!PointQuad && !Material.vertexShader.Contains("attribute", StringComparison.Ordinal) &&
                 !System.Text.RegularExpressions.Regex.IsMatch(Material.vertexShader, @"\bin\s+(?:float|vec[234])\b"))
                ? [] : MaterialAttributeInputs.For((SharedProgram ?? this).CookShaders().Vertex).Where(attribute => !attribute.PerInstance).ToArray();

        internal bool UsesVertexAttributes => VertexAttributeLayout().Length != 0;
        internal MaterialAttribute[] PointVertexAttributes() => VertexAttributeLayout();

        internal void CheckVertexAttributes(BufferGeometry geometry)
        {
            foreach (var input in VertexAttributeLayout())
                if (geometry.getAttribute(input.Name) is not { } stream || stream.PerInstance ||
                    BufferGeometry.AttributeType(stream.itemSize) != input.Type)
                    throw new RenderContractException("THREE_ATTRIBUTE_LAYOUT",
                        $"ShaderMaterial '{Id}' expects a vertex attribute '{input.Name}' of type {input.Type}.");
        }

        public ThreeMaterialProgram Cook()
        {
            if (Standard is { } standard)
            {
                var standardProgram = (SharedProgram ?? this).CookShaders();
                return new(standardProgram.Fragment, standardProgram.Vertex, standard.UniformValues(InitialForwardValues)
                    .ToDictionary(pair => pair.Name, pair => pair.Value.Components(), StringComparer.Ordinal));
            }
            var values = Material.ReadValues().ToDictionary(pair => pair.Name, pair => pair.Value.Components(), StringComparer.Ordinal);
            var identity = N.Matrix4x4.Identity;
            void Add(string id, string name, ThreeUniformValue value) => values.Add(name, value.Components());
            if (!PerViewCamera) SubmitCamera(identity, identity, N.Vector3.Zero, Add);
            if (Instanced is not null) SubmitObject(identity, Add);

            var program = (SharedProgram ?? this).CookShaders();
            return new(program.Fragment, program.Vertex, values);
        }

        private (ShaderProgram Fragment, ShaderProgram Vertex) CookShaders()
        {
            if (shaders is { } cached) return cached;
            // The product lazily resolves vertex attributes after CapturePrograms returns.
            using var scope = UseDataBudget(declarationBudget ?? CurrentDataBudget);
            if (Standard is { } standard)
            {
                var program = (standard.CookFragment(this), standard.CookVertex());
                shaders = program;
                return program;
            }
            var vertexGraph = ThreeGlslMath.Graph();
            var vertex = GlslInputs.ThreeVertex(vertexGraph, vertexGraph.Constant(0f), Material.uniforms, PointQuad);
            vertex.EnableThreeVertexBuiltins = true;
            vertex.ThreePointQuad = PointQuad;
            if (PointQuad || Material.ViewportExtent)
                vertex.BindDeferred("enginePointViewport", () => vertexGraph.ReuseInput<ShaderFloat2>("engineThreeFramePointExtent", ShaderSemantic.None));
            vertex.UseDefaultThreeVertex = !Material.CustomVertexShader;
            vertex.ThreeControlFlow = true;

            var view = BindCamera(vertexGraph, vertex);
            vertex.EnableThreeInstanceBuiltins = Instanced is not null;
            vertex.BindThreeObjectMatrices(view);
            foreach (var (name, type) in InstanceAttributes) vertex.BindThreeInstanceAttribute(name, type);
            Material.BindValues(vertexGraph, vertex);
            if (Sample is { } sample)
                foreach (var (name, texture) in Material.Samplers)
                    if (LayeredOf(texture) is { } layered) vertex.BindVolume(name, sample(name, vertexGraph), layered.Layout());
                    else if (texture is not CubeRenderTargetTexture)
                        vertex.BindResource(name, sample(name, vertexGraph));

            int prefixLines = Material.DefineLines;
            string stage = Id + ".vert";
            try
            {
                string vertexSource = Instanced is not null && Material.CookInstancedVertexSource is { } instancedSource
                    ? instancedSource : Material.CookVertexSource;
                if (Instanced is { } mesh && vertexSource.Contains("USE_INSTANCING", StringComparison.Ordinal))
                {
                    prefixLines += mesh.HasInstanceColor ? 2 : 1;
                    vertexSource = "#define USE_INSTANCING 1\n" +
                        (mesh.HasInstanceColor ? "#define USE_INSTANCING_COLOR 1\n" : "") + vertexSource;
                }
                Material.BindInactiveSamplers(vertex, vertexSource);
                var cookedVertex = vertexGraph.BuildVertex(vertex.CompileThreeVertex(vertexSource, Material.displacementBound, stage));
                stage = Id + ".frag";
                prefixLines = Material.DefineLines;
                var fragmentSource = Material.ThreeFragmentSource(ScreenOutput.HasValue);
                bool translucent = Material.UsesTranslucentProgram;
                var entry = Material.CaptureBlend() is null ? Id : MaterialShaderAuthoring.UnmultipliedForwardEntryPoint(Id);
                if (BillboardAlphaTest && Material.alphaToCoverage)
                    entry = MaterialShaderAuthoring.ThreeBillboardCoverageMarker + entry;
                ShaderProgram CookFragment(bool cutoutColor)
                {
                    var graph = ThreeGlslMath.Graph();
                    var fragment = new ShaderGlslCompiler(graph) { ThreeControlFlow = true, ThreeCutoutColor = cutoutColor };
                    fragment.BindDeferred("gl_FragCoord", () => graph.ReuseInput<ShaderFloat4>(MaterialShaderAuthoring.ThreeFragCoord, ShaderSemantic.None));
                    fragment.BindDeferred("gl_FrontFacing", () =>
                    {
                        var facing = graph.ReuseInput<ShaderBool>(MaterialShaderAuthoring.FrontFacingInput, ShaderSemantic.None);
                        return Material.side == BackSide ? graph.Not(facing) : facing;
                    });
                    Material.BindValues(graph, fragment);
                    foreach (var (name, texture) in Material.Samplers)
                    {
                        if (texture is CubeRenderTargetTexture) fragment.BindCube(name, graph.TextureCube(name));
                        else
                        {
                            var sampler = Sample ?? throw new RenderContractException("THREE_SAMPLER_PRODUCER",
                                $"Capture ShaderMaterial '{Id}' through its WebGLRenderer before cooking a texture sampler.");
                            if (LayeredOf(texture) is { } layered) fragment.BindVolume(name, sampler(name, graph), layered.Layout());
                            else fragment.BindResource(name, sampler(name, graph));
                        }
                    }
                    Material.BindInactiveSamplers(fragment, fragmentSource);
                    BindCamera(graph, fragment);
                    if (ScreenOutput is { } display)
                        display.BindMaterialOutput(graph, fragment, Material.toneMapped, PerViewCamera);
                    var rgba = translucent ? fragment.CompileTranslucentMaterial(fragmentSource, stage, cookedVertex)
                        : fragment.CompileMaterial(fragmentSource, stage, cookedVertex);
                    var surface = translucent ? GlslOutputs.TranslucentMaterial(graph, rgba) : GlslOutputs.Material(graph, rgba);
                    // ShaderMaterial supplies its own lighting. The Three cameras use no fixed
                    // Forward light, so keep exposure and coverage without evaluating GGX and PCF.
                    if (graph.NumericChecks == ShaderNumericChecks.ThreeGpu)
                        surface = surface with { LightingRadiance = graph.Constant(N.Vector3.Zero, ShaderSemantic.LinearColor) };
                    // A discarded transparent fragment must not write depth, even when blending
                    // is disabled. Carry the binary test separately from the author's alpha.
                    if (translucent && surface.GlslCoverage is { } keep)
                    {
                        surface = surface with { GlslCoverage = null, BaseColor = graph.Compose(graph.Rgb(surface.BaseColor), keep) };
                        return graph.BuildSurface(MaterialShaderAuthoring.ThreeBlendCutoutMarker + entry, surface, deviceMaterialAbi: true);
                    }
                    return graph.BuildSurface(entry, surface, deviceMaterialAbi: true);
                }

                var cookedFragment = CookFragment(cutoutColor: false);
                // Points never cast shadows (Three.js default, and CastShadow excludes them), so a point
                // ShaderMaterial keeps its color program without the paired shadow-coverage variant.
                if (!PointQuad && MaterialShaderAuthoring.IsGlslDiscard(cookedFragment) && cookedFragment.SurfaceOutputs?.Raster is null)
                {
                    ShaderProgram EagerColor(string reason, ShaderSourceSpan? source) =>
                        cookedFragment.WithThreeShadowCoverage(null, new("SHADER_GLSL_CONTROL_EAGER", "warning",
                            $"GLSL retains eager evaluation in the color pass because {reason}.",
                            Source: source ?? new(stage, 1, 1), Actual: reason + " in the color pass"));
                    try
                    {
                        var color = CookFragment(cutoutColor: true);
                        if (color.IrSha256 == cookedFragment.IrSha256) cookedFragment = color;
                        else if (color.UsesGlslRuntimeControl && color.CanPairThreeCutout(cookedFragment))
                            cookedFragment = color.WithThreeShadowCoverage(cookedFragment);
                        else cookedFragment = EagerColor("the color and shadow interfaces could not be paired", null);
                    }
                    catch (ShaderBuildException error)
                    {
                        cookedFragment = EagerColor(error.Diagnostic.Message, error.Diagnostic.Source);
                    }
                }
                shaders = (cookedFragment, cookedVertex);
                return shaders.Value;
            }
            catch (ShaderBuildException error)
            {
                throw Material.GlslDiagnostic(Id, stage, error, prefixLines);
            }
        }

        private ShaderExpr<ShaderFloat4>[] BindCamera(ShaderGraphBuilder graph, ShaderGlslCompiler compiler)
        {
            ShaderExpr<ShaderFloat4>[] Columns(string name) => Enumerable.Range(0, 4)
                .Select(i => PerViewCamera
                    ? graph.Input<ShaderFloat4>(ColumnName("engineThreeFrame" + name, i), ShaderSemantic.None)
                    : graph.Uniform<ShaderFloat4>(ColumnName("engineThree" + name, i))).ToArray();
            var view = Columns("View");
            compiler.BindMatrix("viewMatrix", view);
            var projection = Columns("Projection");
            if (PerViewCamera && OffCenterCamera)
                projection = [projection[0], projection[1],
                    graph.Input<ShaderFloat4>("engineThreeFrameOffCenterProjection2", ShaderSemantic.None),
                    graph.Input<ShaderFloat4>("engineThreeFrameOffCenterProjection3", ShaderSemantic.None)];
            compiler.BindMatrix("projectionMatrix", projection);
            if (PerViewCamera)
                compiler.Bind("cameraPosition", graph.Input<ShaderFloat3>("engineThreeFrameEye", ShaderSemantic.None));
            else
                BindUniform(graph, compiler, "cameraPosition", "engineThreeEye", ShaderValueType.Float3);
            return view;
        }

        internal static void BindUniform(ShaderGraphBuilder graph, ShaderGlslCompiler compiler, string name, string binding, ShaderValueType type)
        {
            switch (type)
            {
                case ShaderValueType.Float: compiler.Bind(name, graph.Uniform<ShaderFloat>(binding)); break;
                case ShaderValueType.Float2: compiler.Bind(name, graph.Uniform<ShaderFloat2>(binding)); break;
                case ShaderValueType.Float3: compiler.Bind(name, graph.Uniform<ShaderFloat3>(binding)); break;
                case ShaderValueType.Float4: compiler.Bind(name, graph.Uniform<ShaderFloat4>(binding)); break;
                case ShaderValueType.Bool: compiler.Bind(name, graph.Uniform<ShaderBool>(binding)); break;
            }
        }

        private static readonly string[] CameraNames =
        [
            "engineThreeView0", "engineThreeView1", "engineThreeView2", "engineThreeView3",
            "engineThreeProjection0", "engineThreeProjection1", "engineThreeProjection2", "engineThreeProjection3", "engineThreeEye"
        ];

        internal void SubmitCamera(N.Matrix4x4 view, N.Matrix4x4 projection, N.Vector3 eye,
            Action<string, string, ThreeUniformValue> submit)
        {
            submit(Id, CameraNames[0], new(ShaderValueType.Float4, new(view.M11, view.M12, view.M13, view.M14)));
            submit(Id, CameraNames[1], new(ShaderValueType.Float4, new(view.M21, view.M22, view.M23, view.M24)));
            submit(Id, CameraNames[2], new(ShaderValueType.Float4, new(view.M31, view.M32, view.M33, view.M34)));
            submit(Id, CameraNames[3], new(ShaderValueType.Float4, new(view.M41, view.M42, view.M43, view.M44)));
            submit(Id, CameraNames[4], new(ShaderValueType.Float4, new(projection.M11, projection.M12, projection.M13, projection.M14)));
            submit(Id, CameraNames[5], new(ShaderValueType.Float4, new(projection.M21, projection.M22, projection.M23, projection.M24)));
            submit(Id, CameraNames[6], new(ShaderValueType.Float4, new(projection.M31, projection.M32, projection.M33, projection.M34)));
            submit(Id, CameraNames[7], new(ShaderValueType.Float4, new(projection.M41, projection.M42, projection.M43, projection.M44)));
            submit(Id, CameraNames[8], new(ShaderValueType.Float3, new(eye, 0)));
        }

        private static readonly string[] ModelColumns = Enumerable.Range(0, 4).Select(i => ColumnName("engineThreeBatchModel", i)).ToArray();
        private static readonly string[] InverseColumns = Enumerable.Range(0, 4).Select(i => ColumnName("engineThreeBatchInverse", i)).ToArray();

        internal void SubmitObject(N.Matrix4x4 model, Action<string, string, ThreeUniformValue> submit)
        {
            if (!N.Matrix4x4.Invert(model, out var inverse))
                throw new RenderContractException("THREE_INSTANCE_TRANSFORM", "InstancedMesh matrixWorld is singular.");
            for (int i = 0; i < 2; i++)
            {
                var matrix = i == 0 ? model : inverse;
                var columns = i == 0 ? ModelColumns : InverseColumns;
                submit(Id, columns[0], new(ShaderValueType.Float4, new(matrix.M11, matrix.M12, matrix.M13, matrix.M14)));
                submit(Id, columns[1], new(ShaderValueType.Float4, new(matrix.M21, matrix.M22, matrix.M23, matrix.M24)));
                submit(Id, columns[2], new(ShaderValueType.Float4, new(matrix.M31, matrix.M32, matrix.M33, matrix.M34)));
                submit(Id, columns[3], new(ShaderValueType.Float4, new(matrix.M41, matrix.M42, matrix.M43, matrix.M44)));
            }
        }

        private static string ColumnName(string prefix, int i) => prefix + i.ToString(CultureInfo.InvariantCulture);
    }

    public sealed record ThreeMaterialProgram(ShaderProgram Fragment, ShaderProgram Vertex, IReadOnlyDictionary<string, float[]> InitialUniforms);
}
