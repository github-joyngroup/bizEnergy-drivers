# OCPP 1.6 Reference

This reference covers the OCPP 1.6 actions supported by the BizEnergy Driver SDK, their direction, payload models, and example code.

## OCPP Message Format

OCPP 1.6 uses a JSON array format:

| Type | Format |
|------|--------|
| Call (request) | `[2, "UniqueId", "Action", { payload }]` |
| CallResult (response) | `[3, "UniqueId", { payload }]` |
| CallError (error) | `[4, "UniqueId", "ErrorCode", "Description", { details }]` |

The SDK handles framing automatically. You work with typed objects via the helper methods.

## Action Constants

All action names are available as constants in `OcppActions`:

```csharp
using BizEnergy.Driver.Sdk.Ocpp;

// Driver → Cloud
OcppActions.BootNotification         // "BootNotification"
OcppActions.Heartbeat                // "Heartbeat"
OcppActions.StatusNotification       // "StatusNotification"
OcppActions.MeterValues              // "MeterValues"
OcppActions.Authorize                // "Authorize"
OcppActions.StartTransaction         // "StartTransaction"
OcppActions.StopTransaction          // "StopTransaction"
OcppActions.DataTransfer             // "DataTransfer"

// Cloud → Driver
OcppActions.RemoteStartTransaction   // "RemoteStartTransaction"
OcppActions.RemoteStopTransaction    // "RemoteStopTransaction"
OcppActions.SetChargingProfile       // "SetChargingProfile"
OcppActions.ClearChargingProfile     // "ClearChargingProfile"
OcppActions.Reset                    // "Reset"
OcppActions.ChangeConfiguration      // "ChangeConfiguration"
OcppActions.GetConfiguration         // "GetConfiguration"
```

---

## Driver-Initiated Actions (Driver → Cloud)

### BootNotification

Sent once when the driver connects to the cloud. The cloud responds with a status and an interval for heartbeats.

**Payload model**: `BootNotificationRequest`

```csharp
await SendOcppCallAsync(OcppActions.BootNotification, new BootNotificationRequest
{
    ChargePointVendor = "Acme Corp",
    ChargePointModel = "AcmeCharger-7kW",
    ChargePointSerialNumber = "SN-00123",
    FirmwareVersion = "2.1.4",
    Iccid = null,
    Imsi = null,
    MeterSerialNumber = null,
    MeterType = null
}, ct);
```

| Field | Type | Required | Description |
|-------|------|----------|-------------|
| `ChargePointVendor` | string (max 20) | Yes | Hardware vendor name |
| `ChargePointModel` | string (max 20) | Yes | Hardware model |
| `ChargePointSerialNumber` | string (max 25) | No | Serial number |
| `FirmwareVersion` | string (max 50) | No | Firmware version string |
| `Iccid` | string (max 20) | No | SIM card ICCID |
| `Imsi` | string (max 20) | No | SIM card IMSI |
| `MeterSerialNumber` | string (max 25) | No | Energy meter serial |
| `MeterType` | string (max 25) | No | Energy meter type |

**Response from cloud**: `{ "status": "Accepted"|"Pending"|"Rejected", "currentTime": "...", "interval": 300 }`

---

### Heartbeat

Sent periodically to confirm the driver is alive. Frequency is set by the `interval` returned in `BootNotificationResponse`.

**Payload model**: `HeartbeatRequest` (empty object)

```csharp
await SendOcppCallAsync(OcppActions.Heartbeat, new HeartbeatRequest(), ct);
```

**Response from cloud**: `{ "currentTime": "2026-01-01T00:00:00Z" }`

---

### StatusNotification

Sent when a connector changes state. Must be sent when the driver starts up and whenever state changes.

**Payload model**: `StatusNotificationRequest`

```csharp
await SendOcppCallAsync(OcppActions.StatusNotification, new StatusNotificationRequest
{
    ConnectorId = 1,
    Status = "Available",
    ErrorCode = "NoError",
    Info = null,
    Timestamp = DateTimeOffset.UtcNow,
    VendorId = null,
    VendorErrorCode = null
}, ct);
```

| Field | Type | Required | Description |
|-------|------|----------|-------------|
| `ConnectorId` | int | Yes | 0 = charge point, 1+ = connectors |
| `Status` | string | Yes | See connector status values below |
| `ErrorCode` | string | Yes | See error codes below |
| `Info` | string (max 50) | No | Additional info |
| `Timestamp` | DateTimeOffset | No | Time of status change |
| `VendorId` | string (max 255) | No | Vendor identifier |
| `VendorErrorCode` | string (max 50) | No | Vendor-specific error |

**Connector status values**: `Available`, `Preparing`, `Charging`, `SuspendedEVSE`, `SuspendedEV`, `Finishing`, `Reserved`, `Unavailable`, `Faulted`

**Error codes**: `NoError`, `ConnectorLockFailure`, `EVCommunicationError`, `GroundFailure`, `HighTemperature`, `InternalError`, `LocalListConflict`, `NoError`, `OtherError`, `OverCurrentFailure`, `OverVoltage`, `PowerMeterFailure`, `PowerSwitchFailure`, `ReaderFailure`, `ResetFailure`, `UnderVoltage`, `WeakSignal`

---

### MeterValues

Reports energy consumption readings during a charging session.

**Payload model**: `MeterValuesRequest`

```csharp
await SendOcppCallAsync(OcppActions.MeterValues, new MeterValuesRequest
{
    ConnectorId = 1,
    TransactionId = 42,
    MeterValue = new[]
    {
        new MeterValue
        {
            Timestamp = DateTimeOffset.UtcNow,
            SampledValue = new[]
            {
                new SampledValue
                {
                    Value = "7400",
                    Measurand = "Energy.Active.Import.Register",
                    Unit = "Wh",
                    Context = "Sample.Periodic",
                    Format = "Raw",
                    Phase = "L1"
                },
                new SampledValue
                {
                    Value = "7.4",
                    Measurand = "Power.Active.Import",
                    Unit = "kW"
                },
                new SampledValue
                {
                    Value = "32.0",
                    Measurand = "Current.Import",
                    Unit = "A"
                }
            }
        }
    }
}, ct);
```

**Common Measurand values**: `Energy.Active.Import.Register`, `Energy.Active.Import.Interval`, `Power.Active.Import`, `Current.Import`, `Voltage`, `Temperature`, `SoC`

---

### StartTransaction

Sent when a charging session begins (after authorization succeeds).

**Payload model**: `StartTransactionRequest`

```csharp
await SendOcppCallAsync(OcppActions.StartTransaction, new StartTransactionRequest
{
    ConnectorId = 1,
    IdTag = "RFID-ABCD1234",
    MeterStart = 12500,              // Wh at session start
    ReservationId = null,
    Timestamp = DateTimeOffset.UtcNow
}, ct);
```

**Response from cloud**: `{ "idTagInfo": { "status": "Accepted" }, "transactionId": 42 }` — store the `transactionId` for later use in `MeterValues` and `StopTransaction`.

---

### StopTransaction

Sent when a charging session ends.

**Payload model**: `StopTransactionRequest`

```csharp
await SendOcppCallAsync(OcppActions.StopTransaction, new StopTransactionRequest
{
    TransactionId = 42,
    MeterStop = 15200,               // Wh at session end
    Timestamp = DateTimeOffset.UtcNow,
    Reason = "Local",                // "Local", "Remote", "EVDisconnected", "HardReset", etc.
    IdTag = "RFID-ABCD1234"
}, ct);
```

---

### Authorize

Request authorization for an ID tag before starting a session.

```csharp
await SendOcppCallAsync(OcppActions.Authorize, new { idTag = "RFID-ABCD1234" }, ct);
```

**Response**: `{ "idTagInfo": { "status": "Accepted"|"Blocked"|"Expired"|"Invalid"|"ConcurrentTx" } }`

---

### DataTransfer

Send vendor-specific data outside the OCPP standard (alternative to the Vendor channel for OCPP-only deployments).

**Payload model**: `DataTransferRequest`

```csharp
await SendOcppCallAsync(OcppActions.DataTransfer, new DataTransferRequest
{
    VendorId = "com.acme",
    MessageId = "GetDiagnostics",
    Data = "{\"since\": \"2026-01-01T00:00:00Z\"}"
}, ct);
```

---

## Cloud-Initiated Actions (Cloud → Driver)

These are handled in `HandleOcppCallAsync`. The driver must return an appropriate `OcppFrame`.

### RemoteStartTransaction

Cloud requests the driver to start a charging session on a specific connector.

**Inbound payload model**: `RemoteStartTransactionRequest`

```csharp
case OcppActions.RemoteStartTransaction:
{
    var req = call.GetPayload<RemoteStartTransactionRequest>();
    // req.ConnectorId — which connector to use (null = any available)
    // req.IdTag — the ID tag to authorize
    // req.ChargingProfile — optional charging profile

    var accepted = await StartChargingAsync(req!.ConnectorId ?? 1, req.IdTag, ct);
    return OcppFrame.FromCallResult(new OcppCallResult(
        call.UniqueId,
        new { status = accepted ? "Accepted" : "Rejected" }
    ));
}
```

---

### RemoteStopTransaction

Cloud requests the driver to stop an active charging session.

**Inbound payload model**: `RemoteStopTransactionRequest`

```csharp
case OcppActions.RemoteStopTransaction:
{
    var req = call.GetPayload<RemoteStopTransactionRequest>();
    // req.TransactionId — the transaction to stop

    var stopped = await StopChargingAsync(req!.TransactionId, ct);
    return OcppFrame.FromCallResult(new OcppCallResult(
        call.UniqueId,
        new { status = stopped ? "Accepted" : "Rejected" }
    ));
}
```

---

### SetChargingProfile

Cloud applies a charging profile (current/power limit) to a connector. This is how the BizEnergy load balancer controls charging current.

**Inbound payload model**: `SetChargingProfileRequest`

```csharp
case OcppActions.SetChargingProfile:
{
    var req = call.GetPayload<SetChargingProfileRequest>();
    // req.ConnectorId
    // req.CsChargingProfiles.ChargingSchedule.ChargingSchedulePeriod[]
    //   each period: { startPeriod, limit (A or W), numberPhases }

    var period = req!.CsChargingProfiles.ChargingSchedule.ChargingSchedulePeriod.First();
    await SetCurrentLimitAsync(req.ConnectorId, (int)period.Limit, ct);

    return OcppFrame.FromCallResult(new OcppCallResult(call.UniqueId, new { status = "Accepted" }));
}
```

---

### Reset

Cloud requests a soft or hard reset of the charge point.

```csharp
case OcppActions.Reset:
{
    var resetType = call.Payload.GetProperty("type").GetString(); // "Soft" or "Hard"

    _ = Task.Run(async () =>
    {
        await Task.Delay(1000);
        Environment.Exit(0); // systemd will restart the driver
    });

    return OcppFrame.FromCallResult(new OcppCallResult(call.UniqueId, new { status = "Accepted" }));
}
```

---

### ChangeConfiguration / GetConfiguration

Cloud reads or writes configuration values. Implement these if your hardware supports runtime configuration.

```csharp
case OcppActions.GetConfiguration:
{
    return OcppFrame.FromCallResult(new OcppCallResult(call.UniqueId, new
    {
        configurationKey = new[]
        {
            new { key = "HeartbeatInterval", value = "300", readonly = false },
            new { key = "MeterValueSampleInterval", value = "60", readonly = false }
        },
        unknownKey = Array.Empty<string>()
    }));
}
```

---

## OcppFrame Helpers

```csharp
// From a call result
OcppFrame.FromCallResult(new OcppCallResult(call.UniqueId, payload));

// From an error
OcppFrame.FromCallError(new OcppCallError(call.UniqueId, "InternalError", "message", null));

// Deserializing inbound call payload
var req = call.GetPayload<RemoteStartTransactionRequest>();
```

## OCPP Version

The SDK targets OCPP 1.6. The `OcppVersion` class provides the version string:

```csharp
using BizEnergy.Driver.Sdk.Ocpp;
string version = OcppVersion.V16;  // "1.6"
```
