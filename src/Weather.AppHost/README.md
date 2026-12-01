# Weather.AppHost

The [Aspire](https://aspire.dev/) orchestrator. It launches the API and the
Blazor dashboard together, wires service discovery between them, and opens the
Aspire dashboard for logs, traces and metrics.

## Run it

Install the Aspire CLI once (`curl -sSL https://aspire.dev/install.sh | bash`),
then either:

```bash
cd src/Weather.AppHost && aspire run
```

or, from the repository root:

```bash
dotnet run --project src/Weather.AppHost
```

That starts:

- **api** — the ASP.NET Core Weather API.
- **web** — the Blazor dashboard, with a reference to `api`.

## How the wiring works

```csharp
var api = builder.AddDotnetProject("api", "../Weather.Api/Weather.Api.csproj")
    .WithHttpHealthCheck("/health");

var web = builder.AddDotnetProject("web", "../Weather.Web/Weather.Web.csproj")
    .WithReference(api)
    .WaitFor(api)
    .WithHttpHealthCheck("/health")
    .WithExternalHttpEndpoints();

if (tunnel.Enabled)
{
    builder.AddCloudflareQuickTunnel("tunnel", web, tunnel);
}
```

- This is the Aspire 17 project model. The AppHost uses plain
  `Microsoft.NET.Sdk` with explicit `Aspire.Hosting.AppHost` and
  `Aspire.Hosting.Dotnet` packages (the old `Aspire.AppHost.Sdk` is obsolete,
  `ASPIRE012`), and services are added by path (relative to this directory), so
  there are no `ProjectReference`s and no generated `Projects.*` types.
- `AddDotnetProject` builds each service itself when it starts.
- `.WithReference(api)` injects `services__api__http__0` into the web app, which
  its `https+http://api` client resolves through service discovery. The value
  overrides the standalone default in the web app's
  `appsettings.Development.json`.
- `.WithHttpHealthCheck("/health")` gives both services a real readiness
  signal, so `.WaitFor(api)` holds the web app until the API answers its health
  endpoint rather than merely until its process starts (which is all a
  capability-less Visual Studio session would otherwise wait for).

The dashboard and orchestrator (DCP) come from the Aspire CLI bundle. When the
CLI isn't installed, the build obtains the bundle through the SDK's `dnx`.

## Cloudflare quick tunnel

`CloudflareQuickTunnelExtensions.AddCloudflareQuickTunnel` adds an executable
resource that runs

```text
cloudflared tunnel --no-autoupdate --metrics 127.0.0.1:<MetricsPort> --url <web http endpoint>
```

after the web app is healthy. It is excluded from the publish manifest and is
off unless configured (`QuickTunnelOptions`, section `Tunnel`):

| Setting | Default | Meaning |
| --- | --- | --- |
| `Tunnel:Enabled` | `false` | Start the tunnel resource |
| `Tunnel:Command` | `cloudflared` | Executable name or path |
| `Tunnel:MetricsPort` | `20241` | Local metrics port; `GET /quicktunnel` returns the public hostname |

[`run.sh`](../../run.sh) sets `Tunnel__Enabled=true` and reads the hostname from
the metrics endpoint. To use it without the script:

```bash
Tunnel__Enabled=true dotnet run --project src/Weather.AppHost
```

The public URL also appears in the **tunnel** resource's console log. Only the
web app is tunnelled; the API and the Aspire dashboard stay on `localhost`.

## Profiles

`Properties/launchSettings.json` has a single `http` profile with the dashboard
on `http://localhost:15080` and `ASPIRE_ALLOW_UNSECURED_TRANSPORT=true`, so no
developer certificate is needed. Aspire proxies service endpoints on
`localhost`; for access from other devices use the quick tunnel above or run the
API and web projects directly (see the [root README](../../README.md#run-it)).

## Observability

Both services call `AddServiceDefaults()` from
[`Weather.ServiceDefaults`](../Weather.ServiceDefaults/README.md), which exports
OpenTelemetry over OTLP. Under this host, that telemetry flows into the Aspire
dashboard with no extra configuration.
