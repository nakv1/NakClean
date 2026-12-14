using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace NakClean.Controls;

/// <summary>
/// Поле ввода IPv4 из 4 сегментов с фиксированными точками (как в настройках сети Windows).
/// Поддерживает автопереход между октетами, Space/точку/стрелки, Backspace, Enter и умную вставку Ctrl+V.
/// </summary>
public sealed class Ipv4Box : Border
{
    public static readonly DependencyProperty AddressProperty =
        DependencyProperty.Register(
            nameof(Address),
            typeof(string),
            typeof(Ipv4Box),
            new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnAddressChanged));

    public static readonly DependencyProperty PlaceholderAddressProperty =
        DependencyProperty.Register(
            nameof(PlaceholderAddress),
            typeof(string),
            typeof(Ipv4Box),
            new PropertyMetadata("1.1.1.1", OnPlaceholderChanged));

    public string Address
    {
        get => (string)GetValue(AddressProperty);
        set => SetValue(AddressProperty, value);
    }

    public string PlaceholderAddress
    {
        get => (string)GetValue(PlaceholderAddressProperty);
        set => SetValue(PlaceholderAddressProperty, value);
    }

    public event Action? EnterPressed;
    public event Func<string, bool>? SmartPasted;

    private readonly TextBox[] _boxes = new TextBox[4];
    private readonly TextBlock[] _placeholders = new TextBlock[4];
    private bool _updating;

    public Ipv4Box()
    {
        Height = 36;
        CornerRadius = new CornerRadius(8);
        BorderThickness = new Thickness(1);
        Padding = new Thickness(8, 0, 26, 0);
        Cursor = Cursors.IBeam;
        SetResourceReference(BackgroundProperty, "TrackBrush");
        SetResourceReference(BorderBrushProperty, "CtrlBorderBrush");

        var grid = new Grid();
        for (int i = 0; i < 4; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            if (i < 3)
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        }

        for (int i = 0; i < 4; i++)
        {
            int idx = i;
            var cell = new Grid();

            var ph = new TextBlock
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                FontSize = 13,
                Opacity = 0.36,
                IsHitTestVisible = false,
            };
            ph.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
            _placeholders[i] = ph;

            var tb = new TextBox
            {
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(0),
                MaxLength = 3,
                FontSize = 13,
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Stretch,
            };
            tb.SetResourceReference(TextBox.ForegroundProperty, "TextBrush");
            tb.SetResourceReference(TextBox.CaretBrushProperty, "AccentBrush");

            tb.PreviewTextInput += (_, e) => OnOctetTextInput(idx, e);
            tb.PreviewKeyDown += (_, e) => OnOctetKeyDown(idx, e);
            tb.TextChanged += (_, _) => OnOctetTextChanged();
            tb.GotKeyboardFocus += (_, _) => UpdateFocusBorder();
            tb.LostKeyboardFocus += (_, _) => UpdateFocusBorder();
            DataObject.AddPastingHandler(tb, OnOctetPasting);

            _boxes[i] = tb;
            cell.Children.Add(ph);
            cell.Children.Add(tb);
            Grid.SetColumn(cell, i * 2);
            grid.Children.Add(cell);

            if (i < 3)
            {
                var dot = new TextBlock
                {
                    Text = ".",
                    FontSize = 15,
                    FontWeight = FontWeights.Bold,
                    VerticalAlignment = VerticalAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(1, 0, 1, 2),
                    IsHitTestVisible = false,
                };
                dot.SetResourceReference(TextBlock.ForegroundProperty, "MutedBrush");
                Grid.SetColumn(dot, i * 2 + 1);
                grid.Children.Add(dot);
            }
        }

        Child = grid;
        MouseLeftButtonDown += OnBorderClick;
        ApplyPlaceholderText();
    }

    private void OnBorderClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is TextBox) return;
        for (int i = 0; i < 4; i++)
        {
            if (string.IsNullOrEmpty(_boxes[i].Text))
            {
                _boxes[i].Focus();
                return;
            }
        }
        _boxes[3].Focus();
        _boxes[3].CaretIndex = _boxes[3].Text.Length;
    }

    private void UpdateFocusBorder()
    {
        bool anyFocus = _boxes.Any(b => b.IsKeyboardFocusWithin);
        SetResourceReference(BorderBrushProperty, anyFocus ? "AccentTextBrush" : "CtrlBorderBrush");
    }

    private void OnOctetTextInput(int idx, TextCompositionEventArgs e)
    {
        if (e.Text is "." or "," or "/")
        {
            e.Handled = true;
            if (!string.IsNullOrEmpty(_boxes[idx].Text) && idx < 3)
                FocusOctet(idx + 1, selectAll: true);
            return;
        }

        if (e.Text.Length != 1 || !char.IsDigit(e.Text[0]))
        {
            e.Handled = true;
            return;
        }

        var tb = _boxes[idx];
        char digit = e.Text[0];
        string cur = tb.Text;
        int selStart = tb.SelectionStart;
        int selLen = tb.SelectionLength;

        // Если в сегменте уже "0" и пользователь печатает новую цифру в конец - прыгаем в следующий сегмент
        if (cur == "0" && selLen == 0 && selStart == 1)
        {
            e.Handled = true;
            if (idx < 3)
                MoveAndInsert(idx + 1, digit);
            return;
        }

        string next = cur.Remove(selStart, selLen).Insert(selStart, digit.ToString());
        if (!int.TryParse(next, out int val))
        {
            e.Handled = true;
            return;
        }

        // Если число вышло за 255 (например было "77", нажали "8" -> 778) - переносим цифру в следующий октет!
        if (val > 255)
        {
            e.Handled = true;
            if (idx < 3 && selLen == 0 && selStart == cur.Length)
                MoveAndInsert(idx + 1, digit);
            return;
        }

        // Если вводим в конец и получается ровно 3 цифры (100..255) - вставляем и сразу переходим дальше
        if (next.Length == 3 && idx < 3 && selLen == 0 && selStart == cur.Length)
        {
            e.Handled = true;
            tb.Text = next;
            FocusOctet(idx + 1, selectAll: true);
        }
    }

    private void MoveAndInsert(int nextIdx, char digit)
    {
        var nextBox = _boxes[nextIdx];
        nextBox.Focus();
        nextBox.Text = digit.ToString();
        nextBox.CaretIndex = 1;
    }

    private void FocusOctet(int idx, bool selectAll = false, bool atEnd = false)
    {
        var tb = _boxes[idx];
        tb.Focus();
        if (selectAll) tb.SelectAll();
        else if (atEnd) tb.CaretIndex = tb.Text.Length;
        else tb.CaretIndex = 0;
    }

    private void OnOctetKeyDown(int idx, KeyEventArgs e)
    {
        var tb = _boxes[idx];

        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            EnterPressed?.Invoke();
            return;
        }

        if (e.Key == Key.Space)
        {
            e.Handled = true;
            if (!string.IsNullOrEmpty(tb.Text) && idx < 3)
                FocusOctet(idx + 1, selectAll: true);
            return;
        }

        if (e.Key == Key.Back && tb.SelectionLength == 0 && tb.CaretIndex == 0 && idx > 0)
        {
            e.Handled = true;
            var prev = _boxes[idx - 1];
            prev.Focus();
            if (prev.Text.Length > 0)
                prev.Text = prev.Text[..^1];
            prev.CaretIndex = prev.Text.Length;
            return;
        }

        if (e.Key == Key.Left && tb.SelectionLength == 0 && tb.CaretIndex == 0 && idx > 0)
        {
            e.Handled = true;
            FocusOctet(idx - 1, atEnd: true);
            return;
        }

        if (e.Key == Key.Right && tb.SelectionLength == 0 && tb.CaretIndex == tb.Text.Length && idx < 3)
        {
            e.Handled = true;
            FocusOctet(idx + 1, atEnd: false);
        }
    }

    private void OnOctetPasting(object sender, DataObjectPastingEventArgs e)
    {
        if (!e.DataObject.GetDataPresent(DataFormats.UnicodeText)) return;
        string? text = e.DataObject.GetData(DataFormats.UnicodeText) as string;
        if (string.IsNullOrWhiteSpace(text)) return;

        // 1. Даём родителю шанс разложить пару IP (например "77.88.8.8 / 77.88.8.1")
        if (SmartPasted?.Invoke(text) == true)
        {
            e.CancelCommand();
            return;
        }

        // 2. Если вставляют просто цифры одного октета (0..255) - оставляем, иначе блокируем мусор
        var s = text.Trim();
        if (!int.TryParse(s, out int val) || val < 0 || val > 255)
            e.CancelCommand();
    }

    private void OnOctetTextChanged()
    {
        if (_updating) return;
        UpdatePlaceholdersVisibility();

        bool allEmpty = _boxes.All(b => string.IsNullOrEmpty(b.Text));
        string nextAddr = allEmpty
            ? ""
            : string.Join(".", _boxes.Select(b => b.Text.Trim()));

        _updating = true;
        try { Address = nextAddr; }
        finally { _updating = false; }
    }

    private static void OnAddressChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Ipv4Box box || box._updating) return;
        box.SyncFromAddress(e.NewValue as string ?? "");
    }

    private void SyncFromAddress(string addr)
    {
        _updating = true;
        try
        {
            if (string.IsNullOrWhiteSpace(addr))
            {
                for (int i = 0; i < 4; i++) _boxes[i].Text = "";
            }
            else
            {
                var parts = addr.Split('.');
                for (int i = 0; i < 4; i++)
                    _boxes[i].Text = i < parts.Length ? parts[i].Trim() : "";
            }
            UpdatePlaceholdersVisibility();
        }
        finally
        {
            _updating = false;
        }
    }

    private static void OnPlaceholderChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is Ipv4Box box) box.ApplyPlaceholderText();
    }

    private void ApplyPlaceholderText()
    {
        var parts = (PlaceholderAddress ?? "").Split('.');
        for (int i = 0; i < 4; i++)
            _placeholders[i].Text = i < parts.Length ? parts[i] : "0";
        UpdatePlaceholdersVisibility();
    }

    private void UpdatePlaceholdersVisibility()
    {
        bool allEmpty = _boxes.All(b => string.IsNullOrEmpty(b.Text));
        for (int i = 0; i < 4; i++)
            _placeholders[i].Visibility = allEmpty ? Visibility.Visible : Visibility.Collapsed;
    }
}
