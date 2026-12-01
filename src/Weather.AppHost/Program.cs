using Aspire.Hosting;
using Microsoft.Extensions.Configuration;
using Weather.AppHost;

var builder = DistributedApplication.CreateBuilder(args);

var api = builder.AddDotnetProject("api", "../Weather.Api/Weather.Api.csproj")
    .WithHttpHealthCheck("/health");

var web = builder.AddDotnetProject("web", "../Weather.Web/Weather.Web.csproj")
    .WithReference(api)
    .WaitFor(api)
    .WithHttpHealthCheck("/health")
    .WithExternalHttpEndpoints();

var tunnel = builder.Configuration.GetSection(QuickTunnelOptions.SectionName).Get<QuickTunnelOptions>() ?? new QuickTunnelOptions();
if (tunnel.Enabled)
{
    builder.AddCloudflareQuickTunnel("tunnel", web, tunnel);
}

builder.Build().Run();
