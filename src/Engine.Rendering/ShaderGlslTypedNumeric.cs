using System.Globalization;
using System.Numerics;

namespace Engine.Rendering;

internal static class ShaderGlslTypedNumeric
{
    internal const int SchemaVersion = 53;
    internal const string WebGpuDiagnostic = "TARGET_WEBGPU_GLSL_TYPED_NUMERIC_UNSUPPORTED";

    internal static bool Integer(ShaderValueType type) => type is >= ShaderValueType.Int and <= ShaderValueType.UInt4;

    internal static bool Extended(ShaderValueType type) => type > ShaderValueType.Bool;

    internal static ShaderValueType Scalar(ShaderValueType type) => type switch
    {
        >= ShaderValueType.Int and <= ShaderValueType.Int4 => ShaderValueType.Int,
        >= ShaderValueType.UInt and <= ShaderValueType.UInt4 => ShaderValueType.UInt,
        ShaderValueType.Bool or >= ShaderValueType.Bool2 and <= ShaderValueType.Bool4 => ShaderValueType.Bool,
        _ => ShaderValueType.Float
    };

    internal static ShaderValueType Vector(ShaderValueType scalar, int width)
        => scalar == ShaderValueType.Bool && width > 1 ? ShaderValueType.Bool2 + (width - 2) : scalar + (width - 1);

    internal static string GlslName(ShaderValueType type) => type switch
    {
        ShaderValueType.Float => "float",
        ShaderValueType.Bool => "bool",
        ShaderValueType.Int => "int",
        ShaderValueType.UInt => "uint",
        _ => (type switch
        {
            >= ShaderValueType.Int2 and <= ShaderValueType.Int4 => "ivec",
            >= ShaderValueType.UInt2 and <= ShaderValueType.UInt4 => "uvec",
            >= ShaderValueType.Bool2 => "bvec",
            _ => "vec"
        }) + ShaderTypes.Components(type).ToString(CultureInfo.InvariantCulture)
    };

    internal static ShaderValueType? GlslType(string type) => type switch
    {
        "int" => ShaderValueType.Int, "ivec2" => ShaderValueType.Int2, "ivec3" => ShaderValueType.Int3, "ivec4" => ShaderValueType.Int4,
        "uint" => ShaderValueType.UInt, "uvec2" => ShaderValueType.UInt2, "uvec3" => ShaderValueType.UInt3, "uvec4" => ShaderValueType.UInt4,
        "bvec2" => ShaderValueType.Bool2, "bvec3" => ShaderValueType.Bool3, "bvec4" => ShaderValueType.Bool4,
        _ => null
    };

    internal static bool FloatBuiltin(string name) => name is "ceil" or "round" or "roundEven" or "trunc" or "exp2" or "log2"
        or "radians" or "degrees" or "asin" or "acos" or "sinh" or "cosh" or "tanh" or "asinh" or "acosh" or "atanh";

    internal static string? Relation(string name) => name switch
    {
        "lessThan" => "<", "lessThanEqual" => "<=", "greaterThan" => ">", "greaterThanEqual" => ">=",
        "equal" => "==", "notEqual" => "!=", _ => null
    };

    internal static bool IsOperation(ShaderNode node) => node.Operation == ShaderOperation.GlslTypedNumeric;

    internal static bool IsVisualFloat(string? name) => name is "dot" or "distance" or "length" or "normalize" or "cross"
        or "reflect" or "inversesqrt" or "mix" or "smoothstep" or "pow" or "matrixTimesVector" or "vectorTimesMatrix";

    internal static void Validate(ShaderNode node, IReadOnlyList<ShaderNode> nodes)
    {
        bool Shape(int count) => node.Arguments.Length == count && node.Values.Length == 0;
        int Width(ShaderValueType type) => ShaderTypes.Components(type);
        ShaderValueType Type(int index) => nodes[node.Arguments[index]].Type;
        bool Same(int count) => Shape(count) && node.Arguments.All(id => nodes[id].Type == node.Type);
        bool IntegerPair() => Shape(2) && Integer(Type(0)) && Type(0) == Type(1);
        bool FloatArgument() => Shape(1) && ShaderTypes.Numeric(Type(0));
        bool BoolArgument() => Shape(1) && (Type(0) == ShaderValueType.Bool || Type(0) >= ShaderValueType.Bool2);
        string? op = node.Name;
        bool valid = op switch
        {
            "localIndex" or "localIndexU" => node.Values.Length == 0 &&
                node.Arguments.Length is >= 3 and <= ShaderGlslSyntax.MaximumArrayLength + 1 &&
                Type(0) == (op == "localIndex" ? ShaderValueType.Int : ShaderValueType.UInt) &&
                node.Arguments.Skip(1).All(id => nodes[id].Type == node.Type),
            "literal" => node.Arguments.Length == 0 && node.Values.Length == 2
                && node.Type is ShaderValueType.Int or ShaderValueType.UInt
                && node.Values.All(value => value is >= 0 and <= ushort.MaxValue && value == MathF.Truncate(value)),
            "cast" => Shape(1) && Width(node.Type) == Width(Type(0))
                && (Integer(node.Type) && (Integer(Type(0)) || ShaderTypes.Numeric(Type(0)))
                    || ShaderTypes.Numeric(node.Type) && Integer(Type(0))),
            "floatBitsToUint" => FloatArgument() && node.Type == Vector(ShaderValueType.UInt, Width(Type(0))),
            "floatBitsToInt" => FloatArgument() && node.Type == Vector(ShaderValueType.Int, Width(Type(0))),
            "uintBitsToFloat" or "intBitsToFloat" => Shape(1) && ShaderTypes.Numeric(node.Type)
                && Type(0) == Vector(op == "uintBitsToFloat" ? ShaderValueType.UInt : ShaderValueType.Int, Width(node.Type)),
            "~" or "negate" => Same(1) && Integer(node.Type),
            "+" or "-" or "*" or "/" or "%" or "&" or "|" or "^" or "min" or "max" => IntegerPair() && node.Type == Type(0),
            "<<" or ">>" => Shape(2) && Integer(node.Type) && Type(0) == node.Type && Integer(Type(1))
                && (Width(Type(1)) == 1 || Width(Type(1)) == Width(node.Type)),
            "<" or ">" or "<=" or ">=" or "==" or "!=" => Shape(2) && Type(0) == Type(1)
                && (Integer(Type(0)) || ShaderTypes.Numeric(Type(0))
                    || (op is "==" or "!=" && Type(0) >= ShaderValueType.Bool2))
                && node.Type == Vector(ShaderValueType.Bool, Width(Type(0))),
            "isnan" or "isinf" => FloatArgument() && node.Type == Vector(ShaderValueType.Bool, Width(Type(0))),
            "finiteCoverageOperand" => FloatArgument() && node.Type == ShaderValueType.Bool,
            "any" or "all" => BoolArgument() && node.Type == ShaderValueType.Bool,
            "not" => BoolArgument() && node.Type == Type(0),
            "dot" or "distance" => Shape(2) && ShaderTypes.Numeric(Type(0)) && Width(Type(0)) > 1 && Type(0) == Type(1) && node.Type == ShaderValueType.Float,
            "length" => FloatArgument() && Width(Type(0)) > 1 && node.Type == ShaderValueType.Float,
            "normalize" => Same(1) && ShaderTypes.Numeric(node.Type) && Width(node.Type) > 1,
            "cross" => Same(2) && node.Type == ShaderValueType.Float3,
            "reflect" => Same(2) && ShaderTypes.Numeric(node.Type) && Width(node.Type) > 1,
            "inversesqrt" => Same(1) && ShaderTypes.Numeric(node.Type),
            "pow" => Same(2) && ShaderTypes.Numeric(node.Type),
            "mix" or "smoothstep" => Same(3) && ShaderTypes.Numeric(node.Type),
            "matrixTimesVector" or "vectorTimesMatrix" => ShaderTypes.Numeric(node.Type) && Width(node.Type) > 1 && Same(Width(node.Type) + 1),
            "select" => Shape(3) && Extended(node.Type) && Type(0) == ShaderValueType.Bool
                && Type(1) == node.Type && Type(2) == node.Type,
            "construct" => Extended(node.Type) && Width(node.Type) > 1 && Shape(Width(node.Type))
                && node.Arguments.All(id => nodes[id].Type == Scalar(node.Type)),
            "components" => node.Arguments.Length == 1 && Extended(Type(0)) && Width(Type(0)) > 1
                && node.Type == Vector(Scalar(Type(0)), node.Values.Length)
                && node.Values.Length is >= 1 and <= 4
                && node.Values.All(value => value >= 0 && value < Width(Type(0)) && value == MathF.Truncate(value)),
            _ => op is not null && FloatBuiltin(op) && FloatArgument() && node.Type == Type(0)
        };
        if (!valid || node.Semantic != ShaderSemantic.None
            || op != "finiteCoverageOperand" && node.Arguments.Any(id => nodes[id].Semantic != ShaderSemantic.None))
            throw ShaderErrors.Fail("SHADER_GLSL_TYPED_NUMERIC_SIGNATURE", "The typed GLSL numeric operation does not match its operands and result.", node);
    }

    internal static string Emit(ShaderNode node, Func<int, string> argument)
    {
        string UnaryCall(string name) => name + "(" + argument(0) + ")";
        string Ctor(params string[] operands) => ShaderTypes.Slang(node.Type) + "(" + string.Join(", ", operands) + ")";
        string LeftRight() => "(" + argument(0) + " " + node.Name + " " + argument(1) + ")";
        string Bits() => (((uint)node.Values[1] << 16) | (uint)node.Values[0]).ToString(CultureInfo.InvariantCulture) + "u";
        string Call(string name) => name + "(" + string.Join(", ", node.Arguments.Select((_, index) => argument(index))) + ")";
        string MatrixProduct(bool matrixFirst)
        {
            int width = ShaderTypes.Components(node.Type);
            // Slang constructors take rows. Our graph supplies the GLSL columns, so multiply the transpose.
            string transpose = $"float{width}x{width}(" + string.Join(", ", Enumerable.Range(1, width).Select(argument)) + ")";
            return matrixFirst ? $"mul({argument(0)}, {transpose})" : $"mul({transpose}, {argument(0)})";
        }
        return node.Name switch
        {
            "localIndex" or "localIndexU" => LocalIndex(node, argument),
            "literal" => node.Type == ShaderValueType.UInt ? Bits() : "asint(" + Bits() + ")",
            "construct" => Ctor(node.Arguments.Select((_, index) => argument(index)).ToArray()),
            "cast" => Ctor(argument(0)),
            "floatBitsToUint" => UnaryCall("asuint"),
            "finiteCoverageOperand" => $"all((asuint({argument(0)}) & 0x7f800000u) != 0x7f800000u)",
            "floatBitsToInt" => UnaryCall("asint"),
            "uintBitsToFloat" or "intBitsToFloat" => UnaryCall("asfloat"),
            "components" => argument(0) + "." + new string(node.Values.Select(index => "xyzw"[(int)index]).ToArray()),
            "select" => $"({argument(0)} ? {argument(1)} : {argument(2)})",
            "~" => "(~" + argument(0) + ")",
            "negate" => "(-" + argument(0) + ")",
            "not" => "(!" + argument(0) + ")",
            "inversesqrt" => UnaryCall("rsqrt"),
            "mix" => Call("lerp"),
            "matrixTimesVector" => MatrixProduct(matrixFirst: true),
            "vectorTimesMatrix" => MatrixProduct(matrixFirst: false),
            _ when IsVisualFloat(node.Name) => Call(node.Name!),
            "roundEven" => UnaryCall("round"),
            "radians" => "(" + argument(0) + " * 0.017453292519943295)",
            "degrees" => "(" + argument(0) + " * 57.29577951308232)",
            "+" or "-" or "*" or "/" or "%" or "&" or "|" or "^" or "<<" or ">>" or "<" or ">" or "<=" or ">=" or "==" or "!=" => LeftRight(),
            "min" or "max" => $"{node.Name}({argument(0)}, {argument(1)})",
            _ when node.Name is "any" or "all" or "isnan" or "isinf" || FloatBuiltin(node.Name!) => UnaryCall(node.Name!),
            _ => throw ShaderErrors.Fail("SHADER_GLSL_TYPED_NUMERIC_SIGNATURE", "Unknown typed GLSL numeric operation.", node)
        };
    }

    private static string LocalIndex(ShaderNode node, Func<int, string> argument)
    {
        int length = node.Arguments.Length - 1;
        string items = string.Join(", ", Enumerable.Range(1, length).Select(argument));
        string index = node.Name == "localIndexU" ? $"min({argument(0)}, {length - 1}u)"
            : $"clamp({argument(0)}, 0, {length - 1})";
        return $"{ShaderTypes.Slang(node.Type)}[{length}]({items})[{index}]";
    }

    internal static Vector4 EvaluateVisualFloat(ShaderNode node, ShaderNode[] nodes, Vector4[] values)
    {
        Vector4 A(int index) => values[node.Arguments[index]];
        Vector4 x = A(0);
        int width = ShaderTypes.Components(nodes[node.Arguments[0]].Type);
        float Dot(Vector4 a, Vector4 b)
        {
            float sum = 0;
            for (int i = 0; i < width; i++) sum += a[i] * b[i];
            return sum;
        }
        if (node.Name is "dot") return new(Dot(x, A(1)), 0, 0, 0);
        if (node.Name is "length" or "distance")
        {
            var delta = node.Name == "length" ? x : x - A(1);
            return new(MathF.Sqrt(Dot(delta, delta)), 0, 0, 0);
        }
        if (node.Name == "normalize") return x / MathF.Sqrt(Dot(x, x));
        if (node.Name == "reflect") return x - (2 * Dot(A(1), x)) * A(1);
        if (node.Name == "cross") return new(Vector3.Cross(new(x.X, x.Y, x.Z), new(A(1).X, A(1).Y, A(1).Z)), 0);
        if (node.Name == "matrixTimesVector")
        {
            Vector4 sum = default;
            for (int i = 0; i < width; i++) sum += x[i] * A(i + 1);
            return sum;
        }

        static float Smooth(float low, float high, float value)
        {
            float t = Math.Clamp((value - low) / (high - low), 0, 1);
            return t * t * (3 - 2 * t);
        }

        Vector4 result = default;
        for (int i = 0; i < width; i++)
            result[i] = node.Name switch
            {
                "vectorTimesMatrix" => Dot(x, A(i + 1)),
                "inversesqrt" => 1 / MathF.Sqrt(x[i]),
                "pow" => MathF.Pow(x[i], A(1)[i]),
                "mix" => x[i] + A(2)[i] * (A(1)[i] - x[i]),
                "smoothstep" => Smooth(x[i], A(1)[i], A(2)[i]),
                _ => throw ShaderErrors.Fail("SHADER_REFERENCE_GLSL_TYPED_NUMERIC", "Unknown visual GLSL operation.", node)
            };
        return result;
    }

    internal static Vector4 EvaluateControlInteger(ShaderNode node, ShaderNode[] nodes, Vector4[] values)
    {
        var operation = node.Name;
        ShaderValueType Type(int index) => nodes[node.Arguments[index]].Type;
        float Value(int index, int lane) => values[node.Arguments[index]][lane];
        float Pattern(uint bits) => BitConverter.UInt32BitsToSingle(bits);
        uint Bits(float value) => BitConverter.SingleToUInt32Bits(value);
        float Bool(bool value) => value ? 1f : 0f;
        ShaderBuildException Unsupported() => ShaderErrors.Fail("SHADER_REFERENCE_GLSL_TYPED_NUMERIC",
            "Use GPU Capture for this typed GLSL numerical operation.", node);
        if (operation == "literal") return new(Pattern(((uint)node.Values[1] << 16) | (uint)node.Values[0]), 0, 0, 0);
        if (operation == "select") return values[node.Arguments[values[node.Arguments[0]].X != 0 ? 1 : 2]];
        if (operation is "localIndex" or "localIndexU")
        {
            uint bits = Bits(Value(0, 0));
            int last = node.Arguments.Length - 2;
            int item = operation == "localIndexU" ? (int)Math.Min(bits, (uint)last) : Math.Clamp(unchecked((int)bits), 0, last);
            return values[node.Arguments[1 + item]];
        }
        Vector4 result = default;
        for (int lane = 0; lane < ShaderTypes.Components(node.Type); lane++)
        {
            float left = Value(0, lane);
            uint leftBits = Bits(left);
            bool signed = Scalar(Type(0)) == ShaderValueType.Int;
            int leftSigned = unchecked((int)leftBits);
            if (operation is "cast")
            {
                result[lane] = Integer(Type(0))
                    ? Integer(node.Type) ? left : signed ? (float)leftSigned : leftBits
                    : Scalar(node.Type) == ShaderValueType.Int ? Pattern(unchecked((uint)(int)left)) : Pattern(unchecked((uint)left));
                continue;
            }
            if (operation is "floatBitsToUint" or "floatBitsToInt" or "uintBitsToFloat" or "intBitsToFloat") { result[lane] = left; continue; }
            if (operation == "construct") { result[lane] = Value(lane, 0); continue; }
            if (operation == "components") { result[lane] = Value(0, (int)node.Values[lane]); continue; }
            if (operation is "~" or "negate") { result[lane] = Pattern(operation == "~" ? ~leftBits : unchecked(0u - leftBits)); continue; }
            if (operation == "not") { result[lane] = Bool(left == 0); continue; }
            if (operation is "isnan" or "isinf") { result[lane] = Bool(operation == "isnan" ? float.IsNaN(left) : float.IsInfinity(left)); continue; }
            if (operation == "finiteCoverageOperand")
                return new(Bool(Enumerable.Range(0, ShaderTypes.Components(Type(0))).All(component => float.IsFinite(Value(0, component)))), 0, 0, 0);
            if (operation is "all" or "any")
            {
                var lanes = Enumerable.Range(0, ShaderTypes.Components(Type(0)));
                result[lane] = Bool(operation == "all" ? lanes.All(component => Value(0, component) != 0) : lanes.Any(component => Value(0, component) != 0));
                continue;
            }
            if (node.Arguments.Length != 2) throw Unsupported();
            float right = Value(1, ShaderTypes.Components(Type(1)) == 1 ? 0 : lane);
            uint rightBits = Bits(right);
            int rightSigned = unchecked((int)rightBits);
            if (operation is "<" or "<=" or ">" or ">=" or "==" or "!=")
            {
                double first = Integer(Type(0)) ? signed ? (double)leftSigned : leftBits : left;
                double second = Integer(Type(1)) ? signed ? (double)rightSigned : rightBits : right;
                result[lane] = Bool(operation switch { "<" => first < second, "<=" => first <= second, ">" => first > second,
                    ">=" => first >= second, "==" => first == second, _ => first != second });
                continue;
            }
            if ((operation is "/" or "%") && (rightBits == 0 || signed && leftSigned == int.MinValue && rightSigned == -1)
                || (operation is "<<" or ">>") && rightBits >= 32)
                throw ShaderErrors.Fail("SHADER_REFERENCE_GLSL_INTEGER_UNDEFINED", "The GLSL integer operation has an undefined operand.", node);
            result[lane] = Pattern(unchecked(operation switch
            {
                "+" => leftBits + rightBits, "-" => leftBits - rightBits, "*" => leftBits * rightBits,
                "/" => signed ? (uint)(leftSigned / rightSigned) : leftBits / rightBits,
                "%" => signed ? (uint)(leftSigned % rightSigned) : leftBits % rightBits,
                "&" => leftBits & rightBits, "|" => leftBits | rightBits, "^" => leftBits ^ rightBits,
                "<<" => leftBits << (int)rightBits, ">>" => signed ? (uint)(leftSigned >> (int)rightBits) : leftBits >> (int)rightBits,
                "min" => signed ? (uint)Math.Min(leftSigned, rightSigned) : Math.Min(leftBits, rightBits),
                "max" => signed ? (uint)Math.Max(leftSigned, rightSigned) : Math.Max(leftBits, rightBits),
                _ => throw Unsupported()
            }));
        }
        return result;
    }
}

public sealed partial class ShaderGraphBuilder
{
    internal ShaderGlslArithmetic.Value GlslNumeric(string operation, ShaderValueType type, ShaderSourceSpan source,
        IReadOnlyList<ShaderGlslArithmetic.Value> operands, params float[] values)
    {
        int[] arguments = new int[operands.Count];
        for (int i = 0; i < operands.Count; i++)
        {
            var operand = operands[i].Node;
            if (!ReferenceEquals(operand.Builder, this))
                throw ShaderErrors.Fail("SHADER_GRAPH_OWNER", "A typed GLSL operand belongs to a different graph.", source: source);
            arguments[i] = operand.NodeId;
        }
        int id = AppendNode(ShaderOperation.GlslTypedNumeric, type, ShaderSemantic.None, arguments, values, operation, source);
        return new(new ShaderValue(this, id), type);
    }
}
