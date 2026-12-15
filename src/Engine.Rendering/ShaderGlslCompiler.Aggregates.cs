using static Engine.Rendering.ShaderGlslSyntax;

namespace Engine.Rendering;

public sealed partial class ShaderGlslCompiler
{
    public void BindArray<T>(string name, params ShaderExpr<T>[] elements) where T : struct
    {
        ArgumentNullException.ThrowIfNull(elements);
        if (elements.Length < 1 || elements.Length > MaximumUniformArraySlots)
            throw ShaderErrors.Fail("SHADER_GLSL_ARRAY_BOUND", $"Bind between 1 and {MaximumUniformArraySlots} array elements.");
        var type = ShaderTypes.Type<T>() switch
        {
            ShaderValueType.Float => "float", ShaderValueType.Float2 => "vec2", ShaderValueType.Float3 => "vec3",
            ShaderValueType.Float4 => "vec4", ShaderValueType.Bool => "bool",
            _ => throw ShaderErrors.Fail("SHADER_TYPE_UNSUPPORTED", "Bind arrays of float, float vectors, or bool.")
        };
        AddAggregateBinding(name, FormattableString.Invariant($"{type}[{elements.Length}]"), type, elements);
    }

    public void BindMatrix<T>(string name, params ShaderExpr<T>[] columns) where T : struct
    {
        ArgumentNullException.ThrowIfNull(columns);
        int size = ShaderTypes.Type<T>() switch
        {
            ShaderValueType.Float2 => 2, ShaderValueType.Float3 => 3, ShaderValueType.Float4 => 4,
            _ => throw ShaderErrors.Fail("SHADER_TYPE_UNSUPPORTED", "Bind a square matrix using float vector columns.")
        };
        if (columns.Length != size)
            throw ShaderErrors.Fail("SHADER_TYPE_MISMATCH", "The matrix requires the same number of columns and rows.");
        AddAggregateBinding(name, $"mat{size}", $"vec{size}", columns);
    }

    internal void BindMatrix4Array(string name, ShaderExpr<ShaderFloat4>[][] matrices)
    {
        ValidateAggregateName(name);
        var elements = matrices.Select(columns => new Bound("mat4", null, Elements: BoundElements("vec4", columns))).ToArray();
        AddAggregateBinding(name, FormattableString.Invariant($"mat4[{elements.Length}]"), elements);
    }

    /// <summary>Bind an author uniform matrix as independently validated float vector columns.
    /// A mat4 named transform uses transform0 through transform3 in the pass's uniform dictionary.</summary>
    public void BindUniformMatrix(string name, int size)
    {
        if (!ShaderTypes.Identifier(name) || size is < 2 or > 4)
            throw ShaderErrors.Fail("SHADER_GLSL_MATRIX_UNIFORM", "Use an identifier and a square matrix of size 2, 3 or 4.");
        string type = $"vec{size}";
        var columns = Enumerable.Range(0, size).Select(index =>
        {
            var uniformName = FormattableString.Invariant($"{name}{index}");
            ShaderValue? value = null;
            return new Bound(type, () => value ??= size switch
            {
                2 => ShaderValue.From(graph.Uniform<ShaderFloat2>(uniformName)),
                3 => ShaderValue.From(graph.Uniform<ShaderFloat3>(uniformName)),
                _ => ShaderValue.From(graph.Uniform<ShaderFloat4>(uniformName))
            });
        }).ToArray();
        if (!bindings.TryAdd(name, new($"mat{size}", null, Elements: columns)))
            throw ShaderErrors.Fail("SHADER_SYMBOL_DUPLICATE", "Duplicate GLSL binding.", actual: name);
    }

    internal void BindCameraMatrix(string name, bool inverse, bool markPostView = true)
        => BindCameraColumns(name, column =>
        {
            if (markPostView) graph.NoteGlslPostView();
            return RenderViewShader.MatrixColumn(graph, column, inverse);
        });

    /// <summary>Expose cameraViewProjection to a Windows Forward material as a GLSL mat4.
    /// Use the active color view for color and the light's raster projection for cutout shadows,
    /// with Vulkan clip depth and upper-left UV.</summary>
    public void BindMaterialCameraProjection()
        => BindCameraColumns("cameraViewProjection", column => graph.ReuseInput<ShaderFloat4>(
            MaterialShaderAuthoring.CameraProjectionColumns[column], ShaderSemantic.None));

    private void BindCameraColumns(string name, Func<int, ShaderExpr<ShaderFloat4>> read)
    {
        var columns = Enumerable.Range(0, 4).Select(column =>
        {
            ShaderValue? value = null;
            return new Bound("vec4", () => value ??= ShaderValue.From(read(column)));
        }).ToArray();
        if (!bindings.TryAdd(name, new("mat4", null, Elements: columns)))
            throw ShaderErrors.Fail("SHADER_SYMBOL_DUPLICATE", "Duplicate GLSL binding.", actual: name);
    }

    private void AddAggregateBinding<T>(string name, string type, string elementType, ShaderExpr<T>[] elements) where T : struct
    {
        ValidateAggregateName(name);
        AddAggregateBinding(name, type, BoundElements(elementType, elements));
    }

    private Bound[] BoundElements<T>(string elementType, ShaderExpr<T>[] elements) where T : struct
        => elements.Select(element =>
        {
            if (!ReferenceEquals(element.Builder, graph)) throw ShaderErrors.Fail("SHADER_GRAPH_OWNER", "Binding belongs to another graph.");
            var value = ShaderValue.From(element);
            return new Bound(elementType, () => value);
        }).ToArray();

    private static void ValidateAggregateName(string name)
    {
        if (!ShaderTypes.Identifier(name)) throw ShaderErrors.Fail("SHADER_IDENTIFIER", "GLSL binding requires an identifier.", actual: name);
    }

    private void AddAggregateBinding(string name, string type, Bound[] elements)
    {
        if (!bindings.TryAdd(name, new(type, null, Elements: elements)))
            throw ShaderErrors.Fail("SHADER_SYMBOL_DUPLICATE", "Duplicate GLSL binding.", actual: name);
    }

    private sealed partial class Lower
    {
        private Data BoundValues(Bound bound)
        {
            if (bound.Elements is { } elements) return new(bound.Type, default, elements.Select(BoundValues).ToArray());
            var value = bound.Value!();
            return new(bound.Type, new(value, graph.Node(value.NodeId).Type));
        }

        private Structure? StructureType(string type) => unit.Structures.FirstOrDefault(value => value.Identifier.Text == type);
        private bool AggregateType(string type) => ArrayType(type, out _, out _) || StructureType(type) is not null;
        private bool ConstType(string type) => GraphType(type) || ShaderGlslTypedNumeric.GlslType(type) is not null || MatrixType(type) || AggregateType(type);

        private string[] AggregateParts(string type, ShaderSourceSpan at)
        {
            if (ArrayType(type, out var element, out int length)) return Enumerable.Repeat(element, length).ToArray();
            if (StructureType(type) is { } structure) return structure.Fields.Select(field => field.Type.Text).ToArray();
            throw TypeError(at, "Expected a fixed-size array or a declared struct.", type);
        }

        private int AggregateLeaves(string type, ShaderSourceSpan at)
        {
            if (!AggregateType(type)) return MatrixType(type) ? type[^1] - '0' : 1;
            int count = 0;
            foreach (var part in AggregateParts(type, at))
            {
                if (!ConstType(part)) throw TypeError(at, "Aggregate elements must be numeric, matrices, or declared aggregates.", part);
                count += AggregateLeaves(part, at);
                if (count > 128)
                    throw Error("SHADER_GLSL_AGGREGATE_BOUND", at, "An aggregate value cannot occupy more than 128 graph values.", type, "Split the aggregate or use a texture or buffer.");
            }
            return count;
        }

        private Data ZeroAggregate(string type, ShaderSourceSpan at)
        {
            AggregateLeaves(type, at);
            return new(type, default, AggregateParts(type, at).Select(part => Zero(part, at)).ToArray());
        }

        private Data ConstructAggregate(string type, Data[] values, ShaderSourceSpan at)
        {
            AggregateLeaves(type, at);
            var parts = AggregateParts(type, at);
            if (parts.Length != values.Length)
                throw TypeError(at, "An aggregate constructor must initialize every element or field.", type);
            return new(type, default, values.Select((value, index) => Convert(value, parts[index], at)).ToArray());
        }

        private bool TryField(Data value, Token name, out Data owner, out int index)
        {
            owner = value; index = -1;
            if (StructureType(value.Type) is not { } structure) return false;
            index = Array.FindIndex(structure.Fields, field => field.Identifier.Text == name.Text);
            if (index < 0)
                throw Error("SHADER_GLSL_STRUCT_FIELD", name.Span, "Unknown struct field.", name.Text,
                    "Available fields: " + string.Join(", ", structure.Fields.Select(field => field.Identifier.Text)) + ".");
            return true;
        }

        private Data[] IndexedParts(Data parent, ShaderSourceSpan at)
        {
            if (ArrayType(parent.Type, out _, out _) || MatrixType(parent.Type)) return parent.Columns!;
            if (parent.Columns is null && parent.Resource is null && parent.Cube is null && math.Width(parent.Number) > 1)
                return Enumerable.Range(0, math.Width(parent.Number)).Select(index => Typed(parent)
                    ? TypedComponents(parent, "xyzw"[index].ToString(), at)
                    : new Data("float", math.Component(Numeric(parent, at), index, at))).ToArray();
            throw TypeError(at, "Index an array, matrix or vector.", parent.Type);
        }

        private int? IndexConstant(Data value, int length, ShaderSourceSpan at)
        {
            if (value.Type is not ("int" or "uint")) throw TypeError(at, "An index must be an int or uint scalar.", value.Type);
            long? constant = value.Number.Integer;
            if (constant is null && graph.Node(value.Number.Node.NodeId) is { Operation: ShaderOperation.GlslTypedNumeric, Name: "literal" } literal)
            {
                uint bits = (uint)literal.Values[0] | ((uint)literal.Values[1] << 16);
                constant = value.Type == "int" ? unchecked((int)bits) : bits;
            }
            if (constant is null) return null;
            if (constant < 0 || constant >= length)
                throw Error("SHADER_GLSL_INDEX_BOUND", at, "Constant index lies outside the declared range.", constant.ToString(), $"Use an index in 0..{length - 1}.");
            return (int)constant.Value;
        }

        private Mask BelowIndex(Data value, int limit, ShaderSourceSpan at)
            => Condition(TypedBinary("<", value, LiteralBits(value.Type == "uint" ? ShaderValueType.UInt : ShaderValueType.Int, (uint)limit, at), at), at);

        private Data ReadIndexed(Data parent, Data index, ShaderSourceSpan at)
        {
            var parts = IndexedParts(parent, at);
            if (IndexConstant(index, parts.Length, at) is int constant) return parts[constant];
            if (parts.Length > 1 && !functionBody && index.Number.Type is ShaderValueType.Int or ShaderValueType.UInt &&
                ArrayType(parent.Type, out _, out _) && UniformRead(parts, index, at) is { } read)
                return read;
            if (parts.Length is > 1 and <= MaximumArrayLength && ArrayType(parent.Type, out _, out _) &&
                CanPackLocal(parts))
                return LocalRead(parts, TypedInteger(index, at), at);
            var result = parts[^1];
            for (int item = parts.Length - 2; item >= 0; item--) result = Choose(BelowIndex(index, item + 1, at), parts[item], result, at);
            return result;
        }

        // Locals are SSA values, not addresses. Prove the same field tree and
        // type for every element before building dense, homogeneous field arrays.
        // Never infer a stride from node IDs after a copy or a partial assignment.
        private bool CanPackLocal(Data[] parts)
        {
            var first = parts[0];
            if (parts.Any(p => p.Type != first.Type || p.Columns?.Length != first.Columns?.Length)) return false;
            if (first.Columns is { } columns)
            {
                for (int j = 0; j < columns.Length; ++j)
                    if (!CanPackLocal(parts.Select(p => p.Columns![j]).ToArray())) return false;
                return true;
            }
            return parts.All(p => p.Resource is null && p.Cube is null && p.Number.Node.Builder == graph &&
                p.Number.Type == first.Number.Type && p.Number.Integer is null &&
                graph.Node(p.Number.Node.NodeId).Semantic == ShaderSemantic.None);
        }

        private Data LocalRead(Data[] parts, Data index, ShaderSourceSpan at)
        {
            var first = parts[0];
            if (first.Columns is { } columns)
                return new(first.Type, default, Enumerable.Range(0, columns.Length)
                    .Select(j => LocalRead(parts.Select(p => p.Columns![j]).ToArray(), index, at)).ToArray());
            string operation = index.Number.Type == ShaderValueType.UInt ? "localIndexU" : "localIndex";
            return new(first.Type, graph.GlslNumeric(operation, first.Number.Type, at,
                [index.Number, ..parts.Select(p => p.Number)]));
        }

        // A copied or partially overwritten local array need not have this layout.
        // Prove the entire run before emitting even the first matrix column.
        private Data? UniformRead(Data[] parts, Data index, ShaderSourceSpan at)
        {
            int stride = parts[0].Type == "mat4" ? 4 : 1;
            if (stride == 1 && parts[0].Columns is not null) return null;
            Data Column(Data part, int j) => stride == 1 ? part : part.Columns![j];
            int first = Column(parts[0], 0).Number.Node.NodeId;
            for (int i = 0; i < parts.Length; i++)
                for (int j = 0; j < stride; j++)
                {
                    var value = Column(parts[i], j).Number;
                    if (!ShaderTypes.Numeric(value.Type) || value.Node.Builder != graph || value.Node.NodeId != first + i * stride + j ||
                        graph.Node(value.Node.NodeId) is not { Operation: ShaderOperation.Uniform, Semantic: ShaderSemantic.None })
                        return null;
                }

            Data Load(int j) => new(Column(parts[0], j).Type,
                graph.UniformIndex(index.Number, first + j, stride, parts.Length, at));
            return stride == 1 ? Load(0) : new("mat4", default, Enumerable.Range(0, 4).Select(Load).ToArray());
        }

        private Data WriteIndexed(Data parent, Data index, Data value, ShaderSourceSpan at)
        {
            var parts = (Data[])IndexedParts(parent, at).Clone();
            if (IndexConstant(index, parts.Length, at) is int constant) parts[constant] = Convert(value, parts[constant].Type, at);
            else
            {
                var lower = True;
                for (int item = 0; item < parts.Length; item++)
                {
                    var upper = item == parts.Length - 1 ? True : BelowIndex(index, item + 1, at);
                    parts[item] = Choose(And(lower, upper, at), Convert(value, parts[item].Type, at), parts[item], at);
                    lower = Not(upper, at);
                }
            }
            if (parent.Columns is not null) return parent with { Columns = parts };
            return Typed(parent) ? TypedConstructor(parent.Number.Type, parts, at)
                : new(parent.Type, math.Vector(parts.Select(part => part.Number), parts.Length, at));
        }

        private static bool MatrixBuiltin(string name) => name is "transpose" or "determinant" or "inverse" or "matrixCompMult" or "outerProduct";

        private Data CallMatrixBuiltin(string name, Data[] operands, ShaderSourceSpan at)
        {
            if (name == "outerProduct")
            {
                if (operands.Length != 2 || operands[0].Type != operands[1].Type || operands[0].Type is not ("vec2" or "vec3" or "vec4"))
                    throw TypeError(at, "Use two float vectors of equal width for outerProduct.", name);
                int size = operands[0].Type[^1] - '0';
                return new($"mat{size}", default, Enumerable.Range(0, size).Select(column => new Data(operands[0].Type,
                    math.Binary("*", Numeric(operands[0], at), math.Component(Numeric(operands[1], at), column, at), at))).ToArray());
            }
            if (operands.Length != (name == "matrixCompMult" ? 2 : 1) || !MatrixType(operands[0].Type) || operands.Any(value => value.Type != operands[0].Type))
                throw TypeError(at, "Use matching square matrices for the matrix built-in.", name);
            var matrix = operands[0];
            var columns = matrix.Columns!;
            int width = columns.Length;
            if (name == "matrixCompMult")
                return new(matrix.Type, default, columns.Zip(operands[1].Columns!, (left, right) => NumericBinary("*", left, right, at)).ToArray());
            var values = columns.Select(column => Enumerable.Range(0, width).Select(row => math.Component(Numeric(column, at), row, at)).ToArray()).ToArray();
            ShaderGlslArithmetic.Value Multiply(ShaderGlslArithmetic.Value left, ShaderGlslArithmetic.Value right) => math.Binary("*", left, right, at);
            ShaderGlslArithmetic.Value Determinant(ShaderGlslArithmetic.Value[][] input)
            {
                if (input.Length == 1) return input[0][0];
                var result = Multiply(input[0][0], Determinant(Minor(input, 0, 0)));
                for (int column = 1; column < input.Length; column++)
                    result = math.Binary(column % 2 == 0 ? "+" : "-", result, Multiply(input[column][0], Determinant(Minor(input, column, 0))), at);
                return result;
            }
            static ShaderGlslArithmetic.Value[][] Minor(ShaderGlslArithmetic.Value[][] input, int omittedColumn, int omittedRow)
                => input.Where((_, column) => column != omittedColumn).Select(column => column.Where((_, row) => row != omittedRow).ToArray()).ToArray();
            if (name == "transpose")
                return new(matrix.Type, default, Enumerable.Range(0, width).Select(column => new Data(columns[0].Type, math.Vector(values.Select(source => source[column]), width, at))).ToArray());
            var determinant = Determinant(values);
            if (name == "determinant") return new("float", determinant);
            ShaderGlslArithmetic.Value InverseComponent(int column, int row)
            {
                var cofactor = Determinant(Minor(values, row, column));
                if ((column + row) % 2 != 0) cofactor = math.Unary("-", cofactor, at);
                return math.Binary("/", cofactor, determinant, at);
            }
            return new(matrix.Type, default, Enumerable.Range(0, width).Select(column => new Data(columns[0].Type,
                math.Vector(Enumerable.Range(0, width).Select(row => InverseComponent(column, row)), width, at))).ToArray());
        }
    }
}
