#!/usr/bin/env python3
"""Compile one pinned, frozen FSRCNN-small x2 GraphDef using Python's standard library.

No TensorFlow code is imported or executed. Unknown fields, operations, connections,
attributes, dimensions, data types and provenance are rejected, not approximated.
"""
import argparse
import hashlib
import json
import math
import struct
from pathlib import Path

COMMIT = "6a4812c4ef1c4f5947d79beafa32a05a6eb4a94d"
ORIGINAL_SHA = "429e4793d049c1ae16ddbbc322fd11c3c08831c0c20137390b4d098976a2b0d9"
LICENSE_SHA = "c71d239df91726fc519c6eb72d318ec65820627232b2f796219e87dcf35d0ab4"
SOURCE_SHA = "a1c22221ca47e7a6a48a9fddc9d9bb31170f5d155f6189f117f565e5e035caff"
FLOAT_COUNT = 1622


def require(condition, code):
    if not condition:
        raise ValueError(code)


def read(path, maximum):
    with path.open("rb") as stream:
        result = stream.read(maximum + 1)
    require(0 < len(result) <= maximum, "MODEL_FILE_BOUNDS")
    return result


def sha(data):
    return hashlib.sha256(data).hexdigest()


def varint(data, position):
    value = 0
    for shift in range(0, 70, 7):
        require(position < len(data), "PB_TRUNCATED")
        byte = data[position]
        position += 1
        require(shift != 63 or byte < 2, "PB_VARINT_BOUNDS")
        value |= (byte & 127) << shift
        if byte < 128:
            return value, position
    raise ValueError("PB_VARINT_BOUNDS")


def fields(data, allowed):
    require(len(data) <= 65536, "PB_MESSAGE_BOUNDS")
    position, result = 0, []
    while position < len(data):
        require(len(result) < 1024, "PB_FIELD_BOUNDS")
        tag, position = varint(data, position)
        number, wire = tag >> 3, tag & 7
        require(number in allowed and number != 0, "PB_UNKNOWN_FIELD")
        if wire == 0:
            value, position = varint(data, position)
        elif wire in (1, 5):
            size = 8 if wire == 1 else 4
            require(position + size <= len(data), "PB_TRUNCATED")
            value, position = data[position:position + size], position + size
        elif wire == 2:
            size, position = varint(data, position)
            require(position + size <= len(data), "PB_TRUNCATED")
            value, position = data[position:position + size], position + size
        else:
            raise ValueError("PB_UNKNOWN_WIRE")
        result.append((number, wire, value))
    return result


def many(items, number, wire):
    require(all(w == wire for n, w, _ in items if n == number), "PB_FIELD_WIRE")
    return [value for n, _, value in items if n == number]


def one(items, number, wire, optional=False):
    values = many(items, number, wire)
    require(len(values) == 1 or (optional and not values), "PB_FIELD_CARDINALITY")
    return values[0] if values else None


def text(data):
    result = data.decode("utf-8", "strict")
    require(0 < len(result) <= 256 and "\x00" not in result, "PB_TEXT_BOUNDS")
    return result


def shape(data):
    items = fields(data, {2, 3})
    require(not many(items, 3, 0), "TENSOR_UNKNOWN_SHAPE")
    dimensions = []
    for dim in many(items, 2, 2):
        entry = fields(dim, {1, 2})
        size = one(entry, 1, 0)
        require(1 <= size <= 256 and not many(entry, 2, 2), "TENSOR_SHAPE_BOUNDS")
        dimensions.append(size)
    require(len(dimensions) <= 4, "TENSOR_RANK")
    return dimensions


def tensor(data):
    items = fields(data, {1, 2, 3, 4, 5, 7})
    dtype = one(items, 1, 0)
    require(dtype in (1, 3), "TENSOR_DTYPE")
    dimensions = shape(one(items, 2, 2))
    count = math.prod(dimensions)
    version = one(items, 3, 0, True)
    require(version in (None, 0), "TENSOR_VERSION")
    content = one(items, 4, 2, True)
    floats = []
    for number, wire, value in items:
        if number == 5:
            require(wire in (2, 5) and len(value) % 4 == 0, "TENSOR_FLOAT_WIRE")
            floats.extend(struct.unpack("<" + "f" * (len(value) // 4), value))
    integers = many(items, 7, 0)
    if content is not None:
        require(len(content) == count * 4 and not floats and not integers, "TENSOR_CONTENT_SHAPE")
        values = list(struct.unpack("<" + ("f" if dtype == 1 else "i") * count, content))
    elif dtype == 1:
        require(len(floats) == count and not integers, "TENSOR_FLOAT_SHAPE")
        values = floats
    else:
        require(len(integers) == count and not floats, "TENSOR_INT_SHAPE")
        values = integers
    require(all(math.isfinite(value) for value in values), "TENSOR_NONFINITE")
    return {"dtype": dtype, "shape": dimensions, "values": values}


def attr(data):
    items = fields(data, {1, 2, 3, 5, 6, 8})
    require(len(items) == 1, "ATTR_CARDINALITY")
    number, wire, value = items[0]
    if number == 1:
        require(wire == 2, "ATTR_WIRE")
        values = fields(value, {3})
        result = []
        for _, item_wire, item in values:
            if item_wire == 0:
                result.append(item)
            else:
                require(item_wire == 2, "ATTR_LIST_WIRE")
                position = 0
                while position < len(item):
                    integer, position = varint(item, position)
                    result.append(integer)
        require(len(result) <= 8, "ATTR_LIST_BOUNDS")
        return result
    if number == 2:
        require(wire == 2, "ATTR_WIRE")
        return text(value)
    if number in (3, 5, 6):
        require(wire == 0, "ATTR_WIRE")
        return value
    require(number == 8 and wire == 2, "ATTR_WIRE")
    return tensor(value)


def graph(data):
    items = fields(data, {1, 2, 4})
    library = one(items, 2, 2, True)
    require(library in (None, b""), "GRAPH_FUNCTION_UNSUPPORTED")
    versions = one(items, 4, 2, True)
    if versions is not None:
        version_fields = fields(versions, {1, 2, 3})
        require(all(wire == 0 for _, wire, _ in version_fields), "GRAPH_VERSION_WIRE")
    nodes = {}
    for encoded in many(items, 1, 2):
        node_fields = fields(encoded, {1, 2, 3, 4, 5})
        name = text(one(node_fields, 1, 2))
        operation = text(one(node_fields, 2, 2))
        inputs = [text(value) for value in many(node_fields, 3, 2)]
        require(len(inputs) <= 4 and not many(node_fields, 4, 2), "NODE_BOUNDS")
        attributes = {}
        for encoded_attr in many(node_fields, 5, 2):
            entry = fields(encoded_attr, {1, 2})
            key = text(one(entry, 1, 2))
            require(key not in attributes and len(attributes) < 16, "ATTR_DUPLICATE")
            attributes[key] = attr(one(entry, 2, 2))
        require(name not in nodes and len(nodes) < 64, "NODE_DUPLICATE")
        nodes[name] = {"op": operation, "inputs": inputs, "attrs": attributes}
    return nodes


def validate_graph(nodes):
    expected = {}
    def node(name, op, inputs, attributes):
        expected[name] = (op, inputs, attributes)
    node("IteratorGetNext", "Placeholder", [], {"dtype": 1})
    shapes = [[5, 5, 1, 32], [1, 1, 32, 5], [3, 3, 5, 5], [1, 1, 5, 32], [1, 1, 32, 4]]
    channels = [32, 5, 5, 32]
    for i, dimensions in enumerate(shapes, 1):
        node("f" + str(i), "Const", [], {"dtype": 1, "value": (1, dimensions)})
        node("b" + str(i), "Const", [], {"dtype": 1, "value": (1, [channels[i - 1] if i < 5 else 1])})
    previous = "IteratorGetNext"
    for i in range(1, 6):
        node("conv" + str(i), "Conv2D", [previous, "f" + str(i)], {"T": 1, "data_format": "NHWC", "padding": "SAME", "strides": [1, 1, 1, 1], "dilations": [1, 1, 1, 1], "use_cudnn_on_gpu": 1})
        if i == 5:
            break
        stage = i - 1
        suffix = "" if stage == 0 else "_" + str(stage)
        add = "add" if stage == 0 else "add_" + str(stage * 2)
        mul = "mul" if stage == 0 else "mul_" + str(stage * 2)
        half = "mul_" + str(stage * 2 + 1)
        result = "add_" + str(stage * 2 + 1)
        node("alpha" + str(i), "Const", [], {"dtype": 1, "value": (1, [channels[stage]])})
        node(half + "/y", "Const", [], {"dtype": 1, "value": (1, [], [0.5])})
        node(add, "Add", ["conv" + str(i), "b" + str(i)], {"T": 1})
        node("Abs" + suffix, "Abs", [add], {"T": 1})
        node("sub" + suffix, "Sub", [add, "Abs" + suffix], {"T": 1})
        node(mul, "Mul", ["alpha" + str(i), "sub" + suffix], {"T": 1})
        node(half, "Mul", [mul, half + "/y"], {"T": 1})
        node("Relu" + suffix, "Relu", [add], {"T": 1})
        node(result, "Add", ["Relu" + suffix, half], {"T": 1})
        previous = result
    node("DepthToSpace", "DepthToSpace", ["conv5"], {"T": 1, "data_format": "NHWC", "block_size": 2})
    node("NHWC_output", "BiasAdd", ["DepthToSpace", "b5"], {"T": 1, "data_format": "NHWC"})
    node("NCHW_output/perm", "Const", [], {"dtype": 3, "value": (3, [4], [0, 3, 1, 2])})
    node("NCHW_output", "Transpose", ["NHWC_output", "NCHW_output/perm"], {"Tperm": 3, "T": 1})
    require(set(nodes) == set(expected) and len(nodes) == 56, "GRAPH_NODE_SET")
    for name, (operation, inputs, attributes) in expected.items():
        actual = nodes[name]
        require(actual["op"] == operation, "GRAPH_OPERATION_" + name)
        require(actual["inputs"] == inputs, "GRAPH_CONNECTION_" + name)
        require(set(actual["attrs"]) == set(attributes), "GRAPH_ATTRIBUTE_SET_" + name)
        for key, value in attributes.items():
            selected = actual["attrs"][key]
            if key == "value":
                require(selected["dtype"] == value[0] and selected["shape"] == value[1], "GRAPH_CONSTANT_SHAPE_" + name)
                if len(value) == 3:
                    require(selected["values"] == value[2], "GRAPH_CONSTANT_VALUE_" + name)
            else:
                require(selected == value, "GRAPH_ATTRIBUTE_" + name + "_" + key)


def compile_model(directory):
    original = read(directory / "original.pb", 65536)
    nodes = graph(original)
    validate_graph(nodes)
    require(len(original) == 9595 and sha(original) == ORIGINAL_SHA, "MODEL_SOURCE_HASH")
    require(sha(read(directory / "LICENSE", 32768)) == LICENSE_SHA, "MODEL_LICENSE_HASH")
    require(sha(read(directory / "upstream-fsrcnn.py.txt", 32768)) == SOURCE_SHA, "MODEL_UPSTREAM_CODE_HASH")
    values, layers = [], []
    for i in range(1, 6):
        kernel = nodes["f" + str(i)]["attrs"]["value"]
        dimensions = kernel["shape"]
        layer = {"index": i - 1, "name": "conv" + str(i), "kernelSize": dimensions[0], "inputChannels": dimensions[2], "outputChannels": dimensions[3], "weightOffset": len(values), "biasOffset": -1, "alphaOffset": -1}
        values.extend(kernel["values"])
        if i < 5:
            layer["biasOffset"] = len(values)
            values.extend(nodes["b" + str(i)]["attrs"]["value"]["values"])
            layer["alphaOffset"] = len(values)
            values.extend(nodes["alpha" + str(i)]["attrs"]["value"]["values"])
        layers.append(layer)
    output_bias_offset = len(values)
    values.extend(nodes["b5"]["attrs"]["value"]["values"])
    require(len(values) == FLOAT_COUNT, "MODEL_WEIGHT_COUNT")
    weights = struct.pack("<" + "f" * len(values), *values)
    package = {
        "schemaVersion": 1, "modelId": "fsrcnn-small-x2", "scale": 2, "tensorLayout": "NHWC", "kernelLayout": "HWIO", "padding": "SAME-zero",
        "inputColorSpace": "sRGB-encoded SDR", "inputLuma": [.299, .587, .114],
        "outputAdapter": "learned-Y plus bilinear RGB-minus-Y; clamp0..1 alpha1",
        "weights": {"file": "weights.f32", "dtype": "float32", "byteOrder": "little", "floats": len(values), "bytes": len(weights), "sha256": sha(weights)},
        "upstream": {"repository": "https://github.com/Saafke/FSRCNN_Tensorflow", "commit": COMMIT, "file": "original.pb", "sha256": ORIGINAL_SHA, "bytes": len(original), "frozenGraphNodes": len(nodes), "inputNode": "IteratorGetNext", "outputNode": "NHWC_output", "sourceFile": "upstream-fsrcnn.py.txt", "sourceSha256": SOURCE_SHA},
        "license": {"id": "Apache-2.0", "file": "LICENSE", "sha256": LICENSE_SHA, "attribution": "FSRCNN TensorFlow implementation and trained model by Saafke, from the pinned upstream repository."},
        "conversion": {"tool": "eng/compile-neural-model.py", "format": "engine-fsrcnn-small-v1", "operations": sorted({value["op"] for value in nodes.values()}), "note": "Frozen constants copied to little-endian float32 HWIO. Original GraphDef/license preserved. RGB adapter uses bilinear chroma differences instead of upstream bicubic YCrCb. No TensorFlow code is executed."},
        "layers": layers, "outputBiasOffset": output_bias_offset,
    }
    (directory / "weights.f32").write_bytes(weights)
    (directory / "package.json").write_bytes((json.dumps(package, ensure_ascii=False, indent=2, allow_nan=False) + "\n").encode("utf-8"))
    return nodes, package


def f32(value):
    return struct.unpack("<f", struct.pack("<f", value))[0]


def golden(nodes, package, path):
    """Independent frozen-GraphDef interpreter, not the C# packed-layer inference implementation."""
    require(not path.exists(), "GOLDEN_ALREADY_EXISTS")
    width, height = 8, 7
    rgba = []
    for y in range(height):
        for x in range(width):
            rgba.extend([x / (width - 1), y / (height - 1), ((x * 3 + y * 5) % 11) / 10, 1])
    rgba = [f32(value) for value in rgba]
    luminance = [f32(f32(f32(rgba[i] * f32(.299)) + f32(rgba[i + 1] * f32(.587))) + f32(rgba[i + 2] * f32(.114))) for i in range(0, len(rgba), 4)]
    cache = {"IteratorGetNext": ([height, width, 1], luminance)}
    def evaluate(name):
        if name in cache:
            return cache[name]
        selected = nodes[name]
        operation, attributes = selected["op"], selected["attrs"]
        operands = [evaluate(value) for value in selected["inputs"]]
        if operation == "Const":
            item = attributes["value"]
            result = (item["shape"], item["values"])
        elif operation == "Conv2D":
            dimensions, source = operands[0]
            kernel_shape, weights = operands[1]
            h, w, channels = dimensions
            size, _, _, outputs = kernel_shape
            target = []
            for y in range(h):
                for x in range(w):
                    for out in range(outputs):
                        total = 0.0
                        for ky in range(size):
                            sy = y + ky - size // 2
                            for kx in range(size):
                                sx = x + kx - size // 2
                                if 0 <= sy < h and 0 <= sx < w:
                                    for channel in range(channels):
                                        index = ((ky * size + kx) * channels + channel) * outputs + out
                                        total = f32(total + f32(source[(sy * w + sx) * channels + channel] * weights[index]))
                        target.append(total)
            result = ([h, w, outputs], target)
        elif operation in ("Abs", "Relu"):
            dimensions, source = operands[0]
            result = (dimensions, [abs(value) if operation == "Abs" else max(value, 0.0) for value in source])
        elif operation in ("Add", "Sub", "Mul", "BiasAdd"):
            primary = max(operands, key=lambda value: len(value[1]))
            dimensions = primary[0]
            target = []
            for index in range(len(primary[1])):
                a = operands[0][1][index % len(operands[0][1])]
                b = operands[1][1][index % len(operands[1][1])]
                target.append(f32(a + b if operation in ("Add", "BiasAdd") else a - b if operation == "Sub" else a * b))
            result = (dimensions, target)
        elif operation == "DepthToSpace":
            dimensions, source = operands[0]
            h, w, _ = dimensions
            result = ([h * 2, w * 2, 1], [source[((y // 2) * w + x // 2) * 4 + (y % 2) * 2 + x % 2] for y in range(h * 2) for x in range(w * 2)])
        else:
            raise ValueError("GOLDEN_OPERATION_" + operation)
        cache[name] = result
        return result
    _, learned_y = evaluate("NHWC_output")
    def sample(values, channels, x, y, channel):
        x, y = max(0, min(width - 1, x)), max(0, min(height - 1, y))
        left, top = math.floor(x), math.floor(y)
        tx, ty = f32(x - left), f32(y - top)
        def pixel(px, py):
            return values[(min(height - 1, py) * width + min(width - 1, px)) * channels + channel]
        upper = f32(pixel(left, top) + f32(f32(pixel(left + 1, top) - pixel(left, top)) * tx))
        lower = f32(pixel(left, top + 1) + f32(f32(pixel(left + 1, top + 1) - pixel(left, top + 1)) * tx))
        return f32(upper + f32(f32(lower - upper) * ty))
    expected = []
    for y in range(height * 2):
        for x in range(width * 2):
            sx, sy = f32(f32(f32(x + .5) * width) / (width * 2) - .5), f32(f32(f32(y + .5) * height) / (height * 2) - .5)
            old_y = sample(luminance, 1, sx, sy, 0)
            expected.extend(max(0, min(1, f32(learned_y[y * width * 2 + x] + f32(sample(rgba, 4, sx, sy, channel) - old_y)))) for channel in range(3))
            expected.append(1.0)
    trace = [{"name": "conv" + str(i), "width": width, "height": height, "channels": nodes["f" + str(i)]["attrs"]["value"]["shape"][3],
              "values": evaluate("add_" + str((i - 1) * 2 + 1) if i < 5 else "conv5")[1]} for i in range(1, 6)]
    document = {"schemaVersion": 1, "scope": "Python stdlib interpreter of the original frozen GraphDef, each arithmetic step rounded to float32. Independent of C# packed-layer inference; TensorFlow runtime itself has not been executed.",
                "originalSha256": ORIGINAL_SHA, "weightSha256": package["weights"]["sha256"], "inputWidth": width, "inputHeight": height,
                "inputRgba": rgba, "expectedLearnedY": learned_y, "expectedRgba": expected, "layers": trace}
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_bytes((json.dumps(document, indent=2, allow_nan=False) + "\n").encode("utf-8"))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--model-directory", type=Path, default=Path(__file__).resolve().parent.parent / "assets/models/fsrcnn-small-x2")
    parser.add_argument("--golden-output", type=Path)
    args = parser.parse_args()
    nodes, package = compile_model(args.model_directory.resolve())
    if args.golden_output:
        golden(nodes, package, args.golden_output.resolve())
    print(json.dumps({"status": "passed", "nodes": len(nodes), "weightFloats": package["weights"]["floats"], "weightBytes": package["weights"]["bytes"], "weightSha256": package["weights"]["sha256"]}))


if __name__ == "__main__":
    try:
        main()
    except (ValueError, OSError, UnicodeError, struct.error) as error:
        raise SystemExit("FSRCNN_COMPILE_REJECTED: " + str(error))
