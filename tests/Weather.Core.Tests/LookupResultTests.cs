namespace Weather.Core.Tests;

public sealed class LookupResultTests
{
    private static readonly GridPoint Grid = new("AKQ", 83, 61);
    private static readonly Forecast Sample = new(Grid, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, []);

    private static string Describe(PointLookupResult result) => result switch
    {
        PointLookupResult.Found => "found",
        PointLookupResult.NotCovered => "not-covered",
        PointLookupResult.Unavailable => "unavailable",
    };

    private static string Describe(ForecastLookupResult result) => result switch
    {
        ForecastLookupResult.Found => "found",
        ForecastLookupResult.NotCovered => "not-covered",
        ForecastLookupResult.Unavailable => "unavailable",
    };

    private static string Describe(NeighborhoodLookupResult result) => result switch
    {
        NeighborhoodLookupResult.Found => "found",
        NeighborhoodLookupResult.NotCovered => "not-covered",
        NeighborhoodLookupResult.Unavailable => "unavailable",
    };

    [Test]
    public void Point_outcomes_are_matched_exhaustively()
    {
        var metadata = new PointMetadata(new GeoCoordinate(37.0879, -76.4505), Grid, "f", "h", null, null, null, null);

        Describe(new PointLookupResult.Found(metadata)).ShouldBe("found");
        Describe(new PointLookupResult.NotCovered()).ShouldBe("not-covered");
        Describe(new PointLookupResult.Unavailable("down")).ShouldBe("unavailable");
    }

    [Test]
    public void Forecast_outcomes_are_matched_exhaustively()
    {
        Describe(new ForecastLookupResult.Found(Sample)).ShouldBe("found");
        Describe(new ForecastLookupResult.NotCovered()).ShouldBe("not-covered");
        Describe(new ForecastLookupResult.Unavailable("down")).ShouldBe("unavailable");
    }

    [Test]
    public void Neighborhood_outcomes_are_matched_exhaustively()
    {
        var neighborhood = new NeighborhoodForecast(new GeoCoordinate(37.0879, -76.4505), Sample, []);

        Describe(new NeighborhoodLookupResult.Found(neighborhood)).ShouldBe("found");
        Describe(new NeighborhoodLookupResult.NotCovered()).ShouldBe("not-covered");
        Describe(new NeighborhoodLookupResult.Unavailable("down")).ShouldBe("unavailable");
    }

    [Test]
    public void Unavailable_carries_its_reason() =>
        new ForecastLookupResult.Unavailable("NWS points returned HTTP 403 (Forbidden).").Reason
            .ShouldBe("NWS points returned HTTP 403 (Forbidden).");
}
