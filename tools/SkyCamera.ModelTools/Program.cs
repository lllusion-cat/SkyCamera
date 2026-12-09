// 离线开发工具：只转换固定架构的 ONNX protobuf，发布程序不引用本工具，不需要 Python/PyTorch。
using System.Buffers.Binary;
using System.Text;
using System.Security.Cryptography;

if (args.Length != 2) throw new ArgumentException("Usage: SkyCamera.ModelTools input-fp32.onnx output-fp16.onnx");
var model = Proto.Read(File.ReadAllBytes(args[0]));
var graphField = model.Single(f => f.Id == 7);
var graph = Proto.Read(graphField.Bytes);
var nodes = graph.Where(f => f.Id == 1).Select(f => Proto.Read(f.Bytes)).ToArray();
var operations = nodes.Select(n => n.Single(f => f.Id == 4).Text).Distinct().Order().ToArray();
if (operations.Except(new[] { "Add", "Constant", "Conv", "DepthToSpace", "PRelu", "Resize" }).Any()) throw new InvalidDataException("Unexpected graph operations: " + string.Join(",", operations));
var inputs = graph.Where(f => f.Id == 11).Select(f => Proto.Read(f.Bytes).Single(v => v.Id == 1).Text).ToArray();
var outputs = graph.Where(f => f.Id == 12).Select(f => Proto.Read(f.Bytes).Single(v => v.Id == 1).Text).ToArray();
if (inputs.Length != 1 || outputs.Length != 1) throw new InvalidDataException("Expected one RGB input/output");
var preserve = nodes.Where(n => n.Single(f => f.Id == 4).Text == "Resize").SelectMany(n => n.Where(f => f.Id == 1).Skip(1).Select(f => f.Text)).ToHashSet();
int converted = 0;
var rebuilt = new List<Field> { Field.Message(1, Cast(inputs[0], inputs[0] + "__fp16", 10)) };
foreach (var node in nodes) {
    bool keep = node.Where(f => f.Id == 2).Any(f => preserve.Contains(f.Text));
    for (int i = 0; i < node.Count; i++) {
        var f = node[i];
        if (f.Id is 1 or 2) {
            if (f.Text == inputs[0] || f.Text == outputs[0]) node[i] = Field.String(f.Id, f.Text + "__fp16");
        } else if (f.Id == 5 && !keep) {
            var attr = Proto.Read(f.Bytes);
            for (int a = 0; a < attr.Count; a++) if (attr[a].Id == 5) attr[a] = Field.Message(5, ConvertTensor(Proto.Read(attr[a].Bytes)));
            node[i] = Field.Message(5, attr);
        }
    }
    rebuilt.Add(Field.Message(1, node));
}
rebuilt.Add(Field.Message(1, Cast(outputs[0] + "__fp16", outputs[0], 1)));
foreach (var field in graph.Where(f => f.Id != 1)) {
    if (field.Id == 5) {
        var tensor = Proto.Read(field.Bytes);
        rebuilt.Add(Field.Message(5, preserve.Contains(tensor.First(f => f.Id == 8).Text) ? tensor : ConvertTensor(tensor)));
    } else if (field.Id == 13) {
        var value = Proto.Read(field.Bytes);
        int name = value.FindIndex(f => f.Id == 1);
        if (value[name].Text == inputs[0] || value[name].Text == outputs[0]) value[name] = Field.String(1, value[name].Text + "__fp16");
        int typeAt = value.FindIndex(f => f.Id == 2);
        if (typeAt >= 0 && !preserve.Contains(value[name].Text)) {
            var type = Proto.Read(value[typeAt].Bytes);
            int tensorAt = type.FindIndex(f => f.Id == 1);
            if (tensorAt >= 0) {
                var tensorType = Proto.Read(type[tensorAt].Bytes);
                int elemAt = tensorType.FindIndex(f => f.Id == 1 && f.Number == 1);
                if (elemAt >= 0) tensorType[elemAt] = Field.Varint(1, 10);
                type[tensorAt] = Field.Message(1, tensorType); value[typeAt] = Field.Message(2, type);
            }
        }
        rebuilt.Add(Field.Message(13, value));
    } else rebuilt.Add(field);
}
model[model.IndexOf(graphField)] = Field.Message(7, rebuilt);
byte[] result = Proto.Write(model);
using (var output = new FileStream(args[1], FileMode.CreateNew)) output.Write(result);
Console.WriteLine($"FP16 tensors: {converted}; bytes: {result.Length}; SHA256: {Convert.ToHexStringLower(SHA256.HashData(result))}");

List<Field> ConvertTensor(List<Field> tensor) {
    int at = tensor.FindIndex(f => f.Id == 2 && f.Number == 1);
    if (at < 0) return tensor;
    byte[] raw;
    var data = tensor.Where(f => f.Id == 9).ToArray();
    if (data.Length == 1) raw = data[0].Bytes;
    else raw = tensor.Where(f => f.Id == 4).SelectMany(f => f.Bytes).ToArray();
    if (raw.Length % 4 != 0) throw new InvalidDataException("Invalid float tensor bytes");
    var half = new byte[raw.Length / 2];
    for (int i = 0; i < half.Length / 2; i++) {
        float value = BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(i * 4)));
        if (!float.IsFinite(value) || Math.Abs(value) > 65504) throw new InvalidDataException("Weight exceeds FP16 range");
        BinaryPrimitives.WriteUInt16LittleEndian(half.AsSpan(i * 2), BitConverter.HalfToUInt16Bits((Half)value));
    }
    tensor[at] = Field.Varint(2, 10);
    tensor.RemoveAll(f => f.Id is 4 or 9);
    tensor.Add(new(9, 2, half)); converted++; return tensor;
}
static List<Field> Cast(string input, string output, ulong to) => new() {
    Field.String(1, input), Field.String(2, output), Field.String(3, "SkyCamera_" + output), Field.String(4, "Cast"),
    Field.Message(5, new[] { Field.String(1, "to"), Field.Varint(3, to), Field.Varint(20, 2) })
};
sealed record Field(int Id, int Wire, byte[] Bytes, ulong Number = 0) {
    public string Text => Encoding.UTF8.GetString(Bytes);
    public static Field String(int id, string value) => new(id, 2, Encoding.UTF8.GetBytes(value));
    public static Field Varint(int id, ulong value) => new(id, 0, Array.Empty<byte>(), value);
    public static Field Message(int id, IEnumerable<Field> fields) => new(id, 2, Proto.Write(fields));
}
static class Proto {
    public static List<Field> Read(byte[] bytes) {
        var result = new List<Field>(); int at = 0;
        while (at < bytes.Length) {
            ulong tag = ReadVar(bytes, ref at); int id = (int)(tag >> 3), wire = (int)(tag & 7);
            if (wire == 0) { result.Add(Field.Varint(id, ReadVar(bytes, ref at))); continue; }
            int size = wire switch { 1 => 8, 2 => checked((int)ReadVar(bytes, ref at)), 5 => 4, _ => throw new InvalidDataException("Unsupported protobuf wire type") };
            if (size < 0 || size > bytes.Length - at) throw new InvalidDataException("Truncated protobuf");
            result.Add(new(id, wire, bytes.AsSpan(at, size).ToArray())); at += size;
        }
        return result;
    }
    static ulong ReadVar(byte[] bytes, ref int at) {
        ulong value = 0;
        for (int shift = 0; shift < 64; shift += 7) { if (at >= bytes.Length) break; byte b = bytes[at++]; value |= (ulong)(b & 127) << shift; if (b < 128) return value; }
        throw new InvalidDataException("Invalid varint");
    }
    public static byte[] Write(IEnumerable<Field> fields) {
        using var stream = new MemoryStream();
        foreach (var f in fields) { WriteVar(stream, (ulong)(f.Id << 3 | f.Wire)); if (f.Wire == 0) WriteVar(stream, f.Number); else { if (f.Wire == 2) WriteVar(stream, (ulong)f.Bytes.Length); stream.Write(f.Bytes); } }
        return stream.ToArray();
    }
    static void WriteVar(Stream s, ulong value) { while (value >= 128) { s.WriteByte((byte)(value | 128)); value >>= 7; } s.WriteByte((byte)value); }
}
