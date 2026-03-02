namespace BizEnergy.Driver.Sdk.Hardware;

public interface IMeterProvider : IAsyncDisposable
{
    string DriverId { get; }

    Task<bool> ConnectAsync(MeterConnectionConfig config, CancellationToken ct = default);
    Task<MeterReading> ReadAsync(CancellationToken ct = default);
    Task<MeterEnergy> ReadEnergyAsync(CancellationToken ct = default);
    Task<bool> PingAsync(CancellationToken ct = default);
}

public record MeterConnectionConfig
{
    public string Host { get; init; } = "";
    public int Port { get; init; } = 502;
    public int ModbusAddress { get; init; } = 1;
    public MeterRole Role { get; init; }
    public Dictionary<string, string> Extra { get; init; } = new();
}

public record MeterReading
{
    public MeterRole Role { get; init; }
    public float TotalPowerW { get; init; }
    public float PowerL1W { get; init; }
    public float PowerL2W { get; init; }
    public float PowerL3W { get; init; }
    public float VoltageL1 { get; init; }
    public float VoltageL2 { get; init; }
    public float VoltageL3 { get; init; }
    public float CurrentL1 { get; init; }
    public float CurrentL2 { get; init; }
    public float CurrentL3 { get; init; }
    public float PowerFactor { get; init; }
    public float FrequencyHz { get; init; }
    public DateTimeOffset Timestamp { get; init; }
}

public record MeterEnergy
{
    public float TotalImportWh { get; init; }
    public float TotalExportWh { get; init; }
    public float TodayImportWh { get; init; }
    public float TodayExportWh { get; init; }
    public DateTimeOffset Timestamp { get; init; }
}
