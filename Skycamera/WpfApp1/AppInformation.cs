namespace WpfApp1;

internal static class AppInformation
{
    internal const string Author = "sky.柠檬气泡";
    internal const string Framework = "C# · .NET 10 · WPF · WPF UI 4.3.0";
    internal static string Version => typeof(AppInformation).Assembly.GetName().Version?.ToString(4)
        ?? throw new System.InvalidOperationException("缺少程序版本信息。");
}
