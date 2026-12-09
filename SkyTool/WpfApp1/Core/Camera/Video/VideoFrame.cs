namespace Sky.Camera.Video;

/// <summary>RGB24；模型输入始终为 NCHW float32 [0,1]，不经过 WPF 像素格式。</summary>
public sealed record VideoFrame(int Width, int Height, byte[] Rgb)
{
    public void Validate()
    {
        if (Width < 1 || Height < 1 || Rgb.Length != checked(Width * Height * 3)) throw new ArgumentException("RGB 帧尺寸无效。");
    }

    internal float[] Patch(int left, int top, int width, int height)
    {
        var tensor = new float[checked(width * height * 3)];
        CopyPatchTo(left, top, width, height, tensor);
        return tensor;
    }

    internal void CopyPatchTo(int left, int top, int width, int height, Span<float> tensor)
    {
        int plane = width * height;
        if (tensor.Length < checked(plane * 3)) throw new ArgumentException("分块缓冲区不足。");
        var red = tensor[..plane]; var green = tensor.Slice(plane, plane); var blue = tensor.Slice(plane * 2, plane);
        for (int y = 0; y < height; y++)
        {
            int row = Math.Clamp(top + y, 0, Height - 1) * Width * 3;
            for (int x = 0; x < width; x++)
            {
                int src = row + Math.Clamp(left + x, 0, Width - 1) * 3;
                int dst = y * width + x;
                red[dst] = Rgb[src] / 255f; green[dst] = Rgb[src + 1] / 255f; blue[dst] = Rgb[src + 2] / 255f;
            }
        }
    }

    internal static byte ToByte(float value) => float.IsFinite(value)
        ? (byte)Math.Clamp((int)MathF.Round(value * 255), 0, 255)
        : throw new InvalidDataException("模型输出包含 NaN / Infinity。");

    internal void Paste(ReadOnlySpan<float> tensor, int tensorW, int tensorH, int cropX, int cropY, int left, int top, int width, int height)
    {
        int plane = tensorW * tensorH;
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            int source = (cropY + y) * tensorW + cropX + x;
            int destination = ((top + y) * Width + left + x) * 3;
            Rgb[destination] = ToByte(tensor[source]);
            Rgb[destination + 1] = ToByte(tensor[plane + source]);
            Rgb[destination + 2] = ToByte(tensor[2 * plane + source]);
        }
    }
}

/// <summary>原始帧落盘，编码消费后移除，不把整段视频放进内存。</summary>
internal sealed class RawFrameStore(string root, int width, int height)
{
    public int Width { get; } = width;
    public int Height { get; } = height;
    public int FrameBytes { get; } = checked(width * height * 3);
    public string PathFor(int index) => Path.Combine(root, $"{index:D9}.rgb");
    public VideoFrame Read(int index)
    {
        var bytes = File.ReadAllBytes(PathFor(index));
        if (bytes.Length != FrameBytes) throw new InvalidDataException($"帧 {index} 大小异常。");
        return new(Width, Height, bytes);
    }
    public void Save(int index, VideoFrame frame) { frame.Validate(); File.WriteAllBytes(PathFor(index), frame.Rgb); }
    public FileStream Create(int index)
    {
        Directory.CreateDirectory(root);
        var stream = new FileStream(PathFor(index), FileMode.CreateNew, FileAccess.Write, FileShare.None);
        stream.SetLength(FrameBytes); return stream;
    }
    public void WriteTile(FileStream stream, float[] rgb, int tileW, int tileH, int cropX, int cropY, int left, int top, int copyW, int copyH)
    {
        var row = new byte[copyW * 3]; int plane = tileW * tileH;
        for (int y = 0; y < copyH; y++)
        {
            for (int x = 0; x < copyW; x++)
            for (int c = 0; c < 3; c++) row[x * 3 + c] = VideoFrame.ToByte(rgb[c * plane + (cropY + y) * tileW + cropX + x]);
            stream.Position = ((long)(top + y) * Width + left) * 3; stream.Write(row);
        }
    }
}
