using System.Text.Json.Serialization;

namespace BizEnergy.Driver.Sdk.Ocpp.Payloads;

public sealed record ResetRequest
{
    [JsonPropertyName("type")]
    public string Type { get; init; } = "Soft";
}

public sealed record ResetResponse
{
    [JsonPropertyName("status")]
    public string Status { get; init; } = "Accepted";
}
