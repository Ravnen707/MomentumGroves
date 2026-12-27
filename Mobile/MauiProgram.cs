using Microsoft.Maui.Handlers;
using MomentumGroves.Mobile.Configuration;
using MomentumGroves.Mobile.Data;
using MomentumGroves.Mobile.Data.Local;
using MomentumGroves.Mobile.Data.Supabase;
using MomentumGroves.Mobile.Data.Weight;
using MomentumGroves.Mobile.Infrastructure.Supabase;
using MomentumGroves.Mobile.Views;
using MomentumGroves.Mobile.Views.Nutrition;
using MomentumGroves.Mobile.Service;
using MomentumGroves.Mobile.Service.Supabase;
using ZXing.Net.Maui.Controls;

namespace MomentumGroves.Mobile;

/// <summary>
/// Configures the Android application.
/// </summary>
public static class MauiProgram
{
    /// <summary>
    /// Creates the MAUI application.
    /// </summary>
    /// <returns>The configured application.</returns>
    public static MauiApp CreateMauiApp()
    {
        var builder = MauiApp.CreateBuilder();
        builder.UseMauiApp<App>();
        builder.UseBarcodeReader();
        ConfigureInputChrome();
        var url = Preferences.Default.Get(DataProvider.ProjectUrlKey, "");
        var key = Preferences.Default.Get(DataProvider.PublishableKey, "");
        var cloudEnabled = Preferences.Default.Get(DataProvider.CloudEnabledKey, false);
        builder.Services.AddSingleton(new DataProvider(cloudEnabled));
        builder.Services.AddSingleton(Preferences.Default);
        builder.Services.AddSingleton(SecureStorage.Default);
        builder.Services.AddSingleton<LocalFoodStore>();
        if (cloudEnabled)
        {
            builder.Services.AddSingleton(_ => SupabaseConfiguration.Parse(url, key));
            builder.Services.AddSingleton(new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
            {
                Timeout = TimeSpan.FromSeconds(15)
            });
            builder.Services.AddSingleton<SupabaseSessionStorage>();
            builder.Services.AddSingleton(services => new SupabaseSessionService(
                services.GetRequiredService<SupabaseConfiguration>(),
                services.GetRequiredService<SupabaseSessionStorage>(),
                services.GetRequiredService<HttpClient>()));
            builder.Services.AddSingleton<NutritionOfflineStorage>();
            builder.Services.AddTransient<WeightStore>();
            builder.Services.AddSingleton<SupabaseNutritionStore>();
            builder.Services.AddSingleton<ITrainingImageCache>(services => new SupabaseTrainingImageCache(
                services.GetRequiredService<SupabaseConfiguration>(),
                services.GetRequiredService<SupabaseSessionService>(),
                services.GetRequiredService<HttpClient>(), FileSystem.CacheDirectory));
            builder.Services.AddSingleton<IFoodStore, SupabaseFoodStore>();
            builder.Services.AddSingleton<ITrainingStore, SupabaseTrainingStore>();
        }
        else
        {
            builder.Services.AddTransient(_ => new WeightStore(null));
            builder.Services.AddSingleton<IFoodStore>(services =>
                services.GetRequiredService<LocalFoodStore>());
            builder.Services.AddSingleton<ITrainingStore>(services =>
                services.GetRequiredService<TrainingSyncService>());
        }

        builder.Services.AddSingleton<DataSettingsPage>(services => new(
            services.GetRequiredService<DataProvider>(), services.GetRequiredService<IPreferences>(),
            () => services.GetService<SupabaseSessionService>(),
            () => services.GetService<SupabaseNutritionStore>()?.StartSynchronization()));

        builder.Services.AddSingleton<Service.SyncService>();
        builder.Services.AddSingleton<Service.TrainingSyncService>();
        builder.Services.AddSingleton(provider => new Service.OpenFoodFactsService());
        builder.Services.AddTransient<MainPage>();
        builder.Services.AddTransient<ViewModels.ServingCreationViewModel>();
        builder.Services.AddTransient<ServingCreationPage>();
        builder.Services.AddTransient<OfflineTrainingPage>();
        builder.Services.AddTransient<ViewModels.WeightProgressViewModel>();
        builder.Services.AddTransient<WeightProgressPage>();
        builder.Services.AddTransient<PcSyncPage>();
        App.RegisterUpdates(builder.Services);
        builder.Services.AddSingleton<HomePage>();
        return builder.Build();
    }

    /// <summary>
    /// Removes default Android field underlines while respecting explicit MAUI backgrounds.
    /// </summary>
    private static void ConfigureInputChrome()
    {
        EntryHandler.Mapper.AppendToMapping(nameof(IView.Background), (handler, view) =>
        {
            if (view.Background is null)
            {
                handler.PlatformView.Background = null;
            }
        });
        EditorHandler.Mapper.AppendToMapping(nameof(IView.Background), (handler, view) =>
        {
            if (view.Background is null)
            {
                handler.PlatformView.Background = null;
            }
        });
        PickerHandler.Mapper.AppendToMapping(nameof(IView.Background), (handler, view) =>
        {
            if (view.Background is null)
            {
                handler.PlatformView.Background = null;
            }
        });
        DatePickerHandler.Mapper.AppendToMapping(nameof(IView.Background), (handler, view) =>
        {
            if (view.Background is null)
            {
                handler.PlatformView.Background = null;
            }
        });
    }
}
