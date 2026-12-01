namespace Weather.Core.Models;

public closed record ForecastLookupResult
{
    public sealed record Found(Forecast Forecast) : ForecastLookupResult;

    public sealed record NotCovered : ForecastLookupResult;

    public sealed record Unavailable(string Reason) : ForecastLookupResult;
}
