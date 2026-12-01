using Aspire.Hosting;

var builder = DistributedApplication.CreateBuilder(args);

var api = builder.AddDotnetProject("api", "../Weather.Api/Weather.Api.csproj")
    .WithHttpHealthCheck("/health");

builder.AddDotnetProject("web", "../Weather.Web/Weather.Web.csproj")
    .WithReference(api)
    .WaitFor(api)
    .WithHttpHealthCheck("/health")
    .WithExternalHttpEndpoints();

builder.Build().Run();
