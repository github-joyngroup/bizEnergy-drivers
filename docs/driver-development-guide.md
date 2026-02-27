# Driver Development Guide

This guide walks through building a production-quality driver from scratch, covering hardware initialization, OCPP message handling, polling, vendor commands, and error handling patterns.

## Table of Contents

1. [Driver Structure](#driver-structure)
2. [InitializeAsync — Hardware Setup](#initializeasync--hardware-setup)
3. [RunPollingLoopAsync — Periodic Data Collection](#runpollingloopasync--periodic-data-collection)
4. [HandleOcppCallAsync — Handling Cloud Commands](#handleocppcallasync--handling-cloud-commands)
5. [Sending OCPP Messages](#sending-ocpp-messages)
6. [HandleVendorCommandAsync — Vendor Extensions](#handlevendorcommandasync--vendor-extensions)
7. [Connection Events](#connection-events)
8. [Error Handling Patterns](#error-handling-patterns)
9. [Logging](#logging)
10. [Testing Your Driver](#testing-your-driver)
11. [Complete Example](#complete-example)

---

## Driver Structure

Every driver is a class that extends `DriverBase`. The minimum implementation requires three abstract members:

```csharp
public class MyDriver : DriverBase
{
    public override string DriverId => "my-driver";         // Unique identifier
    public override string DriverVersion => "1.0.0";        // Semantic version

    public MyDriver(IDriverTransport transport, IOptions<DriverOptions> options, ILogger<MyDriver> logger)
        : base(transport, options, logger) { }

    protected override Task InitializeAsync(CancellationToken ct) { ... }
    protected override Task<OcppFrame> HandleOcppCallAsync(OcppCall call, CancellationToken ct) { ... }
    protected override Task<VendorResponse> HandleVendorCommandAsync(VendorCommand cmd, CancellationToken ct) { ... }
}
```

The `DriverId` must match the ID registered in the BizEnergy cloud platform. The `DriverVersion` is reported via the Management channel and used to track OTA deployments.

---

## InitializeAsync — Hardware Setup

`InitializeAsync` is called once at startup, before the cloud connection is established. Use it to:

- Open serial/TCP connections to hardware
- Run self-test or handshake sequences
- Read initial device state

```csharp
private SerialPort? _port;
private const string DevicePath = "/dev/ttyUSB0";

protected override async Task InitializeAsync(CancellationToken ct)
{
    _port = new SerialPort(DevicePath, 9600, Parity.None, 8, StopBits.One);
    _port.Open();

    // Validate communication with a test read
    var response = await ReadRegisterAsync(0x0001, ct);
    if (response is null)
        throw new InvalidOperationException("Device did not respond to initial read. Check wiring.");

    _log.LogInformation("Hardware initialized: device ID = {Id}", response);
}
```

**Important**: If `InitializeAsync` throws an exception and the driver was just updated via OTA, the SDK automatically rolls back the update and restarts. Design this method to fail fast and clearly if the hardware is unreachable.

---

## RunPollingLoopAsync — Periodic Data Collection

`RunPollingLoopAsync` is the main loop that runs after the cloud connection is established. Most drivers use it to read hardware data and send OCPP messages.

```csharp
protected override async Task RunPollingLoopAsync(CancellationToken ct)
{
    // Send BootNotification first
    await SendBootNotificationAsync(ct);

    while (!ct.IsCancellationRequested)
    {
        try
        {
            await PollAndReportAsync(ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            break;
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Poll cycle failed — will retry");
        }

        await Task.Delay(Options.PollIntervalMs, ct);
    }
}

private async Task PollAndReportAsync(CancellationToken ct)
{
    // Read hardware
    var currentA = await ReadCurrentAsync(ct);
    var voltageV = await ReadVoltageAsync(ct);

    // Send to cloud
    await SendMeterValuesAsync(currentA, voltageV, ct);
}
```

**Tip**: Wrap the loop body in a try/catch so that a single hardware error does not crash the driver. Log the error and continue on the next interval.

---

## HandleOcppCallAsync — Handling Cloud Commands

The cloud sends OCPP `Call` frames when it wants the driver to perform an action. The driver must return an `OcppFrame` containing the result.

```csharp
protected override async Task<OcppFrame> HandleOcppCallAsync(OcppCall call, CancellationToken ct)
{
    return call.Action switch
    {
        OcppActions.RemoteStartTransaction => await HandleRemoteStartAsync(call, ct),
        OcppActions.RemoteStopTransaction  => await HandleRemoteStopAsync(call, ct),
        OcppActions.SetChargingProfile     => await HandleSetChargingProfileAsync(call, ct),
        OcppActions.Reset                  => await HandleResetAsync(call, ct),
        _ => OcppFrame.FromCallResult(new OcppCallResult(call.UniqueId, new { status = "NotImplemented" }))
    };
}

private async Task<OcppFrame> HandleRemoteStartAsync(OcppCall call, CancellationToken ct)
{
    var req = call.GetPayload<RemoteStartTransactionRequest>();
    if (req is null)
        return OcppFrame.FromCallError(new OcppCallError(call.UniqueId, "FormationViolation", "Invalid payload"));

    _log.LogInformation("RemoteStart: connector={Connector}, tag={Tag}", req.ConnectorId, req.IdTag);

    // Tell the hardware to start charging
    var started = await StartChargingAsync(req.ConnectorId, ct);

    return OcppFrame.FromCallResult(new OcppCallResult(
        call.UniqueId,
        new { status = started ? "Accepted" : "Rejected" }
    ));
}
```

**Always return a response.** The cloud will time out if no response is sent, causing retries and stale state.

### Deserializing Call Payloads

Use the typed payload classes from the SDK:

```csharp
var req = call.GetPayload<RemoteStartTransactionRequest>();
```

Or deserialize manually if you need custom fields:

```csharp
using System.Text.Json;
var req = call.Payload.Deserialize<MyPayload>(new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
```

---

## Sending OCPP Messages

Use the helper methods on `DriverBase` to send messages to the cloud.

### BootNotification

Send once after connecting (usually from `OnConnectedAsync`):

```csharp
protected override async Task OnConnectedAsync(CancellationToken ct)
{
    await SendOcppCallAsync(OcppActions.BootNotification, new BootNotificationRequest
    {
        ChargePointVendor = "Acme Corp",
        ChargePointModel = "AcmeCharger-7kW",
        FirmwareVersion = "2.1.4",
        ChargePointSerialNumber = "ACME-00123"
    }, ct);
}
```

### StatusNotification

Send whenever a connector changes state:

```csharp
await SendOcppCallAsync(OcppActions.StatusNotification, new StatusNotificationRequest
{
    ConnectorId = 1,
    Status = "Charging",
    ErrorCode = "NoError",
    Timestamp = DateTimeOffset.UtcNow
}, ct);
```

### MeterValues

Send during charging to report energy consumption:

```csharp
await SendOcppCallAsync(OcppActions.MeterValues, new MeterValuesRequest
{
    ConnectorId = 1,
    TransactionId = _transactionId,
    MeterValue = new[]
    {
        new MeterValue
        {
            Timestamp = DateTimeOffset.UtcNow,
            SampledValue = new[]
            {
                new SampledValue { Value = "7.4", Measurand = "Power.Active.Import", Unit = "kW" },
                new SampledValue { Value = "32.0", Measurand = "Current.Import", Unit = "A" }
            }
        }
    }
}, ct);
```

### StartTransaction / StopTransaction

Send when a charging session begins or ends:

```csharp
await SendOcppCallAsync(OcppActions.StartTransaction, new StartTransactionRequest
{
    ConnectorId = 1,
    IdTag = "RFID1234",
    MeterStart = _meterStartWh,
    Timestamp = DateTimeOffset.UtcNow
}, ct);
```

---

## HandleVendorCommandAsync — Vendor Extensions

Vendor commands let the cloud send hardware-specific instructions outside the OCPP standard. See [Vendor Extensions](vendor-extensions.md) for the full guide.

```csharp
protected override async Task<VendorResponse> HandleVendorCommandAsync(VendorCommand cmd, CancellationToken ct)
{
    if (cmd.VendorId != "com.acme")
        return VendorResponse.Fail(cmd.Command, "Unknown vendor");

    return cmd.Command switch
    {
        "SetLedColor"   => await SetLedColorAsync(cmd, ct),
        "GetDiagnostics" => await GetDiagnosticsAsync(cmd, ct),
        _ => VendorResponse.Fail(cmd.Command, $"Unknown command: {cmd.Command}")
    };
}

private async Task<VendorResponse> SetLedColorAsync(VendorCommand cmd, CancellationToken ct)
{
    var color = cmd.Params?.GetProperty("color").GetString() ?? "white";
    await _hardware.SetLedAsync(color, ct);
    return VendorResponse.Ok(cmd.Command, new { applied = color });
}
```

---

## Connection Events

Override `OnConnectedAsync` and `OnDisconnectedAsync` to react to transport state changes:

```csharp
protected override async Task OnConnectedAsync(CancellationToken ct)
{
    _log.LogInformation("Connected to cloud — sending BootNotification");
    await SendOcppCallAsync(OcppActions.BootNotification, new BootNotificationRequest
    {
        ChargePointVendor = "Acme Corp",
        ChargePointModel = "AcmeCharger-7kW"
    }, ct);

    // Re-send current status after reconnect
    await SendStatusNotificationsAsync(ct);
}

protected override Task OnDisconnectedAsync(CancellationToken ct)
{
    _log.LogWarning("Disconnected from cloud — will reconnect automatically");
    return Task.CompletedTask;
}
```

The SDK reconnects automatically with exponential backoff. You do not need to manage reconnection logic.

---

## Error Handling Patterns

### Hardware Errors in the Poll Loop

```csharp
protected override async Task RunPollingLoopAsync(CancellationToken ct)
{
    int consecutiveErrors = 0;

    while (!ct.IsCancellationRequested)
    {
        try
        {
            await PollAsync(ct);
            consecutiveErrors = 0;
        }
        catch (TimeoutException ex)
        {
            consecutiveErrors++;
            _log.LogWarning(ex, "Hardware timeout (attempt {N})", consecutiveErrors);

            if (consecutiveErrors > 5)
            {
                // Report hardware fault to cloud
                await SendOcppCallAsync(OcppActions.StatusNotification, new StatusNotificationRequest
                {
                    ConnectorId = 1,
                    Status = "Faulted",
                    ErrorCode = "InternalError",
                    Info = "Hardware not responding"
                }, ct);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }

        await Task.Delay(Options.PollIntervalMs, ct);
    }
}
```

### OCPP Call Errors

Return an `OcppCallError` for protocol-level errors:

```csharp
return OcppFrame.FromCallError(new OcppCallError(
    call.UniqueId,
    "InternalError",
    "Hardware communication failed",
    null
));
```

Valid OCPP 1.6 error codes: `NotImplemented`, `NotSupported`, `InternalError`, `ProtocolError`, `SecurityError`, `FormationViolation`, `PropertyConstraintViolation`, `OccurenceConstraintViolation`, `TypeConstraintViolation`, `GenericError`.

---

## Logging

The SDK uses `Microsoft.Extensions.Logging`. Your driver has access to the standard logger factory. Use structured logging:

```csharp
_log.LogInformation("Session started: connector={Connector}, tag={Tag}, txId={TxId}",
    connectorId, idTag, transactionId);
```

The SDK maintains a ring buffer of recent log entries (`DriverLogRing`). When the cloud sends a `GetLogs` management request, the last 200 log lines are returned. This ring buffer is populated automatically by the default log provider registered via `UseDriverSdk`.

---

## Testing Your Driver

Use the `IDriverTransport` interface to inject a mock transport in tests:

```csharp
public class MyDriverTests
{
    [Fact]
    public async Task BootNotification_SentOnConnect()
    {
        var transport = new MockDriverTransport();
        var options = Options.Create(new DriverOptions
        {
            SiteId = "test-site",
            DriverId = "test-driver",
            ApiKey = "test-key"
        });
        var logger = new NullLogger<MyDriver>();
        var driver = new MyDriver(transport, options, logger);

        await driver.StartAsync(CancellationToken.None);
        transport.SimulateConnect();

        var sent = transport.SentEnvelopes.Single(e => e.Channel == Channel.Ocpp);
        Assert.Contains("BootNotification", sent.Payload.ToString());
    }
}
```

See `tests/BizEnergy.Driver.Sdk.Tests/` for the full test suite and `MockDriverTransport` implementation.

---

## Complete Example

See `examples/ModbusMeterDriver/` for a complete working driver that:

- Opens a Modbus TCP connection in `InitializeAsync`
- Polls registers every 5 seconds in `RunPollingLoopAsync`
- Sends `MeterValues` with energy, current, and voltage
- Handles `RemoteStartTransaction` and `RemoteStopTransaction`
- Implements `SetChargingProfile` by applying current limits to Modbus registers
- Supports vendor commands for diagnostic reads

The skeleton template at `examples/SkeletonDriver/` is the best starting point for a new driver.
