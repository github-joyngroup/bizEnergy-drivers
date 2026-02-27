# Management Channel

The Management channel is used by the BizEnergy cloud platform to manage the driver process itself. It is separate from the OCPP and Vendor channels and handles infrastructure-level operations: health monitoring, hardware discovery, configuration, log retrieval, and OTA updates.

## Overview

The driver does not need to implement most management actions — `DriverBase` provides sensible defaults for all common actions. Override `HandleManagementAsync` only to add custom behaviour or additional actions.

## Default Implementations

The base class handles these actions automatically:

| Action | Default Behaviour |
|--------|------------------|
| `GetDriverStatus` | Returns `DriverStatusInfo` with ID, version, uptime, transport state |
| `Heartbeat` | Returns a success response (liveness check) |
| `GetLogs` | Returns the last 200 log lines from the in-memory ring buffer |

## ManagementActions Constants

```csharp
using BizEnergy.Driver.Sdk.Management;

ManagementActions.DiscoverChargers   // "DiscoverChargers"
ManagementActions.ScanBus            // "ScanBus"
ManagementActions.RegisterCharger    // "RegisterCharger"
ManagementActions.UnregisterCharger  // "UnregisterCharger"
ManagementActions.EnableCharger      // "EnableCharger"
ManagementActions.DisableCharger     // "DisableCharger"
ManagementActions.GetDriverStatus    // "GetDriverStatus"
ManagementActions.ConfigureDriver    // "ConfigureDriver"
ManagementActions.Heartbeat          // "Heartbeat"
ManagementActions.PrepareUpdate      // "PrepareUpdate"
ManagementActions.UpdateStatus       // "UpdateStatus"
ManagementActions.GetLogs            // "GetLogs"
```

## ManagementRequest / ManagementResponse Models

```csharp
// Inbound
public sealed record ManagementRequest
{
    public string Action { get; init; }
    public JsonElement? Params { get; init; }
}

// Outbound (use factory methods)
ManagementResponse.Success(string action)
ManagementResponse.Success(string action, object data)
ManagementResponse.Failed(string action, string error)
```

## Implementing Custom Management Actions

Override `HandleManagementAsync` and call `base.HandleManagementAsync` for unrecognised actions:

```csharp
protected override async Task<ManagementResponse> HandleManagementAsync(
    ManagementRequest req,
    CancellationToken ct)
{
    return req.Action switch
    {
        ManagementActions.DiscoverChargers => await HandleDiscoverAsync(req, ct),
        ManagementActions.ConfigureDriver  => await HandleConfigureAsync(req, ct),
        _ => await base.HandleManagementAsync(req, ct)
    };
}
```

## Discovery

The `DiscoverChargers` action requests the driver to scan the bus (serial, Modbus, TCP, etc.) and return a list of discovered devices.

### DiscoveredCharger Model

```csharp
public sealed record DiscoveredCharger
{
    public string Address { get; init; }          // Bus address or connection string
    public string Vendor { get; init; }           // Hardware vendor name
    public string? Model { get; init; }           // Model identifier
    public string? FirmwareVersion { get; init; } // Device firmware version
    public string? SerialNumber { get; init; }    // Device serial number
    public int MaxCurrentA { get; init; }         // Maximum current in amperes
    public int Phases { get; init; }              // Number of phases (1 or 3)
}
```

### Implementation Example

```csharp
private async Task<ManagementResponse> HandleDiscoverAsync(ManagementRequest req, CancellationToken ct)
{
    _log.LogInformation("Starting bus scan for charger discovery");

    var discovered = new List<DiscoveredCharger>();

    // Scan each address on the bus
    for (int addr = 1; addr <= 32; addr++)
    {
        try
        {
            var info = await _bus.PingAsync(addr, ct);
            if (info is not null)
            {
                discovered.Add(new DiscoveredCharger
                {
                    Address = addr.ToString(),
                    Vendor = info.Vendor,
                    Model = info.Model,
                    FirmwareVersion = info.FirmwareVersion,
                    SerialNumber = info.SerialNumber,
                    MaxCurrentA = info.MaxCurrentA,
                    Phases = info.Phases
                });
            }
        }
        catch (TimeoutException)
        {
            // No device at this address — continue scanning
        }
    }

    _log.LogInformation("Discovery complete: found {Count} devices", discovered.Count);

    return ManagementResponse.Success(req.Action, new
    {
        chargers = discovered,
        scannedAt = DateTimeOffset.UtcNow
    });
}
```

## Configuration

The `ConfigureDriver` action lets the cloud push runtime configuration to the driver without a restart.

```csharp
private async Task<ManagementResponse> HandleConfigureAsync(ManagementRequest req, CancellationToken ct)
{
    if (req.Params is null)
        return ManagementResponse.Failed(req.Action, "Missing params");

    var options = req.Params.Value.Deserialize<ConfigureDriverParams>(
        new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });

    if (options is null)
        return ManagementResponse.Failed(req.Action, "Invalid params");

    if (options.PollIntervalMs.HasValue)
        _pollIntervalMs = options.PollIntervalMs.Value;

    if (options.MaxCurrentA.HasValue)
        await _hardware.SetCurrentLimitAsync(options.MaxCurrentA.Value, ct);

    return ManagementResponse.Success(req.Action);
}
```

## Health Monitoring

The cloud sends periodic `Heartbeat` management requests to verify the driver is alive and responsive. The default implementation responds with a simple success.

Override only if you want to include health data in the heartbeat response:

```csharp
protected override async Task<ManagementResponse> HandleManagementAsync(ManagementRequest req, CancellationToken ct)
{
    if (req.Action == ManagementActions.Heartbeat)
    {
        return ManagementResponse.Success(req.Action, new
        {
            timestamp = DateTimeOffset.UtcNow,
            hardwareReachable = _hardware.IsConnected,
            activeTransactions = _activeTransactions.Count
        });
    }

    return await base.HandleManagementAsync(req, ct);
}
```

## Log Retrieval

The `GetLogs` action retrieves recent log entries from the driver. The SDK maintains an in-memory ring buffer (`DriverLogRing`) that captures the last N log entries.

The default handler returns the last 200 entries. The cloud can request a different count by passing `count` in params:

```json
{
  "action": "GetLogs",
  "params": { "count": 500 }
}
```

You do not need to implement this — it is handled by the base class.

## Driver Status

The `GetDriverStatus` action returns a `DriverStatusInfo` object:

```csharp
public sealed record DriverStatusInfo
{
    public string DriverId { get; init; }
    public string Version { get; init; }
    public TimeSpan Uptime { get; init; }
    public string TransportState { get; init; }  // "Connected", "Disconnected", etc.
}
```

Override `HandleManagementAsync` if you want to include additional hardware status:

```csharp
if (req.Action == ManagementActions.GetDriverStatus)
{
    return ManagementResponse.Success(req.Action, new
    {
        driverId = DriverId,
        version = DriverVersion,
        uptime = (DateTimeOffset.UtcNow - _startTime).ToString(),
        transportState = Transport.State.ToString(),
        hardwareStatus = _hardware.GetStatus(),
        activeConnectors = _connectors.Count(c => c.IsActive)
    });
}
```

## OTA Updates

The `PrepareUpdate` action is handled internally by `DriverBase`. You do not need to implement it.

See [OTA Updates](ota-updates.md) for the full update protocol.

## Register / Unregister Chargers

The `RegisterCharger` and `UnregisterCharger` actions tell the driver which hardware devices are managed. This is used when devices are added or removed from a site without restarting the driver.

```csharp
if (req.Action == ManagementActions.RegisterCharger)
{
    var address = req.Params?.GetProperty("address").GetString();
    if (address is null)
        return ManagementResponse.Failed(req.Action, "address is required");

    await _bus.AddDeviceAsync(address, ct);
    _log.LogInformation("Registered charger at address {Address}", address);
    return ManagementResponse.Success(req.Action);
}
```

## Error Handling

Always return a `ManagementResponse` — never throw from `HandleManagementAsync`. On exception, return a failed response:

```csharp
try
{
    // ... action handling
}
catch (Exception ex)
{
    _log.LogError(ex, "Management action {Action} failed", req.Action);
    return ManagementResponse.Failed(req.Action, ex.Message);
}
```
