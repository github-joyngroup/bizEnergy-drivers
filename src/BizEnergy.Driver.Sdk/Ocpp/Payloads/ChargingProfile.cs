using System.Text.Json.Serialization;

namespace BizEnergy.Driver.Sdk.Ocpp.Payloads;

public sealed record SetChargingProfileRequest
{
    [JsonPropertyName("connectorId")]
    public int ConnectorId { get; init; }

    [JsonPropertyName("csChargingProfiles")]
    public ChargingProfile CsChargingProfiles { get; init; } = new();
}

public sealed record SetChargingProfileResponse
{
    [JsonPropertyName("status")]
    public string Status { get; init; } = "Accepted";
}

public sealed record ChargingProfile
{
    [JsonPropertyName("chargingProfileId")]
    public int ChargingProfileId { get; init; }

    [JsonPropertyName("stackLevel")]
    public int StackLevel { get; init; }

    [JsonPropertyName("chargingProfilePurpose")]
    public string ChargingProfilePurpose { get; init; } = "TxDefaultProfile";

    [JsonPropertyName("chargingProfileKind")]
    public string ChargingProfileKind { get; init; } = "Absolute";

    [JsonPropertyName("chargingSchedule")]
    public ChargingSchedule ChargingSchedule { get; init; } = new();
}

public sealed record ChargingSchedule
{
    [JsonPropertyName("chargingRateUnit")]
    public string ChargingRateUnit { get; init; } = "A";

    [JsonPropertyName("chargingSchedulePeriod")]
    public List<ChargingSchedulePeriod> ChargingSchedulePeriod { get; init; } = new();
}

public sealed record ChargingSchedulePeriod
{
    [JsonPropertyName("startPeriod")]
    public int StartPeriod { get; init; }

    [JsonPropertyName("limit")]
    public double Limit { get; init; }

    [JsonPropertyName("numberPhases")]
    public int NumberPhases { get; init; } = 3;
}
