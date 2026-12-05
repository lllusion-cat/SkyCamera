using System;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace InfiniteEnergy.Camera;

internal readonly record struct CameraCurvePoint(int X, int Y);
internal readonly record struct CameraCurveSegment(float X, float Width, float A, float B, float C, float D);

// Own the array and compare its contents: curve values are shader cache keys.
[JsonConverter(typeof(CameraToneCurveJsonConverter))]
internal readonly struct CameraToneCurve : IEquatable<CameraToneCurve>
{
    internal const int MaxPoints = 32;
    private readonly CameraCurvePoint[] _points;
    private readonly int _hash;
    internal int Count => _points?.Length ?? 0;
    internal static readonly CameraToneCurve Identity = FromPoints(new[] { new CameraCurvePoint(0, 0), new CameraCurvePoint(1000, 1000) });
    internal CameraCurvePoint[] Points => _points == null ? Array.Empty<CameraCurvePoint>() : (CameraCurvePoint[])_points.Clone();
    private CameraToneCurve(CameraCurvePoint[] points)
    {
        _points = (CameraCurvePoint[])points.Clone();
        var hash = new HashCode(); foreach (var point in _points) hash.Add(point); _hash = hash.ToHashCode();
    }
    public bool Equals(CameraToneCurve other) => Count == other.Count && (_points ?? Array.Empty<CameraCurvePoint>()).AsSpan().SequenceEqual(other._points ?? Array.Empty<CameraCurvePoint>());
    public override bool Equals(object obj) => obj is CameraToneCurve other && Equals(other);
    public override int GetHashCode() => _hash;
    public static bool operator ==(CameraToneCurve a, CameraToneCurve b) => a.Equals(b);
    public static bool operator !=(CameraToneCurve a, CameraToneCurve b) => !a.Equals(b);
    internal static CameraToneCurve FromPoints(CameraCurvePoint[] p)
    {
        if (p == null || p.Length < 2 || p.Length > MaxPoints) throw new ArgumentOutOfRangeException(nameof(p), "曲线需要 2 至 32 个控制点");
        var curve = new CameraToneCurve(p);
        curve.Validate(); return curve;
    }
    internal bool IsIdentity => Count >= 2 && _points.All(p => p.X == p.Y);
    internal void Validate()
    {
        var points = Points;
        if (Count < 2 || Count > MaxPoints || points[0].X != 0 || points[^1].X != 1000 || points.Any(p => p.Y is < 0 or > 1000 || p.X is < 0 or > 1000)
            || Enumerable.Range(1, Count - 1).Any(i => points[i].X - points[i - 1].X < 1))
            throw new ArgumentOutOfRangeException(nameof(CameraToneCurve), "曲线控制点无效");
    }
    internal CameraToneCurve Move(int index, int x, int y)
    {
        if (index < 0 || index >= Count) throw new ArgumentOutOfRangeException(nameof(index));
        var p = Points;
        x = index == 0 ? 0 : index == Count - 1 ? 1000 : Math.Clamp(x, p[index - 1].X + 1, p[index + 1].X - 1);
        p[index] = new(x, Math.Clamp(y, 0, 1000));
        return FromPoints(p);
    }
    internal CameraToneCurve Insert(int x, int y, out int index)
    {
        Validate();
        if (x <= 0 || x >= 1000 || y < 0 || y > 1000) throw new ArgumentOutOfRangeException(nameof(x));
        index = Array.FindIndex(_points, p => p.X >= x);
        if (_points[index].X == x) return this;
        if (Count == MaxPoints) throw new InvalidOperationException("每条曲线最多 32 个控制点，请先删除不需要的点");
        var points = _points.ToList(); points.Insert(index, new(x, y)); return FromPoints(points.ToArray());
    }
    internal CameraToneCurve Remove(int index)
    {
        if (index <= 0 || index >= Count - 1) throw new ArgumentOutOfRangeException(nameof(index), "曲线两端不能删除");
        return FromPoints(_points.Where((_, i) => i != index).ToArray());
    }
    internal CameraCurveSegment[] Segments()
    {
        Validate(); var p = Points; var h = new float[Count - 1]; var d = new float[Count - 1]; var m = new float[Count];
        for (int i = 0; i < h.Length; i++) { h[i] = (p[i + 1].X - p[i].X) / 1000f; d[i] = (p[i + 1].Y - p[i].Y) / 1000f / h[i]; }
        m[0] = d[0]; m[Count - 1] = d[Count - 2];
        for (int i = 1; i < Count - 1; i++)
        {
            if (d[i - 1] * d[i] <= 0) m[i] = 0;
            else { float a = 2 * h[i] + h[i - 1], b = h[i] + 2 * h[i - 1]; m[i] = (a + b) / (a / d[i - 1] + b / d[i]); }
        }
        var result = new CameraCurveSegment[Count - 1];
        for (int i = 0; i < result.Length; i++)
        {
            float y = p[i].Y / 1000f, dy = (p[i + 1].Y - p[i].Y) / 1000f, left = m[i] * h[i], right = m[i + 1] * h[i];
            result[i] = new(p[i].X / 1000f, h[i], -2 * dy + left + right, 3 * dy - 2 * left - right, left, y);
        }
        return result;
    }
    internal float Evaluate(float input)
    {
        if (!float.IsFinite(input)) throw new ArgumentOutOfRangeException(nameof(input));
        if (IsIdentity) return Math.Max(0, input);
        return Evaluate(input, Segments());
    }
    internal static float Evaluate(float input, ReadOnlySpan<CameraCurveSegment> segments)
    {
        if (!float.IsFinite(input) || segments.IsEmpty) throw new ArgumentOutOfRangeException(nameof(input));
        float x = Math.Clamp(input, 0, 1); int index = segments.Length - 1;
        while (index > 0 && x < segments[index].X) index--;
        var s = segments[index]; float t = Math.Clamp((x - s.X) / s.Width, 0, 1);
        return Math.Clamp(((s.A * t + s.B) * t + s.C) * t + s.D, 0, 1) + Math.Max(0, input - 1);
    }
}

// Existing virtual-camera files contain the nine named knots. Read both formats
// without rewriting user files until they explicitly save their camera library.
internal sealed class CameraToneCurveJsonConverter : JsonConverter<CameraToneCurve>
{
    public CameraToneCurveJsonConverter() { }
    public override CameraToneCurve Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
    {
        using var document = JsonDocument.ParseValue(ref reader);
        var root = document.RootElement;
        try
        {
            CameraCurvePoint Point(JsonElement p) => new(p.GetProperty("X").GetInt32(), p.GetProperty("Y").GetInt32());
            var points = root.TryGetProperty("Points", out var array)
                ? array.EnumerateArray().Select(Point).ToArray()
                : new[] { "Black", "DeepShadows", "Shadows", "LowMidtones", "Midtones", "HighMidtones", "Lights", "HighLights", "White" }.Select(name => Point(root.GetProperty(name))).ToArray();
            return CameraToneCurve.FromPoints(points);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.Collections.Generic.KeyNotFoundException or FormatException or OverflowException)
        { throw new JsonException("曲线控制点无效", ex); }
    }
    public override void Write(Utf8JsonWriter writer, CameraToneCurve curve, JsonSerializerOptions options)
    {
        curve.Validate(); writer.WriteStartObject(); writer.WriteStartArray("Points");
        foreach (var point in curve.Points)
        { writer.WriteStartObject(); writer.WriteNumber("X", point.X); writer.WriteNumber("Y", point.Y); writer.WriteEndObject(); }
        writer.WriteEndArray(); writer.WriteEndObject();
    }
}
