using System.Net;
using System.Text;

namespace Weather.Web.Tests;

public sealed class WeatherApiClientTests
{
    private static WeatherApiClient CreateClient(HttpStatusCode statusCode, string body, string mediaType) =>
        new(new HttpClient(new StubHandler(statusCode, body, mediaType)) { BaseAddress = new Uri("http://api.test/") });

    [Test]
    public async Task Not_found_means_no_coverage()
    {
        var client = CreateClient(HttpStatusCode.NotFound, """{"title":"No forecast coverage"}""", "application/problem+json");

        (await client.GetForecastAsync(0, 0)).ShouldBeNull();
    }

    [Test]
    public async Task Service_unavailable_surfaces_the_problem_detail()
    {
        var client = CreateClient(
            HttpStatusCode.ServiceUnavailable,
            """{"title":"Forecast source unavailable","detail":"NWS points returned HTTP 403 (Forbidden).","status":503}""",
            "application/problem+json");

        var exception = await Should.ThrowAsync<HttpRequestException>(() => client.GetForecastAsync(37.0879, -76.4505));

        exception.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable);
        exception.Message.ShouldContain("NWS points returned HTTP 403 (Forbidden).");
    }

    [Test]
    public async Task Failure_without_a_problem_body_still_reports_the_status()
    {
        var client = CreateClient(HttpStatusCode.BadGateway, "upstream exploded", "text/plain");

        var exception = await Should.ThrowAsync<HttpRequestException>(() => client.GetForecastAsync(37.0879, -76.4505));

        exception.Message.ShouldContain("502");
    }

    private sealed class StubHandler(HttpStatusCode statusCode, string body, string mediaType) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(statusCode)
            {
                Content = new StringContent(body, Encoding.UTF8, mediaType),
                RequestMessage = request,
            });
    }
}
