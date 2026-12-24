using System.Globalization;
using MomentumGroves.Mobile.Models;
using MomentumGroves.Mobile.Views.Nutrition;

namespace MomentumGroves.Mobile.Views;

public class WeightGraph : GraphicsView, IDrawable
{
    private static readonly BindableProperty InkProperty = BindableProperty.Create("Ink", typeof(Color),
        typeof(WeightGraph),
        propertyChanged: (view, _, _) => ((WeightGraph)view).Invalidate());

    private static readonly Color Actual = Color.FromArgb("#5ca8ed");
    private static readonly Color Estimate = Color.FromArgb("#f5b66b");
    private static readonly Color Goal = Color.FromArgb("#b8dd9d");
    private static readonly double[] Limits = [10, 18.5, 25, 30, 35, 40, 50];
    private static readonly string[] Bands = ["#78a9cf", "#a6da7e", "#f2c94c", "#e3a347", "#df805e", "#e06c75"];
    private readonly List<(PointF Position, WeightMeasurement Reading)> _hits = [];
    private WeightMeasurement[] _points = [];
    private WeightMeasurement[] _month = [];
    private DateOnly _monthEnd;
    private double _span;
    private double _anchor;
    public event Action<DateOnly, DateOnly>? RangeChanged;
    private DateOnly _start;
    private DateOnly _end;
    private double _low;
    private double _high;
    private double _target;
    private double? _bmi;
    public event Action<WeightMeasurement>? Selected;

    /// <summary>Creates a theme-aware plotting surface with touch selection.</summary>
    public WeightGraph()
    {
        Drawable = this;
        HeightRequest = 230;
        SetDynamicResource(InkProperty, NutritionLayout.Ink);
        var tap = new TapGestureRecognizer();
        tap.Tapped += (_, args) => SelectPoint(args.GetPosition(this));
        GestureRecognizers.Add(tap);
        var pinch = new PinchGestureRecognizer();
        pinch.PinchUpdated += Zoom;
        GestureRecognizers.Add(pinch);
    }

    /// <summary>Keeps the day under the fingers anchored while changing the visible date interval.</summary>
    /// <param name="sender">Chart gesture recognizer.</param>
    /// <param name="args">Relative scale and finger midpoint.</param>
    private void Zoom(object? sender, PinchGestureUpdatedEventArgs args)
    {
        if (_month.Length == 0 || Width <= 56)
        {
            return;
        }

        var fraction = Math.Clamp((args.ScaleOrigin.X * Width - 32) / (Width - 56), 0, 1);
        if (args.Status == GestureStatus.Started)
        {
            _span = _end.DayNumber - _start.DayNumber;
            _anchor = _start.DayNumber + fraction * _span;
            return;
        }

        if (args.Status != GestureStatus.Running || !double.IsFinite(args.Scale) || args.Scale <= 0)
        {
            return;
        }

        var first = _monthEnd.AddMonths(-1).DayNumber;
        _span = Math.Clamp(_span / args.Scale, 3, _monthEnd.DayNumber - first);
        var days = (int)Math.Round(_span);
        var start = Math.Clamp((int)Math.Round(_anchor - fraction * days), first, _monthEnd.DayNumber - days);
        if (start == _start.DayNumber && start + days == _end.DayNumber)
        {
            return;
        }

        _start = DateOnly.FromDayNumber(start);
        _end = _start.AddDays(days);
        _points = _month.Where(point => point.Date >= _start && point.Date <= _end).ToArray();
        _hits.Clear();
        RangeChanged?.Invoke(_start, _end);
        Invalidate();
    }

    /// <summary>Finds the closest dot in either series, including coincident points.</summary>
    /// <param name="tap">Location relative to the chart.</param>
    private void SelectPoint(Point? tap)
    {
        if (tap is not { } location || _hits.Count == 0)
        {
            return;
        }

        var nearest = _hits.MinBy(hit => double.Hypot(location.X - hit.Position.X, location.Y - hit.Position.Y));
        if (double.Hypot(location.X - nearest.Position.X, location.Y - nearest.Position.Y) <= 24)
        {
            Selected?.Invoke(nearest.Reading);
        }
    }

    /// <summary>Displays the visible month using the Web scale around its last measurement.</summary>
    /// <param name="history">Full chronological series.</param>
    /// <param name="end">Inclusive last day.</param>
    /// <param name="target">Current active target or NaN.</param>
    /// <returns>Whether a valid target falls outside the plotted scale.</returns>
    public bool Plot(IEnumerable<WeightMeasurement> history, DateOnly end, double target)
    {
        _monthEnd = _end = end;
        _start = end.AddMonths(-1);
        _target = target;
        _month = _points = history.Where(point => point.Date >= _start && point.Date <= end).ToArray();
        _hits.Clear();
        IsVisible = _points.Length > 0;
        if (!IsVisible)
        {
            return false;
        }

        var latest = _points[^1].Kg;
        _low = Math.Floor(Math.Min(latest - 5, _points.Min(p => Math.Min(p.Kg, p.Trend))));
        _high = Math.Ceiling(Math.Max(latest + 5, _points.Max(p => Math.Max(p.Kg, p.Trend))));
        Invalidate();
        return target < _low || target > _high;
    }

    /// <summary>Configures a semicircular gauge for the unrounded index.</summary>
    /// <param name="index">BMI or null for unavailable data.</param>
    public void Gauge(double? index)
    {
        _bmi = index;
        HeightRequest = 176;
        InputTransparent = true;
        IsVisible = index.HasValue;
        Invalidate();
    }

    /// <summary>Draws the current visualization in device-independent units.</summary>
    /// <param name="canvas">MAUI graphics context.</param>
    /// <param name="bounds">Available plot area.</param>
    public void Draw(ICanvas canvas, RectF bounds)
    {
        var ink = (Color)GetValue(InkProperty) ?? Colors.Gray;
        canvas.FontColor = ink;
        canvas.FontSize = 12;
        _hits.Clear();
        if (_bmi.HasValue)
        {
            DrawGauge(canvas, bounds, ink);
        }
        else if (_month.Length > 0)
        {
            DrawAxes(canvas, bounds, ink);
            DrawSeries(canvas, bounds, false);
            DrawSeries(canvas, bounds, true);
        }
    }

    /// <summary>Maps a weight to the vertical scale with space for axis labels.</summary>
    /// <param name="bounds">Chart bounds.</param>
    /// <param name="kg">Weight in kilograms.</param>
    /// <returns>Vertical position.</returns>
    private float PlotY(RectF bounds, double kg)
    {
        return 12 + (float)((_high - kg) / (_high - _low)) * (bounds.Height - 44);
    }

    /// <summary>Draws kilogram ticks, date ticks and the active goal.</summary>
    /// <param name="canvas">Drawing surface.</param>
    /// <param name="bounds">Available size.</param>
    /// <param name="ink">Theme foreground.</param>
    private void DrawAxes(ICanvas canvas, RectF bounds, Color ink)
    {
        canvas.StrokeSize = 1;
        canvas.StrokeColor = ink.WithAlpha(.22f);
        var step = Math.Ceiling((_high - _low) / 5);
        for (var kg = Math.Ceiling(_low / step) * step; kg <= _high; kg += step)
        {
            var y = PlotY(bounds, kg);
            canvas.DrawString(kg.ToString("0"), 26, y + 4, HorizontalAlignment.Right);
            canvas.DrawLine(32, y, bounds.Width - 8, y);
        }

        var intervals = bounds.Width < 320 ? 2 : 3;
        for (var i = 0; i <= intervals; i++)
        {
            var span = _end.DayNumber - _start.DayNumber;
            var day = (int)Math.Round((double)span * i / intervals);
            var date = _start.AddDays(day);
            canvas.DrawString(date.ToString("dd/MM", CultureInfo.InvariantCulture),
                32 + (bounds.Width - 56) * day / span,
                bounds.Height - 6, HorizontalAlignment.Center);
        }

        if (_target >= _low && _target <= _high)
        {
            canvas.StrokeColor = Goal;
            canvas.StrokeSize = 2;
            canvas.StrokeDashPattern = [6, 4];
            canvas.DrawLine(32, PlotY(bounds, _target), bounds.Width - 8, PlotY(bounds, _target));
            canvas.StrokeDashPattern = null;
        }
    }

    /// <summary>Plots only measured dates and retains their tap coordinates.</summary>
    /// <param name="canvas">Drawing surface.</param>
    /// <param name="bounds">Available size.</param>
    /// <param name="trend">Whether to plot the smoothed estimate.</param>
    private void DrawSeries(ICanvas canvas, RectF bounds, bool trend)
    {
        canvas.StrokeColor = canvas.FillColor = trend ? Estimate : Actual;
        canvas.StrokeSize = 2;
        PointF? previous = null;
        foreach (var point in _points)
        {
            var x = 32 + (bounds.Width - 56) * (point.Date.DayNumber - _start.DayNumber) /
                (_end.DayNumber - _start.DayNumber);
            var position = new PointF(x, PlotY(bounds, trend ? point.Trend : point.Kg));
            if (previous is { } start)
            {
                canvas.DrawLine(start.X, start.Y, x, position.Y);
            }

            canvas.FillCircle(x, position.Y, trend ? 3 : 5);
            _hits.Add((position, point));
            previous = position;
        }
    }

    /// <summary>Draws the Web bands and marker on the clamped 10–50 scale.</summary>
    /// <param name="canvas">Drawing surface.</param>
    /// <param name="bounds">Available size.</param>
    /// <param name="ink">Theme foreground.</param>
    private void DrawGauge(ICanvas canvas, RectF bounds, Color ink)
    {
        var value = _bmi!.Value;
        var centre = bounds.Width / 2;
        var radius = Math.Min(centre - 14, bounds.Height - 28);
        var baseline = (bounds.Height + radius) / 2;
        canvas.StrokeSize = 17;
        for (var i = 0; i < Bands.Length; i++)
        {
            var active = (i == 0 || value >= Limits[i]) && (i == Bands.Length - 1 || value < Limits[i + 1]);
            canvas.StrokeColor = Color.FromArgb(Bands[i]).WithAlpha(active ? 1f : .35f);
            var previous = GaugePoint(Limits[i], centre, baseline, radius);
            for (var segment = 1; segment <= 40; segment++)
            {
                var tick = Limits[i] + (Limits[i + 1] - Limits[i]) * segment / 40;
                var next = GaugePoint(tick, centre, baseline, radius);
                canvas.DrawLine(previous.X, previous.Y, next.X, next.Y);
                previous = next;
            }

            if (i > 0)
            {
                var label = GaugePoint(Limits[i], centre, baseline, radius - 29);
                canvas.DrawString(Limits[i].ToString("0.#", CultureInfo.InvariantCulture), label.X, label.Y + 4,
                    HorizontalAlignment.Center);
            }
        }

        var marker = GaugePoint(value, centre, baseline, radius);
        canvas.FillColor = ink;
        canvas.FillCircle(marker.X, marker.Y, 7);
        canvas.FontSize = 22;
        // JavaScript toFixed rounds exact halfway cases up. For binary doubles these are odd eighths.
        var display = value * 8 % 2 == 1 ? Math.BitIncrement(value) : value;
        canvas.DrawString(display.ToString("F2", CultureInfo.InvariantCulture), centre, baseline - 3,
            HorizontalAlignment.Center);
    }

    /// <summary>Projects a BMI onto a semicircle.</summary>
    /// <param name="value">Index or boundary.</param>
    /// <param name="centre">Horizontal centre.</param>
    /// <param name="baseline">Vertical centre.</param>
    /// <param name="radius">Arc or tick radius.</param>
    /// <returns>Projected location.</returns>
    private static PointF GaugePoint(double value, float centre, float baseline, float radius)
    {
        var angle = Math.PI * (1 - (Math.Clamp(value, 10, 50) - 10) / 40);
        return new PointF(centre + radius * (float)Math.Cos(angle), baseline - radius * (float)Math.Sin(angle));
    }
}