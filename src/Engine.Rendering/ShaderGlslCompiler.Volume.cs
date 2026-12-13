using static Engine.Rendering.ShaderGlslSyntax;
using Value = Engine.Rendering.ShaderGlslArithmetic.Value;

namespace Engine.Rendering;

public sealed partial class ShaderGlslCompiler
{
    internal void BindVolume(string name, ShaderSampled2D resource, ShaderGlslVolumeLayout layout)
    {
        if (!ShaderTypes.Identifier(name)) throw ShaderErrors.Fail("SHADER_IDENTIFIER", "GLSL binding requires an identifier.", actual: name);
        if (!ReferenceEquals(resource.Owner, graph) || resource.Binding.Kind != "storageBuffer")
            throw ShaderErrors.Fail("SHADER_RESOURCE_OWNER", "Bind a layered data asset declared for this graph.");
        if (!bindings.TryAdd(name, new(layout.IsVolume ? "sampler3D" : "sampler2DArray", null, () => resource, Volume: layout)))
            throw ShaderErrors.Fail("SHADER_SYMBOL_DUPLICATE", "Duplicate GLSL binding.", actual: name);
    }

    private void ValidateVolumeDeclarations(Unit unit)
    {
        foreach (var declaration in unit.Declarations.Where(item => item.Type.Text.StartsWith("sampler3D", StringComparison.Ordinal) || item.Type.Text.StartsWith("sampler2DArray", StringComparison.Ordinal)))
            if (declaration.Qualifier.Text != "uniform"
                || !bindings.TryGetValue(declaration.Identifier.Text, out var binding) || binding.Type != declaration.Type.Text)
                throw ShaderErrors.Fail("SHADER_GLSL_LAYERED_SAMPLER", "Declare an owned layered data asset as a matching individual uniform sampler.",
                    source: declaration.Type.Span, actual: declaration.Identifier.Text, hint: "Use BindGlslDataTexture and sampler2DArray or sampler3D of the corresponding asset.");
    }

    private sealed partial class Lower
    {
        private Data SampleVolume(Call call, string operation, ShaderSourceSpan at, ShaderGlslVolumeLayout layout)
        {
            bool sizeOnly = operation == "textureSize", fetch = operation == "texelFetch", implicitLevel = operation == "texture";
            if (!(sizeOnly || fetch || implicitLevel || operation == "textureLod"))
                throw Error("SHADER_GLSL_LAYERED_OPERATION", at, "Unsupported layered sampler operation.", operation,
                    "Use texture, textureLod, texelFetch or textureSize.");
            if (call.Arguments.Length != (sizeOnly || implicitLevel ? 2 : 3)) throw TypeError(at, "Layered texture call argument count differs.", operation);
            var resource = Sampler(call) ?? throw TypeError(at, "Use a bound layered sampler.");
            Value Scalar(float number) => math.Scalar(number, at);
            Value Add(Value left, Value right) => math.Binary("+", left, right, at);
            Value Sub(Value left, Value right) => math.Binary("-", left, right, at);
            Value Mul(Value left, Value right) => math.Binary("*", left, right, at);
            Value Floor(Value value) => math.Call("floor", [value], at);
            Value Clamp(Value value, Value low, Value high) => math.Call("clamp", [value, low, high], at);
            Value Lerp(Value left, Value right, Value factor) => math.Call("mix", [left, right, factor], at);
            Value Vector(params Value[] values) => math.Vector(values, values.Length, at);
            Value Select(Value condition, Value yes, Value no) => math.Select(condition, yes, no, at);
            var baseLevel = layout.Levels[0];
            var dimensions = Vector(Scalar(baseLevel.Width), Scalar(baseLevel.Height), Scalar(baseLevel.Depth));
            var firstRow = Scalar(0);
            if (!implicitLevel)
            {
                var level = Evaluate(call.Arguments[^1]);
                if (level.Type != (sizeOnly || fetch ? "int" : "float")) throw TypeError(at, "Use an integer fetch/size level or a float sampling level.", level.Type);
                var value = Numeric(ShaderGlslTypedNumeric.Integer(level.Number.Type) ? CastTyped(level, ShaderValueType.Float, at) : level, at);
                var lod = fetch || sizeOnly ? value : Floor(Add(value, Scalar(.5f)));
                for (int levelIndex = 1; levelIndex < layout.Levels.Length; levelIndex++)
                {
                    var next = layout.Levels[levelIndex];
                    var useNext = math.Binary(">=", lod, Scalar(levelIndex), at);
                    dimensions = Select(useNext, Vector(Scalar(next.Width), Scalar(next.Height), Scalar(next.Depth)), dimensions);
                    firstRow = Select(useNext, Scalar(next.FirstRow), firstRow);
                }
            }
            else if (layout.Levels.Length > 1)
                diagnostics.Add(new("SHADER_GLSL_SAMPLE_LOD0", "info", "Layered texture uses level zero without explicit LOD.", Source: at,
                    Hint: "Use textureLod to select a supplied mip level."));
            if (sizeOnly) return CastTyped(new("vec3", dimensions), ShaderValueType.Int3, at);
            var coordinate = Evaluate(call.Arguments[1]);
            if (coordinate.Type != (fetch ? "ivec3" : "vec3")) throw TypeError(at, "Use ivec3 texels or vec3 normalized layered coordinates.", coordinate.Type);
            var coords = Numeric(fetch && ShaderGlslTypedNumeric.Integer(coordinate.Number.Type) ? CastTyped(coordinate, ShaderValueType.Float3, at) : coordinate, at);
            Value Axis(Value vector, int axis) => math.Component(vector, axis, at);
            var width = Axis(dimensions, 0); var height = Axis(dimensions, 1); var depth = Axis(dimensions, 2);
            var pos = fetch ? coords : Sub(Mul(coords, dimensions), Scalar(.5f));
            var x = Axis(pos, 0); var y = Axis(pos, 1);
            var z = fetch || layout.IsVolume ? Axis(pos, 2) : Axis(coords, 2);
            var backingLimit = Sub(ShaderGlslArithmetic.From(graph.BufferExtent(resource, at)), Scalar(1));
            // Address each neighbour independently: filtering across the seam needs both ends.
            // Integer texelFetch is independent of sampler wrap modes.
            Value Address(Value index, Value extent, bool repeat)
            {
                if (!fetch && repeat)
                    index = Sub(index, Mul(extent, Floor(math.Binary("/", index, extent, at))));
                return Clamp(index, Scalar(0), Sub(extent, Scalar(1)));
            }
            Value Load(Value col, Value row, Value slice)
            {
                var texel = Vector(Address(col, width, layout.RepeatX),
                    Add(firstRow, Add(Mul(Address(slice, depth, layout.RepeatZ), height), Address(row, height, layout.RepeatY))));
                var boundedTexel = math.Call("min", [texel, backingLimit], at);
                return ShaderGlslArithmetic.From(graph.LoadBufferTexel(resource, math.As<ShaderFloat2>(boundedTexel, at), at));
            }
            var roundedSlice = Floor(Add(z, Scalar(.5f)));
            if (fetch) return new("vec4", Load(x, y, z));
            if (layout.Filter == TextureFilter.Nearest)
                return new("vec4", Load(Floor(Add(x, Scalar(.5f))), Floor(Add(y, Scalar(.5f))), roundedSlice));
            var left = Floor(x); var bottom = Floor(y);
            var right = Add(left, Scalar(1)); var top = Add(bottom, Scalar(1));
            var blendX = Sub(x, left); var blendY = Sub(y, bottom);
            Value Bilinear(Value slice) => Lerp(Lerp(Load(left, bottom, slice), Load(right, bottom, slice), blendX),
                Lerp(Load(left, top, slice), Load(right, top, slice), blendX), blendY);
            if (!layout.IsVolume) return new("vec4", Bilinear(roundedSlice));
            var first = Floor(z);
            return new("vec4", Lerp(Bilinear(first), Bilinear(Add(first, Scalar(1))), Sub(z, first)));
        }
    }
}
