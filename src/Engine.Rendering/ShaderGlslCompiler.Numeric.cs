using static Engine.Rendering.ShaderGlslTypedNumeric;

namespace Engine.Rendering;

public sealed partial class ShaderGlslCompiler
{
    private sealed partial class Lower
    {
        private static bool Typed(Data value) => Extended(value.Number.Type);

        private Data LiteralBits(ShaderValueType type, uint bits, ShaderSourceSpan at)
            => new(GlslName(type), graph.GlslNumeric("literal", type, at, [], (ushort)bits, (ushort)(bits >> 16)));

        private Data TypedExpression(string operation, ShaderValueType type, ShaderSourceSpan at, params Data[] operands)
            => new(GlslName(type), graph.GlslNumeric(operation, type, at, operands.Select(value => Numeric(value, at)).ToArray()));

        private Data CastTyped(Data value, ShaderValueType type, ShaderSourceSpan at)
        {
            if (value.Number.Integer is { } constant)
            {
                if (type == ShaderValueType.Int) return LiteralBits(type, unchecked((uint)constant), at);
                if (type == ShaderValueType.UInt) return LiteralBits(type, unchecked((uint)constant), at);
                if (type == ShaderValueType.Float) return new("float", math.Scalar(constant, at));
            }
            if (type == value.Number.Type) return value with { Type = GlslName(type) };
            if (value.Columns is not null || value.Resource is not null || value.Cube is not null
                || math.Width(value.Number) != ShaderTypes.Components(type)
                || !(Integer(type) && (ShaderTypes.Numeric(value.Number.Type) || Integer(value.Number.Type))
                    || ShaderTypes.Numeric(type) && Integer(value.Number.Type)))
                throw TypeError(at, "Use an explicit cast between equally sized integer and floating-point values.", value.Type + " to " + GlslName(type));
            return TypedExpression("cast", type, at, value);
        }

        private Data TypedInteger(Data value, ShaderSourceSpan at)
        {
            if (value.Number.Integer is not null) return CastTyped(value, ShaderValueType.Int, at);
            if (Integer(value.Number.Type)) return value;
            if (value.Type is "ivec2" or "int" && ShaderTypes.Numeric(value.Number.Type))
                return CastTyped(value, GlslType(value.Type)!.Value, at);
            throw TypeError(at, "This operator requires integer operands. Convert floats with int() or uint().", value.Type);
        }

        private Data TypedSelect(Mask condition, Data yes, Data no, ShaderSourceSpan at)
        {
            var type = GlslType(yes.Type) ?? throw TypeError(at, "Invalid typed selection result.", yes.Type);
            if (Integer(type))
            {
                yes = CastTyped(yes, type, at);
                no = CastTyped(no, type, at);
            }
            return TypedExpression("select", type, at, new Data("bool", ShaderGlslArithmetic.From(condition.Expression)), yes, no);
        }

        private Data TypedComponents(Data input, string mask, ShaderSourceSpan at)
        {
            string? alphabet = new[] { "xyzw", "rgba", "stpq" }.FirstOrDefault(letters => mask.All(letters.Contains));
            int width = math.Width(input.Number);
            if (alphabet is null || mask.Length is < 1 or > 4 || mask.Any(letter => alphabet.IndexOf(letter) >= width) || width == 1)
                throw TypeError(at, "The swizzle must select components inside the typed vector.", mask);
            var type = Vector(Scalar(input.Number.Type), mask.Length);
            return new(GlslName(type), graph.GlslNumeric("components", type, at, [input.Number],
                mask.Select(letter => (float)alphabet.IndexOf(letter)).ToArray()));
        }

        private Data TypedConstructor(ShaderValueType type, Data[] operands, ShaderSourceSpan at)
        {
            int width = ShaderTypes.Components(type);
            var scalar = Scalar(type);
            if (width == 1)
            {
                if (operands.Length != 1)
                    throw TypeError(at, "An integer scalar constructor requires one argument.", GlslName(type));
                return CastTyped(operands[0], type, at);
            }
            if (operands is [var only] && only.Number.Type == type) return only;
            var components = new List<Data>();
            for (int i = 0; i < operands.Length; i++)
            {
                var operand = operands[i];
                int count = math.Width(operand.Number);
                if (components.Count >= width)
                    throw TypeError(at, "Too many constructor arguments.", GlslName(type));
                var numeric = Numeric(operand, at);
                for (int c = 0; c < count && components.Count < width; c++)
                {
                    var component = count == 1 ? operand
                        : Typed(operand) ? TypedComponents(operand, "xyzw"[c].ToString(), at)
                        : new Data("float", math.Component(numeric, c, at));
                    components.Add(scalar == ShaderValueType.Bool
                        ? component.Number.Type == scalar ? component : throw TypeError(at, "A boolean vector constructor requires bool components.")
                        : CastTyped(component, scalar, at));
                }
            }
            if (components.Count == 1 && operands.Length == 1)
                return TypedExpression("construct", type, at, Enumerable.Repeat(components[0], width).ToArray());
            if (components.Count != width)
                throw TypeError(at, "The constructor must supply all vector components.", GlslName(type));
            return TypedExpression("construct", type, at, [.. components]);
        }

        private Data TypedZero(string type, ShaderSourceSpan at)
        {
            var valueType = GlslType(type)!.Value;
            var scalar = Scalar(valueType);
            var zero = scalar == ShaderValueType.Bool ? Zero("bool", at) : LiteralBits(scalar, 0, at);
            return valueType == scalar ? zero : TypedConstructor(valueType, [zero], at);
        }

        private Data TypedBinary(string operation, Data left, Data right, ShaderSourceSpan at)
        {
            left = TypedInteger(left, at);
            right = TypedInteger(right, at);
            var a = left.Number.Type;
            var b = right.Number.Type;
            var scalar = Scalar(a);
            if (operation is "<<" or ">>")
            {
                if (math.Width(right.Number) != 1 && math.Width(right.Number) != math.Width(left.Number))
                    throw TypeError(at, "A shift count must be scalar or have the same width as the value.", operation);
                return TypedExpression(operation, a, at, left, right);
            }
            if (scalar != Scalar(b))
                throw TypeError(at, "Signed and unsigned operands require an explicit conversion.", operation);
            bool comparison = operation is "<" or ">" or "<=" or ">=" or "==" or "!=";
            if (!comparison && a != b)
            {
                if (math.Width(left.Number) == 1) left = TypedConstructor(b, [left], at);
                else if (math.Width(right.Number) == 1) right = TypedConstructor(a, [right], at);
            }
            if (left.Number.Type != right.Number.Type)
                throw TypeError(at, "Integer operands must have matching widths.", operation);
            int width = math.Width(left.Number);
            if (comparison && width != 1)
            {
                if (operation is not ("==" or "!="))
                    throw TypeError(at, "Use lessThan or its related functions for componentwise comparison.", operation);
                var components = TypedExpression(operation, Vector(ShaderValueType.Bool, width), at, left, right);
                return TypedExpression(operation == "==" ? "all" : "any", ShaderValueType.Bool, at, components);
            }
            return TypedExpression(operation, comparison ? ShaderValueType.Bool : left.Number.Type, at, left, right);
        }

        private Data? InvokeTyped(string name, Data[] operands, ShaderSourceSpan at)
        {
            if (GlslType(name) is { } type && (name != "ivec2" || operands.Any(Typed)))
                return TypedConstructor(type, operands, at);
            if (name is "float" or "vec2" or "vec3" or "vec4" && operands.Any(Typed))
            {
                var converted = operands.Select(value => Integer(value.Number.Type)
                    ? CastTyped(value, Vector(ShaderValueType.Float, math.Width(value.Number)), at)
                    : value).ToArray();
                var result = math.Call(name, converted.Select(value => Numeric(value, at)).ToArray(), at);
                return new(GlslName(result.Type), result);
            }
            if (name is "min" or "max" && operands.Length == 2 && operands.Any(Typed))
                return TypedBinary(name, operands[0], operands[1], at);
            if (Relation(name) is { } relation)
            {
                if (operands.Length != 2) throw TypeError(at, "Vector comparison requires two arguments.", name);
                var first = operands[0];
                var second = operands[1];
                if (first.Type != second.Type || math.Width(first.Number) <= 1)
                    throw TypeError(at, "Use equal-width vectors of the same type.", name);
                if (first.Type == "ivec2")
                {
                    first = TypedInteger(first, at);
                    second = TypedInteger(second, at);
                }
                return TypedExpression(relation, Vector(ShaderValueType.Bool, math.Width(first.Number)), at, first, second);
            }
            if (!(FloatBuiltin(name) || name is "floatBitsToUint" or "floatBitsToInt" or "uintBitsToFloat" or "intBitsToFloat"
                or "any" or "all" or "not" or "isnan" or "isinf"))
                return null;
            if (operands.Length != 1) throw TypeError(at, "This built-in requires one argument.", name);
            var operand = operands[0];
            if (operand.Number.Integer is not null)
                operand = name == "intBitsToFloat" ? TypedInteger(operand, at) : CastTyped(operand, ShaderValueType.Float, at);
            int count = math.Width(operand.Number);
            var target = name switch
            {
                "floatBitsToUint" => Vector(ShaderValueType.UInt, count),
                "floatBitsToInt" => Vector(ShaderValueType.Int, count),
                "uintBitsToFloat" or "intBitsToFloat" => Vector(ShaderValueType.Float, count),
                "isnan" or "isinf" => Vector(ShaderValueType.Bool, count),
                "any" or "all" => ShaderValueType.Bool,
                _ => operand.Number.Type
            };
            return TypedExpression(name, target, at, operand);
        }
    }
}
