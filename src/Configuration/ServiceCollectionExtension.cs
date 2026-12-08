using MomentumGroves.Data;
using MomentumGroves.Data.TrainingImages;
using MomentumGroves.Helper;
using MomentumGroves.Repositories;
using MomentumGroves.Service;

namespace MomentumGroves.Configuration;

public static class ServiceCollectionExtension
{
    /// <summary>
    /// Registers the application's MVC, persistence, asset and feature services.
    /// </summary>
    /// <param name="services">The collection to add application services to.</param>
    /// <returns>The collection containing the application registrations.</returns>
    public static IServiceCollection AddApplicationServices(this IServiceCollection services)
    {
        services.AddControllersWithViews();
        services.AddSingleton<JavaScriptModuleAssets>();
        services.AddMemoryCache();
        services.AddSingleton(service => new PersonalDatabase(
            Path.Combine(service.GetRequiredService<IWebHostEnvironment>().ContentRootPath, "src", "Data"),
            service.GetRequiredService<IConfiguration>().GetConnectionString("Supabase"),
            service.GetRequiredService<IConfiguration>().GetValue<bool>("MobileDataApi:Enabled"),
            allowImplicitSqliteCreation: false));
        services.AddHostedService<SupabaseBackupService>();
        services.AddSingleton<DatabaseInitializationService>();
        services.AddSingleton<AdminTechnicalStatusService>();
        services.AddScoped<MomentumGroves.Service.DrinkService>();
        services.AddScoped<MomentumGroves.Service.FoodService>();
        services.AddScoped<MomentumGroves.Service.MobileFoodSyncService>();
        services.AddScoped(service => new MobileFoodSyncRepository(
            service.GetRequiredService<PersonalDatabase>()));
        services.AddSingleton(service => new FoodLibraryService(
            service.GetRequiredService<PersonalDatabase>(),
            service.GetRequiredService<ILogger<FoodLibraryService>>()));
        services.AddSingleton(service => new MomentumDataService(
            service.GetRequiredService<PersonalDatabase>(),
            service.GetRequiredService<ILogger<MomentumDataService>>()));
        services.AddHttpClient<SupabaseTrainingImageStore>(client => client.Timeout = TimeSpan.FromSeconds(20))
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
        services.AddSingleton(service => new TrainingImageService(
            service.GetRequiredService<IWebHostEnvironment>(),
            service.GetRequiredService<PersonalDatabase>().UsesPostgres
                ? service.GetRequiredService<SupabaseTrainingImageStore>()
                : null));
        services.AddHttpClient<MomentumGroves.Service.FridaUpdateService>(client =>
        {
            client.Timeout = TimeSpan.FromMinutes(3);
            client.DefaultRequestHeaders.UserAgent.ParseAdd("MomentumGroves/1.0 (Frida dataset administration)");
        });
        services.AddHttpClient("openfoodfacts", client =>
        {
            client.Timeout = TimeSpan.FromSeconds(15);
            client.DefaultRequestHeaders.UserAgent.ParseAdd(
                "MomentumGroves/0.1 (personal nutrition diary; contact: local development)");
        });
        services.AddHttpClient();

        return services;
    }
}
