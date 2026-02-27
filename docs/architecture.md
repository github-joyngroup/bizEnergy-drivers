# SDK Architecture

This document describes the internal architecture of the BizEnergy Driver SDK: how message channels work, the driver lifecycle, and the transport layer.

## Overview

A BizEnergy driver is a long-running .NET background service that bridges a hardware device (charger, meter, inverter, etc.) with the BizEnergy cloud platform. The SDK provides all the plumbing so that driver authors focus on hardware integration, not infrastructure.

```
┌─────────────────────────────────────────────────────────────────┐
│                        Your Driver                              │
│  InitializeAsync()   HandleOcppCallAsync()   RunPollingLoopAsync│
└──────────────────────────┬──────────────────────────────────────┘
                           │  extends
┌──────────────────────────▼──────────────────────────────────────┐
│                       DriverBase                                │
│  - Message routing     - OTA update agent                       │
│  - Envelope handling   - Lifecycle management                   │
└──────────────────────────┬──────────────────────────────────────┘
                           │  uses
┌──────────────────────────▼──────────────────────────────────────┐
│                    SignalRDriverTransport                        │
│  - WebSocket/LongPolling    - Exponential backoff reconnect     │
│  - Header-based auth        - RegisterDriver handshake          │
└──────────────────────────┬──────────────────────────────────────┘
                           │  connects to
┌──────────────────────────▼──────────────────────────────────────┐
│                BizEnergy Cloud (DriverHub)                       │
│  - OCPP 1.6 Central System proxy                                │
│  - Vendor command routing                                       │
│  - Management API                                               │
└─────────────────────────────────────────────────────────────────┘
```

## Message Channels

All communication is carried over a single SignalR connection using a typed envelope format (`DriverEnvelope`). Three logical channels multiplex over this connection:

### OCPP Channel

Carries OCPP 1.6 messages between the charge point (hardware) and the cloud's Central System.

- **Direction (inbound)**: Cloud sends OCPP `Call` frames — e.g., `RemoteStartTransaction`, `SetChargingProfile`
- **Direction (outbound)**: Driver sends OCPP `Call` frames — e.g., `BootNotification`, `MeterValues`, `StatusNotification`
- **Frame format**: Standard OCPP 1.6 JSON `[MessageTypeId, UniqueId, Action, Payload]`
- **Driver hook**: `HandleOcppCallAsync(OcppCall call, CancellationToken ct)`

### Vendor Channel

Carries proprietary commands that extend beyond the OCPP standard. Used for hardware-specific operations such as reading diagnostics, setting LED colours, or querying firmware.

- **Direction**: Bidirectional — cloud sends commands, driver responds
- **Payload**: `VendorCommand` with `vendorId`, `command`, and optional `params` (JSON)
- **Driver hook**: `HandleVendorCommandAsync(VendorCommand cmd, CancellationToken ct)`

### Management Channel

Used by the BizEnergy platform to manage the driver process itself: discover connected hardware, monitor health, retrieve logs, and trigger OTA updates.

- **Direction**: Bidirectional
- **Actions**: `DiscoverChargers`, `GetDriverStatus`, `GetLogs`, `ConfigureDriver`, `PrepareUpdate`
- **Driver hook**: `HandleManagementAsync(ManagementRequest req, CancellationToken ct)` (virtual — default implementation handles common actions)

## Envelope Format

Every message is wrapped in a `DriverEnvelope`:

```json
{
  "v": "1.0",
  "id": "a1b2c3d4",
  "cid": "correlationId",
  "ts": "2026-01-01T00:00:00Z",
  "src": { "type": "driver", "id": "my-driver" },
  "dst": { "type": "cloud" },
  "auth": { "siteId": "YOUR_SITE_ID", "driverId": "my-driver", "apiKey": "YOUR_API_KEY" },
  "ch": "ocpp",
  "ocppVersion": "1.6",
  "payload": { ... }
}
```

The `ch` (channel) field determines how the payload is routed. The `cid` field links responses to their originating request.

## Driver Lifecycle

The `DriverBase` class extends `BackgroundService` (Microsoft.Extensions.Hosting). The full lifecycle executes in the `ExecuteAsync` method:

```
                    Start
                      │
                      ▼
          ┌─────────────────────┐
          │  Phase 0: Detect    │
          │  pending OTA update │
          └──────────┬──────────┘
                     │
                     ▼
          ┌─────────────────────┐
          │  Phase 1:           │◄── abstract
          │  InitializeAsync()  │    Must connect to hardware
          └──────────┬──────────┘
                     │  success
                     │  (if post-update: ConfirmUpdateSuccess)
                     ▼
          ┌─────────────────────┐
          │  Phase 2: Connect   │
          │  to cloud SignalR   │
          │  hub + register     │
          └──────────┬──────────┘
                     │  connected
                     ▼
          ┌─────────────────────┐
          │  OnConnectedAsync() │◄── virtual
          └──────────┬──────────┘
                     │
                     ▼
          ┌─────────────────────┐
          │  Phase 3:           │◄── virtual
          │  RunPollingLoopAsync│    Main poll loop (runs forever)
          └──────────┬──────────┘
                     │  ct cancelled
                     ▼
          ┌─────────────────────┐
          │  Graceful shutdown  │
          └─────────────────────┘
```

### Post-Update Lifecycle

If the driver detects an `update-marker.json` file on startup (written by the OTA agent before restarting), it enters a special post-update sequence:

- `InitializeAsync()` success → confirm update, continue normally
- `InitializeAsync()` failure → rollback to backup, write result, exit (systemd restarts)

See [OTA Updates](ota-updates.md) for the full update protocol.

## Abstract Methods (must implement)

| Method | When Called | Purpose |
|--------|-------------|---------|
| `InitializeAsync(ct)` | Startup, Phase 1 | Connect to hardware, validate communication |
| `HandleOcppCallAsync(call, ct)` | Inbound OCPP Call | Handle cloud-to-hardware OCPP commands |
| `HandleVendorCommandAsync(cmd, ct)` | Inbound Vendor command | Handle vendor-specific commands |

## Virtual Methods (optional overrides)

| Method | Default Behaviour | Common Override Use |
|--------|-------------------|---------------------|
| `HandleManagementAsync(req, ct)` | Handles GetDriverStatus, Heartbeat, GetLogs | Add custom management actions |
| `OnConnectedAsync(ct)` | No-op | Send BootNotification on connect |
| `OnDisconnectedAsync(ct)` | No-op | Log/alert on disconnect |
| `RunPollingLoopAsync(ct)` | No-op | Periodic hardware polling + OCPP message generation |

## Helper Methods (sending messages to cloud)

| Method | Description |
|--------|-------------|
| `SendOcppCallAsync(action, payload, ct)` | Send an OCPP Call to the Central System |
| `SendOcppCallAsync(action, payload, tag, ct)` | Send an OCPP Call with a routing tag |
| `SendOcppCallResultAsync(uniqueId, payload, ct)` | Send an OCPP CallResult in response to an inbound Call |
| `SendVendorResponseAsync(correlationId, response, ct)` | Send a vendor command response |
| `SendManagementResponseAsync(correlationId, response, ct)` | Send a management response |

## Transport Layer

The `SignalRDriverTransport` class manages the SignalR connection:

- Uses `HttpTransportType.LongPolling` for maximum firewall compatibility
- Authenticates via HTTP headers: `X-Api-Key`, `X-Driver-Id`, `X-Site-Id`
- Calls `RegisterDriver(siteId, driverId)` hub method after connecting to associate the connection with the correct routing slot
- Auto-reconnects with exponential backoff: 1s, 2s, 4s, 8s, 16s, 30s, 60s
- Re-registers after reconnect so routing is restored

See [Transport Details](transport.md) for more.

## OTA Update Agent

The `UpdateAgent` class handles over-the-air updates independently of the driver logic:

- Receives `PrepareUpdate` management command with download URL and SHA256 hash
- Downloads package, verifies hash, backs up current binaries, extracts new binaries
- Writes `update-marker.json` and calls `Environment.Exit(0)` (expects systemd/Docker restart)
- On next startup, detects the marker and validates the update succeeded

See [OTA Updates](ota-updates.md) for the full protocol.

## Dependency Injection

The SDK integrates with `Microsoft.Extensions.Hosting` via `DriverHostExtensions.UseDriverSdk<T>()`:

```csharp
Host.CreateDefaultBuilder(args)
    .UseDriverSdk<MyDriver>()
    .Build()
    .RunAsync();
```

This registers:
- `IOptions<DriverOptions>` — bound from `"Driver"` config section
- `IDriverTransport` (singleton) — `SignalRDriverTransport` configured from options
- `TDriver` (hosted service) — your driver class as a `BackgroundService`

## Source Layout

```
src/BizEnergy.Driver.Sdk/
├── Base/
│   ├── DriverBase.cs              # Abstract base class
│   ├── DriverHostExtensions.cs    # DI setup helper
│   ├── DriverLogRing.cs           # In-memory log ring buffer
│   └── DriverOptions.cs           # Configuration model
├── Envelope/
│   ├── AuthInfo.cs                # Auth header model
│   ├── Channel.cs                 # Channel enum (Ocpp/Vendor/Management)
│   ├── DriverEnvelope.cs          # Envelope record
│   ├── EnvelopeSerializer.cs      # JSON serialization helpers
│   └── MessageEndpoint.cs         # Source/destination endpoint
├── Management/
│   ├── DiscoveredCharger.cs       # Charger discovery result
│   ├── DriverStatusInfo.cs        # Status payload
│   ├── ManagementActions.cs       # Action name constants
│   ├── ManagementRequest.cs       # Inbound management request
│   └── ManagementResponse.cs      # Outbound management response
├── Ocpp/
│   ├── OcppActions.cs             # OCPP action name constants
│   ├── OcppFrame.cs               # OCPP frame union type
│   ├── OcppFrameSerializer.cs     # OCPP JSON array serialization
│   ├── OcppVersion.cs             # OCPP version constants
│   └── Payloads/                  # Typed OCPP payload models
├── Transport/
│   ├── IDriverTransport.cs        # Transport interface
│   ├── SignalRDriverTransport.cs  # SignalR implementation
│   └── TransportState.cs          # Connected/Connecting/Reconnecting/Disconnected
├── Update/
│   ├── UpdateAgent.cs             # OTA update executor
│   ├── UpdateMarker.cs            # Update state marker
│   └── UpdatePayloads.cs          # PrepareUpdate + UpdateStatusReport models
└── Vendor/
    ├── VendorCommand.cs           # Inbound vendor command
    └── VendorResponse.cs          # Outbound vendor response
```
