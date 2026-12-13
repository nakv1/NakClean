using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace NakClean.Controls;

public partial class CircularGauge : UserControl
{
    private const double Cx = 66, Cy = 66, R = 60;

    private double _displayPercent;
    private bool _percentSeeded;
    private Color _displayColor = Color.FromRgb(0xDD, 0xB4, 0x4B);
    private Color _targetColor = Color.FromRgb(0xDD, 0xB4, 0x4B);
    private bool _colorSeeded;
    private readonly SolidColorBrush _arcBrush = new(Color.FromRgb(0xDD, 0xB4, 0x4B));

    private static readonly List<CircularGauge> Animating = new();
    private static DispatcherTimer? _sharedTimer;

    public CircularGauge()
    {
        InitializeComponent();
        Arc.Stroke = _arcBrush;
        Unloaded += (_, _) => StopAnimating(this);
        UpdateVisual(instant: true);
    }

    public static readonly DependencyProperty PercentProperty =
        DependencyProperty.Register(nameof(Percent), typeof(double), typeof(CircularGauge),
            new PropertyMetadata(0.0, OnPercentChanged));

    public static readonly DependencyProperty ValueTextProperty =
        DependencyProperty.Register(nameof(ValueText), typeof(string), typeof(CircularGauge),
            new PropertyMetadata("", OnTextChanged));

    public static readonly DependencyProperty CaptionProperty =
        DependencyProperty.Register(nameof(Caption), typeof(string), typeof(CircularGauge),
            new PropertyMetadata("", OnTextChanged));

    public static readonly DependencyProperty AccentProperty =
        DependencyProperty.Register(nameof(Accent), typeof(Brush), typeof(CircularGauge),
            new PropertyMetadata(new SolidColorBrush(Color.FromRgb(0xDD, 0xB4, 0x4B)), OnAccentChanged));

    public static readonly DependencyProperty SmoothProperty =
        DependencyProperty.Register(nameof(Smooth), typeof(bool), typeof(CircularGauge),
            new PropertyMetadata(false));

    public double Percent { get => (double)GetValue(PercentProperty); set => SetValue(PercentProperty, value); }
    public string ValueText { get => (string)GetValue(ValueTextProperty); set => SetValue(ValueTextProperty, value); }
    public string Caption { get => (string)GetValue(CaptionProperty); set => SetValue(CaptionProperty, value); }
    public Brush Accent { get => (Brush)GetValue(AccentProperty); set => SetValue(AccentProperty, value); }
    public bool Smooth { get => (bool)GetValue(SmoothProperty); set => SetValue(SmoothProperty, value); }

    private static void OnPercentChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var g = (CircularGauge)d;
        if (!g.Smooth || !g._percentSeeded || !g.IsLoaded)
        {
            g._displayPercent = Math.Clamp(g.Percent, 0, 100);
            g._percentSeeded = true;
            g.UpdateVisual(instant: true);
            return;
        }
        StartAnimating(g);
    }

    private static void OnAccentChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var g = (CircularGauge)d;
        if (e.NewValue is SolidColorBrush sb)
        {
            g._targetColor = sb.Color;
            if (!g.Smooth || !g._colorSeeded || !g.IsLoaded)
            {
                g._displayColor = sb.Color;
                g._colorSeeded = true;
                g._arcBrush.Color = sb.Color;
                return;
            }
            StartAnimating(g);
        }
        else if (e.NewValue is Brush b)
        {
            g.Arc.Stroke = b;
        }
    }

    private static void OnTextChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        => ((CircularGauge)d).UpdateLabels();

    private static void StartAnimating(CircularGauge g)
    {
        if (!Animating.Contains(g)) Animating.Add(g);
        if (_sharedTimer is null)
        {
            _sharedTimer = new DispatcherTimer(DispatcherPriority.Render)
            {
                Interval = TimeSpan.FromMilliseconds(33)
            };
            _sharedTimer.Tick += OnTick;
        }
        if (!_sharedTimer.IsEnabled) _sharedTimer.Start();
    }

    private static void StopAnimating(CircularGauge g)
    {
        Animating.Remove(g);
        if (Animating.Count == 0 && _sharedTimer is { IsEnabled: true })
            _sharedTimer.Stop();
    }

    private static void OnTick(object? sender, EventArgs e)
    {
        for (int i = Animating.Count - 1; i >= 0; i--)
        {
            var g = Animating[i];
            if (!g.IsLoaded || !g.Smooth)
            {
                Animating.RemoveAt(i);
                continue;
            }

            double target = Math.Clamp(g.Percent, 0, 100);
            double diff = target - g._displayPercent;
            bool pctDone = Math.Abs(diff) < 0.15;
            g._displayPercent = pctDone ? target : g._displayPercent + diff * 0.16;

            bool colDone = ColorDist(g._displayColor, g._targetColor) <= 2;
            g._displayColor = colDone ? g._targetColor : LerpColor(g._displayColor, g._targetColor, 0.14);

            g.UpdateVisual(instant: false);
            if (pctDone && colDone)
                Animating.RemoveAt(i);
        }

        if (Animating.Count == 0 && _sharedTimer is { IsEnabled: true })
            _sharedTimer.Stop();
    }

    private void UpdateLabels()
    {
        ValueLabel.Text = string.IsNullOrEmpty(ValueText) ? $"{_displayPercent:0}%" : ValueText;
        CaptionLabel.Text = Caption;
    }

    private void UpdateVisual(bool instant)
    {
        if (instant)
        {
            _displayPercent = Math.Clamp(Percent, 0, 100);
            if (Accent is SolidColorBrush sb)
            {
                _displayColor = _targetColor = sb.Color;
                _colorSeeded = true;
            }
        }
        _arcBrush.Color = _displayColor;
        Arc.Stroke = _arcBrush;
        UpdateLabels();
        Arc.Data = BuildArc(_displayPercent);
    }

    private static int ColorDist(Color a, Color b)
        => Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B);

    private static Color LerpColor(Color a, Color b, double t) => Color.FromRgb(
        (byte)Math.Round(a.R + (b.R - a.R) * t),
        (byte)Math.Round(a.G + (b.G - a.G) * t),
        (byte)Math.Round(a.B + (b.B - a.B) * t));

    private static Geometry BuildArc(double percent)
    {
        double sweep = Math.Min(percent / 100.0 * 360.0, 359.9);
        if (sweep <= 0.01)
            return Geometry.Empty;

        double startAngle = -90 * Math.PI / 180.0;
        double endAngle = (-90 + sweep) * Math.PI / 180.0;

        var start = new Point(Cx + R * Math.Cos(startAngle), Cy + R * Math.Sin(startAngle));
        var end = new Point(Cx + R * Math.Cos(endAngle), Cy + R * Math.Sin(endAngle));

        var figure = new PathFigure { StartPoint = start, IsClosed = false };
        figure.Segments.Add(new ArcSegment
        {
            Point = end,
            Size = new Size(R, R),
            IsLargeArc = sweep > 180,
            SweepDirection = SweepDirection.Clockwise
        });

        var geo = new PathGeometry();
        geo.Figures.Add(figure);
        geo.Freeze();
        return geo;
    }
}
