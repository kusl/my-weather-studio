namespace Weather.Core.Models;

public closed record NeighborhoodLookupResult
{
    public sealed record Found(NeighborhoodForecast Neighborhood) : NeighborhoodLookupResult;

    public sealed record NotCovered : NeighborhoodLookupResult;

    public sealed record Unavailable(string Reason) : NeighborhoodLookupResult;
}
