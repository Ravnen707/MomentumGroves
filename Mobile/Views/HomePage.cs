using MomentumGroves.Mobile.Configuration;
using MomentumGroves.Mobile.Models;
using MomentumGroves.Mobile.Data;
using MomentumGroves.Mobile.DTO.Nutrition;
using MomentumGroves.Mobile.ViewModels;
using MomentumGroves.Mobile.Service.Supabase;
using MomentumGroves.Mobile.Views.Nutrition;
using static MomentumGroves.Mobile.Views.Nutrition.NutritionControls;

namespace MomentumGroves.Mobile.Views;

public sealed class HomePage : Shell
{
    private readonly IServiceProvider _services;
    private readonly DataProvider _provider;
    private readonly TabBar _sections = new();
    private const int NutritionIndex = 0;
    private const int MoreIndex = 3;

    private readonly (string Title, NutritionSymbol Symbol)[] _items =
    [
        ("Nutrition", NutritionSymbol.Calories), ("Foods", NutritionSymbol.Food),
        ("Training", NutritionSymbol.Training), ("More", NutritionSymbol.More)
    ];

    private NutritionView? _nutrition;
    private int _accountRevision;
    private MainPage? _creation;
    private OfflineTrainingPage? _trainingPage;
    private bool _pushing;
    private bool _opening;

    /// <summary>Creates persistent section navigation above the Android system controls.</summary>
    /// <param name="services">The destination services.</param>
    /// <param name="provider">The active data provider.</param>
    public HomePage(IServiceProvider services, DataProvider provider)
    {
        _services = services;
        _provider = provider;
        Title = "Momentum Groves";
        FlyoutBehavior = FlyoutBehavior.Disabled;
        SetTabBarIsVisible(this, false);
        SetDynamicResource(Shell.BackgroundColorProperty, "PanelColor");
        SetDynamicResource(Shell.ForegroundColorProperty, NutritionLayout.Ink);
        SetDynamicResource(Shell.TitleColorProperty, NutritionLayout.Ink);
        BuildAccountSections();
        AddSection(MoreIndex, new ContentPage { Content = BuildMore() });
        Items.Add(_sections);
    }

    /// <summary>Replaces private section stacks only when the signed-in account changes.</summary>
    private void BuildAccountSections()
    {
        _accountRevision = _provider.AccountRevision;
        _creation = null;
        _trainingPage = null;
        _nutrition?.Deactivate();
        _nutrition = null;
        ((App)Application.Current!).SelectDay(DateOnly.FromDateTime(DateTime.Today), false, false);
        if (_sections.Items.Count != 0)
        {
            for (var index = MoreIndex - 1; index >= 0; index--)
            {
                _sections.Items.RemoveAt(index);
            }
        }

        AddSection(NutritionIndex, BuildNutrition());
        AddSection(1, new ContentPage { Content = BuildFoods() });
        AddSection(2, new ContentPage { Content = BuildTraining() });
    }

    /// <summary>Creates one persistent Shell stack with a menu at its root.</summary>
    /// <param name="index">The section position in the bottom bar.</param>
    /// <param name="root">The menu that owns the section.</param>
    private void AddSection(int index, ContentPage root)
    {
        var title = _items[index].Title;
        root.Title = title;
        SetNavBarIsVisible(root, false);
        PreparePage(root, index);
        var content = new ShellContent { Title = title, Content = root };
        _sections.Items.Insert(index, new Tab { Title = title, Items = { content } });
    }

    /// <summary>Attaches dated reads to the Nutrition root's visibility.</summary>
    /// <returns>The account's daily overview or standalone guidance.</returns>
    private ContentPage BuildNutrition()
    {
        var root = new ContentPage();
        if (_provider.IsCloud)
        {
            var store = _services.GetRequiredService<SupabaseNutritionStore>();
            var nutrition = new NutritionView(store, root, new NutritionDayViewModel(store));
            root.Content = nutrition;
            root.Appearing += async (_, _) => await nutrition.ActivateAsync();
            root.Disappearing += (_, _) => nutrition.Deactivate();
            _nutrition = nutrition;
        }
        else
        {
            var local = Menu("Nutrition", "Daily monitoring", NutritionSymbol.Calories);
            local.Children.Add(NutritionLayout.Section("Standalone mode",
                Text(
                    "You can save foods and sync them with your PC. To use the daily diary, configure Supabase in More → Account Settings.")));
            root.Content = new ScrollView { Content = local };
        }

        return root;
    }

    /// <summary>Creates settings and update destinations for the More stack.</summary>
    /// <returns>The scrollable management menu.</returns>
    private View BuildMore()
    {
        var more = Menu("More", "Momentum Groves", NutritionSymbol.More);
        more.Children.Add(Link("Account Settings", NutritionSymbol.Settings, _services.GetRequiredService<DataSettingsPage>));
        more.Children.Add(Card("Themes", NutritionSymbol.Theme, ChooseThemeAsync));
        if (_provider.IsCloud)
        {
            more.Children.Add(Link("Nutrition days off", NutritionSymbol.Calendar,
                () => new NutritionBreaksPage(_services.GetRequiredService<SupabaseNutritionStore>(), _provider)));
        }
        more.Children.Add(Link("PC Settings", NutritionSymbol.Refresh, _services.GetRequiredService<PcSyncPage>));
        more.Children.Add(Link("Application Updates", NutritionSymbol.Queue,
            _services.GetRequiredService<UpdatesPage>));
        return new ScrollView { Content = more };
    }

    /// <summary>Applies and remembers an explicit appearance choice from More.</summary>
    /// <returns>Completion of the theme picker.</returns>
    private async Task ChooseThemeAsync()
    {
        var choice = await DisplayActionSheet("Themes", "Cancel", null, "Dark", "Light");
        if (choice is "Dark" or "Light" && Application.Current is App app)
        {
            var light = choice == "Light";
            _services.GetRequiredService<IPreferences>().Set(App.LightPreference, light);
            app.SelectTheme(light);
        }
    }

    /// <summary>Separates consumption from the reusable food library.</summary>
    /// <returns>The Foods menu for the current provider.</returns>
    private View BuildFoods()
    {
        var foods = Menu("Foods", _nutrition == null ? "Manage your food library" : "Diary and food library",
            NutritionSymbol.Food);
        if (_nutrition is { } diary)
        {
            var log = Action("Register intake", ChooseConsumptionAsync, true);
            log.MinimumHeightRequest = 64;
            log.FontSize = 18;
            foods.Children.Add(IconButton(log, NutritionSymbol.Plus));
            foods.Children.Add(Link("View intake log", NutritionSymbol.Queue, diary.CreateLog));
        }

        foods.Children.Add(NutritionLayout.Heading("Food library"));
        foods.Children.Add(Text("Create reusable foods and servings, or browse saved items.", true));
        foods.Children.Add(NutritionLayout.Row(
            Tile("Scan barcode", NutritionSymbol.Barcode, () => OpenFoodAsync(FoodScan.Barcode), compact: true),
            Tile("Scan Nutrition Field", NutritionSymbol.Camera, () => OpenFoodAsync(FoodScan.Nutrition),
                compact: true),
            Tile("Manual entry", NutritionSymbol.Plus, ChooseManualEntryAsync, compact: true)));
        foods.Children.Add(
            Link("Servings", NutritionSymbol.Serving, () => CreateLibrary(NutritionLibraryKind.Servings)));
        foods.Children.Add(Link("Recipes", NutritionSymbol.Recipe, () => CreateLibrary(NutritionLibraryKind.Recipes)));

        foods.Children.Add(Link("Food Database", NutritionSymbol.Search,
            () => CreateLibrary(NutritionLibraryKind.Foods)));
        return new ScrollView { Content = foods };
    }

    /// <summary>Opens meal registration for the selected diary date.</summary>
    /// <returns>The registration navigation task.</returns>
    private Task ChooseConsumptionAsync()
    {
        return OpenAsync(() => Task.FromResult<Page?>(_nutrition!.CreateRegistration(NewLibrary)));
    }

    /// <summary>Gives each browser or intake query an independent provider-scoped cursor.</summary>
    /// <param name="kind">The requested library.</param>
    /// <returns>The library reader for this account.</returns>
    private NutritionLibraryViewModel NewLibrary(NutritionLibraryKind kind)
    {
        return new NutritionLibraryViewModel(_services.GetService<SupabaseNutritionStore>(), kind,
            _services.GetRequiredService<IFoodStore>(), _provider);
    }

    /// <summary>Builds a single searchable library using only the active provider.</summary>
    /// <param name="kind">The requested library.</param>
    /// <returns>The browser for this library.</returns>
    private Page CreateLibrary(NutritionLibraryKind kind)
    {
        var model = NewLibrary(kind);
        var diary = _nutrition;
        return new NutritionLibraryPage(model,
            diary == null ? null : source => diary.CreateRegistration(NewLibrary, source),
            _services.GetRequiredService<MainPage>);
    }

    /// <summary>Groups programme access and the dated calculator.</summary>
    /// <returns>The Training menu for the current provider.</returns>
    private View BuildTraining()
    {
        var training = Menu("Training", "Programmes and exercise weights", NutritionSymbol.Training);
        training.Children.Add(Link("My programmes", NutritionSymbol.Training,
            () => _trainingPage ??= _services.GetRequiredService<OfflineTrainingPage>(), tile: true));
        if (_nutrition != null)
        {
            training.Children.Add(Card("Calculator", NutritionSymbol.Calculator, OpenCalculatorAsync));
        }

        training.Children.Add(Link("Weight Progress", NutritionSymbol.Health,
            () => _services.GetRequiredService<WeightProgressPage>()));

        return new ScrollView { Content = training };
    }

    /// <summary>Creates a scrollable section's content with a shared heading.</summary>
    /// <param name="title">The section name.</param>
    /// <param name="description">The section purpose.</param>
    /// <param name="symbol">The section icon.</param>
    /// <returns>The menu content.</returns>
    private static VerticalStackLayout Menu(string title, string description, NutritionSymbol symbol)
    {
        return new VerticalStackLayout
            { Padding = 16, Spacing = 14, Children = { NutritionLayout.Banner(title, description, symbol) } };
    }

    /// <summary>Creates a destination card with deferred page resolution.</summary>
    /// <param name="title">The destination name.</param>
    /// <param name="symbol">The leading icon.</param>
    /// <param name="resolve">The page factory.</param>
    /// <param name="tile">Whether to use a large icon above the title.</param>
    /// <returns>The navigation control.</returns>
    private View Link(string title, NutritionSymbol symbol, Func<Page> resolve, bool tile = false)
    {
        Func<Task> open = () => OpenAsync(() => Task.FromResult<Page?>(resolve()));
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

    /// <summary>Offers reusable records and, when a diary is available, one-off intake.</summary>
    /// <returns>The manual entry selection and navigation task.</returns>
    private Task ChooseManualEntryAsync()
    {
        return OpenAsync(async () =>
        {
            var diary = _nutrition;
            string[] options = diary == null
                ? ["Create Food or Drink", "Create Serving"]
                : ["Create Food or Drink", "Create Serving", "Log food", "Log drink"];
            var choice = await DisplayActionSheet("Manual entry", "Cancel", null, options);
            if (diary != _nutrition)
            {
                return null;
            }

            return choice switch
            {
                "Create Food or Drink" => FoodForm(),
                "Create Serving" => _services.GetRequiredService<ServingCreationPage>(),
                "Log food" or "Log drink" => diary?.CreateManualIntake(choice == "Log drink",
                    NewLibrary(NutritionLibraryKind.Foods)),
                _ => null
            };
        });
    }

    /// <summary>Retains the complete draft, including the basis of any unsaved serving values.</summary>
    /// <returns>The account's retained creation form.</returns>
    private MainPage FoodForm()
    {
        _creation ??= _services.GetRequiredService<MainPage>();
        return _creation;
    }

    /// <summary>Opens the reusable food creation form.</summary>
    /// <param name="scan">The requested scan mode.</param>
    /// <returns>The navigation task.</returns>
    private async Task OpenFoodAsync(FoodScan scan)
    {
        MainPage? food = null;
        await OpenAsync(() =>
        {
            food = FoodForm();
            return Task.FromResult<Page?>(food);
        });
        if (food != null && CurrentPage == food)
        {
            await food.ScanAsync(scan);
        }
    }

    /// <summary>Allows a scanned serving to reference an explicitly selected existing food.</summary>
    /// <param name="source">The scanning form on the Foods stack.</param>
    /// <param name="portion">The printed portion heading and name.</param>
    /// <param name="saved">Optional completion callback for a portion-only food draft.</param>
    /// <returns>The section push task.</returns>
    public Task OpenScannedServingAsync(MainPage source, LabelColumn portion, EventHandler? saved = null)
    {
        var page = _services.GetRequiredService<ServingCreationPage>();
        page.PrefillScan(portion);
        page.ServingSaved += saved;
        return PushSectionAsync(source, page);
    }

    /// <summary>Continues an acknowledged food save on the existing Foods stack.</summary>
    /// <param name="source">The creation form that owns this request.</param>
    /// <param name="food">The acknowledged source food.</param>
    /// <param name="quantity">The serving quantity, if known.</param>
    /// <returns>The section push task.</returns>
    public Task OpenServingAsync(MainPage source, DTO.FoodDto food, double? quantity)
    {
        var page = _services.GetRequiredService<ServingCreationPage>();
        page.Prefill(food, quantity);
        return PushSectionAsync(source, page);
    }

    /// <summary>Loads the target version for the selected nutrition date.</summary>
    /// <returns>The calculator navigation task.</returns>
    private Task OpenCalculatorAsync()
    {
        return OpenAsync(async () => await _nutrition!.CreateCalculatorAsync());
    }

    /// <summary>Serializes menu navigation and reports failed destination loads.</summary>
    /// <param name="resolve">The destination factory.</param>
    /// <returns>The navigation task.</returns>
    private async Task OpenAsync(Func<Task<Page?>> resolve)
    {
        var source = CurrentPage;
        if (_opening || source == null || Window?.Page != this)
        {
            return;
        }

        _opening = true;
        try
        {
            var page = await resolve();
            if (page != null)
            {
                await PushSectionAsync(source, page);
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

    /// <summary>Pushes ordinary destinations onto the initiating section while leaving modal navigation independent.</summary>
    /// <param name="source">The visible page initiating the push.</param>
    /// <param name="destination">The new ordinary page.</param>
    /// <returns>The guarded section push.</returns>
    public static async Task PushSectionAsync(Page source, Page destination)
    {
        if (source.Window?.Page is not HomePage home || home.CurrentPage != source || home._pushing ||
            source.Navigation.ModalStack.Count != 0 || source.Navigation.NavigationStack.Contains(destination))
        {
            return;
        }

        home._pushing = true;
        try
        {
            var index = home._sections.Items.IndexOf(home._sections.CurrentItem);
            home.PreparePage((ContentPage)destination, index);
            await source.Navigation.PushAsync(destination);
        }
        finally
        {
            home._pushing = false;
        }
    }

    /// <summary>Gives ordinary pages a shared template and mirrors existing write guards in Shell's toolbar.</summary>
    /// <param name="page">The root or nested content page.</param>
    /// <param name="section">The owning section index.</param>
    private void PreparePage(ContentPage page, int section)
    {
        if (page.ControlTemplate != null)
        {
            return;
        }

        SetTabBarIsVisible(page, false);
        page.ControlTemplate = new ControlTemplate(() => SectionLayout(section));
        page.PropertyChanged += UpdateBackButton;
    }

    /// <summary>Mirrors the page's write guard in the Shell toolbar.</summary>
    /// <param name="sender">The page reporting a property change.</param>
    /// <param name="args">The changed property.</param>
    private static void UpdateBackButton(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (args.PropertyName == NavigationPage.HasBackButtonProperty.PropertyName && sender is ContentPage page)
        {
            var enabled = NavigationPage.GetHasBackButton(page);
            SetBackButtonBehavior(page, new BackButtonBehavior { IsEnabled = enabled, IsVisible = enabled });
        }
    }

    /// <summary>Allocates separate content and navigation rows so the last control remains reachable.</summary>
    /// <param name="section">The stack owning the displayed page.</param>
    /// <returns>The page template with the original bottom bar.</returns>
    private Grid SectionLayout(int section)
    {
        var tabs = new Grid { Padding = new Thickness(4, 6) };
        tabs.SetDynamicResource(VisualElement.BackgroundColorProperty, "PanelColor");
        for (var i = 0; i < _items.Length; i++)
        {
            tabs.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
            tabs.Add(TabButton(i, section), i);
        }

        var root = new Grid { RowDefinitions = { new(GridLength.Star), new(GridLength.Auto) } };
        root.Add(new ContentPresenter());
        root.Add(tabs, 0, 1);
        return root;
    }

    /// <summary>Changes the active stack without pushing or popping any of its pages.</summary>
    /// <param name="index">The requested main section.</param>
    private void SelectSection(int index)
    {
        if (_opening || _pushing || _nutrition?.Busy == true || Window?.Page != this ||
            CurrentPage is not { } current ||
            !NavigationPage.GetHasBackButton(current) || current.Navigation.ModalStack.Count != 0)
        {
            return;
        }

        if (_accountRevision != _provider.AccountRevision)
        {
            BuildAccountSections();
        }

        var target = _sections.Items[index];
        if (_sections.CurrentItem == target)
        {
            return;
        }

        if (current is ContentPage page)
        {
            SectionScroll.Remember(page);
        }

        _sections.CurrentItem = target;
    }

    /// <summary>Creates a labelled native tab button with a highlighted selected icon.</summary>
    /// <param name="index">The destination index.</param>
    /// <param name="section">The section owning this bar.</param>
    /// <returns>The tab control.</returns>
    private View TabButton(int index, int section)
    {
        var (title, symbol) = _items[index];
        var selected = index == section;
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
            button.SetDynamicResource(VisualElement.BackgroundColorProperty, "HighlightColor");
        }

        SemanticProperties.SetDescription(button, selected ? $"{title}, selected" : title);
        button.Clicked += (_, _) =>
        {
            if (index != section)
            {
                SelectSection(index);
            }
        };
        return new Grid { Children = { button, face } };
    }

    /// <summary>Lets Shell handle nested and modal back actions before returning a secondary root to Nutrition.</summary>
    /// <returns>Whether the current navigation hierarchy handled Back.</returns>
    protected override bool OnBackButtonPressed()
    {
        if (Navigation.ModalStack.Count > 0)
        {
            return base.OnBackButtonPressed();
        }

        if (_opening || _pushing || _nutrition?.Busy == true ||
            CurrentPage is { } page && !NavigationPage.GetHasBackButton(page))
        {
            return true;
        }

        if (_sections.CurrentItem.Stack.Count > 1 || _sections.CurrentItem == _sections.Items[NutritionIndex])
        {
            return base.OnBackButtonPressed();
        }

        SelectSection(NutritionIndex);
        return true;
    }
}
