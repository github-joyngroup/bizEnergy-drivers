using BizEnergy.Driver.Sdk.Base;
using BizEnergy.Driver.Sdk.Hardware;
using BizEnergy.Driver.Sdk.Ocpp;
using BizEnergy.Driver.Sdk.Ocpp.Payloads;
using BizEnergy.Driver.Sdk.Transport;
using BizEnergy.Driver.Sdk.Vendor;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BizEnergy.Driver.Sdk.Bridge;

/// <summary>
/// Wraps an <see cref="IInverterDriver"/> as a <see cref="DriverBase"/> for cloud communication.
/// Polls inverter state and sends solar/grid/battery power as OCPP MeterValues.
/// </summary>
public class InverterDriverBridge : DriverBase
{
    private readonly IInverterDriver _inverter;
    private readonly ILogger<InverterDriverBridge> _log;
    private InverterConnectionConfig? _connectionConfig;

    public override string DriverId => _inverter.DriverId;
    public override string DriverVersion => "0.2.0";

    public InverterDriverBridge(
        IInverterDriver inverter,
        IDriverTransport transport,
        IOptions<DriverOptions> options,
        ILogger<InverterDriverBridge> logger)
        : base(transport, options, logger)
    {
        _inverter = inverter;
        _log = logger;
    }

    public void SetConnectionConfig(InverterConnectionConfig config)
    {
        _connectionConfig = config;
    }

    protected override async Task InitializeAsync(CancellationToken ct)
    {
        if (_connectionConfig is not null)
        {
            var connected = await _inverter.ConnectAsync(_connectionConfig, ct);
            if (!connected)
                throw new InvalidOperationException($"Failed to connect inverter driver '{_inverter.DriverId}'");
        }

        _log.LogInformation("InverterDriverBridge: initialized inverter '{DriverId}'", _inverter.DriverId);
    }

    protected override async Task OnConnectedAsync(CancellationToken ct)
    {
        await SendOcppCallAsync(OcppActions.BootNotification, new BootNotificationRequest
        {
            ChargePointVendor = "BizEnergy",
            ChargePointModel = _inverter.DriverId,
            FirmwareVersion = DriverVersion
        }, ct);

        await SendOcppCallAsync(OcppActions.StatusNotification, new StatusNotificationRequest
        {
            ConnectorId = 0,
            Status = "Available",
            ErrorCode = "NoError"
        }, ct);
    }

    protected override Task<OcppFrame> HandleOcppCallAsync(OcppCall call, CancellationToken ct)
    {
        return Task.FromResult(OcppFrame.FromCallResult(
            new OcppCallResult(call.UniqueId, new { status = "NotSupported" })));
    }

    protected override Task<VendorResponse> HandleVendorCommandAsync(VendorCommand cmd, CancellationToken ct)
    {
        return Task.FromResult(VendorResponse.Failed(_inverter.DriverId, $"Unknown command: {cmd.Command}"));
    }

    protected override async Task RunPollingLoopAsync(CancellationToken ct)
    {
        _log.LogInformation("InverterDriverBridge: polling loop started (interval: {Interval}ms)", Options.PollIntervalMs);

        while (!ct.IsCancellationRequested)
        {
            await Task.Delay(Options.PollIntervalMs, ct);

            try
            {
                var state = await _inverter.ReadStateAsync(ct);
                var energy = await _inverter.ReadEnergyAsync(ct);

                var sampledValues = new List<SampledValue>
                {
                    new() { Value = state.SolarPowerW.ToString("F1"), Measurand = "Power.Active.Import", Unit = "W", Phase = "L1", Context = "Sample.Periodic" },
                    new() { Value = state.GridPowerW.ToString("F1"), Measurand = "Power.Active.Import", Unit = "W", Phase = "L2", Context = "Sample.Periodic" },
                    new() { Value = state.BatteryPowerW.ToString("F1"), Measurand = "Power.Active.Import", Unit = "W", Phase = "L3", Context = "Sample.Periodic" },
                    new() { Value = (energy.TotalSolarKwh * 1000f).ToString("F0"), Measurand = "Energy.Active.Import.Register", Unit = "Wh" }
                };

                if (state.BatterySocPct.HasValue)
                    sampledValues.Add(new() { Value = state.BatterySocPct.Value.ToString("F1"), Measurand = "SoC", Unit = "Percent" });

                // Per-phase grid measurements
                if (state.GridL1Voltage > 0)
                {
                    sampledValues.Add(new() { Value = state.GridL1Voltage.ToString("F1"), Measurand = "Voltage", Unit = "V", Phase = "L1" });
                    sampledValues.Add(new() { Value = state.GridL2Voltage.ToString("F1"), Measurand = "Voltage", Unit = "V", Phase = "L2" });
                    sampledValues.Add(new() { Value = state.GridL3Voltage.ToString("F1"), Measurand = "Voltage", Unit = "V", Phase = "L3" });
                    sampledValues.Add(new() { Value = state.GridL1Current.ToString("F1"), Measurand = "Current.Import", Unit = "A", Phase = "L1" });
                    sampledValues.Add(new() { Value = state.GridL2Current.ToString("F1"), Measurand = "Current.Import", Unit = "A", Phase = "L2" });
                    sampledValues.Add(new() { Value = state.GridL3Current.ToString("F1"), Measurand = "Current.Import", Unit = "A", Phase = "L3" });
                }

                await SendOcppCallAsync(OcppActions.MeterValues, new MeterValuesRequest
                {
                    ConnectorId = 0,
                    MeterValue = new List<MeterValue>
                    {
                        new()
                        {
                            Timestamp = state.Timestamp,
                            SampledValue = sampledValues
                        }
                    }
                }, ct);
            }
            catch (Exception ex)
            {
                _log.LogWarning(ex, "InverterDriverBridge: polling error — will retry next cycle");
            }
        }
    }
}
