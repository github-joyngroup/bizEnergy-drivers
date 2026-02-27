using BizEnergy.Driver.Sdk.Base;
using BizEnergy.Driver.Sdk.Ocpp;
using BizEnergy.Driver.Sdk.Ocpp.Payloads;
using BizEnergy.Driver.Sdk.Transport;
using BizEnergy.Driver.Sdk.Vendor;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BizEnergy.Driver.Examples.ModbusMeter;

/// <summary>
/// Example driver that reads energy data from a Modbus TCP meter.
/// Demonstrates how to translate Modbus registers to OCPP MeterValues.
///
/// This is a reference implementation — adapt the register addresses
/// and data formats to match your specific meter model.
///
/// Common Modbus energy meters: Eastron SDM630, Schneider PM5xxx, ABB B2x.
/// </summary>
public class ModbusMeterDriver : DriverBase
{
    private readonly ILogger<ModbusMeterDriver> _log;

    // In a real driver, you'd use a Modbus library like NModbus4 or FluentModbus
    // This example shows the structure without requiring a Modbus dependency

    public override string DriverId => "modbus-meter";
    public override string DriverVersion => "0.1.0";

    public ModbusMeterDriver(
        IDriverTransport transport,
        IOptions<DriverOptions> options,
        ILogger<ModbusMeterDriver> logger)
        : base(transport, options, logger)
    {
        _log = logger;
    }

    protected override Task InitializeAsync(CancellationToken ct)
    {
        _log.LogInformation("Modbus meter driver initializing");

        // In a real driver, you would:
        // 1. Read Modbus connection settings from configuration
        // 2. Open TCP connection to the meter (e.g., 192.168.x.x:502)
        // 3. Verify communication by reading a known register

        // var modbusClient = new ModbusTcpClient();
        // await modbusClient.ConnectAsync("METER_IP_ADDRESS", 502, ct);

        _log.LogInformation("Modbus connection established (simulated)");
        return Task.CompletedTask;
    }

    protected override async Task OnConnectedAsync(CancellationToken ct)
    {
        await SendOcppCallAsync(OcppActions.BootNotification, new BootNotificationRequest
        {
            ChargePointVendor = "YourCompany",
            ChargePointModel = "ModbusMeter",
            ChargePointSerialNumber = "METER_SERIAL_001",
            FirmwareVersion = DriverVersion
        }, ct);

        await SendOcppCallAsync(OcppActions.StatusNotification, new StatusNotificationRequest
        {
            ConnectorId = 0, // Connector 0 = meter/site level
            Status = "Available",
            ErrorCode = "NoError"
        }, ct);
    }

    protected override Task<OcppFrame> HandleOcppCallAsync(OcppCall call, CancellationToken ct)
    {
        _log.LogInformation("OCPP call: {Action}", call.Action);

        // Meters typically don't receive many commands from the cloud,
        // but we handle the basics for completeness
        return call.Action switch
        {
            OcppActions.Reset => Task.FromResult(OcppFrame.FromCallResult(
                new OcppCallResult(call.UniqueId, new { status = "Accepted" }))),
            _ => Task.FromResult(OcppFrame.FromCallResult(
                new OcppCallResult(call.UniqueId, new { status = "NotSupported" })))
        };
    }

    protected override Task<VendorResponse> HandleVendorCommandAsync(VendorCommand cmd, CancellationToken ct)
    {
        _log.LogInformation("Vendor command: {Command}", cmd.Command);

        return cmd.Command switch
        {
            "readRegister" => HandleReadRegister(cmd),
            _ => Task.FromResult(VendorResponse.Failed("modbus-meter", $"Unknown command: {cmd.Command}"))
        };
    }

    private Task<VendorResponse> HandleReadRegister(VendorCommand cmd)
    {
        // Example: custom command to read a specific Modbus register on demand
        // In reality, you'd parse cmd.Params for register address and count
        return Task.FromResult(VendorResponse.Success("modbus-meter", new
        {
            register = 0,
            value = 0.0,
            note = "Implement actual Modbus read here"
        }));
    }

    protected override async Task RunPollingLoopAsync(CancellationToken ct)
    {
        _log.LogInformation("Meter polling loop started (interval: {Interval}ms)", Options.PollIntervalMs);

        while (!ct.IsCancellationRequested)
        {
            await Task.Delay(Options.PollIntervalMs, ct);

            try
            {
                var readings = ReadMeterData();
                await SendMeterValues(readings, ct);
            }
            catch (Exception ex)
            {
                _log.LogWarning(ex, "Failed to read meter data — will retry next cycle");
            }
        }
    }

    /// <summary>
    /// Read data from the Modbus meter.
    /// In a real driver, this would use a Modbus library to read registers.
    /// </summary>
    private MeterReadings ReadMeterData()
    {
        // ──────────────────────────────────────────────────
        // EXAMPLE: Eastron SDM630 Modbus Register Map
        // ──────────────────────────────────────────────────
        // Register 0x0000 (0)   — Phase 1 Voltage (V)     — Float32
        // Register 0x0002 (2)   — Phase 2 Voltage (V)     — Float32
        // Register 0x0004 (4)   — Phase 3 Voltage (V)     — Float32
        // Register 0x0006 (6)   — Phase 1 Current (A)     — Float32
        // Register 0x0008 (8)   — Phase 2 Current (A)     — Float32
        // Register 0x000A (10)  — Phase 3 Current (A)     — Float32
        // Register 0x000C (12)  — Phase 1 Power (W)       — Float32
        // Register 0x0034 (52)  — Total Power (W)         — Float32
        // Register 0x0156 (342) — Total Energy (kWh)      — Float32
        //
        // var voltage1 = await modbusClient.ReadFloat32Async(slaveId: 1, register: 0);
        // var current1 = await modbusClient.ReadFloat32Async(slaveId: 1, register: 6);
        // var totalPower = await modbusClient.ReadFloat32Async(slaveId: 1, register: 52);
        // var totalEnergy = await modbusClient.ReadFloat32Async(slaveId: 1, register: 342);

        // Simulated readings for this example
        var rng = new Random();
        return new MeterReadings
        {
            VoltageL1 = 230.0 + rng.NextDouble() * 5,
            VoltageL2 = 230.0 + rng.NextDouble() * 5,
            VoltageL3 = 230.0 + rng.NextDouble() * 5,
            CurrentL1 = 10.0 + rng.NextDouble() * 5,
            CurrentL2 = 8.0 + rng.NextDouble() * 5,
            CurrentL3 = 12.0 + rng.NextDouble() * 5,
            TotalPowerW = 5000.0 + rng.NextDouble() * 2000,
            TotalEnergyWh = 150000 + rng.Next(0, 100)
        };
    }

    private async Task SendMeterValues(MeterReadings readings, CancellationToken ct)
    {
        await SendOcppCallAsync(OcppActions.MeterValues, new MeterValuesRequest
        {
            ConnectorId = 0,
            MeterValue = new List<MeterValue>
            {
                new()
                {
                    Timestamp = DateTimeOffset.UtcNow,
                    SampledValue = new List<SampledValue>
                    {
                        new() { Value = readings.TotalPowerW.ToString("F1"), Measurand = "Power.Active.Import", Unit = "W" },
                        new() { Value = readings.TotalEnergyWh.ToString("F0"), Measurand = "Energy.Active.Import.Register", Unit = "Wh" },
                        new() { Value = readings.VoltageL1.ToString("F1"), Measurand = "Voltage", Unit = "V", Phase = "L1" },
                        new() { Value = readings.VoltageL2.ToString("F1"), Measurand = "Voltage", Unit = "V", Phase = "L2" },
                        new() { Value = readings.VoltageL3.ToString("F1"), Measurand = "Voltage", Unit = "V", Phase = "L3" },
                        new() { Value = readings.CurrentL1.ToString("F1"), Measurand = "Current.Import", Unit = "A", Phase = "L1" },
                        new() { Value = readings.CurrentL2.ToString("F1"), Measurand = "Current.Import", Unit = "A", Phase = "L2" },
                        new() { Value = readings.CurrentL3.ToString("F1"), Measurand = "Current.Import", Unit = "A", Phase = "L3" }
                    }
                }
            }
        }, ct);
    }

    private record MeterReadings
    {
        public double VoltageL1 { get; init; }
        public double VoltageL2 { get; init; }
        public double VoltageL3 { get; init; }
        public double CurrentL1 { get; init; }
        public double CurrentL2 { get; init; }
        public double CurrentL3 { get; init; }
        public double TotalPowerW { get; init; }
        public double TotalEnergyWh { get; init; }
    }
}
