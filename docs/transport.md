# Transport Layer

This document covers the SignalR transport used by the BizEnergy Driver SDK: connection setup, authentication, reconnection behaviour, and how to work with the transport interface.

## Overview

All communication between the driver and the BizEnergy cloud goes through a single persistent SignalR connection. The SDK uses HTTP Long Polling as the underlying transport (not WebSockets) for maximum compatibility with firewalls, load balancers, and restricted network environments.

The `SignalRDriverTransport` class implements the `IDriverTransport` interface and handles:

- Initial connection with retry
- Header-based authentication
- Driver registration handshake
- Envelope serialization/deserialization
- Automatic reconnection with exponential backoff
- Re-registration after reconnect

## Authentication

The driver authenticates using three HTTP headers sent on every request:

| Header | Value | Description |
|--------|-------|-------------|
| `X-Api-Key` | Your API key | Site-level authentication |
| `X-Driver-Id` | Your driver ID | Identifies the driver instance |
| `X-Site-Id` | Your site ID | Identifies which site this driver belongs to |

These values come from `DriverOptions` (configured via `appsettings.json` or environment variables).

Example:
```
X-Api-Key: YOUR_API_KEY
X-Driver-Id: my-modbus-driver
X-Site-Id: YOUR_SITE_ID
```

## Hub Connection

The `SignalRDriverTransport` connects to the DriverHub on the cloud:

```
{CloudUrl}{HubPath}
```

Default: `https://your-bizenergy-instance.com/hubs/driver`

After the SignalR connection is established, the driver invokes the `RegisterDriver` hub method:

```csharp
await _hub.InvokeAsync("RegisterDriver", siteId, driverId, ct);
```

This registers the driver's connection ID with the cloud routing layer so that messages can be delivered to the correct driver.

## Connection Flow

```
Driver starts
    │
    ▼
Create HubConnection with auth headers
    │
    ▼
HubConnection.StartAsync()
    │ Success
    ▼
Invoke RegisterDriver(siteId, driverId)
    │
    ▼
TransportState → Connected
    │
    ▼
DriverBase.OnConnectedAsync() fires
    │
    ▼
Messages flow normally
```

## Retry on Initial Connect

If the initial connection fails, the transport retries with exponential backoff:

| Attempt | Delay |
|---------|-------|
| 1 | 1 second |
| 2 | 2 seconds |
| 3 | 4 seconds |
| 4 | 8 seconds |
| 5 | 16 seconds |
| 6 | 30 seconds |
| 7+ | 60 seconds |

This prevents thundering-herd issues when multiple drivers restart simultaneously (e.g., after a power outage).

## Automatic Reconnection

The SignalR connection is configured with `.WithAutomaticReconnect(new ExponentialBackoffPolicy())`. When the connection drops:

1. SignalR sets state to `Reconnecting`
2. `OnStateChanged` fires with `TransportState.Reconnecting`
3. SignalR attempts to reconnect using the same exponential backoff intervals
4. On reconnect: `RegisterDriver` is invoked again to restore routing
5. `OnStateChanged` fires with `TransportState.Connected`
6. `DriverBase.OnConnectedAsync()` fires again

The driver should handle `OnConnectedAsync` being called multiple times (e.g., re-send `BootNotification`).

## TransportState

```csharp
public enum TransportState
{
    Disconnected,
    Connecting,
    Connected,
    Reconnecting
}
```

Access the current state via `Transport.State` from within your driver.

## IDriverTransport Interface

```csharp
public interface IDriverTransport : IAsyncDisposable
{
    TransportState State { get; }
    event Action<TransportState>? OnStateChanged;
    event Action<DriverEnvelope>? OnEnvelopeReceived;

    Task ConnectAsync(string siteId, string driverId, string apiKey, CancellationToken ct);
    Task SendEnvelopeAsync(DriverEnvelope envelope, CancellationToken ct);
    Task DisconnectAsync(CancellationToken ct);
}
```

The interface is used for testing — inject a `MockDriverTransport` in unit tests instead of the real SignalR transport.

## Sending Envelopes

Envelopes are sent via the SignalR `SendEnvelope` hub method as a JSON string:

```csharp
var json = EnvelopeSerializer.Serialize(envelope);
await _hub.InvokeAsync("SendEnvelope", json, ct);
```

If the connection is not in `Connected` state, `SendEnvelopeAsync` logs a warning and drops the message. Messages are not queued during disconnection — design your driver to tolerate occasional message loss.

## Receiving Envelopes

The transport subscribes to the `ReceiveEnvelope` hub method:

```csharp
_hub.On<string>("ReceiveEnvelope", json =>
{
    var envelope = EnvelopeSerializer.Deserialize(json);
    OnEnvelopeReceived?.Invoke(envelope);
});
```

`DriverBase` subscribes to `OnEnvelopeReceived` and routes envelopes to the appropriate handler (`HandleOcppCallAsync`, `HandleVendorCommandAsync`, or `HandleManagementAsync`).

## Update Transport (OTA)

OTA updates use a separate transport instance connected to the update hub:

```
{CloudUrl}{UpdateHubPath}
```

Default: `https://your-bizenergy-instance.com/hubs/updates`

This is an optional second connection. If `UpdateHubPath` is configured, `DriverHostExtensions` creates a second `SignalRDriverTransport` for OTA messages. The update transport is dedicated to `PrepareUpdate` commands and `UpdateStatus` responses.

## Network Requirements

| Requirement | Value |
|-------------|-------|
| Protocol | HTTPS (TLS 1.2+) |
| Transport type | HTTP Long Polling |
| Ports | 443 (HTTPS) |
| Firewall | Outbound HTTPS only (no inbound required) |
| Proxy | Standard HTTP proxy support via `HTTPS_PROXY` env var |

Because the driver uses Long Polling rather than WebSockets, it works in environments where WebSocket connections are blocked (corporate firewalls, some cellular gateways).

## Configuring the Hub URL

The hub URL is assembled from `DriverOptions`:

```
hubUrl = options.CloudUrl.TrimEnd('/') + options.HubPath
```

Example with defaults:
```
https://your-bizenergy-instance.com/hubs/driver
```

Override both parts if your installation uses a custom path:

```json
{
  "Driver": {
    "CloudUrl": "https://your-bizenergy-instance.com",
    "HubPath": "/hubs/driver",
    "UpdateHubPath": "/hubs/updates"
  }
}
```

## Debugging Transport Issues

Enable debug logging to see all transport state changes and envelope routing:

```json
{
  "Logging": {
    "LogLevel": {
      "Default": "Information",
      "BizEnergy.Driver.Sdk.Transport": "Debug",
      "Microsoft.AspNetCore.SignalR": "Debug"
    }
  }
}
```

This will log every state change, envelope received, and envelope sent.

See also [Troubleshooting](troubleshooting.md) for common connectivity issues.
