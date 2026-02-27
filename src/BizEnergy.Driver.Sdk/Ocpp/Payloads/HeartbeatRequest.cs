using System.Text.Json.Serialization;

namespace BizEnergy.Driver.Sdk.Ocpp.Payloads;

public sealed record HeartbeatRequest;

public sealed record HeartbeatResponse
{
    [JsonPropertyName("currentTime")]
    public DateTimeOffset CurrentTime { get; init; } = DateTimeOffset.UtcNow;
}
