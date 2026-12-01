using System.Net;
using System.Net.Http.Json;
using Weather.Api.Tests.Fakes;

namespace Weather.Api.Tests;

public sealed class ForecastEndpointsTests : IDisposable
{
    private readonly WeatherApiFactory _factory = new();

    [Test]
    public async Task GetForecast_with_valid_coordinates_returns_200_and_a_forecast()
    {
        using var client = _factory.CreateClient();

        using var response = await client.GetAsync("/api/forecast?latitude=37.0879&longitude=-76.4505");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);

        var body = await response.Content.ReadFromJsonAsync<ApiForecast>();
        body.ShouldNotBeNull();
        body!.GridId.ShouldBe("AKQ");
        body.Periods.ShouldNotBeEmpty();
        body.Periods[0].Temperature.ShouldBe(90);
        body.Periods[0].ShortForecast.ShouldBe("Sunny");
    }

    [Test]
    public async Task GetForecast_with_invalid_latitude_returns_400()
    {
        using var client = _factory.CreateClient();

        using var response = await client.GetAsync("/api/forecast?latitude=200&longitude=-76.4505");

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Test]
    public async Task GetForecast_for_an_uncovered_location_returns_404()
    {
        using var client = _factory.CreateClient();

        using var response = await client.GetAsync("/api/forecast?latitude=0&longitude=0");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Test]
    public async Task GetForecast_when_nws_is_unavailable_returns_503_with_the_reason()
    {
        using var client = _factory.CreateClient();

        using var response = await client.GetAsync("/api/forecast?latitude=1&longitude=1");

        response.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        var problem = await response.Content.ReadFromJsonAsync<ApiProblem>();
        problem.ShouldNotBeNull();
        problem!.Detail.ShouldBe(FakeNwsApiClient.OutageReason);
    }

    [Test]
    public async Task GetNeighborhood_when_nws_is_unavailable_returns_503()
    {
        using var client = _factory.CreateClient();

        using var response = await client.GetAsync("/api/forecast/neighborhood?latitude=1&longitude=1");

        response.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
    }

    [Test]
    public async Task Root_returns_a_service_index_instead_of_404()
    {
        using var client = _factory.CreateClient();

        using var response = await client.GetAsync("/");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        var index = await response.Content.ReadFromJsonAsync<ApiIndex>();
        index.ShouldNotBeNull();
        index!.Links.ShouldContainKey("forecast");
    }

    [Test]
    public async Task GetNeighborhood_with_valid_coordinates_returns_200()
    {
        using var client = _factory.CreateClient();

        using var response = await client.GetAsync("/api/forecast/neighborhood?latitude=37.0879&longitude=-76.4505");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);

        var body = await response.Content.ReadFromJsonAsync<ApiNeighborhood>();
        body.ShouldNotBeNull();
        body!.Primary.GridId.ShouldBe("AKQ");
    }

    public void Dispose() => _factory.Dispose();

    // Minimal mirrors of the API's camelCase JSON contract for assertions.
    private sealed record ApiForecast(string GridId, int GridX, int GridY, IReadOnlyList<ApiPeriod> Periods);

    private sealed record ApiPeriod(int Temperature, string ShortForecast);

    private sealed record ApiNeighborhood(double Latitude, double Longitude, ApiForecast Primary);

    private sealed record ApiProblem(string? Title, string? Detail, int? Status);

    private sealed record ApiIndex(string Service, Dictionary<string, string> Links);
}
