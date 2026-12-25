using Aml.Infra.PartiesAndLists.Persistence;
using Aml.Infra.PartiesAndLists.Txt;
using Aml.Services.PartiesAndLists;
using Aml.Services.Ports;

namespace Aml.Api.PartiesAndLists;

internal static class ListsConfiguration
{
    public static void AddLists(this IServiceCollection services)
    {
        services.AddSingleton<IListStore, ListStore>();
        services.AddSingleton<IProfileExports, ProfileExportReader>();
        services.AddSingleton<ListService>();
        services.AddExceptionHandler<ListChangingProblemHandler>();
    }
}
