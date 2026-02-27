using BizEnergy.Driver.Sdk.Base;
using BizEnergy.Driver.Sdk.Ocpp;
using BizEnergy.Driver.Sdk.Ocpp.Payloads;
using BizEnergy.Driver.Sdk.Transport;
using BizEnergy.Driver.Sdk.Vendor;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BizEnergy.Driver.Examples.OcppSimulator;

/// <summary>
/// Simulates an OCPP 1.6 charger — generates fake data for testing.
/// No real hardware needed. Useful for development and integration testing.
/// </summary>
public class OcppSimulatorDriver : DriverBase
{
    private readonly ILogger<OcppSimulatorDriver> _log;
    private readonly Random _rng = new();
    private bool _isCharging;
    private int _transactionId;
    private double _energyWh;
    private double _currentAmps = 16.0;

    public override string DriverId => "ocpp-simulator";
    public override string DriverVersion => "0.1.0";

    public OcppSimulatorDriver(
        IDriverTransport transport,
        IOptions<DriverOptions> options,
        ILogger<OcppSimulatorDriver> logger)
        : base(transport, options, logger)
    {
        _log = logger;
    }

    protected override Task InitializeAsync(CancellationToken ct)
    {
        _log.LogInformation("OCPP Simulator initializing — no hardware needed");
        return Task.CompletedTask;
    }

    protected override async Task OnConnectedAsync(CancellationToken ct)
    {
        _log.LogInformation("Connected — sending BootNotification");

        await SendOcppCallAsync(OcppActions.BootNotification, new BootNotificationRequest
        {
            ChargePointVendor = "BizEnergy",
            ChargePointModel = "Simulator",
            ChargePointSerialNumber = "SIM-001",
            FirmwareVersion = DriverVersion
        }, ct);

        await SendOcppCallAsync(OcppActions.StatusNotification, new StatusNotificationRequest
        {
            ConnectorId = 1,
            Status = "Available",
            ErrorCode = "NoError"
        }, ct);
    }

    protected override Task<OcppFrame> HandleOcppCallAsync(OcppCall call, CancellationToken ct)
    {
        _log.LogInformation("Received: {Action}", call.Action);

        return call.Action switch
        {
            OcppActions.RemoteStartTransaction => HandleRemoteStart(call),
            OcppActions.RemoteStopTransaction => HandleRemoteStop(call),
            OcppActions.SetChargingProfile => HandleSetProfile(call),
            OcppActions.Reset => HandleReset(call),
            _ => Task.FromResult(OcppFrame.FromCallResult(
                new OcppCallResult(call.UniqueId, new { status = "Accepted" })))
        };
    }

    private async Task<OcppFrame> HandleRemoteStart(OcppCall call)
    {
        _isCharging = true;
        _transactionId = _rng.Next(1000, 9999);
        _energyWh = 0;
        _log.LogInformation("Charging started (txn={TransactionId})", _transactionId);

        _ = Task.Run(async () =>
        {
            await Task.Delay(100);
            await SendOcppCallAsync(OcppActions.StartTransaction, new StartTransactionRequest
            {
                ConnectorId = 1,
                IdTag = "SIM-TAG-001",
                MeterStart = 0,
                Timestamp = DateTimeOffset.UtcNow
            }, CancellationToken.None);

            await SendOcppCallAsync(OcppActions.StatusNotification, new StatusNotificationRequest
            {
                ConnectorId = 1,
                Status = "Charging",
                ErrorCode = "NoError"
            }, CancellationToken.None);
        });

        return OcppFrame.FromCallResult(new OcppCallResult(call.UniqueId, new { status = "Accepted" }));
    }

    private async Task<OcppFrame> HandleRemoteStop(OcppCall call)
    {
        _isCharging = false;
        _log.LogInformation("Charging stopped (txn={TransactionId}, energy={Energy:F0}Wh)", _transactionId, _energyWh);

        _ = Task.Run(async () =>
        {
            await Task.Delay(100);
            await SendOcppCallAsync(OcppActions.StopTransaction, new StopTransactionRequest
            {
                TransactionId = _transactionId,
                MeterStop = (int)_energyWh,
                Timestamp = DateTimeOffset.UtcNow,
                Reason = "Remote"
            }, CancellationToken.None);

            await SendOcppCallAsync(OcppActions.StatusNotification, new StatusNotificationRequest
            {
                ConnectorId = 1,
                Status = "Available",
                ErrorCode = "NoError"
            }, CancellationToken.None);
        });

        return OcppFrame.FromCallResult(new OcppCallResult(call.UniqueId, new { status = "Accepted" }));
    }

    private Task<OcppFrame> HandleSetProfile(OcppCall call)
    {
        // Simulate accepting a charging profile (current limit)
        _currentAmps = _rng.Next(6, 32);
        _log.LogInformation("Charging profile set: {Current}A", _currentAmps);
        return Task.FromResult(OcppFrame.FromCallResult(
            new OcppCallResult(call.UniqueId, new { status = "Accepted" })));
    }

    private Task<OcppFrame> HandleReset(OcppCall call)
    {
        _isCharging = false;
        _log.LogInformation("Reset received");
        return Task.FromResult(OcppFrame.FromCallResult(
            new OcppCallResult(call.UniqueId, new { status = "Accepted" })));
    }

    protected override Task<VendorResponse> HandleVendorCommandAsync(VendorCommand cmd, CancellationToken ct)
    {
        _log.LogInformation("Vendor command: {Command}", cmd.Command);
        return Task.FromResult(VendorResponse.Success("simulator"));
    }

    protected override async Task RunPollingLoopAsync(CancellationToken ct)
    {
        _log.LogInformation("Simulator polling loop started");

        while (!ct.IsCancellationRequested)
        {
            await Task.Delay(Options.PollIntervalMs, ct);

            if (!_isCharging) continue;

            // Simulate energy consumption
            var powerW = _currentAmps * 230.0 * (0.9 + _rng.NextDouble() * 0.2);
            var intervalHours = Options.PollIntervalMs / 3_600_000.0;
            _energyWh += powerW * intervalHours;

            await SendOcppCallAsync(OcppActions.MeterValues, new MeterValuesRequest
            {
                ConnectorId = 1,
                TransactionId = _transactionId,
                MeterValue = new List<MeterValue>
                {
                    new()
                    {
                        Timestamp = DateTimeOffset.UtcNow,
                        SampledValue = new List<SampledValue>
                        {
                            new() { Value = powerW.ToString("F1"), Measurand = "Power.Active.Import", Unit = "W" },
                            new() { Value = _energyWh.ToString("F0"), Measurand = "Energy.Active.Import.Register", Unit = "Wh" },
                            new() { Value = _currentAmps.ToString("F1"), Measurand = "Current.Import", Unit = "A" }
                        }
                    }
                }
            }, ct);
        }
    }
}
