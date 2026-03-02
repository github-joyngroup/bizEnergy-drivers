using BizEnergy.Driver.Sdk.Hardware;
using Microsoft.Extensions.Logging;

namespace BizEnergy.Driver.Examples.Meters;

/// <summary>
/// Schneider Electric PowerLogic PM5100 series energy meter via Modbus TCP.
/// Register map: IEEE 754 float32 (big-endian, 2 holding registers per value).
/// Energy counters at 3203/3219 are int64 (4 registers) in Wh.
/// </summary>
public sealed class SchneiderPm5100ModbusDriver : IMeterProvider
{
    private readonly IModbusClient _modbus;
    private readonly ILogger<SchneiderPm5100ModbusDriver> _logger;
    private MeterConnectionConfig _config = new();
    private bool _connected;

    // --- Current (float32, A) ---
    private const ushort RegCurrentL1 = 2999; // 0x0BB7 — also written as 1-based address 3000 in some docs
    private const ushort RegCurrentL2 = 3001;
    private const ushort RegCurrentL3 = 3003;

    // --- Voltage L-N (float32, V) ---
    private const ushort RegVoltageL1N = 3027;
    private const ushort RegVoltageL2N = 3029;
    private const ushort RegVoltageL3N = 3031;

    // --- Active power per phase (float32, W) ---
    private const ushort RegPowerL1 = 3053;
    private const ushort RegPowerL2 = 3055;
    private const ushort RegPowerL3 = 3057;

    // --- Total active power (float32, W) ---
    private const ushort RegTotalPower = 3059;

    // --- Power factor (float32) ---
    private const ushort RegPfL1 = 3077;
    private const ushort RegPfL2 = 3079;
    private const ushort RegPfL3 = 3081;
    private const ushort RegPfTotal = 3083;

    // --- Frequency (float32, Hz) ---
    private const ushort RegFrequency = 3109;

    // --- Energy counters (int64, 4 registers, Wh) ---
    // Import total: register 3203 (4 registers)
    // Export total: register 3219 (4 registers)
    // Note: some firmware revisions store kWh float32 at 3207/3223 — we use the int64 counters.
    private const ushort RegEnergyImport = 3203;
    private const ushort RegEnergyExport = 3219;

    public SchneiderPm5100ModbusDriver(IModbusClient modbus, ILogger<SchneiderPm5100ModbusDriver> logger)
    {
        _modbus = modbus;
        _logger = logger;
    }

    public string DriverId => "schneider-pm5100-modbus";

    public async Task<bool> ConnectAsync(MeterConnectionConfig config, CancellationToken ct = default)
    {
        _config = config;
        try
        {
            await _modbus.ConnectAsync(config.Host, config.Port, ct);
            _connected = true;
            _logger.LogInformation(
                "Schneider PM5100 connected to {Host}:{Port} unit={Unit}",
                config.Host, config.Port, config.ModbusAddress);
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Schneider PM5100 connection failed to {Host}:{Port}", config.Host, config.Port);
            return false;
        }
    }

    public async Task<MeterReading> ReadAsync(CancellationToken ct = default)
    {
        EnsureConnected();
        byte unitId = (byte)_config.ModbusAddress;

        // Read current L1-L3: 3 float32s starting at 2999 (6 registers)
        // Registers 2999, 3001, 3003 — 2 regs each, but there is a gap pattern.
        // Read them individually to avoid crossing non-contiguous blocks.
        var currentL1Regs = await _modbus.ReadHoldingRegistersAsync(unitId, RegCurrentL1, 2, ct);
        var currentL2Regs = await _modbus.ReadHoldingRegistersAsync(unitId, RegCurrentL2, 2, ct);
        var currentL3Regs = await _modbus.ReadHoldingRegistersAsync(unitId, RegCurrentL3, 2, ct);

        // Read voltage L1-N through L3-N: 3 float32s starting at 3027 (6 consecutive registers)
        var voltageRegs = await _modbus.ReadHoldingRegistersAsync(unitId, RegVoltageL1N, 6, ct);

        // Read active power L1-L3 + total: 4 float32s starting at 3053 (8 consecutive registers)
        var powerRegs = await _modbus.ReadHoldingRegistersAsync(unitId, RegPowerL1, 8, ct);

        // Read power factor total at 3083 (2 registers — skip per-phase PF to reduce transactions)
        var pfRegs = await _modbus.ReadHoldingRegistersAsync(unitId, RegPfTotal, 2, ct);

        // Read frequency at 3109 (2 registers)
        var freqRegs = await _modbus.ReadHoldingRegistersAsync(unitId, RegFrequency, 2, ct);

        float powerL1 = ModbusHelper.ToFloat32(powerRegs[0], powerRegs[1]);
        float powerL2 = ModbusHelper.ToFloat32(powerRegs[2], powerRegs[3]);
        float powerL3 = ModbusHelper.ToFloat32(powerRegs[4], powerRegs[5]);
        float totalPower = ModbusHelper.ToFloat32(powerRegs[6], powerRegs[7]);

        return new MeterReading
        {
            Role = _config.Role,
            TotalPowerW = totalPower,
            PowerL1W = powerL1,
            PowerL2W = powerL2,
            PowerL3W = powerL3,
            VoltageL1 = ModbusHelper.ToFloat32(voltageRegs[0], voltageRegs[1]),
            VoltageL2 = ModbusHelper.ToFloat32(voltageRegs[2], voltageRegs[3]),
            VoltageL3 = ModbusHelper.ToFloat32(voltageRegs[4], voltageRegs[5]),
            CurrentL1 = ModbusHelper.ToFloat32(currentL1Regs[0], currentL1Regs[1]),
            CurrentL2 = ModbusHelper.ToFloat32(currentL2Regs[0], currentL2Regs[1]),
            CurrentL3 = ModbusHelper.ToFloat32(currentL3Regs[0], currentL3Regs[1]),
            PowerFactor = ModbusHelper.ToFloat32(pfRegs[0], pfRegs[1]),
            FrequencyHz = ModbusHelper.ToFloat32(freqRegs[0], freqRegs[1]),
            Timestamp = DateTimeOffset.UtcNow
        };
    }

    public async Task<MeterEnergy> ReadEnergyAsync(CancellationToken ct = default)
    {
        EnsureConnected();
        byte unitId = (byte)_config.ModbusAddress;

        // Energy import: int64 at register 3203 (4 registers, big-endian, Wh)
        var importRegs = await _modbus.ReadHoldingRegistersAsync(unitId, RegEnergyImport, 4, ct);
        // Energy export: int64 at register 3219 (4 registers, big-endian, Wh)
        var exportRegs = await _modbus.ReadHoldingRegistersAsync(unitId, RegEnergyExport, 4, ct);

        long importWh = ToInt64BigEndian(importRegs);
        long exportWh = ToInt64BigEndian(exportRegs);

        return new MeterEnergy
        {
            TotalImportWh = importWh,
            TotalExportWh = exportWh,
            TodayImportWh = 0,  // PM5100 does not expose daily counters via standard Modbus
            TodayExportWh = 0,
            Timestamp = DateTimeOffset.UtcNow
        };
    }

    public async Task<bool> PingAsync(CancellationToken ct = default)
    {
        try
        {
            await _modbus.ReadHoldingRegistersAsync((byte)_config.ModbusAddress, RegFrequency, 2, ct);
            return true;
        }
        catch { return false; }
    }

    public ValueTask DisposeAsync()
    {
        _modbus.Disconnect();
        _modbus.Dispose();
        _connected = false;
        return ValueTask.CompletedTask;
    }

    // --- Private helpers ---

    private void EnsureConnected()
    {
        if (!_connected)
            throw new InvalidOperationException("Not connected. Call ConnectAsync first.");
    }

    /// <summary>
    /// Combine four 16-bit Modbus registers into a signed int64 (big-endian word order).
    /// Register order: [word0 (MSW), word1, word2, word3 (LSW)].
    /// </summary>
    private static long ToInt64BigEndian(ushort[] regs)
    {
        // regs[0] = most significant 16 bits
        ulong value =
            ((ulong)regs[0] << 48) |
            ((ulong)regs[1] << 32) |
            ((ulong)regs[2] << 16) |
            (ulong)regs[3];
        return (long)value;
    }
}
