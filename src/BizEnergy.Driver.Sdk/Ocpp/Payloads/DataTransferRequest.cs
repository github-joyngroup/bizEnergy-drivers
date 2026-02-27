using System.Text.Json.Serialization;

namespace BizEnergy.Driver.Sdk.Ocpp.Payloads;

public sealed record DataTransferRequest
{
    [JsonPropertyName("vendorId")]
    public string VendorId { get; init; } = "";

    [JsonPropertyName("messageId")]
    public string? MessageId { get; init; }

    [JsonPropertyName("data")]
    public string? Data { get; init; }
}

public sealed record DataTransferResponse
{
    [JsonPropertyName("status")]
    public string Status { get; init; } = "Accepted";

    [JsonPropertyName("data")]
    public string? Data { get; init; }
}
