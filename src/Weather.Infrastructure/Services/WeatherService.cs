using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Weather.Core.Abstractions;
using Weather.Core.Models;
using Weather.Core.Telemetry;
using Weather.Infrastructure.Logging;
using Weather.Infrastructure.Nws;

namespace Weather.Infrastructure.Services;

internal sealed class WeatherService(
    IPointMetadataCache metadataCache,
    IForecastCache forecastCache,
    INwsApiClient nwsClient,
    INeighborhoodWarmer warmer,
    WeatherTelemetry telemetry,
    TimeProvider timeProvider,
    IOptions<NwsClientOptions> options,
    ILogger<WeatherService> logger) : IWeatherService
{
    private const string MetadataCacheName = "metadata";
    private const string ForecastCacheName = "forecast";
    private const string NotModifiedWithoutCopy = "NWS reported the forecast as not modified, but no cached copy exists.";

    private readonly NwsClientOptions _options = options.Value;

    public async Task<ForecastLookupResult> GetForecastAsync(GeoCoordinate coordinate, CancellationToken cancellationToken = default)
    {
        var metadata = await ResolveMetadataAsync(coordinate.Rounded(), cancellationToken);
        if (metadata is not PointLookupResult.Found { Metadata: var point })
        {
            return metadata is PointLookupResult.Unavailable unavailable
                ? new ForecastLookupResult.Unavailable(unavailable.Reason)
                : new ForecastLookupResult.NotCovered();
        }

        var forecast = await LookupForecastAsync(point.Grid, cancellationToken);
        if (forecast is ForecastLookupResult.Found)
        {
            warmer.RequestWarming(point.Grid);
        }

        return forecast;
    }

    public async Task<NeighborhoodLookupResult> GetNeighborhoodForecastAsync(GeoCoordinate coordinate, CancellationToken cancellationToken = default)
    {
        var rounded = coordinate.Rounded();
        var metadata = await ResolveMetadataAsync(rounded, cancellationToken);
        if (metadata is not PointLookupResult.Found { Metadata: var point })
        {
            return metadata is PointLookupResult.Unavailable unavailable
                ? new NeighborhoodLookupResult.Unavailable(unavailable.Reason)
                : new NeighborhoodLookupResult.NotCovered();
        }

        var lookup = await LookupForecastAsync(point.Grid, cancellationToken);
        if (lookup is not ForecastLookupResult.Found { Forecast: var primary })
        {
            return lookup is ForecastLookupResult.Unavailable unavailable
                ? new NeighborhoodLookupResult.Unavailable(unavailable.Reason)
                : new NeighborhoodLookupResult.NotCovered();
        }

        warmer.RequestWarming(point.Grid);

        var now = timeProvider.GetUtcNow();
        List<Forecast> neighbors = [];
        foreach (var cell in GridNeighborhood.Surrounding(point.Grid))
        {
            if (await forecastCache.GetAsync(cell, cancellationToken) is { } cached && cached.IsFresh(now))
            {
                neighbors.Add(cached.Forecast);
            }
        }

        return new NeighborhoodLookupResult.Found(new NeighborhoodForecast(rounded, primary, neighbors));
    }

    public async Task<Forecast?> GetForecastByGridAsync(GridPoint grid, CancellationToken cancellationToken = default) =>
        await LookupForecastAsync(grid, cancellationToken) is ForecastLookupResult.Found found ? found.Forecast : null;

    private async Task<ForecastLookupResult> LookupForecastAsync(GridPoint grid, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var cached = await forecastCache.GetAsync(grid, cancellationToken);
        if (cached is not null && cached.IsFresh(now))
        {
            telemetry.RecordCacheHit(ForecastCacheName);
            return new ForecastLookupResult.Found(cached.Forecast);
        }

        telemetry.RecordCacheMiss(ForecastCacheName);

        switch (await nwsClient.GetForecastAsync(grid, cached?.ETag, cancellationToken))
        {
            case ForecastFetchResult.Fetched fetched:
                await forecastCache.UpsertAsync(
                    new CachedForecast(fetched.Forecast, fetched.ETag, now, ComputeExpiry(now, fetched.MaxAge)),
                    cancellationToken);
                return new ForecastLookupResult.Found(fetched.Forecast);

            case ForecastFetchResult.NotModified notModified when cached is not null:
                await forecastCache.UpsertAsync(
                    cached with
                    {
                        ETag = notModified.ETag ?? cached.ETag,
                        RetrievedAtUtc = now,
                        ExpiresAtUtc = ComputeExpiry(now, notModified.MaxAge),
                    },
                    cancellationToken);
                return new ForecastLookupResult.Found(cached.Forecast);

            case ForecastFetchResult.Unavailable when cached is not null:
                logger.ServingStaleForecast(grid);
                return new ForecastLookupResult.Found(cached.Forecast);

            case ForecastFetchResult.NotFound:
                return new ForecastLookupResult.NotCovered();

            case ForecastFetchResult.Unavailable unavailable:
                return new ForecastLookupResult.Unavailable(unavailable.Reason ?? "The National Weather Service is unavailable.");

            default:
                return new ForecastLookupResult.Unavailable(NotModifiedWithoutCopy);
        }
    }

    private async Task<PointLookupResult> ResolveMetadataAsync(GeoCoordinate coordinate, CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var cached = await metadataCache.GetAsync(coordinate, cancellationToken);
        if (cached is not null && cached.IsFresh(now))
        {
            telemetry.RecordCacheHit(MetadataCacheName);
            return new PointLookupResult.Found(cached.Metadata);
        }

        telemetry.RecordCacheMiss(MetadataCacheName);

        var fetched = await nwsClient.GetPointMetadataAsync(coordinate, cancellationToken);
        if (fetched is PointLookupResult.Found found)
        {
            await metadataCache.UpsertAsync(new CachedPointMetadata(found.Metadata, now, now + _options.PointMetadataTtl), cancellationToken);
            return found;
        }

        if (cached is not null)
        {
            logger.ServingStaleMetadata(coordinate);
            return new PointLookupResult.Found(cached.Metadata);
        }

        return fetched;
    }

    private DateTimeOffset ComputeExpiry(DateTimeOffset now, TimeSpan? maxAge)
    {
        var ttl = maxAge is { } value && value > TimeSpan.Zero ? value : _options.DefaultForecastTtl;
        return now + (ttl > _options.MaxForecastTtl ? _options.MaxForecastTtl : ttl);
    }
}
