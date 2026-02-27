using System.Text.Json.Serialization;

namespace BizEnergy.Driver.Sdk.Ocpp.Payloads;

public sealed record StopTransactionRequest
{
    [JsonPropertyName("transactionId")]
    public int TransactionId { get; init; }

    [JsonPropertyName("meterStop")]
    public int MeterStop { get; init; }

    [JsonPropertyName("timestamp")]
    public DateTimeOffset Timestamp { get; init; } = DateTimeOffset.UtcNow;

    [JsonPropertyName("reason")]
    public string? Reason { get; init; }

    [JsonPropertyName("idTag")]
    public string? IdTag { get; init; }

    [JsonPropertyName("transactionData")]
    public List<MeterValue>? TransactionData { get; init; }
}

public sealed record StopTransactionResponse
{
    [JsonPropertyName("idTagInfo")]
    public IdTagInfo? IdTagInfo { get; init; }
}
