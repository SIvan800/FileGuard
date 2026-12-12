using FileGuard.Cli.Hosting;
using FileGuard.Core.Interfaces;
using FileGuard.Core.Services;
using FileGuard.Core.Settings;
using FileGuard.Infrastructure.FileSystem;
using FileGuard.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;

namespace FileGuard.Cli.Composition;

/// <summary>
/// The one place where FileGuard's components are connected to each other (the "composition root").
/// Components never create their own helpers; each one only declares what it needs, for example "something that can list files",
/// and this file decides which real class provides it. That is dependency injection (DI): the .NET host reads these
/// registrations and builds every object with the right helpers already in place.
/// The payoff is that Core stays free of disk code, tests can plug in fakes instead of the real classes,
/// and replacing a component later means changing a single line here.
/// </summary>
public static class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers all of FileGuard's components, using the given settings.
    /// Program.cs calls it when the program starts, and the integration tests call it to build the same program.
    /// </summary>
    public static IServiceCollection AddFileGuard(this IServiceCollection services, FileGuardSettings settings)
    {
        // Configuration and clock
        services.AddSingleton(settings);
        services.AddSingleton(TimeProvider.System);

        // Infrastructure: the real disk access behind the contracts defined in Core
        services.AddSingleton<IFileEnumerator, FileEnumerator>();
        services.AddSingleton<IFileContentReader, FileContentReader>();
        services.AddSingleton<IBaselineStore>(_ => new JsonBaselineStore(settings.BaselineDirectory));
        services.AddSingleton<IDirectoryPermissionsValidator, DirectoryPermissionsValidator>();

        // Logic and startup sequence
        services.AddSingleton<ICreateBaselineService, CreateBaselineService>();
        services.AddSingleton<StartupRunner>();

        return services;
    }
}
