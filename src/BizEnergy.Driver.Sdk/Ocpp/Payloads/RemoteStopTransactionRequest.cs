using System.Text.Json.Serialization;

namespace BizEnergy.Driver.Sdk.Ocpp.Payloads;

public sealed record RemoteStopTransactionRequest
{
    [JsonPropertyName("transactionId")]
    public int TransactionId { get; init; }
}

public sealed record RemoteStopTransactionResponse
{
    [JsonPropertyName("status")]
    public string Status { get; init; } = "Accepted";
}
