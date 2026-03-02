using BizEnergy.Driver.Sdk.Base;
using BizEnergy.Driver.Sdk.Hardware;
using BizEnergy.Driver.Sdk.Ocpp;
using BizEnergy.Driver.Sdk.Ocpp.Payloads;
using BizEnergy.Driver.Sdk.Transport;
using BizEnergy.Driver.Sdk.Vendor;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Text.Json;

namespace BizEnergy.Driver.Sdk.Bridge;

/// <summary>
/// Wraps an <see cref="IChargerDriver"/> as a <see cref="DriverBase"/> for cloud communication.
/// Polls charger state and sends OCPP MeterValues; handles RemoteStart/Stop by delegating
/// to Pause/Resume on the hardware driver.
/// </summary>
public class ChargerDriverBridge : DriverBase
{
    private readonly IChargerDriver _charger;
    private readonly ILogger<ChargerDriverBridge> _log;
    private ChargerConnectionConfig? _connectionConfig;
    private int _transactionId;
    private bool _isCharging;

    public override string DriverId => _charger.DriverId;
    public override string DriverVersion => "0.2.0";

    public ChargerDriverBridge(
        IChargerDriver charger,
        IDriverTransport transport,
        IOptions<DriverOptions> options,
        ILogger<ChargerDriverBridge> logger)
        : base(transport, options, logger)
    {
        _charger = charger;
        _log = logger;
    }

    /// <summary>
    /// Set the hardware connection config before the bridge starts.
    /// Call this before the host is started if the charger needs ConnectAsync.
    /// </summary>
    public void SetConnectionConfig(ChargerConnectionConfig config)
    {
        _connectionConfig = config;
    }

    protected override async Task InitializeAsync(CancellationToken ct)
    {
        if (_connectionConfig is not null)
        {
            var connected = await _charger.ConnectAsync(_connectionConfig, ct);
            if (!connected)
                throw new InvalidOperationException($"Failed to connect charger driver '{_charger.DriverId}'");
        }

        _log.LogInformation("ChargerDriverBridge: initialized charger '{DriverId}'", _charger.DriverId);
    }

    protected override async Task OnConnectedAsync(CancellationToken ct)
    {
        await SendOcppCallAsync(OcppActions.BootNotification, new BootNotificationRequest
        {
            ChargePointVendor = "BizEnergy",
            ChargePointModel = _charger.DriverId,
            FirmwareVersion = DriverVersion
        }, ct);

        var state = await _charger.GetStateAsync(ct);
        var ocppStatus = MapToOcppStatus(state.Status);

        await SendOcppCallAsync(OcppActions.StatusNotification, new StatusNotificationRequest
        {
            ConnectorId = 1,
            Status = ocppStatus,
            ErrorCode = state.FaultCode != 0 ? "OtherError" : "NoError"
        }, ct);
    }

    protected override async Task<OcppFrame> HandleOcppCallAsync(OcppCall call, CancellationToken ct)
    {
        _log.LogInformation("ChargerDriverBridge: OCPP call '{Action}'", call.Action);

        switch (call.Action)
        {
            case OcppActions.RemoteStartTransaction:
                var resumed = await _charger.ResumeAsync(ct);
                if (resumed)
                {
                    _isCharging = true;
                    _transactionId = Random.Shared.Next(1000, 99999);
                    _ = Task.Run(async () =>
                    {
                        await SendOcppCallAsync(OcppActions.StartTransaction, new StartTransactionRequest
                        {
                            ConnectorId = 1,
                            IdTag = "BRIDGE-TAG",
                            MeterStart = 0,
                            Timestamp = DateTimeOffset.UtcNow
                        }, CancellationToken.None);
                        await SendOcppCallAsync(OcppActions.StatusNotification, new StatusNotificationRequest
                        {
                            ConnectorId = 1, Status = "Charging", ErrorCode = "NoError"
                        }, CancellationToken.None);
                    }, ct);
                }
                return OcppFrame.FromCallResult(new OcppCallResult(call.UniqueId,
                    new { status = resumed ? "Accepted" : "Rejected" }));

            case OcppActions.RemoteStopTransaction:
                var paused = await _charger.PauseAsync(ct);
                if (paused)
                {
                    _isCharging = false;
                    _ = Task.Run(async () =>
                    {
                        var finalState = await _charger.GetStateAsync(CancellationToken.None);
                        await SendOcppCallAsync(OcppActions.StopTransaction, new StopTransactionRequest
                        {
                            TransactionId = _transactionId,
                            MeterStop = (int)finalState.EnergyWh,
                            Timestamp = DateTimeOffset.UtcNow,
                            Reason = "Remote"
                        }, CancellationToken.None);
                        await SendOcppCallAsync(OcppActions.StatusNotification, new StatusNotificationRequest
                        {
                            ConnectorId = 1, Status = "Available", ErrorCode = "NoError"
                        }, CancellationToken.None);
                    }, ct);
                }
                return OcppFrame.FromCallResult(new OcppCallResult(call.UniqueId,
                    new { status = paused ? "Accepted" : "Rejected" }));

            case OcppActions.SetChargingProfile:
                var profileJson = call.Payload is JsonElement je ? je.GetRawText() : "{}";
                var profile = JsonSerializer.Deserialize<SetChargingProfileRequest>(profileJson,
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                if (profile?.CsChargingProfiles?.ChargingSchedule?.ChargingSchedulePeriod is { Count: > 0 } periods)
                {
                    var limitAmps = (int)periods[0].Limit;
                    await _charger.SetMaxCurrentAsync(limitAmps, ct);
                }
                return OcppFrame.FromCallResult(new OcppCallResult(call.UniqueId, new { status = "Accepted" }));

            case OcppActions.Reset:
                await _charger.RebootAsync(ct);
                return OcppFrame.FromCallResult(new OcppCallResult(call.UniqueId, new { status = "Accepted" }));

            default:
                return OcppFrame.FromCallResult(new OcppCallResult(call.UniqueId, new { status = "NotSupported" }));
        }
    }

    protected override Task<VendorResponse> HandleVendorCommandAsync(VendorCommand cmd, CancellationToken ct)
    {
        return cmd.Command switch
        {
            "emergencyStop" => HandleEmergencyStop(ct),
            "setMaxCurrent" => HandleSetMaxCurrent(cmd, ct),
            _ => Task.FromResult(VendorResponse.Failed(_charger.DriverId, $"Unknown command: {cmd.Command}"))
        };
    }

    private async Task<VendorResponse> HandleEmergencyStop(CancellationToken ct)
    {
        var result = await _charger.EmergencyStopAsync(ct);
        return result
            ? VendorResponse.Success(_charger.DriverId)
            : VendorResponse.Failed(_charger.DriverId, "Emergency stop failed");
    }

    private async Task<VendorResponse> HandleSetMaxCurrent(VendorCommand cmd, CancellationToken ct)
    {
        if (cmd.Params is JsonElement p && p.TryGetProperty("amps", out var ampsEl))
        {
            var amps = ampsEl.GetInt32();
            var result = await _charger.SetMaxCurrentAsync(amps, ct);
            return result
                ? VendorResponse.Success(_charger.DriverId, new { amps })
                : VendorResponse.Failed(_charger.DriverId, "SetMaxCurrent failed");
        }
        return VendorResponse.Failed(_charger.DriverId, "Missing 'amps' parameter");
    }

    protected override async Task RunPollingLoopAsync(CancellationToken ct)
    {
        _log.LogInformation("ChargerDriverBridge: polling loop started (interval: {Interval}ms)", Options.PollIntervalMs);

        while (!ct.IsCancellationRequested)
        {
            await Task.Delay(Options.PollIntervalMs, ct);

            try
            {
                var state = await _charger.GetStateAsync(ct);

                await SendOcppCallAsync(OcppActions.MeterValues, new MeterValuesRequest
                {
                    ConnectorId = 1,
                    TransactionId = _isCharging ? _transactionId : null,
                    MeterValue = new List<MeterValue>
                    {
                        new()
                        {
                            Timestamp = state.Timestamp,
                            SampledValue = new List<SampledValue>
                            {
                                new() { Value = state.PowerWatts.ToString("F1"), Measurand = "Power.Active.Import", Unit = "W" },
                                new() { Value = state.EnergyWh.ToString("F0"), Measurand = "Energy.Active.Import.Register", Unit = "Wh" },
                                new() { Value = state.CurrentAmps.ToString("F1"), Measurand = "Current.Import", Unit = "A" },
                                new() { Value = state.VoltageV.ToString("F1"), Measurand = "Voltage", Unit = "V" }
                            }
                        }
                    }
                }, ct);
            }
            catch (Exception ex)
            {
                _log.LogWarning(ex, "ChargerDriverBridge: polling error — will retry next cycle");
            }
        }
    }

    private static string MapToOcppStatus(ChargerStatus status) => status switch
    {
        ChargerStatus.Available => "Available",
        ChargerStatus.Charging => "Charging",
        ChargerStatus.Paused => "SuspendedEV",
        ChargerStatus.Faulted => "Faulted",
        ChargerStatus.Finishing => "Finishing",
        _ => "Unavailable"
    };
}
