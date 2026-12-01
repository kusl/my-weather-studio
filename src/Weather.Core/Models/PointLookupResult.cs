namespace Weather.Core.Models;

public closed record PointLookupResult
{
    public sealed record Found(PointMetadata Metadata) : PointLookupResult;

    public sealed record NotCovered : PointLookupResult;

    public sealed record Unavailable(string Reason) : PointLookupResult;
}
