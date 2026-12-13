using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace NakClean.Controls;

/// <summary>
/// Плавная живая волна-график для нижней кромки плиток «Обзора системы».
/// Рисуется напрямую через DrawingContext (без лишних UI-элементов), сглажена кривой Безье,
/// плавно смещается 30 кадров/сек между замерами и полностью останавливается, когда вкладка скрыта или свёрнута.
/// </summary>
public sealed class SparklineView : FrameworkElement
{
    private const int Capacity = 24;
    private readonly double[] _samples = new double[Capacity];
    private bool _seeded;
    private double _targetValue;
    private double _lastSampleTickMs;
    private double _phase;

    private Color _displayColor = Color.FromRgb(0x3D, 0xD6, 0x8C);
    private Color _targetColor = Color.FromRgb(0x3D, 0xD6, 0x8C);
    private bool _colorSeeded;

    // Один общий лёгкий таймер на все активные графики (останавливается автоматически, когда список пуст)
    private static readonly List<SparklineView> ActiveViews = new();
    private static DispatcherTimer? _sharedTimer;
    private static readonly Stopwatch Clock = Stopwatch.StartNew();

    public static readonly DependencyProperty ValueProperty =
        DependencyProperty.Register(nameof(Value), typeof(double), typeof(SparklineView),
            new PropertyMetadata(0.0, OnValueChanged));

    public static readonly DependencyProperty TickIdProperty =
        DependencyProperty.Register(nameof(TickId), typeof(int), typeof(SparklineView),
            new PropertyMetadata(0, OnTickIdChanged));

    public static readonly DependencyProperty AccentProperty =
        DependencyProperty.Register(nameof(Accent), typeof(Brush), typeof(SparklineView),
            new PropertyMetadata(null, OnAccentChanged));

    public static readonly DependencyProperty PeriodSecondsProperty =
        DependencyProperty.Register(nameof(PeriodSeconds), typeof(double), typeof(SparklineView),
            new PropertyMetadata(1.0));

    public static readonly DependencyProperty IsActiveProperty =
        DependencyProperty.Register(nameof(IsActive), typeof(bool), typeof(SparklineView),
            new PropertyMetadata(true, OnActiveChanged));

    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public int TickId { get => (int)GetValue(TickIdProperty); set => SetValue(TickIdProperty, value); }
    public Brush? Accent { get => (Brush?)GetValue(AccentProperty); set => SetValue(AccentProperty, value); }
    public double PeriodSeconds { get => (double)GetValue(PeriodSecondsProperty); set => SetValue(PeriodSecondsProperty, value); }
    public bool IsActive { get => (bool)GetValue(IsActiveProperty); set => SetValue(IsActiveProperty, value); }

    public SparklineView()
    {
        IsHitTestVisible = false;
        Loaded += (_, _) => UpdateRegistration();
        Unloaded += (_, _) => Unregister(this);
        IsVisibleChanged += (_, _) => UpdateRegistration();
    }

    private static void OnValueChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var v = (SparklineView)d;
        v._targetValue = Math.Clamp((double)e.NewValue, 0, 100);
        if (!v._seeded)
        {
            Array.Fill(v._samples, v._targetValue);
            v._seeded = true;
            v._lastSampleTickMs = Clock.Elapsed.TotalMilliseconds;
            v.InvalidateVisual();
        }
    }

    private static void OnTickIdChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var v = (SparklineView)d;
        double val = Math.Clamp(v.Value, 0, 100);
        if (!v._seeded)
        {
            Array.Fill(v._samples, val);
            v._seeded = true;
        }
        else
        {
            Array.Copy(v._samples, 1, v._samples, 0, Capacity - 1);
            v._samples[Capacity - 1] = val;
        }
        v._targetValue = val;
        v._lastSampleTickMs = Clock.Elapsed.TotalMilliseconds;
        v.InvalidateVisual();
    }

    private static void OnAccentChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var v = (SparklineView)d;
        if (e.NewValue is SolidColorBrush sb)
        {
            v._targetColor = sb.Color;
            if (!v._colorSeeded)
            {
                v._displayColor = sb.Color;
                v._colorSeeded = true;
            }
        }
    }

    private static void OnActiveChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        => ((SparklineView)d).UpdateRegistration();

    private void UpdateRegistration()
    {
        if (IsLoaded && IsVisible && IsActive)
            Register(this);
        else
            Unregister(this);
    }

    private static void Register(SparklineView view)
    {
        if (!ActiveViews.Contains(view))
            ActiveViews.Add(view);

        if (_sharedTimer is null)
        {
            _sharedTimer = new DispatcherTimer(DispatcherPriority.Render)
            {
                Interval = TimeSpan.FromMilliseconds(33) // ~30 FPS, плавно и почти нулевая нагрузка
            };
            _sharedTimer.Tick += OnSharedTick;
        }
        if (!_sharedTimer.IsEnabled)
            _sharedTimer.Start();
    }

    private static void Unregister(SparklineView view)
    {
        ActiveViews.Remove(view);
        if (ActiveViews.Count == 0 && _sharedTimer is { IsEnabled: true })
            _sharedTimer.Stop();
    }

    private static void OnSharedTick(object? sender, EventArgs e)
    {
        double nowMs = Clock.Elapsed.TotalMilliseconds;
        for (int i = ActiveViews.Count - 1; i >= 0; i--)
        {
            var v = ActiveViews[i];
            if (!v.IsLoaded || !v.IsVisible || !v.IsActive)
            {
                ActiveViews.RemoveAt(i);
                continue;
            }
            v.Step(nowMs);
        }
        if (ActiveViews.Count == 0 && _sharedTimer is { IsEnabled: true })
            _sharedTimer.Stop();
    }

    private void Step(double nowMs)
    {
        _phase = (nowMs / 1000.0) * Math.PI * 1.4; // спокойное дыхание точки (~1.4 с цикл)
        _displayColor = LerpColor(_displayColor, _targetColor, 0.12);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth;
        double h = ActualHeight;
        if (w < 20 || h < 8) return;

        if (!_seeded)
        {
            Array.Fill(_samples, Math.Clamp(Value, 0, 100));
            _seeded = true;
            _lastSampleTickMs = Clock.Elapsed.TotalMilliseconds;
        }
        if (!_colorSeeded && Accent is SolidColorBrush sb)
        {
            _displayColor = _targetColor = sb.Color;
            _colorSeeded = true;
        }

        double periodMs = Math.Max(0.5, PeriodSeconds) * 1000.0;
        double elapsed = Math.Max(0, Clock.Elapsed.TotalMilliseconds - _lastSampleTickMs);
        // Плавно скользим от 0 до 1 за интервал замера (замедляясь у самого края, если тик чуть задержался)
        double frac = Math.Min(1.0, elapsed / periodMs);
        double ease = frac * frac * (3.0 - 2.0 * frac);

        int visible = Capacity - 2; // 22 точки в окне
        double tipX = w - 9.0;
        double dx = tipX / (visible - 1);

        var pts = new Point[Capacity];
        for (int i = 0; i < Capacity; i++)
        {
            double x = (i - 1 - frac) * dx;
            double val = _samples[i];
            // Последняя точка плавно поднимается/опускается к свежему значению
            if (i == Capacity - 1)
                val = Lerp(_samples[Capacity - 2], _samples[Capacity - 1], ease);
            double y = h - 3.0 - (Math.Clamp(val, 0, 100) / 100.0) * (h - 9.0);
            pts[i] = new Point(x, y);
        }

        double tipY = SampleYAtX(pts, tipX);
        var clipped = new List<Point>(Capacity);
        for (int i = 0; i < pts.Length; i++)
            if (pts[i].X < tipX) clipped.Add(pts[i]);
        clipped.Add(new Point(tipX, tipY));
        if (clipped.Count < 2) return;

        var c = _displayColor;
        var lineGeo = BuildSmoothBezier(clipped, closedArea: false, h);
        var areaGeo = BuildSmoothBezier(clipped, closedArea: true, h);

        dc.PushClip(new RectangleGeometry(new Rect(0, 0, w, h)));

        var areaFill = new LinearGradientBrush(
            Color.FromArgb(0x46, c.R, c.G, c.B),
            Color.FromArgb(0x04, c.R, c.G, c.B),
            new Point(0, 0), new Point(0, 1));
        dc.DrawGeometry(areaFill, null, areaGeo);

        var strokeBrush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0.5),
            EndPoint = new Point(1, 0.5)
        };
        strokeBrush.GradientStops.Add(new GradientStop(Color.FromArgb(0x16, c.R, c.G, c.B), 0.0));
        strokeBrush.GradientStops.Add(new GradientStop(Color.FromArgb(0xCC, c.R, c.G, c.B), 0.35));
        strokeBrush.GradientStops.Add(new GradientStop(Color.FromArgb(0xFF, c.R, c.G, c.B), 1.0));

        var pen = new Pen(strokeBrush, 1.85)
        {
            LineJoin = PenLineJoin.Round,
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round
        };
        dc.DrawGeometry(null, pen, lineGeo);

        // Мягкое «дышащее» свечение + точка на правом конце
        double pulse = 0.5 + 0.5 * Math.Sin(_phase);
        double haloR = 5.5 + pulse * 1.8;
        var haloBrush = new SolidColorBrush(Color.FromArgb((byte)(46 + pulse * 32), c.R, c.G, c.B));
        dc.DrawEllipse(haloBrush, null, new Point(tipX, tipY), haloR, haloR);

        var dotBrush = new SolidColorBrush(Lighten(c, 0.32));
        dc.DrawEllipse(dotBrush, null, new Point(tipX, tipY), 2.6, 2.6);

        dc.Pop();
    }

    private static PathGeometry BuildSmoothBezier(List<Point> pts, bool closedArea, double height)
    {
        var fig = new PathFigure { StartPoint = pts[0], IsClosed = closedArea, IsFilled = closedArea };
        for (int i = 0; i < pts.Count - 1; i++)
        {
            var p0 = pts[Math.Max(0, i - 1)];
            var p1 = pts[i];
            var p2 = pts[i + 1];
            var p3 = pts[Math.Min(pts.Count - 1, i + 2)];

            var c1 = new Point(p1.X + (p2.X - p0.X) / 6.0, p1.Y + (p2.Y - p0.Y) / 6.0);
            var c2 = new Point(p2.X - (p3.X - p1.X) / 6.0, p2.Y - (p3.Y - p1.Y) / 6.0);
            fig.Segments.Add(new BezierSegment(c1, c2, p2, true));
        }

        if (closedArea)
        {
            fig.Segments.Add(new LineSegment(new Point(pts[^1].X, height), false));
            fig.Segments.Add(new LineSegment(new Point(pts[0].X, height), false));
        }

        var geo = new PathGeometry();
        geo.Figures.Add(fig);
        return geo;
    }

    private static double SampleYAtX(Point[] pts, double targetX)
    {
        for (int i = 0; i < pts.Length - 1; i++)
        {
            if (pts[i].X <= targetX && pts[i + 1].X >= targetX)
            {
                double t = (targetX - pts[i].X) / Math.Max(0.001, pts[i + 1].X - pts[i].X);
                return Lerp(pts[i].Y, pts[i + 1].Y, t);
            }
        }
        return pts[^1].Y;
    }

    private static double Lerp(double a, double b, double t) => a + (b - a) * t;

    private static Color LerpColor(Color a, Color b, double t) => Color.FromRgb(
        (byte)Math.Round(Lerp(a.R, b.R, t)),
        (byte)Math.Round(Lerp(a.G, b.G, t)),
        (byte)Math.Round(Lerp(a.B, b.B, t)));

    private static Color Lighten(Color c, double amt) => Color.FromRgb(
        (byte)Math.Min(255, c.R + (255 - c.R) * amt),
        (byte)Math.Min(255, c.G + (255 - c.G) * amt),
        (byte)Math.Min(255, c.B + (255 - c.B) * amt));
}
