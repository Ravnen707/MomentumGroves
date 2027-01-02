namespace MomentumGroves.Mobile.Views.Nutrition;

internal enum NutritionSymbol
{
    Training,
    Food,
    Calories,
    Settings,
    Theme,
    Calendar,
    Recipe,
    Serving,
    Protein,
    Carbs,
    Fat,
    Fibre,
    Search,
    Chevron,
    Back,
    Refresh,
    Queue,
    Calculator,
    Plus,
    Health,
    More,
    Barcode,
    Medal
}

internal sealed class NutritionIcon : GraphicsView
{
    private static readonly BindableProperty ForegroundProperty =
        BindableProperty.Create("Foreground", typeof(Color), typeof(NutritionIcon));

    /// <summary>
    /// Creates a decorative, scalable line icon with the app's accent color.
    /// </summary>
    /// <param name="symbol">The symbol to draw.</param>
    /// <param name="size">The icon size in device-independent units.</param>
    /// <param name="color">The icon resource key, defaulting to the brand accent.</param>
    public NutritionIcon(NutritionSymbol symbol, double size = 22, string color = NutritionLayout.Accent)
    {
        PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == ForegroundProperty.PropertyName &&
                GetValue(ForegroundProperty) is Color foreground)
            {
                Drawable = new Outline(symbol, foreground);
                Invalidate();
            }
        };
        SetDynamicResource(ForegroundProperty, color);
        WidthRequest = HeightRequest = size;
        HorizontalOptions = LayoutOptions.Center;
        VerticalOptions = LayoutOptions.Center;
        InputTransparent = true;
        AutomationProperties.SetExcludedWithChildren(this, true);
    }

    private sealed class Outline : IDrawable
    {
        private readonly NutritionSymbol _symbol;
        private readonly Color _color;

        /// <summary>
        /// Selects the path rendered by the icon.
        /// </summary>
        /// <param name="symbol">The selected icon.</param>
        /// <param name="color">The stroke color.</param>
        public Outline(NutritionSymbol symbol, Color color)
        {
            _symbol = symbol;
            _color = color;
        }

        /// <summary>
        /// Draws the selected symbol with consistent stroke proportions.
        /// </summary>
        /// <param name="canvas">The platform canvas.</param>
        /// <param name="dirtyRect">The drawing bounds.</param>
        public void Draw(ICanvas canvas, RectF dirtyRect)
        {
            canvas.SaveState();
            canvas.Scale(dirtyRect.Width / 24, dirtyRect.Height / 24);
            canvas.StrokeColor = _color;
            canvas.StrokeSize = 1.65f;
            canvas.StrokeLineCap = LineCap.Round;
            canvas.StrokeLineJoin = LineJoin.Round;

            switch (_symbol)
            {
                case NutritionSymbol.Medal:
                    canvas.DrawCircle(12, 9, 6);
                    canvas.DrawCircle(12, 9, 3);
                    canvas.DrawLine(8, 14, 6, 22);
                    canvas.DrawLine(6, 22, 12, 19);
                    canvas.DrawLine(12, 19, 18, 22);
                    canvas.DrawLine(18, 22, 16, 14);
                    break;
                case NutritionSymbol.More:
                    canvas.FillColor = _color;
                    canvas.FillCircle(5, 12, 2);
                    canvas.FillCircle(12, 12, 2);
                    canvas.FillCircle(19, 12, 2);
                    break;
                case NutritionSymbol.Barcode:
                    foreach (var x in new[] { 3, 6, 8, 12, 16, 18, 21 })
                    {
                        canvas.DrawLine(x, 5, x, 19);
                    }

                    break;
                case NutritionSymbol.Training:
                case NutritionSymbol.Protein:
                    canvas.DrawLine(8, 12, 16, 12);
                    canvas.DrawRoundedRectangle(4, 7, 4, 10, 1.2f);
                    canvas.DrawRoundedRectangle(16, 7, 4, 10, 1.2f);
                    canvas.DrawLine(2, 10, 2, 14);
                    canvas.DrawLine(22, 10, 22, 14);
                    break;
                case NutritionSymbol.Food:
                    var fork = new PathF();
                    fork.MoveTo(4, 3);
                    fork.LineTo(4, 8);
                    fork.QuadTo(4, 12, 8, 12);
                    fork.QuadTo(12, 12, 12, 8);
                    fork.LineTo(12, 3);
                    canvas.DrawPath(fork);
                    canvas.DrawLine(8, 3, 8, 21);
                    var knife = new PathF();
                    knife.MoveTo(20, 21);
                    knife.LineTo(20, 3);
                    knife.CurveTo(16, 5, 15, 9, 15, 13);
                    knife.LineTo(20, 13);
                    canvas.DrawPath(knife);
                    break;
                case NutritionSymbol.Calories:
                    var flame = new PathF();
                    flame.MoveTo(12, 2);
                    flame.CurveTo(12, 8, 20, 9, 20, 15);
                    flame.CurveTo(20, 23, 4, 23, 4, 15);
                    flame.CurveTo(4, 11, 7, 8, 9, 7);
                    flame.CurveTo(9, 11, 13, 10, 12, 2);
                    canvas.DrawPath(flame);
                    break;
                case NutritionSymbol.Fat:
                    var drop = new PathF();
                    drop.MoveTo(12, 2);
                    drop.CurveTo(9, 7, 5, 11, 5, 15);
                    drop.CurveTo(5, 24, 19, 24, 19, 15);
                    drop.CurveTo(19, 11, 15, 7, 12, 2);
                    canvas.DrawPath(drop);
                    break;
                case NutritionSymbol.Theme:
                    canvas.DrawCircle(12, 12, 9);
                    canvas.DrawLine(12, 3, 12, 21);
                    canvas.DrawLine(15, 6, 15, 18);
                    canvas.DrawLine(18, 8, 18, 16);
                    break;
                case NutritionSymbol.Calendar:
                    canvas.DrawRoundedRectangle(3, 5, 18, 16, 3);
                    canvas.DrawLine(3, 10, 21, 10);
                    canvas.DrawLine(8, 3, 8, 7);
                    canvas.DrawLine(16, 3, 16, 7);
                    canvas.DrawLine(9, 15, 15, 15);
                    break;
                case NutritionSymbol.Settings:
                    canvas.DrawCircle(12, 12, 7);
                    canvas.DrawCircle(12, 12, 2.5f);
                    for (var index = 0; index < 8; index++)
                    {
                        var angle = index * MathF.PI / 4;
                        var x = MathF.Cos(angle);
                        var y = MathF.Sin(angle);
                        canvas.DrawLine(12 + 7 * x, 12 + 7 * y, 12 + 10 * x, 12 + 10 * y);
                    }

                    break;
                case NutritionSymbol.Recipe:
                    canvas.DrawRoundedRectangle(5, 3, 14, 18, 2);
                    canvas.DrawLine(9, 8, 16, 8);
                    canvas.DrawLine(9, 12, 16, 12);
                    canvas.DrawLine(9, 16, 14, 16);
                    break;
                case NutritionSymbol.Serving:
                    canvas.DrawLine(3, 12, 21, 12);
                    canvas.DrawArc(3, 5, 21, 20, 180, 0, true, false);
                    canvas.DrawLine(8, 21, 16, 21);
                    break;
                case NutritionSymbol.Carbs:
                    canvas.DrawLine(12, 3, 12, 22);
                    for (var y = 7; y <= 17; y += 5)
                    {
                        canvas.DrawLine(6, y - 2, 12, y + 2);
                        canvas.DrawLine(18, y - 2, 12, y + 2);
                    }

                    break;
                case NutritionSymbol.Fibre:
                    var leaf = new PathF();
                    leaf.MoveTo(5, 18);
                    leaf.CurveTo(2, 7, 12, 4, 21, 3);
                    leaf.CurveTo(20, 12, 17, 22, 5, 18);
                    canvas.DrawPath(leaf);
                    canvas.DrawLine(3, 21, 15, 10);
                    break;
                case NutritionSymbol.Chevron:
                    canvas.DrawLine(9, 5, 16, 12);
                    canvas.DrawLine(16, 12, 9, 19);
                    break;
                case NutritionSymbol.Back:
                    canvas.DrawLine(15, 5, 8, 12);
                    canvas.DrawLine(8, 12, 15, 19);
                    break;
                case NutritionSymbol.Refresh:
                    var refresh = new PathF();
                    refresh.MoveTo(19, 8);
                    refresh.CurveTo(16, 2, 6, 3, 4, 10);
                    refresh.CurveTo(1, 21, 17, 24, 21, 14);
                    canvas.DrawPath(refresh);
                    canvas.DrawLine(19, 8, 19, 3);
                    canvas.DrawLine(19, 8, 14, 8);
                    break;
                case NutritionSymbol.Queue:
                    canvas.DrawRoundedRectangle(4, 5, 16, 14, 2);
                    canvas.DrawLine(7, 9, 16, 9);
                    canvas.DrawLine(7, 13, 16, 13);
                    canvas.DrawLine(7, 16, 12, 16);
                    break;
                case NutritionSymbol.Calculator:
                    canvas.DrawRoundedRectangle(5, 3, 14, 18, 2);
                    canvas.DrawLine(8, 8, 16, 8);
                    canvas.DrawLine(8, 12, 10, 12);
                    canvas.DrawLine(14, 12, 16, 12);
                    canvas.DrawLine(8, 16, 10, 16);
                    canvas.DrawLine(14, 16, 16, 16);
                    break;
                case NutritionSymbol.Plus:
                case NutritionSymbol.Health:
                    canvas.DrawLine(5, 12, 19, 12);
                    canvas.DrawLine(12, 5, 12, 19);
                    break;
                case NutritionSymbol.Search:
                    canvas.DrawCircle(10, 10, 6);
                    canvas.DrawLine(14.5f, 14.5f, 21, 21);
                    break;
            }

            canvas.RestoreState();
        }
    }
}
