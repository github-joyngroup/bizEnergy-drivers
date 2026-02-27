using System.Text.Json;
using System.Text.Json.Serialization;

namespace BizEnergy.Driver.Sdk.Envelope;

public sealed record DriverEnvelope
{
    [JsonPropertyName("v")]
    public string Version { get; init; } = "1.0";

    [JsonPropertyName("id")]
    public string Id { get; init; } = Guid.NewGuid().ToString();

    [JsonPropertyName("cid")]
    public string? CorrelationId { get; init; }

    [JsonPropertyName("ts")]
    public DateTimeOffset Timestamp { get; init; } = DateTimeOffset.UtcNow;

    [JsonPropertyName("src")]
    public MessageEndpoint Source { get; init; } = new();

    [JsonPropertyName("dst")]
    public MessageEndpoint Destination { get; init; } = new();

    [JsonPropertyName("auth")]
    public AuthInfo? Auth { get; init; }

    [JsonPropertyName("ch")]
    public Channel Channel { get; init; }

    [JsonPropertyName("ocppVersion")]
    public string? OcppVersion { get; init; }

    [JsonPropertyName("payload")]
    public JsonElement? Payload { get; init; }

    [JsonPropertyName("tag")]
    public string? Tag { get; init; }
}
