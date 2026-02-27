using System.Text.Json.Serialization;

namespace BizEnergy.Driver.Sdk.Management;

public sealed record DiscoveredCharger
{
    [JsonPropertyName("address")]
    public string Address { get; init; } = "";

    [JsonPropertyName("vendor")]
    public string Vendor { get; init; } = "";

    [JsonPropertyName("model")]
    public string? Model { get; init; }

    [JsonPropertyName("firmwareVersion")]
    public string? FirmwareVersion { get; init; }

    [JsonPropertyName("serialNumber")]
    public string? SerialNumber { get; init; }

    [JsonPropertyName("maxCurrentA")]
    public int MaxCurrentA { get; init; }

    [JsonPropertyName("phases")]
    public int Phases { get; init; }
}
