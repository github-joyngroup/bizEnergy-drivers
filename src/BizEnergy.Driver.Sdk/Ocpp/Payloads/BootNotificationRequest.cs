using System.Text.Json.Serialization;

namespace BizEnergy.Driver.Sdk.Ocpp.Payloads;

public sealed record BootNotificationRequest
{
    [JsonPropertyName("chargePointVendor")]
    public string ChargePointVendor { get; init; } = "";

    [JsonPropertyName("chargePointModel")]
    public string ChargePointModel { get; init; } = "";

    [JsonPropertyName("chargePointSerialNumber")]
    public string? ChargePointSerialNumber { get; init; }

    [JsonPropertyName("firmwareVersion")]
    public string? FirmwareVersion { get; init; }
}

public sealed record BootNotificationResponse
{
    [JsonPropertyName("status")]
    public string Status { get; init; } = "Accepted";

    [JsonPropertyName("currentTime")]
    public DateTimeOffset CurrentTime { get; init; } = DateTimeOffset.UtcNow;

    [JsonPropertyName("interval")]
    public int Interval { get; init; } = 300;
}
