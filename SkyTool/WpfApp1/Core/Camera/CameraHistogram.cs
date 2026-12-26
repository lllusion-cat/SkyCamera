using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace InfiniteEnergy.Camera;

// 只读当前账号的可见游戏客户区；256×144 采样不创建游戏 GPU 资源。
internal static class CameraHistogram
{
    internal const int Width = 256, Height = 144;
    internal static int[][] Calculate(byte[] bgra)
    {
        if (bgra.Length == 0 || bgra.Length % 4 != 0) throw new ArgumentException("直方图像素无效");
        int[][] result = { new int[256], new int[256], new int[256], new int[256] };
        for (int i = 0; i < bgra.Length; i += 4) {
            int b = bgra[i], g = bgra[i + 1], r = bgra[i + 2];
            result[0][(int)Math.Round(.2126 * r + .7152 * g + .0722 * b)]++;
            result[1][r]++; result[2][g]++; result[3][b]++;
        }
        return result;
    }
    internal static (IntPtr Window, Rect Bounds) Locate(GameProcessIdentity target)
    {
        using var process = Process.GetProcessById(target.ProcessId);
        target.Require(process);
        IntPtr window = process.MainWindowHandle;
        if (window == IntPtr.Zero || IsIconic(window) || GetForegroundWindow() != window)
            throw new InvalidOperationException("直方图等待游戏窗口在前台显示。");
        GetWindowThreadProcessId(window, out uint owner);
        if (owner != target.ProcessId || !GetClientRect(window, out var rect))
            throw new InvalidOperationException("游戏窗口归属已变化。");
        var point = new Point();
        if (!ClientToScreen(window, ref point) || rect.Right < 8 || rect.Bottom < 8)
            throw new InvalidOperationException("游戏客户区尚未就绪。");
        return (window, new Rect { Left = point.X, Top = point.Y, Right = point.X + rect.Right, Bottom = point.Y + rect.Bottom });
    }
    internal static int[][] Capture(GameProcessIdentity target)
    {
        var location = Locate(target);
        IntPtr screen = GetDC(IntPtr.Zero), dc = IntPtr.Zero, bitmap = IntPtr.Zero, old = IntPtr.Zero;
        try {
            if (screen == IntPtr.Zero) throw new Win32Exception();
            dc = CreateCompatibleDC(screen); bitmap = CreateCompatibleBitmap(screen, Width, Height);
            if (dc == IntPtr.Zero || bitmap == IntPtr.Zero) throw new Win32Exception();
            old = SelectObject(dc, bitmap);
            SetStretchBltMode(dc, 4); // HALFTONE
            var rect = location.Bounds;
            if (!StretchBlt(dc, 0, 0, Width, Height, screen, rect.Left, rect.Top,
                rect.Right - rect.Left, rect.Bottom - rect.Top, 0x00CC0020)) throw new Win32Exception();
            SelectObject(dc, old); old = IntPtr.Zero;
            var info = new BitmapInfo { Size = 40, Width = Width, Height = -Height, Planes = 1, BitCount = 32 };
            byte[] pixels = new byte[Width * Height * 4];
            if (GetDIBits(dc, bitmap, 0, Height, pixels, ref info, 0) != Height) throw new Win32Exception();
            // 窗口移动、切换账号或退出期间的采样全部丢弃。
            if (!Locate(target).Equals(location)) throw new IOException("游戏窗口正在变化，已丢弃旧采样。");
            return Calculate(pixels);
        }
        finally {
            if (old != IntPtr.Zero) SelectObject(dc, old);
            if (bitmap != IntPtr.Zero) DeleteObject(bitmap);
            if (dc != IntPtr.Zero) DeleteDC(dc);
            if (screen != IntPtr.Zero) ReleaseDC(IntPtr.Zero, screen);
        }
    }
    [StructLayout(LayoutKind.Sequential)] internal struct Rect : IEquatable<Rect> {
        public int Left, Top, Right, Bottom;
        public bool Equals(Rect other) => Left == other.Left && Top == other.Top && Right == other.Right && Bottom == other.Bottom;
        public override bool Equals(object obj) => obj is Rect rect && Equals(rect);
        public override int GetHashCode() => HashCode.Combine(Left, Top, Right, Bottom);
    }
    [StructLayout(LayoutKind.Sequential)] private struct Point { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct BitmapInfo {
        public uint Size; public int Width, Height; public ushort Planes, BitCount;
        public uint Compression, ImageSize; public int XPels, YPels; public uint Colors, Important;
    }
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);
    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr window, out Rect rect);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr window, ref Point point);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr window);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr window, IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int w, int h);
    [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr dc, IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] private static extern int SetStretchBltMode(IntPtr dc, int mode);
    [DllImport("gdi32.dll")] private static extern bool StretchBlt(IntPtr dst, int x, int y, int w, int h, IntPtr src, int sx, int sy, int sw, int sh, uint rop);
    [DllImport("gdi32.dll")] private static extern int GetDIBits(IntPtr dc, IntPtr bitmap, uint start, uint lines, byte[] pixels, ref BitmapInfo info, uint usage);
}
