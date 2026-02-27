# Vendor Extensions

The Vendor channel allows drivers to exchange hardware-specific commands with the BizEnergy cloud platform. These commands extend beyond the OCPP 1.6 standard and are fully customizable per hardware vendor.

## Overview

The Vendor channel operates as a request-response mechanism over the same SignalR connection as the OCPP channel. The cloud sends a `VendorCommand` and the driver returns a `VendorResponse`.

This is distinct from the OCPP `DataTransfer` action — the Vendor channel is a first-class SDK feature with typed models and routing built in.

## VendorCommand Model

```csharp
public sealed record VendorCommand
{
    public string VendorId { get; init; }   // Reverse-DNS identifier, e.g. "com.acme"
    public string Command { get; init; }    // Action name, e.g. "SetLedColor"
    public JsonElement? Params { get; init; } // Optional JSON parameters
}
```

## VendorResponse Model

```csharp
VendorResponse.Ok(string command)
VendorResponse.Ok(string command, object data)
VendorResponse.Fail(string command, string error)
```

## Implementing Vendor Commands

Override `HandleVendorCommandAsync` in your driver:

```csharp
protected override async Task<VendorResponse> HandleVendorCommandAsync(VendorCommand cmd, CancellationToken ct)
{
    // Validate the vendor identifier
    if (cmd.VendorId != "com.acme")
        return VendorResponse.Fail(cmd.Command, $"Unknown vendor: {cmd.VendorId}");

    return cmd.Command switch
    {
        "SetLedColor"      => await HandleSetLedColorAsync(cmd, ct),
        "GetDiagnostics"   => await HandleGetDiagnosticsAsync(cmd, ct),
        "SetCurrentLimit"  => await HandleSetCurrentLimitAsync(cmd, ct),
        "GetTemperature"   => await HandleGetTemperatureAsync(cmd, ct),
        _ => VendorResponse.Fail(cmd.Command, $"Unknown command: {cmd.Command}")
    };
}
```

## Example Commands

### SetLedColor

```csharp
private async Task<VendorResponse> HandleSetLedColorAsync(VendorCommand cmd, CancellationToken ct)
{
    if (cmd.Params is null)
        return VendorResponse.Fail(cmd.Command, "Missing params");

    var color = cmd.Params.Value.GetProperty("color").GetString();
    if (string.IsNullOrEmpty(color))
        return VendorResponse.Fail(cmd.Command, "color is required");

    await _hardware.SetLedColorAsync(color, ct);

    return VendorResponse.Ok(cmd.Command, new { applied = color });
}
```

### GetDiagnostics

```csharp
private async Task<VendorResponse> HandleGetDiagnosticsAsync(VendorCommand cmd, CancellationToken ct)
{
    var diagnostics = await _hardware.ReadDiagnosticsAsync(ct);

    return VendorResponse.Ok(cmd.Command, new
    {
        uptime = diagnostics.UptimeSeconds,
        errorCount = diagnostics.ErrorCount,
        lastError = diagnostics.LastError,
        temperature = diagnostics.TemperatureC,
        firmwareVersion = diagnostics.FirmwareVersion
    });
}
```

### SetCurrentLimit

```csharp
private async Task<VendorResponse> HandleSetCurrentLimitAsync(VendorCommand cmd, CancellationToken ct)
{
    if (cmd.Params is null)
        return VendorResponse.Fail(cmd.Command, "Missing params");

    var limitA = cmd.Params.Value.GetProperty("limitA").GetInt32();

    if (limitA < 0 || limitA > 32)
        return VendorResponse.Fail(cmd.Command, $"limitA out of range: {limitA}");

    await _hardware.SetCurrentLimitAsync(limitA, ct);

    return VendorResponse.Ok(cmd.Command, new { appliedLimitA = limitA });
}
```

## Deserializing Params

Use `System.Text.Json` to deserialize complex parameter objects:

```csharp
using System.Text.Json;

var options = new JsonSerializerOptions
{
    PropertyNamingPolicy = JsonNamingPolicy.CamelCase
};

if (cmd.Params.HasValue)
{
    var myParams = cmd.Params.Value.Deserialize<MyParamType>(options);
    // use myParams
}
```

Or use extension methods to simplify:

```csharp
var limitA = cmd.Params?.GetProperty("limitA").GetInt32() ?? 0;
var color = cmd.Params?.GetProperty("color").GetString() ?? "white";
```

## Vendor ID Convention

Use a reverse-DNS format for the vendor identifier. This avoids collisions between different driver implementations:

| Vendor | VendorId |
|--------|----------|
| Acme Corp | `com.acme` |
| Example Devices | `com.example-devices` |
| Your Company | `com.your-company` |

The BizEnergy platform passes the `vendorId` field through without interpretation. Your driver should validate it and reject commands from unknown vendors.

## Error Handling

Always return a `VendorResponse` — never throw an unhandled exception from `HandleVendorCommandAsync`. The base class catches exceptions and logs them, but the cloud will receive a timeout rather than a structured error.

```csharp
private async Task<VendorResponse> HandleSomeCommandAsync(VendorCommand cmd, CancellationToken ct)
{
    try
    {
        var result = await _hardware.DoSomethingAsync(ct);
        return VendorResponse.Ok(cmd.Command, new { result });
    }
    catch (HardwareCommunicationException ex)
    {
        _log.LogError(ex, "Hardware error handling {Command}", cmd.Command);
        return VendorResponse.Fail(cmd.Command, $"Hardware error: {ex.Message}");
    }
}
```

## Testing Vendor Commands

Vendor commands can be tested by constructing them directly:

```csharp
var cmd = new VendorCommand
{
    VendorId = "com.acme",
    Command = "SetLedColor",
    Params = JsonDocument.Parse("{\"color\": \"blue\"}").RootElement
};

var response = await driver.HandleVendorCommandAsync(cmd, CancellationToken.None);
Assert.True(response.Success);
```

## Relationship to OCPP DataTransfer

The OCPP 1.6 standard provides a `DataTransfer` action for proprietary extensions. The Vendor channel in the BizEnergy SDK is an alternative approach that:

- Uses a dedicated message channel (not wrapped in OCPP framing)
- Has structured request/response models
- Supports richer routing metadata

If your deployment requires strict OCPP 1.6 compliance and you cannot use the Vendor channel, implement `DataTransfer` handling in `HandleOcppCallAsync` instead.
