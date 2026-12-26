using System;
using System.IO;

namespace InfiniteEnergy.Camera;

internal static class CameraRecordingRates
{
    internal const int Default = 120;
    internal static readonly int[] Values = { 30, 60, 90, 120, 144, 165, 240 };
    internal static void Require(int fps)
    {
        if (Array.IndexOf(Values, fps) < 0) throw new InvalidDataException("不支持的录像帧率");
    }
}

internal static class CameraRecordingDurations
{
    internal const int DefaultHours = 1;
    internal static readonly int[] Hours = { 1, 2, 3, 6, 12 };
    internal static int Seconds(int hours)
    {
        if (Array.IndexOf(Hours, hours) < 0) throw new InvalidDataException("不支持的录制时长");
        return checked(hours * 3600);
    }
}

internal static class CameraRecordingHookCode
{
    internal const long FpsSite = 0x7CEB53, LimitSite = 0x7CECA7, StopSite = 0x7CEDC7, ExitSite = 0x7CECC5;
    internal const long RenderSite = 0x1F797E1;
    internal static readonly byte[] RenderOriginal = Convert.FromHexString("C5EB58F080BE5105000001");
    internal const long BitrateSite = 0x1FE56C8, ResultSite = 0x1FDFB58;
    internal static readonly byte[] BitrateOriginal = Convert.FromHexString("C4C1F22ACFC5F2590D0B2D3900");
    internal static readonly byte[] ResultOriginal = Convert.FromHexString("89D9F6D184C1");
    internal static readonly byte[] FpsOriginal = Convert.FromHexString("83F81EB91E0000000F42C8");
    internal static readonly byte[] LimitOriginal = Convert.FromHexString("8B97940000003B9798000000");
    internal static readonly byte[] StopOriginal = Convert.FromHexString("8B9798000000399794000000");
    internal static readonly byte[] ExitOriginal = Convert.FromHexString("89D84881C488000000");
    internal const long DurationSite = 0x7CE461, ProgressSite = 0x7CF432, SavingSite = 0x7CF503;
    internal static readonly byte[] DurationOriginal = Convert.FromHexString("C5F82E05AF141F03");
    internal static readonly byte[] ProgressOriginal = Convert.FromHexString("C5FA1015DE041F03");
    internal static readonly byte[] SavingOriginal = Convert.FromHexString("C5FA100D0D041F03");
    internal static byte[] Build(long data, long module, long contextType, long playerType)
    {
        byte[] bytes = CameraRecordingNativeCode.Bytes;
        long[] values = { data, module + 0x4728460, contextType, playerType,
            module + FpsSite + FpsOriginal.Length, module + ExitSite,
            module + LimitSite + LimitOriginal.Length, module + 0x7CEDD5,
            module + 0x7CEDE5, module + StopSite + StopOriginal.Length, module + ExitSite + ExitOriginal.Length,
            module + RenderSite + RenderOriginal.Length, module + 0x23783E0,
            module + BitrateSite + BitrateOriginal.Length, module + ResultSite + ResultOriginal.Length,
            module + 0x39BF918, module + DurationSite + DurationOriginal.Length,
            module + ProgressSite + ProgressOriginal.Length, module + SavingSite + SavingOriginal.Length };
        for (int i = 0; i <= bytes.Length - 8; i++)
        {
            long value = BitConverter.ToInt64(bytes, i);
            for (int slot = 0; slot < values.Length; slot++)
                if (value == 0x1111222233334444L + slot * 0x1111L)
                { BitConverter.GetBytes(values[slot]).CopyTo(bytes, i); i += 7; break; }
        }
        return bytes;
    }
}
