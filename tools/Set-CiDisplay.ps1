param([switch]$Apply)
$ErrorActionPreference = 'Stop'
# WPF resize regressions exercise a 1440x1000 window. Hosted runners may start
# with a 1024x768 desktop, which caps the real window size despite its Width/Height.
# DEVMODEW offsets and flags: Microsoft win32/wingdi.h and ChangeDisplaySettingsW.
Add-Type -TypeDefinition @'
using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
public static class SkyCameraCiDisplay
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool EnumDisplaySettingsW(string device, int mode, IntPtr settings);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern int ChangeDisplaySettingsW(IntPtr settings, uint flags);
    public static string Configure(bool apply)
    {
        IntPtr settings = Marshal.AllocHGlobal(220);
        try
        {
            Marshal.Copy(new byte[220], 0, settings, 220);
            Marshal.WriteInt16(settings, 68, 220);
            if (!EnumDisplaySettingsW(null, -1, settings)) throw new Win32Exception(Marshal.GetLastWin32Error(), "Cannot read CI display mode.");
            int width = Marshal.ReadInt32(settings, 172), height = Marshal.ReadInt32(settings, 176);
            string before = width + "x" + height;
            if (!apply) return "Desktop: " + before + " (read only)";
            if (width < 1920 || height < 1080)
            {
                Marshal.WriteInt32(settings, 172, 1920);
                Marshal.WriteInt32(settings, 176, 1080);
                Marshal.WriteInt32(settings, 72, Marshal.ReadInt32(settings, 72) | 0x00080000 | 0x00100000);
                int result = ChangeDisplaySettingsW(settings, 0);
                if (result != 0) throw new InvalidOperationException("Cannot configure 1920x1080 CI desktop; code=" + result + ", before=" + before);
            }
            if (!EnumDisplaySettingsW(null, -1, settings)) throw new InvalidOperationException("Cannot verify CI display mode.");
            width = Marshal.ReadInt32(settings, 172); height = Marshal.ReadInt32(settings, 176);
            if (width < 1920 || height < 1080) throw new InvalidOperationException("CI desktop is still too small: " + width + "x" + height);
            return "Desktop: " + before + " -> " + width + "x" + height;
        }
        finally { Marshal.FreeHGlobal(settings); }
    }
}
'@
[SkyCameraCiDisplay]::Configure($Apply.IsPresent)
