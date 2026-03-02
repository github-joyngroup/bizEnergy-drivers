namespace BizEnergy.Driver.Sdk.Hardware;

public interface IInverterDriver : IAsyncDisposable
{
    string DriverId { get; }

    Task<bool> ConnectAsync(InverterConnectionConfig config, CancellationToken ct = default);
    Task<InverterState> ReadStateAsync(CancellationToken ct = default);
    Task<InverterEnergy> ReadEnergyAsync(CancellationToken ct = default);
    Task<bool> PingAsync(CancellationToken ct = default);
}

public record InverterConnectionConfig
{
    public string Host { get; init; } = "";
    public int Port { get; init; } = 1883;
    public string PortalId { get; init; } = "";
    public Dictionary<string, string> Extra { get; init; } = new();
}

public record InverterState
{
    public InverterStatus Status { get; init; }
    public float SolarPowerW { get; init; }
    public float BatteryPowerW { get; init; }
    public float GridPowerW { get; init; }
    public float ConsumptionW { get; init; }
    public float? BatterySocPct { get; init; }
    public float? BatteryVoltage { get; init; }
    public float GridL1PowerW { get; init; }
    public float GridL2PowerW { get; init; }
    public float GridL3PowerW { get; init; }
    public float GridL1Voltage { get; init; }
    public float GridL2Voltage { get; init; }
    public float GridL3Voltage { get; init; }
    public float GridL1Current { get; init; }
    public float GridL2Current { get; init; }
    public float GridL3Current { get; init; }
    public DateTimeOffset Timestamp { get; init; }
}

public record InverterEnergy
{
    public float TotalSolarKwh { get; init; }
    public float TotalGridImportKwh { get; init; }
    public float TotalGridExportKwh { get; init; }
    public float TotalBatteryChargeKwh { get; init; }
    public float TotalBatteryDischargeKwh { get; init; }
    public float TodaySolarKwh { get; init; }
    public float TodayGridImportKwh { get; init; }
    public float TodayGridExportKwh { get; init; }
    public DateTimeOffset Timestamp { get; init; }
}
