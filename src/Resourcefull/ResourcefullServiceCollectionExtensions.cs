using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Resourcefull.Providers;

namespace Resourcefull;

/// <summary>
/// Registers Resourcefull with an application's services.
/// </summary>
public static class ResourcefullServiceCollectionExtensions
{
    /// <summary>
    /// Adds Resourcefull: <see cref="IResourceServiceClient"/> as a scoped service, configured by
    /// <paramref name="configure"/>, which must choose exactly one storage provider. To add more stores beside it, use
    /// <see cref="AddKeyedResourcefull"/>.
    /// </summary>
    /// <param name="services">The application's service collection.</param>
    /// <param name="configure">A callback to configure <see cref="ResourcefullOptionsBuilder"/>.</param>
    /// <returns><paramref name="services"/>, for chaining.</returns>
    /// <exception cref="InvalidOperationException">
    /// <paramref name="configure"/> configures no provider, or more than one, or Resourcefull is already added.
    /// </exception>
    public static IServiceCollection AddResourcefull(this IServiceCollection services, Action<ResourcefullOptionsBuilder> configure)
        => AddStore(services, null, configure);

    /// <summary>
    /// Adds a store named <paramref name="storeName"/>, with its own provider and settings, beside any others: for example,
    /// hot and archive storage, or a database for each tenant. Resolve its <see cref="IResourceServiceClient"/> as a
    /// keyed service, such as with <c>[FromKeyedServices("archive")]</c>.
    /// </summary>
    /// <param name="services">The application's service collection.</param>
    /// <param name="storeName">The store's name, its service key.</param>
    /// <param name="configure">A callback to configure <see cref="ResourcefullOptionsBuilder"/>.</param>
    /// <returns><paramref name="services"/>, for chaining.</returns>
    /// <exception cref="ArgumentException"><paramref name="storeName"/> is null, empty or white space.</exception>
    /// <exception cref="InvalidOperationException">
    /// <paramref name="configure"/> configures no provider, or more than one, or a store with this name is already added.
    /// </exception>
    public static IServiceCollection AddKeyedResourcefull(this IServiceCollection services, string storeName,
        Action<ResourcefullOptionsBuilder> configure)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(storeName);
        return AddStore(services, storeName, configure);
    }

    /// <summary>
    /// Removes what <see cref="AddResourcefull"/> or <see cref="AddKeyedResourcefull"/> registered for a store, so that it
    /// can be added again with other settings or another provider, as a test host does to replace the application's
    /// store. Other stores are left alone. If there's no such store, it does nothing.
    /// </summary>
    /// <remarks>
    /// Registrations made separately, such as <c>AddResourcefullLinks</c> and <c>AddResourcefullCheck</c>, aren't
    /// removed, and use whichever store replaces the removed one. Everything a provider registered while the store was
    /// added is removed with it, so a custom provider should register its services under the store's name, not share them
    /// with <c>TryAdd</c>.
    /// </remarks>
    /// <param name="services">The application's service collection.</param>
    /// <param name="storeName">The store's name, or <see langword="null"/> for the store added with <see cref="AddResourcefull"/>.</param>
    /// <returns><paramref name="services"/>, for chaining.</returns>
    public static IServiceCollection RemoveResourcefull(this IServiceCollection services, string? storeName = null)
    {
        ServiceDescriptor? recorded = services.FirstOrDefault(d => d.ServiceType == typeof(StoreRegistrations)
            && ((StoreRegistrations)d.ImplementationInstance!).StoreName == storeName);
        if (recorded is null) return services;

        foreach (ServiceDescriptor descriptor in ((StoreRegistrations)recorded.ImplementationInstance!).Descriptors)
            services.Remove(descriptor);
        services.Remove(recorded);
        return services;
    }

    private static IServiceCollection AddStore(IServiceCollection services, string? name, Action<ResourcefullOptionsBuilder> configure)
    {
        // A second call would replace some of the first one's settings and keep the rest.
        if (services.Any(d => d.ServiceType == typeof(IResourceServiceClient) && Equals(d.ServiceKey, name)))
        {
            throw new InvalidOperationException(name is null
                ? "Resourcefull is already added. Add other stores with AddKeyedResourcefull."
                : $"A Resourcefull store named '{name}' is already added.");
        }

        var builder = new ResourcefullOptionsBuilder(services, name);
        services.AddOptions();
        var earlier = new HashSet<ServiceDescriptor>(services);
        if (name is not null) services.Configure<ResourcefullOptions>(name, options => options.StoreName = name);
        services.Add(new ServiceDescriptor(typeof(IResourceServiceClient), name, (provider, _) =>
        {
            ResourcefullOptions options = provider.GetRequiredService<IOptionsMonitor<ResourcefullOptions>>().Get(builder.OptionsName);
            ResourceRepository repository = provider.GetRequiredStoreService<ResourceRepository>(name);
            return new ResourceServiceClient(repository, Options.Create(options), provider.GetStoreService<IResourceUriProvider>(name),
                provider.GetService<ILogger<ResourceContainerClient>>(), provider.GetStoreService<ContainerPolicies>(name),
                provider.GetStoreService<IResourceCleanupHandler>(name), provider.GetService<TimeProvider>(),
                provider.GetStoreService<ExpirySettings>(name), provider.GetStoreService<IResourceUploadInspector>(name));
        }, ServiceLifetime.Scoped));
        configure.Invoke(builder);

        if (!builder.ProviderConfigured)
        {
            throw new InvalidOperationException("No provider configured.");
        }
        builder.ThrowIfInconsistent();

        services.AddSingleton(new StoreRegistrations(name, [.. services.Where(d => !earlier.Contains(d))]));
        return services;
    }

    /// <summary>What adding a store registered, for <see cref="RemoveResourcefull"/>.</summary>
    private sealed record StoreRegistrations(string? StoreName, IReadOnlyList<ServiceDescriptor> Descriptors);
}