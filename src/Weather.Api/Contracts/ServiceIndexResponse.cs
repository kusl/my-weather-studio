namespace Weather.Api.Contracts;

public sealed record ServiceIndexResponse(string Service, IReadOnlyDictionary<string, string> Links);
