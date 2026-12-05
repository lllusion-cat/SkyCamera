using System.Windows;

namespace WpfApp1;

public partial class UpdateInformationWindow : Wpf.Ui.Controls.FluentWindow
{
    public UpdateInformationWindow() : this(new CameraUpdateNoticeStore()) { }
    internal UpdateInformationWindow(CameraUpdateNoticeStore store)
    {
        InitializeComponent();
        UpdateVersionText.Text = "SkyCamera v" + AppInformation.Version;
        UpdateLogText.Text = string.Join("\n", CameraUpdateInfo.Changelog.Split('\n')
            .Select(line => line.TrimEnd('\r').StartsWith("- ") ? "• " + line.TrimEnd('\r')[2..] : line.TrimEnd('\r').TrimStart('#', ' ')));
        PageScrolling.Attach(UpdateScroll);
        bool recorded = false;
        ContentRendered += (_, _) =>
        {
            if (recorded) return;
            recorded = true;
            try { store.MarkSeen(AppInformation.Version); }
            catch (Exception ex)
            {
                UpdateSaveNotice.Text = "阅读记录未能保存，下次启动可能再次显示。";
                SkyCameraDebug.Exception("updates.mark-seen-failed", ex);
            }
        };
    }
    private void CloseClick(object sender, RoutedEventArgs e) => Close();
}
