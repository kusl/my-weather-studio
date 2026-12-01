using Weather.Core.Models;

namespace Weather.Core.Abstractions;

public interface IWeatherService
{
    Task<ForecastLookupResult> GetForecastAsync(GeoCoordinate coordinate, CancellationToken cancellationToken = default);

    Task<NeighborhoodLookupResult> GetNeighborhoodForecastAsync(GeoCoordinate coordinate, CancellationToken cancellationToken = default);

    Task<Forecast?> GetForecastByGridAsync(GridPoint grid, CancellationToken cancellationToken = default);
}
