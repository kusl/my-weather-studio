# Weather.Api

The HTTP edge: a thin **ASP.NET Core Minimal API**. It validates incoming
coordinates and delegates everything else to
[`IWeatherService`](../Weather.Core/README.md). Caching, resilience, and
background warming are implementation details it knows nothing about.

## Endpoints

### `GET /`

A small service index (`ServiceIndexResponse`) with links to the forecast
endpoints, plus `openapi` and `health` in Development. It exists so the API's
base URL — the link the Aspire dashboard shows — answers `200` instead of `404`.

The forecast endpoints live under `/api/forecast` and take `latitude` and
`longitude` query parameters.

### `GET /api/forecast?latitude={lat}&longitude={lon}`

The forecast for the grid cell containing the coordinate.

- `200 OK` — a `ForecastResponse` (grid id/x/y, generated/updated timestamps,
  and the list of periods).
- `400 Bad Request` — coordinate out of range, as a `ProblemDetails`.
- `404 Not Found` — NWS has no grid for that coordinate, as a `ProblemDetails`.
- `503 Service Unavailable` — NWS could not be reached and nothing usable was
  cached; the `ProblemDetails.detail` carries the upstream reason (status code
  or transport error).

### `GET /api/forecast/neighborhood?latitude={lat}&longitude={lon}`

The primary cell plus any **already-warm** adjacent cells. It returns
immediately and never blocks to fetch neighbours — they appear only if the
background warmer has already fetched them.

- `200 OK` — a `NeighborhoodResponse` (the query coordinate, the primary
  forecast, and zero-or-more neighbour forecasts).
- `400` / `404` / `503` as above.

## Request/response shape

The wire contract is decoupled from the domain model. `ForecastResponse`,
`ForecastPeriodResponse`, and `NeighborhoodResponse` (in `Contracts/`) are plain
records with `FromDomain(...)` mappers, so the public API and the internal
`Forecast` can evolve independently. Coordinate validation uses
`GeoCoordinate.IsValid` at the edge; invalid input returns RFC-7807
`ProblemDetails` via `TypedResults.Problem`. The endpoints switch over the
closed `ForecastLookupResult` / `NeighborhoodLookupResult` hierarchies, so "not
covered" and "upstream unavailable" can never collapse into the same status.

## How it's wired (`Program.cs`)

```csharp
builder.AddServiceDefaults();
builder.Services.AddProblemDetails();
builder.Services.AddOpenApi();
builder.Services.AddWeatherInfrastructure(builder.Configuration);
builder.Services.ConfigureOpenTelemetryMeterProvider(static m => m.AddMeter(WeatherTelemetry.MeterName));
builder.Services.ConfigureOpenTelemetryTracerProvider(static t => t.AddSource(WeatherTelemetry.ActivitySourceName));
```

The app's own meter and trace source are registered here rather than in
ServiceDefaults, so ServiceDefaults stays app-agnostic.

The pipeline uses `UseExceptionHandler` + `UseStatusCodePages` (so failures come
back as `ProblemDetails`), maps the default health endpoints, exposes an OpenAPI
document at `/openapi/v1.json` in Development, and maps the service index and
the forecast endpoints.

Since .NET 10 the top-level `Program` class is generated as public, so the test
project drives it with `WebApplicationFactory<Program>` without a hand-written
`public partial class Program;`.

## Running

`Properties/launchSettings.json` binds `http://0.0.0.0:5180`, so
`dotnet run --project src/Weather.Api` is reachable from other devices on the
network. Under Aspire the port comes from the same profile.

The SQLite cache defaults to `Data Source=weather-cache.db` relative to the
working directory (the project directory under `dotnet run` and Aspire). Change
it with `Cache:ConnectionString`.

## Observability

Because of `AddServiceDefaults()` plus the meter/source registration above, the
API emits ASP.NET Core, `HttpClient`, and runtime (`System.Runtime`) metrics **and** the app's cache
hit/miss and NWS latency/throttling signals over OTLP — visible in the Aspire
dashboard when run under the [AppHost](../Weather.AppHost/README.md). See
[`docs/ARCHITECTURE.md`](../../docs/ARCHITECTURE.md#decision-3--observability).

## Tested by

[`Weather.Api.Tests`](../../tests/Weather.Api.Tests/) — the endpoints end-to-end
via `WebApplicationFactory<Program>`, with the NWS client replaced by a fake and
the cache pointed at a throwaway temp database, asserting the `200` / `400` /
`404` / `503` behaviours, the root index, and the response shape.
