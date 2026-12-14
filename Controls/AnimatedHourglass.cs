using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace NakClean.Controls;

/// <summary>
/// Живой векторный значок песочных часов для оверлея занятости:
/// золотой песок плавно пересыпается сверху вниз тонкой струйкой, затем колба мягко переворачивается на 180°.
/// Таймер работает только пока контрол видим (0% CPU в фоне).
/// </summary>
public sealed class AnimatedHourglass : FrameworkElement
{
    private readonly DispatcherTimer _timer;
    private long _startTick;
    private double _phase; // 0..1 (полный цикл 2.6 с)
    private const double CycleMs = 2600.0;

    public AnimatedHourglass()
    {
        Width = 54;
        Height = 54;
        SnapsToDevicePixels = false;

        _timer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(33) // ~30 FPS
        };
        _timer.Tick += OnTick;

        IsVisibleChanged += (_, _) => SyncTimer();
        Loaded += (_, _) => SyncTimer();
        Unloaded += (_, _) => _timer.Stop();
    }

    private void SyncTimer()
    {
        if (IsLoaded && IsVisible)
        {
            _startTick = Environment.TickCount64;
            if (!_timer.IsEnabled) _timer.Start();
            InvalidateVisual();
        }
        else
        {
            _timer.Stop();
        }
    }

    private void OnTick(object? sender, EventArgs e)
    {
        if (!IsVisible) { _timer.Stop(); return; }
        long elapsed = Environment.TickCount64 - _startTick;
        _phase = (elapsed % (long)CycleMs) / CycleMs;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth > 0 ? ActualWidth : 54;
        double h = ActualHeight > 0 ? ActualHeight : 54;
        double cx = w / 2.0;
        double cy = h / 2.0;

        // 0.00 .. 0.72 — пересыпание песка; 0.72 .. 1.00 — плавный поворот на 180°
        const double flipStart = 0.72;
        double sandProgress;
        double angleDeg;
        if (_phase < flipStart)
        {
            sandProgress = _phase / flipStart;
            angleDeg = 0;
        }
        else
        {
            sandProgress = 1.0;
            double t = (_phase - flipStart) / (1.0 - flipStart);
            double ease = t * t * (3.0 - 2.0 * t); // smoothstep
            angleDeg = ease * 180.0;
        }

        // Цвета: тёплый золотой песок + чёткая светлая колба (отлично смотрится на тёмном оверлее)
        var gold = Color.FromRgb(0xEB, 0xC2, 0x56);
        var goldDim = Color.FromRgb(0xC9, 0x9B, 0x2E);
        var sandBrush = new LinearGradientBrush(gold, goldDim, 90);
        sandBrush.Freeze();

        var frameBrush = new SolidColorBrush(Color.FromArgb(0xEE, 0xF5, 0xF5, 0xF7));
        frameBrush.Freeze();
        var glassBrush = new SolidColorBrush(Color.FromArgb(0x1E, 0xFF, 0xFF, 0xFF));
        glassBrush.Freeze();
        var framePen = new Pen(frameBrush, 2.2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
        framePen.Freeze();
        var capPen = new Pen(frameBrush, 3.0) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        capPen.Freeze();
        var streamPen = new Pen(new SolidColorBrush(gold), 1.8) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        streamPen.Freeze();

        if (angleDeg > 0.01)
            dc.PushTransform(new RotateTransform(angleDeg, cx, cy));

        // Геометрия колбы (в координатах 54x54, масштабируем при необходимости)
        double topY = 8;
        double botY = h - 8;
        double halfW = w * 0.27;
        double neckW = 2.4;

        var bulbGeo = new StreamGeometry();
        using (var g = bulbGeo.Open())
        {
            g.BeginFigure(new Point(cx - halfW, topY), true, true);
            g.LineTo(new Point(cx + halfW, topY), true, false);
            g.BezierTo(new Point(cx + halfW, cy - 6), new Point(cx + neckW, cy - 3), new Point(cx + neckW, cy), true, false);
            g.BezierTo(new Point(cx + neckW, cy + 3), new Point(cx + halfW, cy + 6), new Point(cx + halfW, botY), true, false);
            g.LineTo(new Point(cx - halfW, botY), true, false);
            g.BezierTo(new Point(cx - halfW, cy + 6), new Point(cx - neckW, cy + 3), new Point(cx - neckW, cy), true, false);
            g.BezierTo(new Point(cx - neckW, cy - 3), new Point(cx - halfW, cy - 6), new Point(cx - halfW, topY), true, false);
        }
        bulbGeo.Freeze();

        // Стеклянный фон колбы
        dc.DrawGeometry(glassBrush, null, bulbGeo);

        // Обрезаем песок строго по внутреннему контуру колбы
        dc.PushClip(bulbGeo);

        // Верхний песок: убывает сверху вниз к горлышку
        double topRemaining = Math.Max(0, 1.0 - sandProgress);
        if (topRemaining > 0.01)
        {
            double topAvailH = (cy - 2) - (topY + 4);
            double sandTopY = (cy - 2) - topAvailH * Math.Sqrt(topRemaining);
            dc.DrawRectangle(sandBrush, null, new Rect(cx - halfW, sandTopY, halfW * 2, (cy - 1) - sandTopY));
        }

        // Тонкая струйка песка во время пересыпания
        if (sandProgress > 0.01 && sandProgress < 0.99)
        {
            dc.DrawLine(streamPen, new Point(cx, cy - 1), new Point(cx, botY - 2));
        }

        // Нижний песок: растёт снизу вверх горкой
        if (sandProgress > 0.01)
        {
            double botAvailH = (botY - 1) - (cy + 5);
            double moundH = botAvailH * Math.Sqrt(sandProgress);
            double baseY = botY;
            double peakY = baseY - moundH;

            var mound = new StreamGeometry();
            using (var g = mound.Open())
            {
                g.BeginFigure(new Point(cx - halfW, baseY), true, true);
                g.LineTo(new Point(cx + halfW, baseY), true, false);
                g.LineTo(new Point(cx + halfW, baseY - moundH * 0.45), true, false);
                g.QuadraticBezierTo(new Point(cx, peakY - 2.5), new Point(cx - halfW, baseY - moundH * 0.45), true, false);
            }
            mound.Freeze();
            dc.DrawGeometry(sandBrush, null, mound);
        }

        dc.Pop(); // снять Clip

        // Контур колбы
        dc.DrawGeometry(null, framePen, bulbGeo);

        // Верхняя и нижняя крышечки
        dc.DrawLine(capPen, new Point(cx - halfW - 3.5, topY - 0.5), new Point(cx + halfW + 3.5, topY - 0.5));
        dc.DrawLine(capPen, new Point(cx - halfW - 3.5, botY + 0.5), new Point(cx + halfW + 3.5, botY + 0.5));

        if (angleDeg > 0.01)
            dc.Pop();
    }
}
