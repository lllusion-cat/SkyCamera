#nullable enable
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace WpfApp1;
internal static class PageScrolling
{
    internal static void Attach(ScrollViewer viewport) => viewport.PreviewMouseWheel += (_, e) =>
    {
        // A closed selector must not swallow page scrolling or change an account's settings.
        // Open dropdowns keep their own scrolling; all other content uses WPF's native wheel handling.
        ComboBox? selector = null;
        for (var source = e.OriginalSource as DependencyObject; source != null;
             source = source is Visual ? VisualTreeHelper.GetParent(source) : LogicalTreeHelper.GetParent(source))
        {
            // Popup events can route through their logical page parent. Only the
            // nearest viewport owns the wheel; never scroll a page behind a menu.
            if (source is ScrollViewer owner)
            {
                if (owner != viewport || selector == null || selector.IsDropDownOpen) return;
                e.Handled = true;
                viewport.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta)
                    { RoutedEvent = Mouse.MouseWheelEvent, Source = viewport });
                return;
            }
            if (source is ComboBox combo) selector = combo;
        }
    };
}
