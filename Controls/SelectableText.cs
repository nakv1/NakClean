using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace NakClean.Controls;

/// <summary>
/// Выделяемый мышкой текст (для раздела «Диагностика»):
/// выглядит и переносится точно как TextBlock, поддерживает выделение фрагментов и Ctrl+C / ПКМ → Копировать,
/// но НЕ перехватывает прокрутку колёсиком мыши у родительского ScrollViewer.
/// </summary>
public sealed class SelectableText : TextBox
{
    static SelectableText()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(SelectableText),
            new FrameworkPropertyMetadata(typeof(SelectableText)));
    }

    public SelectableText()
    {
        IsReadOnly = true;
        IsReadOnlyCaretVisible = false;
        IsTabStop = false;
        BorderThickness = new Thickness(0);
        Background = Brushes.Transparent;
        Padding = new Thickness(0);
        Cursor = Cursors.IBeam;
    }

    protected override void OnPreviewMouseWheel(MouseWheelEventArgs e)
    {
        // Пробрасываем колесо мыши родителю (ScrollViewer), чтобы текст никогда не «съедал» прокрутку
        if (!e.Handled && Parent is UIElement parent)
        {
            e.Handled = true;
            var args = new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta)
            {
                RoutedEvent = UIElement.MouseWheelEvent,
                Source = this
            };
            parent.RaiseEvent(args);
        }
    }
}
