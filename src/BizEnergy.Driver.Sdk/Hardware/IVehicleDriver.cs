namespace BizEnergy.Driver.Sdk.Hardware;

public interface IVehicleDriver : IAsyncDisposable
{
    string DriverType { get; }
    VehicleDriverCapabilities Capabilities { get; }

    Task<bool> ConnectAsync(VehicleConnectionConfig config, CancellationToken ct = default);
    Task<VehicleState> GetStateAsync(CancellationToken ct = default);
    Task<VehicleChargingState> GetChargingStateAsync(CancellationToken ct = default);
    Task<VehicleLocationState?> GetLocationAsync(CancellationToken ct = default);
    Task<bool> IsOnlineAsync(CancellationToken ct = default);
    Task<bool> WakeUpAsync(CancellationToken ct = default);
}

public record VehicleDriverCapabilities
{
    public bool SupportsLocation { get; init; }
    public bool SupportsChargeState { get; init; }
    public bool SupportsClimate { get; init; }
    public bool SupportsCommands { get; init; }
    public bool SupportsStreaming { get; init; }
}

public record VehicleConnectionConfig
{
    public string Vin { get; init; } = "";
    public string ExternalId { get; init; } = "";
    public Guid? OAuthTokenId { get; init; }
    public Dictionary<string, string> Extra { get; init; } = new();
}

public record VehicleState
{
    public string Vin { get; init; } = "";
    public string Status { get; init; } = "";
    public double? BatteryLevelPct { get; init; }
    public double? BatteryRangeKm { get; init; }
    public string? ChargingState { get; init; }
    public double? ChargeRateKw { get; init; }
    public int? ChargeLimitPct { get; init; }
    public int? MinutesToFullCharge { get; init; }
    public double? OdometerKm { get; init; }
    public bool? IsLocked { get; init; }
    public string? FirmwareVersion { get; init; }
    public double? InsideTempC { get; init; }
    public double? OutsideTempC { get; init; }
    public DateTimeOffset LastSeen { get; init; }
}

public record VehicleLocationState
{
    public double Latitude { get; init; }
    public double Longitude { get; init; }
    public double? SpeedKmh { get; init; }
    public int? Heading { get; init; }
    public DateTimeOffset Timestamp { get; init; }
}

public record VehicleChargingState
{
    public string State { get; init; } = "";
    public double BatteryLevelPct { get; init; }
    public double? ChargeRateKw { get; init; }
    public double? ChargerVoltage { get; init; }
    public double? ChargerAmps { get; init; }
    public int? Phases { get; init; }
    public int ChargeLimitPct { get; init; }
    public int? MinutesToFullCharge { get; init; }
    public bool ChargePortOpen { get; init; }
    public double? EnergyAddedKwh { get; init; }
}
