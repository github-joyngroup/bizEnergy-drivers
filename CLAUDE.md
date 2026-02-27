# BizEnergy Driver SDK — Claude Code Instructions

## Project Overview

This is the **BizEnergy Driver SDK** — an open-source .NET 9 framework for building edge device drivers that communicate with the BizEnergy energy management platform via SignalR. Drivers translate hardware protocols (Modbus, RS-485, TCP) into OCPP 1.6 messages.

## Key Architecture

- `DriverBase` extends `BackgroundService` (Microsoft.Extensions.Hosting)
- Three message channels: `Ocpp`, `Vendor`, `Management`
- SignalR transport with HTTP Long Polling and exponential backoff reconnect
- OTA update support via `UpdateAgent` (download → verify SHA256 → backup → extract → exit → restart)
- DI setup via `DriverHostExtensions.UseDriverSdk<T>()`

## Source Layout

```
src/BizEnergy.Driver.Sdk/    SDK source (only thing that gets published as NuGet)
examples/                    Example drivers (SkeletonDriver, OcppSimulator, ModbusMeterDriver)
tests/                       Unit tests
docs/                        Documentation
scripts/                     Build, deploy, sanitize scripts
```

## Abstract Methods (must implement in every driver)

```csharp
protected abstract Task InitializeAsync(CancellationToken ct);
protected abstract Task<OcppFrame> HandleOcppCallAsync(OcppCall call, CancellationToken ct);
protected abstract Task<VendorResponse> HandleVendorCommandAsync(VendorCommand cmd, CancellationToken ct);
```

## Virtual Methods (override as needed)

```csharp
protected virtual Task RunPollingLoopAsync(CancellationToken ct)
protected virtual Task OnConnectedAsync(CancellationToken ct)
protected virtual Task OnDisconnectedAsync(CancellationToken ct)
protected virtual Task<ManagementResponse> HandleManagementAsync(ManagementRequest req, CancellationToken ct)
```

## Helper Methods (from DriverBase)

```csharp
SendOcppCallAsync(action, payload, ct)
SendOcppCallAsync(action, payload, tag, ct)
SendOcppCallResultAsync(uniqueId, payload, ct)
SendVendorResponseAsync(correlationId, response, ct)
SendManagementResponseAsync(correlationId, response, ct)
```

## Configuration

All configuration lives in `DriverOptions` bound from the `"Driver"` config section:

```json
{
  "Driver": {
    "SiteId": "YOUR_SITE_ID",
    "DriverId": "YOUR_DRIVER_ID",
    "ApiKey": "YOUR_API_KEY",
    "CloudUrl": "https://your-bizenergy-instance.com",
    "HubPath": "/hubs/driver",
    "UpdateHubPath": "/hubs/updates",
    "PollIntervalMs": 5000
  }
}
```

## Security Rules (MANDATORY)

This is a public repository. Never introduce:

- Real API keys, passwords, or secrets
- Connection strings with credentials
- Internal URLs (other than `bizenergy.ai` in documentation)
- Private IP addresses (unless in examples with clear `192.168.x.x` placeholder notation)
- Hardware serial numbers or device addresses from production systems
- Windows user paths (`C:\Users\...`)
- JWT signing keys
- OAuth client IDs or secrets

Use these placeholders:
- `YOUR_SITE_ID`, `YOUR_API_KEY`, `YOUR_DRIVER_ID`
- `https://your-bizenergy-instance.com`
- `CHARGER_ADDRESS_1`, `CHARGER_ADDRESS_2`

Run `scripts/sanitize-check.sh` before committing. It runs automatically as a pre-commit hook.

## Code Style

- .NET 9 / C# 13 idioms
- Records for immutable models (`public sealed record`)
- Nullable reference types enabled (`<Nullable>enable</Nullable>`)
- Async/await throughout — no `.Result` or `.Wait()`
- `ILogger<T>` for logging — no `Console.WriteLine` in SDK code
- XML doc comments on all public API members
- Match the style of existing SDK files

## Testing

```bash
dotnet test tests/BizEnergy.Driver.Sdk.Tests/
```

Use `IDriverTransport` interface for mock injection. See existing tests for patterns.

## Build

```bash
./scripts/build.sh        # Linux/macOS
.\scripts\build.ps1       # Windows
```

## Commit Guidance

- Keep commits small and focused
- Commit message format: `[area]: short description`
- Do not commit `.env` files or any file matching the sanitization patterns
- Run sanitize-check before committing

## Documentation

All documentation is in `docs/`. Docs are Markdown. Keep them accurate to the actual code — do not document APIs that do not exist.

## License

Apache 2.0 — all new code must be compatible with this license.
