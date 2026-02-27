using System.Text.Json.Serialization;

namespace BizEnergy.Driver.Sdk.Ocpp.Payloads;

public sealed record RemoteStartTransactionRequest
{
    [JsonPropertyName("connectorId")]
    public int? ConnectorId { get; init; }

    [JsonPropertyName("idTag")]
    public string IdTag { get; init; } = "";

    [JsonPropertyName("chargingProfile")]
    public ChargingProfile? ChargingProfile { get; init; }
}

public sealed record RemoteStartTransactionResponse
{
    [JsonPropertyName("status")]
    public string Status { get; init; } = "Accepted";
}
