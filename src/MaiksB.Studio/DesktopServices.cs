using Microsoft.Extensions.DependencyInjection;
using MaiksB.Studio.ViewModels;

namespace MaiksB.Studio;

/// <summary>Builds the small application service graph.</summary>
public static class DesktopServices
{
    /// <summary>Creates the disposable root provider for one application lifetime.</summary>
    /// <returns>A provider containing the desktop window and its view model.</returns>
    public static ServiceProvider CreateProvider()
    {
        var services = new ServiceCollection();
        services.AddTransient<WorkspaceViewModel>();
        services.AddTransient<MainWindow>();
        return services.BuildServiceProvider(validateScopes: true);
    }
}
