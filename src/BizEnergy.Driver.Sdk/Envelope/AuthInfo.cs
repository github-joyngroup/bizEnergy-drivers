using System.Text.Json.Serialization;

namespace BizEnergy.Driver.Sdk.Envelope;

public sealed record AuthInfo
{
    [JsonPropertyName("siteId")]
    public string SiteId { get; init; } = "";

    [JsonPropertyName("driverId")]
    public string DriverId { get; init; } = "";

    [JsonPropertyName("apiKey")]
    public string ApiKey { get; init; } = "";
}
