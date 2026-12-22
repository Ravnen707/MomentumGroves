using MomentumGroves.Mobile.Configuration;
using MomentumGroves.Mobile.DTO.Nutrition;
using MomentumGroves.Mobile.Service.Supabase;
using MomentumGroves.Mobile.Views.Nutrition;
using static MomentumGroves.Mobile.Views.Nutrition.NutritionControls;

namespace MomentumGroves.Mobile.Views;

public sealed class HomePage : ContentPage
{
    private readonly IServiceProvider _services;
    private readonly DataProvider _provider;
    private readonly Grid _body = new();
    private readonly Grid _tabs = new() { Padding = new Thickness(4, 6) };
    private readonly List<View> _sections = [];
    private readonly (string Title, NutritionSymbol Symbol)[] _items =
    [
        ("Nutrition", NutritionSymbol.Calories), ("Foods", NutritionSymbol.Food),
        ("Training", NutritionSymbol.Training), ("More", NutritionSymbol.More)
    ];
    private NutritionView? _nutrition;
    private int _accountRevision;
    private int _selected;
    private bool _diary;
    private bool _visible;
    private bool _opening;

    /// <summary>Creates persistent section navigation above the Android system controls.</summary>
    /// <param name="services">The destination services.</param>
    /// <param name="provider">The active data provider.</param>
    public HomePage(IServiceProvider services, DataProvider provider)
    {
        _services = services;
        _provider = provider;
        Title = "Momentum Groves";
        NavigationPage.SetHasNavigationBar(this, false);
        _tabs.SetDynamicResource(BackgroundColorProperty, "PanelColor");
        var root = new Grid { RowDefinitions = { new(GridLength.Star), new(GridLength.Auto) } };
        root.Add(_body);
        root.Add(_tabs, 0, 1);
        Content = root;
        BuildSections();
    }

    /// <summary>Creates account-scoped sections without loading hidden pages.</summary>
    private void BuildSections()
    {
        _accountRevision = _provider.AccountRevision;
        _body.Children.Clear();
        _sections.Clear();
        if (_provider.IsCloud)
        {
            _nutrition = new NutritionView(_services.GetRequiredService<SupabaseNutritionStore>(), this);
            _sections.Add(_nutrition);
        }
        else
        {
            var local = Menu("Nutrition", "Daily monitoring", NutritionSymbol.Calories);
            local.Children.Add(NutritionLayout.Section("Standalone mode",
                Text("You can save foods and sync them with your PC. To use the daily diary, configure Supabase in More → Settings.")));
            _sections.Add(new ScrollView { Content = local });
        }

        _sections.Add(BuildFoods());
        _sections.Add(BuildTraining());
        var more = Menu("More", "Momentum Groves", NutritionSymbol.More);
        more.Children.Add(Link("Settings", NutritionSymbol.Settings, _services.GetRequiredService<DataSettingsPage>));
        more.Children.Add(Link("PC Settings", NutritionSymbol.Refresh, _services.GetRequiredService<PcSyncPage>));
        more.Children.Add(Link("Application Updates", NutritionSymbol.Queue, _services.GetRequiredService<UpdatesPage>));
        _sections.Add(new ScrollView { Content = more });
        foreach (var section in _sections)
        {
            _body.Add(section);
        }
        SelectSection(_selected);
    }

    /// <summary>Separates consumption from the reusable food library.</summary>
    /// <returns>The Foods menu for the current provider.</returns>
    private View BuildFoods()
    {
        var foods = Menu("Foods", "Food management and consumption", NutritionSymbol.Food);
        if (_nutrition != null)
        {
            var register = Action("Register Intake", () =>
            {
                SelectSection(1, true);
                return Task.CompletedTask;
            }, true);
            register.MinimumHeightRequest = 64;
            register.FontSize = 18;
            foods.Children.Add(IconButton(register, NutritionSymbol.Plus));
        }
        foods.Children.Add(NutritionLayout.Heading("Add Food"));
        foods.Children.Add(Text("Create a reusable food", true));
        foods.Children.Add(NutritionLayout.Row(
            Tile("Scan barcode", NutritionSymbol.Barcode, () => OpenFoodAsync(false, true)),
            Tile("Manual entry", NutritionSymbol.Plus, () => OpenFoodAsync(false, false))));
        foods.Children.Add(Card("My Foods", NutritionSymbol.Food, () => OpenFoodAsync(true, false)));
        if (_nutrition is { } nutrition)
        {
            foods.Children.Add(Link("Servings", NutritionSymbol.Serving, () => nutrition.CreateLibrary(NutritionLibraryKind.Servings)));
            foods.Children.Add(Link("Recipes", NutritionSymbol.Recipe, () => nutrition.CreateLibrary(NutritionLibraryKind.Recipes)));
            foods.Children.Add(Link("Food Database", NutritionSymbol.Search, () => nutrition.CreateLibrary(NutritionLibraryKind.Foods)));
        }
        return new ScrollView { Content = foods };
    }

    /// <summary>Groups programme access and the dated calculator.</summary>
    /// <returns>The Training menu for the current provider.</returns>
    private View BuildTraining()
    {
        var training = Menu("Training", "Programmes and exercise weights", NutritionSymbol.Training);
        training.Children.Add(Link("My programmes", NutritionSymbol.Training, _services.GetRequiredService<OfflineTrainingPage>, tile: true));
        if (_nutrition != null)
        {
            training.Children.Add(Card("Calculator", NutritionSymbol.Calculator, OpenCalculatorAsync));
        }
        return new ScrollView { Content = training };
    }

    /// <summary>Creates a scrollable section's content with a shared heading.</summary>
    /// <param name="title">The section name.</param>
    /// <param name="description">The section purpose.</param>
    /// <param name="symbol">The section icon.</param>
    /// <returns>The menu content.</returns>
    private static VerticalStackLayout Menu(string title, string description, NutritionSymbol symbol)
    {
        return new VerticalStackLayout { Padding = 16, Spacing = 14, Children = { NutritionLayout.Banner(title, description, symbol) } };
    }

    /// <summary>Creates a destination card with deferred page resolution.</summary>
    /// <param name="title">The destination name.</param>
    /// <param name="symbol">The leading icon.</param>
    /// <param name="resolve">The page factory.</param>
    /// <param name="tile">Whether to use a large icon above the title.</param>
    /// <returns>The navigation control.</returns>
    private View Link(string title, NutritionSymbol symbol, Func<Page> resolve, bool tile = false)
    {
        Func<Task> open = () => OpenAsync(() => Task.FromResult(resolve()));
        return tile ? Tile(title, symbol, open) : Card(title, symbol, open);
    }

    /// <summary>Styles a menu action with an icon and chevron.</summary>
    /// <param name="title">The action label.</param>
    /// <param name="symbol">The leading icon.</param>
    /// <param name="open">The navigation callback.</param>
    /// <returns>The menu card.</returns>
    private static View Card(string title, NutritionSymbol symbol, Func<Task> open)
    {
        var button = Action(title, open);
        button.MinimumHeightRequest = 56;
        button.FontSize = 16;
        return IconButton(button, symbol, navigation: true);
    }

    /// <summary>Routes creation and saved food actions through the existing food form.</summary>
    /// <param name="list">Whether to open saved foods.</param>
    /// <param name="scan">Whether to launch the scanner after navigation.</param>
    /// <returns>The navigation task.</returns>
    private async Task OpenFoodAsync(bool list, bool scan)
    {
        MainPage? food = null;
        await OpenAsync(() =>
        {
            food = _services.GetRequiredService<MainPage>();
            food.SelectFoodPanel(list);
            return Task.FromResult<Page>(food);
        });
        if (scan && food != null && Navigation.NavigationStack.LastOrDefault() == food)
        {
            await food.ScanAsync();
        }
    }

    /// <summary>Loads the target version for the selected nutrition date.</summary>
    /// <returns>The calculator navigation task.</returns>
    private Task OpenCalculatorAsync()
    {
        return OpenAsync(() => _nutrition!.CreateCalculatorAsync());
    }

    /// <summary>Serializes menu navigation and reports failed destination loads.</summary>
    /// <param name="resolve">The destination factory.</param>
    /// <returns>The navigation task.</returns>
    private async Task OpenAsync(Func<Task<Page>> resolve)
    {
        if (_opening || !_visible)
        {
            return;
        }
        _opening = true;
        try
        {
            var page = await resolve();
            if (_visible)
            {
                await Navigation.PushAsync(page);
            }
        }
        catch (Exception exception)
        {
            await DisplayAlert("Unable to open", Error(exception), "OK");
        }
        finally
        {
            _opening = false;
        }
    }

    /// <summary>Changes sections while keeping each menu's scroll position.</summary>
    /// <param name="index">The selected tab index.</param>
    /// <param name="diary">Whether Foods is displaying the dated diary.</param>
    private void SelectSection(int index, bool diary = false)
    {
        if (_opening || _nutrition?.Busy == true)
        {
            return;
        }
        _nutrition?.Deactivate();
        _selected = index;
        _diary = diary;
        _tabs.Children.Clear();
        _tabs.ColumnDefinitions.Clear();
        for (var i = 0; i < _items.Length; i++)
        {
            _sections[i].IsVisible = i == (diary ? 0 : index);
            _tabs.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            _tabs.Add(Tab(i), i);
        }
        if (_visible && _nutrition?.IsVisible == true)
        {
            _ = _nutrition.ActivateAsync(diary);
        }
    }

    /// <summary>Creates a labelled native tab button with a highlighted selected icon.</summary>
    /// <param name="index">The destination index.</param>
    /// <returns>The tab control.</returns>
    private View Tab(int index)
    {
        var (title, symbol) = _items[index];
        var selected = index == _selected;
        var color = selected ? NutritionLayout.Accent : NutritionLayout.Ink;
        var label = Text(title);
        label.FontSize = 12;
        label.SetDynamicResource(Label.TextColorProperty, color);
        label.HorizontalTextAlignment = TextAlignment.Center;
        label.FontAttributes = selected ? FontAttributes.Bold : FontAttributes.None;
        var face = new VerticalStackLayout
        {
            InputTransparent = true, Spacing = 3, VerticalOptions = LayoutOptions.Center,
            Children = { new NutritionIcon(symbol, 25, color), label }
        };
        AutomationProperties.SetExcludedWithChildren(face, true);
        var button = new Button
        {
            CornerRadius = 16, MinimumHeightRequest = 56,
            BackgroundColor = Colors.Transparent
        };
        if (selected)
        {
            button.SetDynamicResource(BackgroundColorProperty, "HighlightColor");
        }
        SemanticProperties.SetDescription(button, selected ? $"{title}, selected" : title);
        button.Clicked += (_, _) =>
        {
            if (index != _selected || _diary)
            {
                SelectSection(index);
            }
        };
        return new Grid { Children = { button, face } };
    }

    /// <summary>Replaces old account data before resuming the selected section.</summary>
    protected override void OnAppearing()
    {
        base.OnAppearing();
        if (_accountRevision != _provider.AccountRevision)
        {
            BuildSections();
        }
        _visible = true;
        if (_nutrition?.IsVisible == true)
        {
            _ = _nutrition.ActivateAsync(_diary);
        }
    }

    /// <summary>Stops dated reads and listeners while another page is open.</summary>
    protected override void OnDisappearing()
    {
        _visible = false;
        _nutrition?.Deactivate();
        base.OnDisappearing();
    }

    /// <summary>Returns from intake to Foods and from secondary sections to Nutrition.</summary>
    /// <returns>Whether section navigation consumed the back action.</returns>
    protected override bool OnBackButtonPressed()
    {
        if (_opening || _nutrition?.Busy == true)
        {
            return true;
        }
        if (_selected == 0)
        {
            return base.OnBackButtonPressed();
        }
        SelectSection(_diary ? 1 : 0);
        return true;
    }
}
