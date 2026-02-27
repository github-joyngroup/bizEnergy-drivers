using BizEnergy.Driver.Sdk.Base;
using BizEnergy.Driver.Sdk.Ocpp;
using BizEnergy.Driver.Sdk.Ocpp.Payloads;
using BizEnergy.Driver.Sdk.Transport;
using BizEnergy.Driver.Sdk.Vendor;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BizEnergy.Driver.Examples.Skeleton;

/// <summary>
/// Minimal driver skeleton — copy this to start building your own driver.
/// Sends BootNotification on connect and responds to RemoteStart/Stop commands.
/// </summary>
public class SkeletonDriver : DriverBase
{
    private readonly ILogger<SkeletonDriver> _log;

    public override string DriverId => "skeleton-driver";
    public override string DriverVersion => "0.1.0";

    public SkeletonDriver(
        IDriverTransport transport,
        IOptions<DriverOptions> options,
        ILogger<SkeletonDriver> logger)
        : base(transport, options, logger)
    {
        _log = logger;
    }

    protected override Task InitializeAsync(CancellationToken ct)
    {
        _log.LogInformation("Skeleton driver initializing — connect to your hardware here");
        // TODO: Open serial port, TCP connection, or other hardware interface
        return Task.CompletedTask;
    }

    protected override async Task OnConnectedAsync(CancellationToken ct)
    {
        _log.LogInformation("Connected to cloud — sending BootNotification");

        await SendOcppCallAsync(OcppActions.BootNotification, new BootNotificationRequest
        {
            ChargePointVendor = "YourCompany",
            ChargePointModel = "SkeletonCharger",
            ChargePointSerialNumber = "CHARGER_ADDRESS_1",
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
        _log.LogInformation("OCPP call: {Action}", call.Action);

        return call.Action switch
        {
            OcppActions.RemoteStartTransaction => HandleRemoteStart(call),
            OcppActions.RemoteStopTransaction => HandleRemoteStop(call),
            OcppActions.SetChargingProfile => HandleSetChargingProfile(call),
            OcppActions.Reset => HandleReset(call),
            _ => Task.FromResult(OcppFrame.FromCallResult(
                new OcppCallResult(call.UniqueId, new { status = "NotSupported" })))
        };
    }

    private Task<OcppFrame> HandleRemoteStart(OcppCall call)
    {
        _log.LogInformation("RemoteStartTransaction received");
        // TODO: Send start command to your hardware
        return Task.FromResult(OcppFrame.FromCallResult(
            new OcppCallResult(call.UniqueId, new { status = "Accepted" })));
    }

    private Task<OcppFrame> HandleRemoteStop(OcppCall call)
    {
        _log.LogInformation("RemoteStopTransaction received");
        // TODO: Send stop command to your hardware
        return Task.FromResult(OcppFrame.FromCallResult(
            new OcppCallResult(call.UniqueId, new { status = "Accepted" })));
    }

    private Task<OcppFrame> HandleSetChargingProfile(OcppCall call)
    {
        _log.LogInformation("SetChargingProfile received");
        // TODO: Apply charging profile to your hardware
        return Task.FromResult(OcppFrame.FromCallResult(
            new OcppCallResult(call.UniqueId, new { status = "Accepted" })));
    }

    private Task<OcppFrame> HandleReset(OcppCall call)
    {
        _log.LogInformation("Reset received");
        // TODO: Reset your hardware
        return Task.FromResult(OcppFrame.FromCallResult(
            new OcppCallResult(call.UniqueId, new { status = "Accepted" })));
    }

    protected override Task<VendorResponse> HandleVendorCommandAsync(VendorCommand cmd, CancellationToken ct)
    {
        _log.LogInformation("Vendor command: {Command} from {VendorId}", cmd.Command, cmd.VendorId);
        // TODO: Handle vendor-specific commands for your hardware
        return Task.FromResult(VendorResponse.Success("skeleton", new { message = "Command received" }));
    }

    protected override async Task RunPollingLoopAsync(CancellationToken ct)
    {
        _log.LogInformation("Polling loop started (interval: {Interval}ms)", Options.PollIntervalMs);

        while (!ct.IsCancellationRequested)
        {
            await Task.Delay(Options.PollIntervalMs, ct);

            // TODO: Read data from your hardware and send to cloud
            // Example: send meter values
            // await SendOcppCallAsync(OcppActions.MeterValues, new MeterValuesRequest { ... }, ct);
        }
    }
}
