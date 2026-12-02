using CtrfHub.Web.Services;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Services;

namespace CtrfHub.Web;

public static class WebServiceCollectionExtensions
{
    public static IServiceCollection AddCtrfHubWeb(this IServiceCollection services, long maxUploadBytes)
    {
        services.AddRazorComponents().AddInteractiveServerComponents();
        services.AddMudServices(o =>
        {
            o.SnackbarConfiguration.PositionClass = Defaults.Classes.Position.BottomRight;
            o.SnackbarConfiguration.VisibleStateDuration = 4000;
        });
        services.AddScoped<AppServices>();
        services.AddSingleton(new UploadLimits(maxUploadBytes));
        return services;
    }
}

public sealed record UploadLimits(long MaxBytes);
