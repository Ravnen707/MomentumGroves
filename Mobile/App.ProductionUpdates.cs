using Microsoft.Extensions.DependencyInjection;
using MomentumGroves.Mobile.Service;
using MomentumGroves.Mobile.Views;
using MomentumGroves.Mobile.Views.Nutrition;

namespace MomentumGroves.Mobile;

public partial class App
{
    /// <summary>Registers the production feed, verified downloads and shared mandatory update state.</summary>
    /// <param name="services">The application service collection.</param>
    public static void RegisterUpdates(IServiceCollection services)
    {
        services.AddSingleton<GitHubUpdateSource>();
        services.AddSingleton<UpdateService>();
        services.AddSingleton<ViewModels.UpdateViewModel>();
        services.AddTransient<UpdatesPage>();
    }

    /// <summary>Restores mandatory navigation before activation and checks for updates on launch and resume.</summary>
    /// <param name="homePage">The normal navigation root for installation notices.</param>
    /// <returns>The window guarded by production update state.</returns>
    private Window CreateNavigationWindow(HomePage homePage)
    {
        var updates = _services.GetRequiredService<ViewModels.UpdateViewModel>();
        var navigation = NutritionLayout.Navigation(homePage);
        var window = CreateSyncWindow(navigation);
        Action enforceUpdate = () =>
        {
            if (updates.Required && window.Page == navigation)
            {
                window.Page = NutritionLayout.Navigation(_services.GetRequiredService<UpdatesPage>());
            }
            else if (!updates.Required && window.Page != navigation)
            {
                window.Page = navigation;
            }
        };
        enforceUpdate();
        updates.Changed += enforceUpdate;
        window.Destroying += (_, _) => updates.Changed -= enforceUpdate;
        window.Resumed += (_, _) =>
        {
            updates.Resume();
            _ = updates.CheckAutomaticallyAsync();
        };
        window.Activated += async (_, _) =>
        {
            if (!_updatesStarted)
            {
                _updatesStarted = true;
                var notice = updates.Start();
                _ = updates.CheckAutomaticallyAsync();
                if (notice != null)
                {
                    await homePage.DisplayAlert("Application Updates", notice, "OK");
                }
            }
        };
        return window;
    }

    private bool _updatesStarted;
}
