using Microsoft.Extensions.DependencyInjection;
using MomentumGroves.Mobile.Views;

namespace MomentumGroves.Mobile;

public partial class App
{
    /// <summary>Registers only the informational update page in Debug builds.</summary>
    /// <param name="services">The application service collection.</param>
    public static void RegisterUpdates(IServiceCollection services)
    {
        services.AddTransient<UpdatesPage>();
    }

    /// <summary>Opens the section shell without reading or changing stored update state.</summary>
    /// <param name="homePage">The primary application sections.</param>
    /// <returns>The development window.</returns>
    private Window CreateNavigationWindow(HomePage homePage)
    {
        return CreateSyncWindow(homePage);
    }
}
