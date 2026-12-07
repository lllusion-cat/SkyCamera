using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Sky.Camera.Dlss5;
using WpfApp1;

internal static partial class Program
{
    private static async Task CheckDlss5DeploymentGuide(DisplayPage display)
    {
        var card=(Border)display.FindName("Dlss5Card");
        var layout=(StackPanel)card.Parent;
        Check(layout.Children.OfType<FrameworkElement>().Last(e=>e is not System.Windows.Controls.Primitives.Popup)==card,
            "DLSS5 follows all ordinary display controls at the bottom of the page");
        Check(All<TextBlock>(card).Any(t=>t.Text.Contains("严重声明"))&&All<TextBlock>(card).Any(t=>t.Text.Contains("自身技术能力")&&t.Text.Contains("实验性")),
            "DLSS5 visibly warns users to assess their equipment and troubleshooting ability before enabling");
        var inspect = display.InspectDlss5Deployment;
        var change = display.ChangeDlss5Deployment;
        var confirm = display.ConfirmDlss5;
        var select = display.SelectDlss5Executable;
        var fetch = display.FetchDlss5Runtime;
        var swapperCheck = display.CheckDlss5Swapper;
        var runtimeImport = display.ImportDlss5Runtime;
        string originalPath = ((TextBox)display.FindName("Dlss5GamePath")).Text;
        string root = Path.Combine(Output, "dlss5-guide-" + Guid.NewGuid().ToString("N"));
        string first = Path.Combine(root, "first", "sky.exe"), second = Path.Combine(root, "second", "sky.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(first)!);
        Directory.CreateDirectory(Path.GetDirectoryName(second)!);
        File.WriteAllText(first, "fixture"); File.WriteAllText(second, "fixture");
        int prompts = 0, selections = 0, installs = 0;
        var missing = new DeploymentReport(false, false, false, true, "未部署");
        void Choose(string path) {
            display.SelectDlss5Executable = _ => path;
            typeof(DisplayPage).GetMethod("Dlss5ChooseClick", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                .Invoke(display, new object[] { display, new RoutedEventArgs() });
        }
        try {
            Check(((Button)display.FindName("Dlss5InspectButton")).IsEnabled, "DLSS5 detection guide is available without a selected game process");
            display.InspectDlss5Deployment = _ => Task.FromResult(missing);
            display.ChangeDlss5Deployment = (path, install, progress, runtime) => { installs++; return Task.FromResult(missing); };
            display.ConfirmDlss5 = _ => { prompts++; return false; };
            Choose("");
            display.SelectDlss5Executable = _ => { selections++; return null; };
            await display.InspectDlss5Async();
            Check(selections == 1 && prompts == 0 && installs == 0, "cancelling initial DLSS5 game selection does not prompt or download");
            Choose(first); selections = 0;
            await display.InspectDlss5Async();
            Check(prompts == 1 && selections == 0 && installs == 0, "declining missing DLSS5 acquisition does not select a destination or download");
            display.ConfirmDlss5 = text => { prompts++; Check(text.Contains("是否获取并部署") && text.Contains("不稳定") && text.Contains("大量 GPU"), "DLSS5 acquisition consent includes experimental resource warning"); return true; };
            display.SelectDlss5Executable = _ => { selections++; return null; };
            await display.InspectDlss5Async();
            Check(installs == 0 && ((TextBlock)display.FindName("Dlss5Status")).Text.Contains("未开始下载"), "cancelling DLSS5 destination leaves downloads untouched and explains cancellation");
            var order = new List<string>();
            display.ConfirmDlss5 = _ => { order.Add("consent"); return true; };
            display.SelectDlss5Executable = _ => { order.Add("destination"); return second; };
            display.InspectDlss5Deployment = path => { order.Add("inspect:" + path); return Task.FromResult(missing); };
            display.ChangeDlss5Deployment = (path, install, progress, runtime) => {
                Check(path == second && install, "DLSS5 guide deploys into the newly selected game directory");
                order.Add("deploy"); installs++;
                return Task.FromResult(new DeploymentReport(true, true, true, true, "fixture deployed"));
            };
            await display.InspectDlss5Async();
            Check(order.SequenceEqual(new[] { "inspect:" + first, "consent", "destination", "inspect:" + second, "deploy" }) && installs == 1,
                "DLSS5 missing detection asks once, selects destination, rechecks it and deploys once");
            Check(((TextBox)display.FindName("Dlss5GamePath")).Text == second, "DLSS5 guide shows the actual deployment target");
            display.InspectDlss5Deployment = _ => Task.FromResult(new DeploymentReport(true, true, true, false, "RTX 30 deployed; neural compatibility unverified"));
            await display.InspectDlss5Async();
            Check(((Button)display.FindName("Dlss5LaunchButton")).IsEnabled && !((FeatureStateButton)display.FindName("Dlss5Switch")).IsActive,
                "RTX 30 managed deployment exposes Vulkan launch without claiming active neural rendering");
            string runtimePath = Path.Combine(root, "local runtime", "nvngx_dlssnr.dll");
            display.SelectDlss5NeuralRuntime = () => runtimePath;
            typeof(DisplayPage).GetMethod("Dlss5RuntimeClick", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                .Invoke(display, new object[] { display, new RoutedEventArgs() });
            Check(((TextBlock)display.FindName("Dlss5RuntimePath")).Text == runtimePath, "local runtime selection is visible before consent");
            display.ConfirmDlss5 = text => { Check(text.Contains(runtimePath) && text.Contains("不验证安全性"), "custom runtime consent names the file and its unverified compatibility"); return true; };
            display.SelectDlss5Executable = _ => second;
            display.InspectDlss5Deployment = _ => Task.FromResult(missing with { SupportedGpu = false });
            display.ChangeDlss5Deployment = (path, install, progress, runtime) => {
                Check(runtime == runtimePath && path == second && install, "RTX 30 deployment passes selected runtime through the real WPF guide");
                return Task.FromResult(new DeploymentReport(true, true, true, false, "custom fixture deployed"));
            };
            await display.InspectDlss5Async();
            typeof(DisplayPage).GetMethod("Dlss5RuntimeClearClick", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                .Invoke(display, new object[] { display, new RoutedEventArgs() });
            Check(((TextBlock)display.FindName("Dlss5RuntimePath")).Text.Contains("未选择"), "runtime choice can return to default without changing game files");
            order.Clear();
            display.InspectDlss5Deployment = _ => Task.FromResult(missing with { Installed = true });
            await display.InspectDlss5Async();
            Check(order.Count == 0 && installs == 1, "existing unmanaged DLSS5 files are not offered automatic replacement");
            display.InspectDlss5Deployment = _ => Task.FromResult(missing with { Managed = true });
            await display.InspectDlss5Async();
            Check(order.Count == 0 && installs == 1, "incomplete managed DLSS5 installation stays on the rollback path");
            display.InspectDlss5Deployment = _ => throw new IOException("fixture unreadable directory");
            await display.InspectDlss5Async();
            Check(((TextBlock)display.FindName("Dlss5Status")).Text.Contains("fixture unreadable directory") && ((Button)display.FindName("Dlss5InspectButton")).IsEnabled,
                "DLSS5 inspection errors remain readable and allow retry");
            var pending = new TaskCompletionSource<DeploymentReport>(); int reads = 0;
            display.InspectDlss5Deployment = _ => { reads++; return pending.Task; };
            var operation = display.InspectDlss5Async();
            await display.InspectDlss5Async();
            Check(reads == 1 && !((Button)display.FindName("Dlss5ChooseButton")).IsEnabled, "DLSS5 guide serializes inspection and locks destination changes");
            pending.SetResult(missing with { Installed = true }); await operation;
            int acquisitions = 0;
            display.FetchDlss5Runtime = _ => { acquisitions++; throw new IOException("must not be called"); };
            display.ConfirmDlss5 = _ => false;
            await display.DownloadDlss5RuntimeAsync();
            Check(acquisitions == 0, "declining community runtime consent starts no download");
            display.ConfirmDlss5 = text => {
                Check(text.Contains("ShyVortex") && text.Contains("711 MiB") && text.Contains("尚未验证") && text.Contains("不运行"),
                    "community runtime consent names source, size, execution boundary and unverified Vulkan support");
                return true;
            };
            var acquisition = new TaskCompletionSource<CompatibilityRuntimeResult>();
            IProgress<DeploymentProgress>? receivedProgress = null;
            display.FetchDlss5Runtime = progress => { acquisitions++; receivedProgress = progress; return acquisition.Task; };
            var downloading = display.DownloadDlss5RuntimeAsync();
            receivedProgress!.Report(new("正在下载社区包", true, "下载", 50 * 1024 * 1024, 100 * 1024 * 1024, 2 * 1024 * 1024));
            await Task.Delay(50);
            Check(((ProgressBar)display.FindName("Dlss5ProgressBar")).Value == 50 && !((ProgressBar)display.FindName("Dlss5ProgressBar")).IsIndeterminate &&
                ((TextBlock)display.FindName("Dlss5Transfer")).Text.Contains("2.0 MiB/s"), "WPF renders real transfer percent, bytes and speed");
            Check(!((Button)display.FindName("Dlss5ChooseButton")).IsEnabled && !((Button)display.FindName("Dlss5RuntimeDownloadButton")).IsEnabled &&
                ((Button)display.FindName("Dlss5CancelButton")).Visibility == Visibility.Visible, "runtime download locks target changes and exposes cancellation");
            RenderDlss5Card(display, "dlss5-download-progress-light");
            receivedProgress.Report(new("正在校验", true, "校验")); await Task.Delay(50);
            Check(((ProgressBar)display.FindName("Dlss5ProgressBar")).IsIndeterminate, "hashing switches to indeterminate progress instead of fake percentages");
            acquisition.SetResult(new(runtimePath, "fixture hash", "fixture source", "fixture log")); await downloading;
            receivedProgress.Report(new("stale callback", true, "下载", 0, 1)); await Task.Delay(50);
            Check(((TextBlock)display.FindName("Dlss5RuntimePath")).Text == runtimePath && ((FrameworkElement)display.FindName("Dlss5ProgressPanel")).Visibility == Visibility.Collapsed,
                "completed runtime is selected and queued stale progress cannot reopen transfer UI");
            Check(!((Expander)display.FindName("Dlss5DetailsExpander")).IsExpanded, "long deployment details are collapsed by default");
            display.ConfirmDlss5 = _ => true;
            display.FetchDlss5Runtime = _ => throw new IOException("fixture community failure");
            await display.DownloadDlss5RuntimeAsync();
            Check(((TextBlock)display.FindName("Dlss5RuntimeStatus")).Text.Contains("fixture community failure") &&
                ((Button)display.FindName("Dlss5RuntimeDownloadButton")).IsEnabled, "community download errors stay visible and permit retry");
            int preferredChecks = 0;
            display.CheckDlss5Swapper = () => { preferredChecks++; return Task.FromResult(new Sky.Camera.Dlss5.SwapperSourceReport("Coolaid003：暂无发布资产。rakanki911：404。", Sky.Camera.Dlss5.SwapperSourceService.SourcePage)); };
            display.FetchDlss5Runtime = _ => { acquisitions++; return Task.FromResult(new Sky.Camera.Dlss5.CompatibilityRuntimeResult(runtimePath, "hash", "fallback", "log")); };
            int beforePreferred = acquisitions;
            display.ConfirmDlss5 = text => { Check(text.Contains("Swapper") && text.Contains("备用") && text.Contains("711 MiB"), "Swapper fallback consent names both sources and download size"); return false; };
            await display.CheckDlss5SwapperAsync();
            Check(preferredChecks == 1 && acquisitions == beforePreferred && ((TextBlock)display.FindName("Dlss5RuntimeStatus")).Text.Contains("暂无"),
                "Swapper is checked first; declining fallback preserves runtime and starts no download");
            display.ConfirmDlss5 = _ => true;
            await display.CheckDlss5SwapperAsync();
            Check(acquisitions == beforePreferred + 1, "explicitly accepted Swapper fallback downloads once without duplicate consent");
            int imports = 0;
            display.ImportDlss5Runtime = (path, progress) => { imports++; Check(path.EndsWith("swapper.zip"), "WPF forwards user-selected Swapper archive"); return Task.FromResult(new Sky.Camera.Dlss5.CompatibilityRuntimeResult(runtimePath, "hash", "Swapper import", "log")); };
            display.ConfirmDlss5 = _ => false; await display.ImportDlss5RuntimeAsync("swapper.zip");
            Check(imports == 0, "declining Swapper archive import changes no files");
            display.ConfirmDlss5 = _ => true; await display.ImportDlss5RuntimeAsync("swapper.zip");
            Check(imports == 1 && ((TextBlock)display.FindName("Dlss5RuntimeStatus")).Text.Contains("Swapper import"), "imported Swapper runtime is selected with explicit unverified status");
        } finally {
            Choose(originalPath);
            display.InspectDlss5Deployment = inspect;
            display.ChangeDlss5Deployment = change;
            display.ConfirmDlss5 = confirm;
            display.SelectDlss5Executable = select;
            display.SelectDlss5NeuralRuntime = null;
            display.FetchDlss5Runtime = fetch;
            display.CheckDlss5Swapper = swapperCheck;
            display.ImportDlss5Runtime = runtimeImport;
            Directory.Delete(root, true);
        }
    }
    private static void RenderDlss5Card(DisplayPage display, string name)
    {
        var card = (FrameworkElement)display.FindName("Dlss5Card"); card.UpdateLayout();
        var rectangle = new Rect(0, 0, card.ActualWidth, card.ActualHeight);
        var drawing = new DrawingVisual();
        using (var context = drawing.RenderOpen()) context.DrawRectangle(new VisualBrush(card) { Stretch = Stretch.Fill }, null, rectangle);
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(card.ActualWidth), (int)Math.Ceiling(card.ActualHeight), 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(drawing);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(Path.Combine(Output, name + ".png")); encoder.Save(file);
    }
}
