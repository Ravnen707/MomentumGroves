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

    /// <summary>Retains the section shell behind mandatory updates and checks for updates on launch and resume.</summary>
    /// <param name="homePage">The normal navigation root for installation notices.</param>
    /// <returns>The window guarded by production update state.</returns>
    private Window CreateNavigationWindow(HomePage homePage)
    {
        var updates = _services.GetRequiredService<ViewModels.UpdateViewModel>();
        var window = CreateSyncWindow(homePage);
        Action enforceUpdate = () => ApplyUpdateRequirement(window, homePage, updates.Required);
        enforceUpdate();
        updates.Changed += enforceUpdate;
        window.Destroying += (_, _) => updates.Changed -= enforceUpdate;
        window.Resumed += (_, _) =>
        {
            updates.Resume();
            _ = updates.CheckAutomaticallyAsync();
        };
        window.Activated += async (_, _) => await StartUpdatesAsync(homePage, updates);
        return window;
    }

    /// <summary>Switches between the retained shell and the mandatory update screen.</summary>
    /// <param name="window">The production window.</param>
    /// <param name="homePage">The retained section shell.</param>
    /// <param name="required">Whether a mandatory update blocks normal navigation.</param>
    private void ApplyUpdateRequirement(Window window, HomePage homePage, bool required)
    {
        if (required && window.Page == homePage)
        {
            window.Page = NutritionLayout.Navigation(_services.GetRequiredService<UpdatesPage>());
        }
        else if (!required && window.Page != homePage)
        {
            window.Page = homePage;
        }
    }

    /// <summary>Starts automatic checks and displays any installation notice on first activation.</summary>
    /// <param name="homePage">The host for installation notices.</param>
    /// <param name="updates">The shared update state.</param>
    /// <returns>The installation notice task.</returns>
    private async Task StartUpdatesAsync(HomePage homePage, ViewModels.UpdateViewModel updates)
    {
        if (_updatesStarted)
        {
            return;
        }
        _updatesStarted = true;
        var notice = updates.Start();
        _ = updates.CheckAutomaticallyAsync();
        if (notice != null)
        {
            await homePage.DisplayAlert("Application Updates", notice, "OK");
        }
    }

    private bool _updatesStarted;
}
