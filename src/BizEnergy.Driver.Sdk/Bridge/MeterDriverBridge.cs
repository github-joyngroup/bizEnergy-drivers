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
/// Wraps an <see cref="IMeterProvider"/> as a <see cref="DriverBase"/> for cloud communication.
/// Polls meter readings and sends per-phase MeterValues via OCPP.
/// </summary>
public class MeterDriverBridge : DriverBase
{
    private readonly IMeterProvider _meter;
    private readonly ILogger<MeterDriverBridge> _log;
    private MeterConnectionConfig? _connectionConfig;

    public override string DriverId => _meter.DriverId;
    public override string DriverVersion => "0.2.0";

    public MeterDriverBridge(
        IMeterProvider meter,
        IDriverTransport transport,
        IOptions<DriverOptions> options,
        ILogger<MeterDriverBridge> logger)
        : base(transport, options, logger)
    {
        _meter = meter;
        _log = logger;
    }

    public void SetConnectionConfig(MeterConnectionConfig config)
    {
        _connectionConfig = config;
    }

    protected override async Task InitializeAsync(CancellationToken ct)
    {
        if (_connectionConfig is not null)
        {
            var connected = await _meter.ConnectAsync(_connectionConfig, ct);
            if (!connected)
                throw new InvalidOperationException($"Failed to connect meter driver '{_meter.DriverId}'");
        }

        _log.LogInformation("MeterDriverBridge: initialized meter '{DriverId}'", _meter.DriverId);
    }

    protected override async Task OnConnectedAsync(CancellationToken ct)
    {
        await SendOcppCallAsync(OcppActions.BootNotification, new BootNotificationRequest
        {
            ChargePointVendor = "BizEnergy",
            ChargePointModel = _meter.DriverId,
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
        return Task.FromResult(VendorResponse.Failed(_meter.DriverId, $"Unknown command: {cmd.Command}"));
    }

    protected override async Task RunPollingLoopAsync(CancellationToken ct)
    {
        _log.LogInformation("MeterDriverBridge: polling loop started (interval: {Interval}ms)", Options.PollIntervalMs);

        while (!ct.IsCancellationRequested)
        {
            await Task.Delay(Options.PollIntervalMs, ct);

            try
            {
                var reading = await _meter.ReadAsync(ct);
                var energy = await _meter.ReadEnergyAsync(ct);

                await SendOcppCallAsync(OcppActions.MeterValues, new MeterValuesRequest
                {
                    ConnectorId = 0,
                    MeterValue = new List<MeterValue>
                    {
                        new()
                        {
                            Timestamp = reading.Timestamp,
                            SampledValue = new List<SampledValue>
                            {
                                new() { Value = reading.TotalPowerW.ToString("F1"), Measurand = "Power.Active.Import", Unit = "W" },
                                new() { Value = energy.TotalImportWh.ToString("F0"), Measurand = "Energy.Active.Import.Register", Unit = "Wh" },
                                new() { Value = reading.VoltageL1.ToString("F1"), Measurand = "Voltage", Unit = "V", Phase = "L1" },
                                new() { Value = reading.VoltageL2.ToString("F1"), Measurand = "Voltage", Unit = "V", Phase = "L2" },
                                new() { Value = reading.VoltageL3.ToString("F1"), Measurand = "Voltage", Unit = "V", Phase = "L3" },
                                new() { Value = reading.CurrentL1.ToString("F1"), Measurand = "Current.Import", Unit = "A", Phase = "L1" },
                                new() { Value = reading.CurrentL2.ToString("F1"), Measurand = "Current.Import", Unit = "A", Phase = "L2" },
                                new() { Value = reading.CurrentL3.ToString("F1"), Measurand = "Current.Import", Unit = "A", Phase = "L3" },
                                new() { Value = reading.PowerL1W.ToString("F1"), Measurand = "Power.Active.Import", Unit = "W", Phase = "L1" },
                                new() { Value = reading.PowerL2W.ToString("F1"), Measurand = "Power.Active.Import", Unit = "W", Phase = "L2" },
                                new() { Value = reading.PowerL3W.ToString("F1"), Measurand = "Power.Active.Import", Unit = "W", Phase = "L3" },
                                new() { Value = reading.PowerFactor.ToString("F2"), Measurand = "Power.Factor" },
                                new() { Value = reading.FrequencyHz.ToString("F2"), Measurand = "Frequency" }
                            }
                        }
                    }
                }, ct);
            }
            catch (Exception ex)
            {
                _log.LogWarning(ex, "MeterDriverBridge: polling error — will retry next cycle");
            }
        }
    }
}
