using System.Globalization;
using Aspire.Hosting;
using Aspire.Hosting.ApplicationModel;

namespace Weather.AppHost;

public static class CloudflareQuickTunnelExtensions
{
    public static IResourceBuilder<ExecutableResource> AddCloudflareQuickTunnel(
        this IDistributedApplicationBuilder builder,
        string name,
        IResourceBuilder<IResourceWithEndpoints> target,
        QuickTunnelOptions options)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(options);

        var metricsAddress = string.Create(CultureInfo.InvariantCulture, $"127.0.0.1:{options.MetricsPort}");

        return builder.AddExecutable(name, options.Command, builder.AppHostDirectory)
            .WithArgs("tunnel", "--no-autoupdate", "--metrics", metricsAddress, "--url", target.GetEndpoint("http"))
            .WaitFor(target)
            .ExcludeFromManifest();
    }
}
