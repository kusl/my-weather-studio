using Weather.Core.Abstractions;
using Weather.Core.Models;

namespace Weather.Api.Tests.Fakes;

internal sealed class FakeNwsApiClient : INwsApiClient
{
    public const string OutageReason = "NWS points returned HTTP 503 (ServiceUnavailable).";

    public Task<PointLookupResult> GetPointMetadataAsync(GeoCoordinate coordinate, CancellationToken cancellationToken = default)
    {
        if (IsAt(coordinate, 0, 0))
        {
            return Task.FromResult<PointLookupResult>(new PointLookupResult.NotCovered());
        }

        if (IsAt(coordinate, 1, 1))
        {
            return Task.FromResult<PointLookupResult>(new PointLookupResult.Unavailable(OutageReason));
        }

        return Task.FromResult<PointLookupResult>(new PointLookupResult.Found(new PointMetadata(
            Query: coordinate,
            Grid: new GridPoint("AKQ", 83, 61),
            ForecastUrl: "https://api.weather.gov/gridpoints/AKQ/83,61/forecast",
            ForecastHourlyUrl: "https://api.weather.gov/gridpoints/AKQ/83,61/forecast/hourly",
            City: "Bethel Manor",
            State: "VA",
            TimeZone: "America/New_York",
            RadarStation: "KAKQ")));
    }

    public Task<ForecastFetchResult> GetForecastAsync(GridPoint grid, string? etag = null, CancellationToken cancellationToken = default)
    {
        var now = DateTimeOffset.UtcNow;
        var forecast = new Forecast(grid, now, now,
        [
            new ForecastPeriod(1, "This Afternoon", now, now.AddHours(4), true, 90, "F", 3,
                "5 to 12 mph", "S", "Sunny", "Sunny, with a high near 90.", "icon-day"),
            new ForecastPeriod(2, "Tonight", now.AddHours(4), now.AddHours(16), false, 74, "F", null,
                "12 mph", "S", "Mostly Clear", "Mostly clear, with a low around 74.", "icon-night"),
        ]);

        return Task.FromResult<ForecastFetchResult>(new ForecastFetchResult.Fetched(forecast, "\"e\"", TimeSpan.FromMinutes(30)));
    }

    private static bool IsAt(GeoCoordinate coordinate, double latitude, double longitude) =>
        Math.Abs(coordinate.Latitude - latitude) < 0.001 && Math.Abs(coordinate.Longitude - longitude) < 0.001;
}
