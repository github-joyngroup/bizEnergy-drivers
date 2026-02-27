using System.Text.Json.Serialization;

namespace BizEnergy.Driver.Sdk.Ocpp.Payloads;

public sealed record StartTransactionRequest
{
    [JsonPropertyName("connectorId")]
    public int ConnectorId { get; init; }

    [JsonPropertyName("idTag")]
    public string IdTag { get; init; } = "";

    [JsonPropertyName("meterStart")]
    public int MeterStart { get; init; }

    [JsonPropertyName("timestamp")]
    public DateTimeOffset Timestamp { get; init; } = DateTimeOffset.UtcNow;
}

public sealed record StartTransactionResponse
{
    [JsonPropertyName("transactionId")]
    public int TransactionId { get; init; }

    [JsonPropertyName("idTagInfo")]
    public IdTagInfo IdTagInfo { get; init; } = new();
}

public sealed record IdTagInfo
{
    [JsonPropertyName("status")]
    public string Status { get; init; } = "Accepted";

    [JsonPropertyName("expiryDate")]
    public DateTimeOffset? ExpiryDate { get; init; }
}
