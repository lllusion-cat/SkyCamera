using System.Windows.Controls;
namespace WpfApp1;
public partial class VideoPostPanel : UserControl
{
    public VideoPostViewModel ViewModel { get; } = new();
    public VideoPostPanel() { InitializeComponent(); DataContext = ViewModel; }
}
