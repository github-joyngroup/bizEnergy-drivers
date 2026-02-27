using System.Text.Json.Serialization;

namespace BizEnergy.Driver.Sdk.Ocpp.Payloads;

public sealed record MeterValue
{
    [JsonPropertyName("timestamp")]
    public DateTimeOffset Timestamp { get; init; } = DateTimeOffset.UtcNow;

    [JsonPropertyName("sampledValue")]
    public List<SampledValue> SampledValue { get; init; } = new();
}

public sealed record SampledValue
{
    [JsonPropertyName("value")]
    public string Value { get; init; } = "0";

    [JsonPropertyName("measurand")]
    public string? Measurand { get; init; }

    [JsonPropertyName("unit")]
    public string? Unit { get; init; }

    [JsonPropertyName("phase")]
    public string? Phase { get; init; }

    [JsonPropertyName("context")]
    public string? Context { get; init; }

    [JsonPropertyName("location")]
    public string? Location { get; init; }
}
