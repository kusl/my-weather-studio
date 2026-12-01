using Microsoft.AspNetCore.Http.HttpResults;
using Weather.Api.Contracts;

namespace Weather.Api.Endpoints;

public static class ServiceIndexEndpoints
{
    private const string ServiceName = "Weather API";
    private const string SampleQuery = "?latitude=37.0879&longitude=-76.4505";

    public static IEndpointRouteBuilder MapServiceIndex(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/", GetIndex)
            .WithName("GetServiceIndex")
            .ExcludeFromDescription();

        return endpoints;
    }

    private static Ok<ServiceIndexResponse> GetIndex(IHostEnvironment environment)
    {
        var links = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["forecast"] = "/api/forecast" + SampleQuery,
            ["neighborhood"] = "/api/forecast/neighborhood" + SampleQuery,
        };

        if (environment.IsDevelopment())
        {
            links["openapi"] = "/openapi/v1.json";
            links["health"] = "/health";
        }

        return TypedResults.Ok(new ServiceIndexResponse(ServiceName, links));
    }
}
