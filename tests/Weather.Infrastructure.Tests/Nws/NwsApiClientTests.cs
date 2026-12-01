using System.Net;
using System.Net.Http.Headers;
using Microsoft.Extensions.Logging.Abstractions;
using Weather.Core.Telemetry;
using Weather.Infrastructure.Nws;
using Weather.Infrastructure.Tests.Fakes;

namespace Weather.Infrastructure.Tests.Nws;

public sealed class NwsApiClientTests
{
    private static readonly GeoCoordinate SampleCoordinate = new(37.0879, -76.4505);
    private static readonly GridPoint SampleGrid = new("AKQ", 83, 61);

    private static NwsApiClient CreateClient(StubHttpMessageHandler handler, WeatherTelemetry telemetry)
    {
        var httpClient = new HttpClient(handler)
        {
            BaseAddress = new Uri("https://api.weather.gov/"),
        };
        return new NwsApiClient(httpClient, telemetry, NullLogger<NwsApiClient>.Instance);
    }

    [Test]
    public async Task GetPointMetadata_parses_grid_and_location()
    {
        var handler = new StubHttpMessageHandler(_ =>
            StubHttpMessageHandler.GeoJson(HttpStatusCode.OK, NwsPayloads.Points));
        using var telemetry = new WeatherTelemetry();
        var client = CreateClient(handler, telemetry);

        var metadata = (await client.GetPointMetadataAsync(SampleCoordinate))
            .ShouldBeOfType<PointLookupResult.Found>().Metadata;

        metadata.Grid.ShouldBe(SampleGrid);
        metadata.City.ShouldBe("Bethel Manor");
        metadata.State.ShouldBe("VA");
        metadata.TimeZone.ShouldBe("America/New_York");
        metadata.RadarStation.ShouldBe("KAKQ");
        metadata.ForecastUrl.ShouldBe("https://api.weather.gov/gridpoints/AKQ/83,61/forecast");
    }

    [Test]
    public async Task GetPointMetadata_requests_the_rounded_coordinate_path()
    {
        var handler = new StubHttpMessageHandler(_ =>
            StubHttpMessageHandler.GeoJson(HttpStatusCode.OK, NwsPayloads.Points));
        using var telemetry = new WeatherTelemetry();
        var client = CreateClient(handler, telemetry);

        await client.GetPointMetadataAsync(SampleCoordinate);

        handler.LastRequest.ShouldNotBeNull();
        handler.LastRequest!.RequestUri!.AbsolutePath.ShouldBe("/points/37.0879,-76.4505");
    }

    [Test]
    public async Task GetPointMetadata_reports_not_covered_on_404()
    {
        var handler = new StubHttpMessageHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.NotFound));
        using var telemetry = new WeatherTelemetry();
        var client = CreateClient(handler, telemetry);

        (await client.GetPointMetadataAsync(SampleCoordinate)).ShouldBeOfType<PointLookupResult.NotCovered>();
    }

    [Test]
    public async Task GetPointMetadata_reports_unavailable_with_status_on_server_error()
    {
        var handler = new StubHttpMessageHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.InternalServerError));
        using var telemetry = new WeatherTelemetry();
        var client = CreateClient(handler, telemetry);

        (await client.GetPointMetadataAsync(SampleCoordinate))
            .ShouldBeOfType<PointLookupResult.Unavailable>().Reason.ShouldContain("500");
    }

    [Test]
    public async Task GetPointMetadata_reports_unavailable_on_transport_failure()
    {
        var handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK))
        {
            ThrowOnSend = new HttpRequestException("No such host is known."),
        };
        using var telemetry = new WeatherTelemetry();
        var client = CreateClient(handler, telemetry);

        (await client.GetPointMetadataAsync(SampleCoordinate))
            .ShouldBeOfType<PointLookupResult.Unavailable>().Reason.ShouldContain("No such host is known.");
    }

    [Test]
    public async Task GetForecast_success_maps_periods_etag_and_maxage()
    {
        var handler = new StubHttpMessageHandler(_ =>
        {
            var response = StubHttpMessageHandler.GeoJson(HttpStatusCode.OK, NwsPayloads.Forecast);
            response.Headers.ETag = new EntityTagHeaderValue("\"abc123\"");
            response.Headers.CacheControl = new CacheControlHeaderValue { MaxAge = TimeSpan.FromMinutes(45) };
            return response;
        });
        using var telemetry = new WeatherTelemetry();
        var client = CreateClient(handler, telemetry);

        var result = await client.GetForecastAsync(SampleGrid);

        var fetched = result.ShouldBeOfType<ForecastFetchResult.Fetched>();
        fetched.ETag.ShouldBe("\"abc123\"");
        fetched.MaxAge.ShouldBe(TimeSpan.FromMinutes(45));

        var forecast = fetched.Forecast;
        forecast.Grid.ShouldBe(SampleGrid);
        forecast.Periods.Count.ShouldBe(2);

        var first = forecast.Periods[0];
        first.Name.ShouldBe("This Afternoon");
        first.Temperature.ShouldBe(90);
        first.TemperatureUnit.ShouldBe("F");
        first.IsDaytime.ShouldBeTrue();
        first.ProbabilityOfPrecipitation.ShouldBe(3);
        first.ShortForecast.ShouldBe("Sunny");

        // A null POP value must map to null, not zero.
        forecast.Periods[1].ProbabilityOfPrecipitation.ShouldBeNull();
    }

    [Test]
    public async Task GetForecast_requests_the_grid_forecast_path()
    {
        var handler = new StubHttpMessageHandler(_ =>
            StubHttpMessageHandler.GeoJson(HttpStatusCode.OK, NwsPayloads.Forecast));
        using var telemetry = new WeatherTelemetry();
        var client = CreateClient(handler, telemetry);

        await client.GetForecastAsync(SampleGrid);

        handler.LastRequest!.RequestUri!.AbsolutePath.ShouldBe("/gridpoints/AKQ/83,61/forecast");
    }

    [Test]
    public async Task GetForecast_sends_conditional_header_and_maps_304()
    {
        const string etag = "\"abc123\"";
        var handler = new StubHttpMessageHandler(_ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.NotModified);
            response.Headers.ETag = new EntityTagHeaderValue(etag);
            response.Headers.CacheControl = new CacheControlHeaderValue { MaxAge = TimeSpan.FromMinutes(20) };
            return response;
        });
        using var telemetry = new WeatherTelemetry();
        var client = CreateClient(handler, telemetry);

        var result = await client.GetForecastAsync(SampleGrid, etag);

        var notModified = result.ShouldBeOfType<ForecastFetchResult.NotModified>();
        notModified.ETag.ShouldBe(etag);
        notModified.MaxAge.ShouldBe(TimeSpan.FromMinutes(20));

        handler.LastRequest!.Headers.TryGetValues("If-None-Match", out var values).ShouldBeTrue();
        values!.ShouldContain(etag);
    }

    [Test]
    public async Task GetForecast_without_etag_sends_no_conditional_header()
    {
        var handler = new StubHttpMessageHandler(_ =>
            StubHttpMessageHandler.GeoJson(HttpStatusCode.OK, NwsPayloads.Forecast));
        using var telemetry = new WeatherTelemetry();
        var client = CreateClient(handler, telemetry);

        await client.GetForecastAsync(SampleGrid);

        handler.LastRequest!.Headers.Contains("If-None-Match").ShouldBeFalse();
    }

    [Test]
    public async Task GetForecast_maps_404_to_NotFound()
    {
        var handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound));
        using var telemetry = new WeatherTelemetry();
        var client = CreateClient(handler, telemetry);

        (await client.GetForecastAsync(SampleGrid)).ShouldBeOfType<ForecastFetchResult.NotFound>();
    }

    [Test]
    public async Task GetForecast_maps_429_to_Unavailable()
    {
        var handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.TooManyRequests));
        using var telemetry = new WeatherTelemetry();
        var client = CreateClient(handler, telemetry);

        (await client.GetForecastAsync(SampleGrid)).ShouldBeOfType<ForecastFetchResult.Unavailable>().Reason.ShouldNotBeNullOrWhiteSpace();
    }

    [Test]
    public async Task GetForecast_maps_500_to_Unavailable()
    {
        var handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError));
        using var telemetry = new WeatherTelemetry();
        var client = CreateClient(handler, telemetry);

        (await client.GetForecastAsync(SampleGrid)).ShouldBeOfType<ForecastFetchResult.Unavailable>();
    }

    [Test]
    public async Task GetForecast_maps_transport_failure_to_Unavailable()
    {
        var handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK))
        {
            ThrowOnSend = new HttpRequestException("connection reset"),
        };
        using var telemetry = new WeatherTelemetry();
        var client = CreateClient(handler, telemetry);

        (await client.GetForecastAsync(SampleGrid)).ShouldBeOfType<ForecastFetchResult.Unavailable>();
    }
}
