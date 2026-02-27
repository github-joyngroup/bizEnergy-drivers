using System.Text.Json.Serialization;

namespace BizEnergy.Driver.Sdk.Envelope;

public sealed record MessageEndpoint
{
    [JsonPropertyName("type")]
    public string Type { get; init; } = "";

    [JsonPropertyName("id")]
    public string Id { get; init; } = "";

    public static MessageEndpoint Driver(string driverId) => new() { Type = "driver", Id = driverId };
    public static MessageEndpoint Cloud() => new() { Type = "cloud", Id = "api" };
}
