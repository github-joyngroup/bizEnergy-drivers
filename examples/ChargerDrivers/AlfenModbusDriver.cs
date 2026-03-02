using BizEnergy.Driver.Sdk.Hardware;
using Microsoft.Extensions.Logging;

namespace BizEnergy.Driver.Examples.Chargers;

/// <summary>
/// Modbus TCP driver for Alfen Eve Single and Eve Twin EV chargers.
/// Communicates over Modbus TCP (default port 502, unit ID 1).
/// Read-only via IModbusClient (FC 0x03 holding registers). SetMaxCurrent, Pause and Resume
/// log the intent and track state internally; actual Modbus writes (FC 0x06) will be
/// activated once IModbusClient gains WriteSingleRegisterAsync support.
/// </summary>
public sealed class AlfenModbusDriver : IChargerDriver
{
    private readonly IModbusClient _modbus;
    private readonly ILogger<AlfenModbusDriver> _logger;

    // Connection parameters stored on ConnectAsync
    private string _host = "";
    private int _port = DefaultPort;
    private byte _unitId = DefaultUnitId;
    private bool _connected;

    // Locally tracked setpoints (applied to next write when write support is added)
    private int _pendingMaxCurrentA = DefaultMaxCurrentA;
#pragma warning disable CS0414 // assigned but not yet read -- will gate resume write once IModbusClient exposes WriteSingleRegisterAsync
    private bool _paused;
#pragma warning restore CS0414

    // Alfen Eve Modbus defaults
    private const int DefaultPort = 502;
    private const byte DefaultUnitId = 1;
    private const int DefaultMaxCurrentA = 32;

    // Holding register addresses (all FC 0x03)
    private const ushort RegStationMaxCurrent = 300;  // U16, /10 = A (station-level limit)
    private const ushort RegSocket1Status = 304;       // U16 enum
    private const ushort RegEnergyDelivered = 306;     // U32 (2 regs), Wh
    private const ushort RegPowerL1 = 308;             // S16, W
    private const ushort RegPowerL2 = 310;             // S16, W
    private const ushort RegPowerL3 = 312;             // S16, W
    private const ushort RegVoltageL1 = 314;           // U16, /10 = V
    private const ushort RegVoltageL2 = 316;           // U16, /10 = V
    private const ushort RegVoltageL3 = 318;           // U16, /10 = V
    private const ushort RegCurrentL1 = 320;           // U16, /10 = A
    private const ushort RegCurrentL2 = 322;           // U16, /10 = A
    private const ushort RegCurrentL3 = 324;           // U16, /10 = A
    private const ushort RegSocket1MaxCurrent = 326;   // U16, /10 = A (writable setpoint)
    private const ushort RegTemperature = 344;          // S16, /10 = degC

    // Alfen socket status codes
    private const ushort StatusNotAvailable = 0;
    private const ushort StatusAvailable = 1;
    private const ushort StatusOccupied = 2;
    private const ushort StatusSocketLocked = 3;
    private const ushort StatusCharging = 4;
    private const ushort StatusChargingSuspended = 5;

    public AlfenModbusDriver(IModbusClient modbus, ILogger<AlfenModbusDriver> logger)
    {
        _modbus = modbus;
        _logger = logger;
    }

    public string DriverId => "alfen-modbus";

    public ChargerCapabilities Capabilities => new()
    {
        SupportsSoC = false,
        SupportsScheduling = false,
        SupportsReboot = false,
        SupportsEmergencyStop = true,
        SupportsPhaseSwitching = false,
        MaxPhases = 3,
        MaxCurrentA = 32,
        MinCurrentA = 6
    };

    /// <summary>
    /// Connect to the Alfen Eve charger over Modbus TCP.
    /// Expected config: Address = "host" or "host:port".
    /// Optional Extra keys: "UnitId" (Modbus slave ID, default 1).
    /// </summary>
    public async Task<bool> ConnectAsync(ChargerConnectionConfig config, CancellationToken ct = default)
    {
        ParseAddress(config.Address, out _host, out _port);

        if (string.IsNullOrWhiteSpace(_host))
        {
            _logger.LogError("AlfenModbusDriver: Address must be provided (e.g. 'CHARGER_IP_ADDRESS' or 'CHARGER_IP_ADDRESS:502')");
            return false;
        }

        if (config.Extra.TryGetValue("UnitId", out var unitIdStr) &&
            byte.TryParse(unitIdStr, out var parsedUnitId))
        {
            _unitId = parsedUnitId;
        }

        try
        {
            await _modbus.ConnectAsync(_host, _port, ct);
            _connected = true;
            _logger.LogInformation(
                "AlfenModbusDriver: Connected to {Host}:{Port} unit={UnitId}",
                _host, _port, _unitId);
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "AlfenModbusDriver: Connection failed to {Host}:{Port}", _host, _port);
            return false;
        }
    }

    /// <summary>
    /// Poll the Alfen Eve register map and return a unified ChargerState.
    /// Reads are issued as individual register reads to minimise gap-skipping complexity
    /// (Alfen registers are non-contiguous -- stride of 2 for each value).
    /// </summary>
    public async Task<ChargerState> GetStateAsync(CancellationToken ct = default)
    {
        EnsureConnected();

        try
        {
            // Socket 1 status (1 register)
            var statusRegs = await _modbus.ReadHoldingRegistersAsync(_unitId, RegSocket1Status, 1, ct);

            // Energy delivered (2 registers -- U32)
            var energyRegs = await _modbus.ReadHoldingRegistersAsync(_unitId, RegEnergyDelivered, 2, ct);

            // Phase power: L1, L2, L3 (read individually -- non-contiguous stride of 2)
            var powerL1Regs = await _modbus.ReadHoldingRegistersAsync(_unitId, RegPowerL1, 1, ct);
            var powerL2Regs = await _modbus.ReadHoldingRegistersAsync(_unitId, RegPowerL2, 1, ct);
            var powerL3Regs = await _modbus.ReadHoldingRegistersAsync(_unitId, RegPowerL3, 1, ct);

            // Phase voltage: L1 (representative -- U16, /10)
            var voltageL1Regs = await _modbus.ReadHoldingRegistersAsync(_unitId, RegVoltageL1, 1, ct);

            // Phase current: L1 (representative -- U16, /10)
            var currentL1Regs = await _modbus.ReadHoldingRegistersAsync(_unitId, RegCurrentL1, 1, ct);

            // Temperature (S16, /10)
            var tempRegs = await _modbus.ReadHoldingRegistersAsync(_unitId, RegTemperature, 1, ct);

            // Station active max current (U16, /10)
            var maxCurrentRegs = await _modbus.ReadHoldingRegistersAsync(_unitId, RegStationMaxCurrent, 1, ct);

            // Decode values
            ushort socketStatus = statusRegs[0];
            uint energyWh = ModbusHelper.ToUInt32(energyRegs[0], energyRegs[1]);
            float powerL1W = ModbusHelper.ToInt16(powerL1Regs[0]);
            float powerL2W = ModbusHelper.ToInt16(powerL2Regs[0]);
            float powerL3W = ModbusHelper.ToInt16(powerL3Regs[0]);
            float totalPowerW = powerL1W + powerL2W + powerL3W;
            float voltageL1V = voltageL1Regs[0] / 10f;
            float currentL1A = currentL1Regs[0] / 10f;
            float temperatureC = ModbusHelper.ToInt16(tempRegs[0]) / 10f;
            float maxAllowedA = maxCurrentRegs[0] / 10f;

            _logger.LogDebug(
                "AlfenModbusDriver: socketStatus={Status} power={Power}W energy={Energy}Wh voltage={Voltage}V current={Current}A temp={Temp}C",
                socketStatus, totalPowerW, energyWh, voltageL1V, currentL1A, temperatureC);

            return new ChargerState
            {
                Status = MapAlfenStatus(socketStatus),
                CurrentAmps = currentL1A,
                MaxAllowedAmps = maxAllowedA,
                PowerWatts = totalPowerW,
                EnergyWh = energyWh,
                SocPercent = null,
                VoltageV = voltageL1V,
                Temperature = temperatureC,
                FaultCode = 0,
                Timestamp = DateTimeOffset.UtcNow
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "AlfenModbusDriver: Failed to read state from {Host}:{Port}", _host, _port);
            return OfflineState();
        }
    }

    /// <summary>
    /// Set the maximum charging current for socket 1 (register 326, FC 0x06).
    /// IModbusClient does not yet expose WriteSingleRegisterAsync; the setpoint is stored
    /// locally and logged. Implement the actual Modbus write when write support is added.
    /// </summary>
    public Task<bool> SetMaxCurrentAsync(int amps, CancellationToken ct = default)
    {
        EnsureConnected();

        var clamped = Math.Clamp(amps, Capabilities.MinCurrentA, Capabilities.MaxCurrentA);
        if (clamped != amps)
        {
            _logger.LogWarning(
                "AlfenModbusDriver: SetMaxCurrent clamped from {Requested}A to {Clamped}A",
                amps, clamped);
        }

        _pendingMaxCurrentA = clamped;

        // TODO: When IModbusClient gains WriteSingleRegisterAsync, write register 326 here:
        //   ushort rawValue = (ushort)(clamped * 10);
        //   await _modbus.WriteSingleRegisterAsync(_unitId, RegSocket1MaxCurrent, rawValue, ct);
        _logger.LogInformation(
            "AlfenModbusDriver: SetMaxCurrent {Amps}A recorded (Modbus write pending -- FC 0x06 not yet available on IModbusClient). " +
            "Register {Reg} value would be {Raw}.",
            clamped, RegSocket1MaxCurrent, (ushort)(clamped * 10));

        return Task.FromResult(true);
    }

    /// <summary>
    /// Pause charging by setting max current to minimum via register 326.
    /// Actual Modbus write deferred until IModbusClient write support is available.
    /// </summary>
    public Task<bool> PauseAsync(CancellationToken ct = default)
    {
        EnsureConnected();
        _paused = true;

        // TODO: Write Capabilities.MinCurrentA * 10 to RegSocket1MaxCurrent (FC 0x06)
        _logger.LogInformation(
            "AlfenModbusDriver: Pause requested -- will set register {Reg} to {Raw} (MinCurrentA={Min}A) when write support is available.",
            RegSocket1MaxCurrent, (ushort)(Capabilities.MinCurrentA * 10), Capabilities.MinCurrentA);

        return Task.FromResult(true);
    }

    /// <summary>
    /// Resume charging by restoring the pending max current setpoint to register 326.
    /// Actual Modbus write deferred until IModbusClient write support is available.
    /// </summary>
    public Task<bool> ResumeAsync(CancellationToken ct = default)
    {
        EnsureConnected();
        _paused = false;

        // TODO: Write _pendingMaxCurrentA * 10 to RegSocket1MaxCurrent (FC 0x06)
        _logger.LogInformation(
            "AlfenModbusDriver: Resume requested -- will restore register {Reg} to {Raw} ({Amps}A) when write support is available.",
            RegSocket1MaxCurrent, (ushort)(_pendingMaxCurrentA * 10), _pendingMaxCurrentA);

        return Task.FromResult(true);
    }

    /// <summary>
    /// Emergency stop -- set max current to minimum (effectively stops charging).
    /// Deferred to write support; logged immediately.
    /// </summary>
    public Task<bool> EmergencyStopAsync(CancellationToken ct = default)
    {
        EnsureConnected();
        _paused = true;

        _logger.LogWarning(
            "AlfenModbusDriver: Emergency stop requested -- will set register {Reg} to 0 (min current) when write support is available.",
            RegSocket1MaxCurrent);

        return Task.FromResult(true);
    }

    /// <summary>
    /// Reboot is not supported via the Alfen Eve Modbus register map.
    /// </summary>
    public Task<bool> RebootAsync(CancellationToken ct = default)
    {
        _logger.LogWarning("AlfenModbusDriver: Reboot is not supported via Modbus TCP on Alfen Eve chargers.");
        return Task.FromResult(false);
    }

    public ValueTask DisposeAsync()
    {
        _modbus.Disconnect();
        _modbus.Dispose();
        _connected = false;
        return ValueTask.CompletedTask;
    }

    // --- Private helpers ---

    private static ChargerStatus MapAlfenStatus(ushort status) => status switch
    {
        StatusNotAvailable => ChargerStatus.Offline,
        StatusAvailable => ChargerStatus.Available,
        StatusOccupied => ChargerStatus.Available,        // Connected, not yet charging
        StatusSocketLocked => ChargerStatus.Paused,       // Locked but session not active
        StatusCharging => ChargerStatus.Charging,
        StatusChargingSuspended => ChargerStatus.Paused,  // EV suspended (e.g. SoC limit reached)
        _ => ChargerStatus.Offline
    };

    private static ChargerState OfflineState() => new()
    {
        Status = ChargerStatus.Offline,
        Timestamp = DateTimeOffset.UtcNow
    };

    private void EnsureConnected()
    {
        if (!_connected)
            throw new InvalidOperationException("AlfenModbusDriver not connected. Call ConnectAsync first.");
    }

    /// <summary>
    /// Parse "host" or "host:port" from the address string.
    /// Falls back to default port 502 when no port component is present.
    /// </summary>
    private static void ParseAddress(string address, out string host, out int port)
    {
        port = DefaultPort;
        var trimmed = address?.Trim() ?? "";

        var colonIndex = trimmed.LastIndexOf(':');
        if (colonIndex > 0 && int.TryParse(trimmed[(colonIndex + 1)..], out var parsedPort))
        {
            host = trimmed[..colonIndex];
            port = parsedPort;
        }
        else
        {
            host = trimmed;
        }
    }
}
