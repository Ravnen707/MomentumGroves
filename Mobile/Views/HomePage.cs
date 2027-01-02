using MomentumGroves.Mobile.Configuration;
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
    private readonly SectionNavigationViewModel _navigation = new();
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
            var nutrition = new NutritionView(store, root, new NutritionDayViewModel(store),
                achievements: AchievementsButton());
            root.Content = nutrition;
            root.Appearing += async (_, _) => await nutrition.ActivateAsync();
            root.Disappearing += (_, _) => nutrition.Deactivate();
            _nutrition = nutrition;
        }
        else
        {
            var local = Menu("Nutrition", "Daily monitoring", NutritionSymbol.Calories, AchievementsButton());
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
        var more = Menu("More", "Momentum Groves", NutritionSymbol.More, null);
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
            NutritionSymbol.Food, AchievementsButton());
        if (_nutrition is { } diary)
        {
            var log = Action("Register intake", ChooseConsumptionAsync, true);
            log.MinimumHeightRequest = 64;
            log.FontSize = 18;
            foods.Children.Add(IconButton(log, NutritionSymbol.Plus));
            foods.Children.Add(Link("View intake log", NutritionSymbol.Queue, diary.CreateLog));
        }

        foods.Children.Add(NutritionLayout.Heading("Food library"));
        foods.Children.Add(Text("Create and manage reusable items.", true));
        foods.Children.Add(LibraryCard(NutritionLibraryKind.Foods, NutritionSymbol.Food, "Foods and drinks"));
        foods.Children.Add(LibraryCard(NutritionLibraryKind.Recipes, NutritionSymbol.Recipe, "Reusable ingredient combinations"));
        foods.Children.Add(LibraryCard(NutritionLibraryKind.Servings, NutritionSymbol.Serving, "Reusable portion sizes"));
        return new ScrollView { Content = foods };
    }

    /// <summary>Pairs a library destination with shortcuts to create records in that library.</summary>
    /// <param name="kind">The destination library.</param>
    /// <param name="symbol">The matching library icon.</param>
    /// <param name="description">The type of reusable items.</param>
    /// <returns>The themed navigation card.</returns>
    private View LibraryCard(NutritionLibraryKind kind, NutritionSymbol symbol, string description)
    {
        var link = Link($"My {kind}", symbol, () => CreateLibrary(kind));
        var actions = NutritionLibraryPage.CreationActions(kind, () => CreateItemAsync(kind), OpenBarcodeAsync);
        return NutritionLayout.Surface(new VerticalStackLayout
        {
            Spacing = 8, Children = { link, Text(description, true), actions }
        }, padding: 12);
    }

    /// <summary>Opens the appropriate creation form from either the menu or the current browser.</summary>
    /// <param name="kind">The destination library.</param>
    /// <returns>The guarded navigation task.</returns>
    private Task CreateItemAsync(NutritionLibraryKind kind)
    {
        return OpenAsync(() => Task.FromResult<Page?>(kind == NutritionLibraryKind.Foods
            ? FoodForm()
            : NutritionLibraryPage.CreateDefinition(NewLibrary(kind))));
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
            _services.GetRequiredService<MainPage>, () => CreateItemAsync(kind), OpenBarcodeAsync);
    }

    /// <summary>Groups programme access and the dated calculator.</summary>
    /// <returns>The Training menu for the current provider.</returns>
    private View BuildTraining()
    {
        var training = Menu("Training", "Programmes and exercise weights",
            NutritionSymbol.Training, AchievementsButton());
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

    /// <summary>Opens achievements from the current section using a transparent, labelled touch target.</summary>
    /// <returns>The medal centred over a native button.</returns>
    private View AchievementsButton()
    {
        var button = new Button
        {
            BackgroundColor = Colors.Transparent, BorderWidth = 0, Padding = 0,
            WidthRequest = NutritionLayout.HeaderActionSize, HeightRequest = NutritionLayout.HeaderActionSize
        };
        SemanticProperties.SetDescription(button, "Achievements");
        button.Clicked += async (_, _) =>
            await OpenAsync(() => Task.FromResult<Page?>(_services.GetRequiredService<AchievementsPage>()));
        return new Grid
        {
            VerticalOptions = LayoutOptions.Center,
            Children = { button, new NutritionIcon(NutritionSymbol.Medal, 32) }
        };
    }

    /// <summary>Creates a scrollable section's content with a shared heading.</summary>
    /// <param name="title">The section name.</param>
    /// <param name="description">The section purpose.</param>
    /// <param name="symbol">The section icon.</param>
    /// <param name="achievements">The optional medal beside the section heading.</param>
    /// <returns>The menu content.</returns>
    private static VerticalStackLayout Menu(string title, string description, NutritionSymbol symbol, View? achievements)
    {
        return new VerticalStackLayout
        {
            Padding = achievements == null ? new Thickness(16) : NutritionLayout.SectionPadding,
            Margin = new Thickness(0, 0, 0, achievements == null ? 0 : 16),
            Spacing = 14,
            Children = { NutritionLayout.Banner(title, description, symbol, achievements) }
        };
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

    /// <summary>Retains the food draft across manual entry and barcode lookup.</summary>
    /// <returns>The account's retained creation form.</returns>
    private MainPage FoodForm()
    {
        _creation ??= _services.GetRequiredService<MainPage>();
        return _creation;
    }

    /// <summary>Opens the retained food draft before requesting camera access.</summary>
    /// <returns>The navigation and barcode lookup task.</returns>
    private async Task OpenBarcodeAsync()
    {
        MainPage? food = null;
        await OpenAsync(() =>
        {
            food = FoodForm();
            return Task.FromResult<Page?>(food);
        });
        if (food != null && CurrentPage == food)
        {
            await food.ScanAsync();
        }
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
        if (source.Window?.Page is not HomePage home || home.CurrentPage != source || home._pushing || home._navigation.IsSelecting ||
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
        if (page is DiaryEditorPage)
        {
            ConfigureBackButton(page);
        }
    }

    /// <summary>Mirrors the page's write guard in the Shell toolbar.</summary>
    /// <param name="sender">The page reporting a property change.</param>
    /// <param name="args">The changed property.</param>
    private static void UpdateBackButton(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (args.PropertyName == NavigationPage.HasBackButtonProperty.PropertyName && sender is ContentPage page)
        {
            ConfigureBackButton(page);
        }
    }

    /// <summary>Preserves the editor confirmation command across submission and failed retries.</summary>
    /// <param name="page">The page owning the toolbar.</param>
    private static void ConfigureBackButton(ContentPage page)
    {
        var enabled = NavigationPage.GetHasBackButton(page);
        var behavior = new BackButtonBehavior { IsEnabled = enabled, IsVisible = enabled };
        if (page is DiaryEditorPage editor)
        {
            behavior.Command = new Command(async () => await editor.RequestBackAsync());
        }

        SetBackButtonBehavior(page, behavior);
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

    /// <summary>Resets the active Shell stack before switching sections or reselecting its root.</summary>
    /// <param name="index">The requested main section.</param>
    /// <returns>Completion of the guarded selection.</returns>
    private async Task SelectSectionAsync(int index)
    {
        if (_opening || _pushing || _nutrition?.Busy == true || Window?.Page != this ||
            CurrentPage is not { } current || !NavigationPage.GetHasBackButton(current) ||
            current.Navigation.ModalStack.Count != 0)
        {
            return;
        }

        var section = _sections.CurrentItem;
        var origin = _sections.Items.IndexOf(section);
        try
        {
            await _navigation.SelectAsync(origin, index, section.Stack.Count,
                () => ReturnToRootAsync(section, current), target =>
                {
                    if (_accountRevision != _provider.AccountRevision)
                    {
                        BuildAccountSections();
                    }

                    if (CurrentPage is ContentPage root)
                    {
                        SectionScroll.Remember(root);
                    }

                    _sections.CurrentItem = _sections.Items[target];
                });
        }
        catch (Exception exception)
        {
            await DisplayAlert("Unable to switch sections", Error(exception), "OK");
        }
    }

    /// <summary>Checks the full outgoing stack for a registration beneath a one-off entry form.</summary>
    /// <param name="section">The section owning the request.</param>
    /// <param name="current">The visible page when the button was pressed.</param>
    /// <returns>Whether Shell reached the original section root.</returns>
    private Task<bool> ReturnToRootAsync(ShellSection section, Page current)
    {
        var editor = section.Stack.OfType<DiaryEditorPage>().LastOrDefault();
        return editor == null
            ? PopSectionAsync(section, current)
            : editor.LeaveAsync(current, () => PopSectionAsync(section, current));
    }

    /// <summary>Awaits the active stack reset and checks that Shell accepted it before changing tabs.</summary>
    /// <param name="section">The outgoing section.</param>
    /// <param name="current">The page that initiated navigation.</param>
    /// <returns>Whether the active stack now contains just its root.</returns>
    private async Task<bool> PopSectionAsync(ShellSection section, Page current)
    {
        if (CurrentPage != current || section != _sections.CurrentItem || !NavigationPage.GetHasBackButton(current))
        {
            return false;
        }

        await current.Navigation.PopToRootAsync(false);
        return section == _sections.CurrentItem && section.Stack.Count == 1;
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
        button.Clicked += async (_, _) => await SelectSectionAsync(index);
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

        if (_navigation.IsSelecting || _opening || _pushing || _nutrition?.Busy == true ||
            CurrentPage is { } page && !NavigationPage.GetHasBackButton(page))
        {
            return true;
        }

        if (CurrentPage is DiaryEditorPage editor)
        {
            _ = editor.RequestBackAsync();
            return true;
        }

        if (_sections.CurrentItem.Stack.Count > 1 || _sections.CurrentItem == _sections.Items[NutritionIndex])
        {
            return base.OnBackButtonPressed();
        }

        _ = SelectSectionAsync(NutritionIndex);
        return true;
    }
}
