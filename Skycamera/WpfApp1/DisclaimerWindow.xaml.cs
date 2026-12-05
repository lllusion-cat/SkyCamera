using System.Windows;

namespace WpfApp1;

public partial class DisclaimerWindow : Wpf.Ui.Controls.FluentWindow
{
    public DisclaimerWindow() => InitializeComponent();

    private void AcceptClick(object sender, RoutedEventArgs e) => DialogResult = true;
}
