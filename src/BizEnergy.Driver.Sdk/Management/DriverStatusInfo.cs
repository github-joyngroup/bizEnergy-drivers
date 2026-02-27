using System.Text.Json.Serialization;

namespace BizEnergy.Driver.Sdk.Management;

public sealed record DriverStatusInfo
{
    [JsonPropertyName("driverId")]
    public string DriverId { get; init; } = "";

    [JsonPropertyName("version")]
    public string Version { get; init; } = "";

    [JsonPropertyName("uptime")]
    public TimeSpan Uptime { get; init; }

    [JsonPropertyName("connectedChargers")]
    public int ConnectedChargers { get; init; }

    [JsonPropertyName("transportState")]
    public string TransportState { get; init; } = "";

    [JsonPropertyName("lastHeartbeat")]
    public DateTimeOffset? LastHeartbeat { get; init; }
}
