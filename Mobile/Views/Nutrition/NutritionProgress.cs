namespace MomentumGroves.Mobile.Views.Nutrition;

internal sealed class NutritionProgress : GraphicsView
{
    private const float RingRadius = .43f;
    private const float RingStroke = .091f;
    public const double InnerDiameterRatio = 2 * RingRadius - RingStroke;

    private static readonly BindableProperty ForegroundProperty =
        BindableProperty.Create("Foreground", typeof(Color), typeof(NutritionProgress));

    private static readonly BindableProperty TrackColorProperty =
        BindableProperty.Create("TrackColor", typeof(Color), typeof(NutritionProgress));

    /// <summary>
    /// Creates a rounded progress track for a card.
    /// </summary>
    /// <param name="fraction">The consumed fraction. Only the drawn fill is capped at one.</param>
    /// <param name="circular">Whether to draw a circular track.</param>
    /// <param name="foreground">The dynamic assessment colour used by the associated value.</param>
    /// <param name="track">Optional theme resource for the unfilled portion.</param>
    public NutritionProgress(double fraction, string foreground, bool circular = false, string? track = null)
    {
        PropertyChanged += (_, args) =>
        {
            if ((args.PropertyName == ForegroundProperty.PropertyName ||
                 args.PropertyName == TrackColorProperty.PropertyName)
                && GetValue(ForegroundProperty) is Color fill && GetValue(TrackColorProperty) is Color line)
            {
                Drawable = new Track(fraction, fill, circular, line);
                Invalidate();
            }
        };
        SetDynamicResource(TrackColorProperty, track ?? (circular ? "RingTrack" : "ProgressTrack"));
        SetDynamicResource(ForegroundProperty, foreground);
        if (!circular)
        {
            HeightRequest = 6;
        }

        InputTransparent = true;
        AutomationProperties.SetExcludedWithChildren(this, true);
    }

    private sealed class Track : IDrawable
    {
        private readonly Color _line;
        private readonly float _fraction;
        private readonly Color _color;
        private readonly bool _circular;

        /// <summary>
        /// Captures the track presentation independently of the displayed percentage.
        /// </summary>
        /// <param name="fraction">The consumed fraction.</param>
        /// <param name="color">The foreground color.</param>
        /// <param name="circular">Whether to draw a circular track.</param>
        /// <param name="line">The unfilled track colour.</param>
        public Track(double fraction, Color color, bool circular, Color line)
        {
            _line = line;
            _fraction = (float)Math.Clamp(fraction, 0, 1);
            _color = color;
            _circular = circular;
        }

        /// <summary>
        /// Draws a rounded horizontal bar or a clockwise calorie ring.
        /// </summary>
        /// <param name="canvas">The drawing canvas.</param>
        /// <param name="dirtyRect">The available bounds.</param>
        public void Draw(ICanvas canvas, RectF dirtyRect)
        {
            if (!_circular)
            {
                var radius = dirtyRect.Height / 2;
                canvas.FillColor = _line;
                canvas.FillRoundedRectangle(dirtyRect.X, dirtyRect.Y, dirtyRect.Width, dirtyRect.Height, radius);
                if (_fraction > 0)
                {
                    canvas.FillColor = _color;
                    canvas.FillRoundedRectangle(dirtyRect.X, dirtyRect.Y, dirtyRect.Width * _fraction, dirtyRect.Height,
                        radius);
                }

                return;
            }

            var size = Math.Min(dirtyRect.Width, dirtyRect.Height);
            var radiusRing = size * RingRadius;
            var center = new PointF(dirtyRect.Center.X, dirtyRect.Center.Y);
            canvas.StrokeSize = size * RingStroke;
            canvas.StrokeLineCap = LineCap.Round;
            canvas.StrokeColor = _line;
            canvas.DrawCircle(center.X, center.Y, radiusRing);
            if (_fraction <= 0)
            {
                return;
            }

            canvas.StrokeColor = _color;
            if (_fraction >= 1)
            {
                canvas.DrawCircle(center.X, center.Y, radiusRing);
                return;
            }

            var path = new PathF();
            var angle = -MathF.PI / 2;
            var sweep = _fraction * 2 * MathF.PI;
            var segments = (int)MathF.Ceiling(sweep / (MathF.PI / 2));
            var step = sweep / segments;
            path.MoveTo(center.X, center.Y - radiusRing);
            for (var index = 0; index < segments; index++)
            {
                var end = angle + step;
                var tangent = 4f / 3 * MathF.Tan(step / 4) * radiusRing;
                var x1 = center.X + radiusRing * MathF.Cos(angle);
                var y1 = center.Y + radiusRing * MathF.Sin(angle);
                var x2 = center.X + radiusRing * MathF.Cos(end);
                var y2 = center.Y + radiusRing * MathF.Sin(end);
                path.CurveTo(x1 - tangent * MathF.Sin(angle), y1 + tangent * MathF.Cos(angle),
                    x2 + tangent * MathF.Sin(end), y2 - tangent * MathF.Cos(end), x2, y2);
                angle = end;
            }

            canvas.DrawPath(path);
        }
    }
}
