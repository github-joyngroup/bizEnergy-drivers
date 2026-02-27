using System.Text.Json.Serialization;

namespace BizEnergy.Driver.Sdk.Ocpp.Payloads;

public sealed record StatusNotificationRequest
{
    [JsonPropertyName("connectorId")]
    public int ConnectorId { get; init; }

    [JsonPropertyName("errorCode")]
    public string ErrorCode { get; init; } = "NoError";

    [JsonPropertyName("status")]
    public string Status { get; init; } = "Available";

    [JsonPropertyName("timestamp")]
    public DateTimeOffset? Timestamp { get; init; }

    [JsonPropertyName("vendorId")]
    public string? VendorId { get; init; }

    [JsonPropertyName("vendorErrorCode")]
    public string? VendorErrorCode { get; init; }
}

public sealed record StatusNotificationResponse;
