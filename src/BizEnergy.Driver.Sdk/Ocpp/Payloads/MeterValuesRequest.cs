using System.Text.Json.Serialization;

namespace BizEnergy.Driver.Sdk.Ocpp.Payloads;

public sealed record MeterValuesRequest
{
    [JsonPropertyName("connectorId")]
    public int ConnectorId { get; init; }

    [JsonPropertyName("transactionId")]
    public int? TransactionId { get; init; }

    [JsonPropertyName("meterValue")]
    public List<MeterValue> MeterValue { get; init; } = new();
}

public sealed record MeterValuesResponse;
