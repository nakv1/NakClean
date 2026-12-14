using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace NakClean.Controls;

/// <summary>
/// Выделяемый мышкой многострочный документ (FlowDocument внутри RichTextBox):
/// позволяет протягивать выделение сразу через заголовок, описание, совет или несколько строк карточки
/// и копировать единым Ctrl+C — как на веб-странице. Не перехватывает прокрутку колёсиком мыши.
/// </summary>
public sealed class SelectableDoc : RichTextBox
{
    public static readonly DependencyProperty DocumentSourceProperty =
        DependencyProperty.Register(
            nameof(DocumentSource),
            typeof(FlowDocument),
            typeof(SelectableDoc),
            new PropertyMetadata(null, OnDocumentSourceChanged));

    public FlowDocument? DocumentSource
    {
        get => (FlowDocument?)GetValue(DocumentSourceProperty);
        set => SetValue(DocumentSourceProperty, value);
    }

    public SelectableDoc()
    {
        IsReadOnly = true;
        IsReadOnlyCaretVisible = false;
        IsDocumentEnabled = false;
        IsTabStop = false;
        BorderThickness = new Thickness(0);
        Background = Brushes.Transparent;
        Padding = new Thickness(0);
        Margin = new Thickness(0);
        Cursor = Cursors.IBeam;
        VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        SetResourceReference(SelectionBrushProperty, "AccentBrush");
        SelectionOpacity = 0.35;
        Document = new FlowDocument { PagePadding = new Thickness(0) };
    }

    private static void OnDocumentSourceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not SelectableDoc rtb) return;
        if (e.NewValue is FlowDocument doc)
        {
            doc.PagePadding = new Thickness(0);
            rtb.Document = doc;
        }
        else
        {
            rtb.Document = new FlowDocument { PagePadding = new Thickness(0) };
        }
    }

    protected override void OnPreviewMouseWheel(MouseWheelEventArgs e)
    {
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
