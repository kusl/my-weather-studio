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

builder.AddDotnetProject("web", "../Weather.Web/Weather.Web.csproj")
    .WithReference(api)
    .WaitFor(api)
    .WithHttpHealthCheck("/health")
    .WithExternalHttpEndpoints();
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

## Visual Studio

Visual Studio launches the compiled AppHost directly, so the DCP and dashboard
locations must be embedded in the assembly at build time (the Aspire CLI passes
them at runtime instead). `DisableFastUpToDateCheck` in the project file makes
every F5 go through MSBuild so those paths are always refreshed. If an F5 still
reports a missing DCP `CliPath`/`DashboardPath`, rebuild the AppHost; see
[microsoft/aspire#22415](https://github.com/microsoft/aspire/issues/22415).

## Public access

The AppHost has no tunnel of its own. [`run.sh`](../../run.sh) starts
`cloudflared` next to it once the web app is healthy, so orchestration and
public exposure stay separate concerns and the dashboard is never exposed.

## Profiles

`Properties/launchSettings.json` has a single `http` profile with the dashboard
on `http://localhost:15080` and `ASPIRE_ALLOW_UNSECURED_TRANSPORT=true`, so no
developer certificate is needed. Aspire proxies service endpoints on
`localhost`; for access from other devices use `run.sh` or run the API and web
projects directly (see the [root README](../../README.md#run-it)).

## Observability

Both services call `AddServiceDefaults()` from
[`Weather.ServiceDefaults`](../Weather.ServiceDefaults/README.md), which exports
OpenTelemetry over OTLP. Under this host, that telemetry flows into the Aspire
dashboard with no extra configuration.
