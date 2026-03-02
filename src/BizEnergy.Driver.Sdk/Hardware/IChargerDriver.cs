namespace BizEnergy.Driver.Sdk.Hardware;

public interface IChargerDriver : IAsyncDisposable
{
    string DriverId { get; }
    ChargerCapabilities Capabilities { get; }

    Task<bool> ConnectAsync(ChargerConnectionConfig config, CancellationToken ct = default);
    Task<ChargerState> GetStateAsync(CancellationToken ct = default);
    Task<bool> SetMaxCurrentAsync(int amps, CancellationToken ct = default);
    Task<bool> PauseAsync(CancellationToken ct = default);
    Task<bool> ResumeAsync(CancellationToken ct = default);
    Task<bool> EmergencyStopAsync(CancellationToken ct = default);
    Task<bool> RebootAsync(CancellationToken ct = default);
}

public record ChargerCapabilities
{
    public bool SupportsSoC { get; init; }
    public bool SupportsScheduling { get; init; }
    public bool SupportsReboot { get; init; }
    public bool SupportsEmergencyStop { get; init; }
    public bool SupportsPhaseSwitching { get; init; }
    public int MaxPhases { get; init; } = 1;
    public int MaxCurrentA { get; init; } = 32;
    public int MinCurrentA { get; init; } = 6;
}

public record ChargerConnectionConfig
{
    public string Address { get; init; } = "";
    public string Protocol { get; init; } = "";
    public string ConnectionString { get; init; } = "";
    public Dictionary<string, string> Extra { get; init; } = new();
}

public record ChargerState
{
    public ChargerStatus Status { get; init; }
    public float CurrentAmps { get; init; }
    public float MaxAllowedAmps { get; init; }
    public float PowerWatts { get; init; }
    public float EnergyWh { get; init; }
    public float? SocPercent { get; init; }
    public float VoltageV { get; init; }
    public float Temperature { get; init; }
    public int FaultCode { get; init; }
    public DateTimeOffset Timestamp { get; init; }
}
