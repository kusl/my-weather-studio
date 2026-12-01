using Microsoft.AspNetCore.Http.HttpResults;
using Weather.Api.Contracts;
using Weather.Core.Abstractions;
using Weather.Core.Models;

namespace Weather.Api.Endpoints;

public static class WeatherEndpoints
{
    public static IEndpointRouteBuilder MapWeatherEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/forecast").WithTags("Forecast");

        group.MapGet("/", GetForecastAsync)
            .WithName("GetForecast")
            .WithSummary("Forecast for the grid cell containing a coordinate.")
            .WithDescription("Resolves the coordinate to an NWS grid cell and returns its forecast, served from cache when fresh.")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        group.MapGet("/neighborhood", GetNeighborhoodForecastAsync)
            .WithName("GetNeighborhoodForecast")
            .WithSummary("Forecast for a coordinate plus any already-warm adjacent cells.")
            .WithDescription("Returns the primary cell immediately and includes neighbouring cells only if they were already warmed in the background.")
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        return endpoints;
    }

    private static async Task<Results<Ok<ForecastResponse>, ProblemHttpResult>> GetForecastAsync(
        double latitude,
        double longitude,
        IWeatherService weatherService,
        CancellationToken cancellationToken)
    {
        if (!GeoCoordinate.IsValid(latitude, longitude))
        {
            return InvalidCoordinates();
        }

        var result = await weatherService.GetForecastAsync(new GeoCoordinate(latitude, longitude), cancellationToken);
        return result switch
        {
            ForecastLookupResult.Found found => TypedResults.Ok(ForecastResponse.FromDomain(found.Forecast)),
            ForecastLookupResult.Unavailable unavailable => UpstreamUnavailable(unavailable.Reason),
            _ => NotCovered(),
        };
    }

    private static async Task<Results<Ok<NeighborhoodResponse>, ProblemHttpResult>> GetNeighborhoodForecastAsync(
        double latitude,
        double longitude,
        IWeatherService weatherService,
        CancellationToken cancellationToken)
    {
        if (!GeoCoordinate.IsValid(latitude, longitude))
        {
            return InvalidCoordinates();
        }

        var result = await weatherService.GetNeighborhoodForecastAsync(new GeoCoordinate(latitude, longitude), cancellationToken);
        return result switch
        {
            NeighborhoodLookupResult.Found found => TypedResults.Ok(NeighborhoodResponse.FromDomain(found.Neighborhood)),
            NeighborhoodLookupResult.Unavailable unavailable => UpstreamUnavailable(unavailable.Reason),
            _ => NotCovered(),
        };
    }

    private static ProblemHttpResult InvalidCoordinates() => TypedResults.Problem(
        title: "Invalid coordinates",
        detail: "Latitude must be between -90 and 90 and longitude between -180 and 180.",
        statusCode: StatusCodes.Status400BadRequest);

    private static ProblemHttpResult NotCovered() => TypedResults.Problem(
        title: "No forecast coverage",
        detail: "The National Weather Service has no forecast grid for this coordinate.",
        statusCode: StatusCodes.Status404NotFound);

    private static ProblemHttpResult UpstreamUnavailable(string reason) => TypedResults.Problem(
        title: "Forecast source unavailable",
        detail: reason,
        statusCode: StatusCodes.Status503ServiceUnavailable);
}
