using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Weather.Web.Services;

public sealed class WeatherApiClient(HttpClient httpClient) : IWeatherApiClient
{
    public Task<ForecastDto?> GetForecastAsync(double latitude, double longitude, CancellationToken cancellationToken = default) =>
        GetOrDefaultAsync<ForecastDto>("/api/forecast", latitude, longitude, cancellationToken);

    public Task<NeighborhoodDto?> GetNeighborhoodAsync(double latitude, double longitude, CancellationToken cancellationToken = default) =>
        GetOrDefaultAsync<NeighborhoodDto>("/api/forecast/neighborhood", latitude, longitude, cancellationToken);

    private async Task<T?> GetOrDefaultAsync<T>(string path, double latitude, double longitude, CancellationToken cancellationToken)
        where T : class
    {
        using var response = await httpClient.GetAsync(
            string.Create(CultureInfo.InvariantCulture, $"{path}?latitude={latitude}&longitude={longitude}"),
            cancellationToken);

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException(await DescribeFailureAsync(response, cancellationToken), inner: null, response.StatusCode);
        }

        return await response.Content.ReadFromJsonAsync<T>(cancellationToken);
    }

    private static async Task<string> DescribeFailureAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        var fallback = string.Create(
            CultureInfo.InvariantCulture,
            $"The weather API returned HTTP {(int)response.StatusCode} ({response.ReasonPhrase}).");

        try
        {
            var problem = await response.Content.ReadFromJsonAsync<ProblemPayload>(cancellationToken);
            return problem is { Detail: { Length: > 0 } detail } ? $"{fallback} {detail}" : fallback;
        }
        catch (JsonException)
        {
            return fallback;
        }
        catch (NotSupportedException)
        {
            return fallback;
        }
    }

    private sealed record ProblemPayload(string? Title, string? Detail);
}
