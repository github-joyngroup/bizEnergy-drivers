# Over-the-Air Updates

The BizEnergy Driver SDK includes a built-in over-the-air (OTA) update mechanism. The cloud can push new driver binaries to edge devices without manual intervention.

## Overview

OTA updates work by:

1. Cloud sends a `PrepareUpdate` management command with a download URL and SHA256 hash
2. Driver downloads the package, verifies the hash, backs up the current binaries
3. Driver extracts the new binaries and writes an `update-marker.json` file
4. Driver calls `Environment.Exit(0)` to restart (expects systemd or Docker to restart it)
5. On next startup, the driver detects the marker and validates that initialization succeeds
6. If initialization fails, the driver rolls back to the backup and reports the failure

## Update Flow

```
Cloud                           Driver
  │                               │
  │  PrepareUpdate {               │
  │    downloadUrl,                │
  │    sha256Hash,                 │
  │    deploymentId,               │
  │    targetVersion               │
  │  }                            │
  │──────────────────────────────►│
  │                               │
  │◄─── Ack (PrepareUpdate OK) ───│
  │                               │
  │                    [Download package]
  │                    [Verify SHA256]
  │                    [Backup current binaries]
  │                    [Extract new binaries]
  │                    [Write update-marker.json]
  │                    [Exit(0) → systemd restart]
  │                               │
  │               ┌───────────────┘
  │          [Restart]
  │               │
  │         [Detect marker]
  │               │
  │         InitializeAsync()
  │         ┌─────┴─────┐
  │       OK            FAIL
  │         │             │
  │  [Confirm]      [Rollback]
  │  [Delete        [Write result]
  │   marker]       [Exit(0) → restart]
  │         │             │
  │◄── UpdateStatus ──────┘
  │    {status: Succeeded|RolledBack|Failed}
```

## PrepareUpdate Command

The cloud sends `PrepareUpdate` via the Management channel (over the update transport):

```json
{
  "action": "PrepareUpdate",
  "params": {
    "deploymentId": "deploy-abc123",
    "packageId": "pkg-20260101-001",
    "targetVersion": "1.2.0",
    "downloadUrl": "https://your-bizenergy-instance.com/updates/my-driver-1.2.0.zip",
    "sha256Hash": "a1b2c3d4e5f6...",
    "fileSizeBytes": 2048576
  }
}
```

### PrepareUpdateParams Fields

| Field | Type | Description |
|-------|------|-------------|
| `deploymentId` | string | Unique deployment identifier for tracking |
| `packageId` | string | Package identifier |
| `targetVersion` | string | Target version string |
| `downloadUrl` | string | HTTPS URL to download the update ZIP |
| `sha256Hash` | string | Expected SHA256 hash (lowercase hex) |
| `fileSizeBytes` | long | Expected file size in bytes |

## Update Package Format

The update package is a standard ZIP file containing the new driver binaries. It should mirror the deployment directory structure:

```
my-driver-1.2.0.zip
├── MyDriver.dll
├── MyDriver.runtimeconfig.json
├── BizEnergy.Driver.Sdk.dll
└── (all other .dll dependencies)
```

The `UpdateAgent` extracts the ZIP directly into the application base directory, overwriting existing files.

## Security

The download request includes the driver API key:

```
GET {downloadUrl}
X-Api-Key: YOUR_API_KEY
```

The cloud validates the API key before serving the package. After download, the SHA256 hash is verified before any files are modified. If the hash does not match, the update is aborted and a failure result is reported.

## Update Marker

The `update-marker.json` file is written to the application base directory before restarting:

```json
{
  "deploymentId": "deploy-abc123",
  "packageId": "pkg-20260101-001",
  "previousVersion": "1.1.0",
  "targetVersion": "1.2.0",
  "backupPath": "/app/.update-backup",
  "rollbackAttempt": 0,
  "installedAt": "2026-01-01T12:00:00Z"
}
```

On startup, `DriverBase` checks for this file. If present, the driver is in post-update mode.

## Rollback

If `InitializeAsync` throws an exception after an update:

1. The driver restores the backup directory
2. The marker is updated with `rollbackAttempt: 1`
3. An `update-result.json` file is written with `status: "RolledBack"`
4. The driver calls `Exit(0)` — systemd restarts it with the restored binaries

On the next restart, the driver detects `rollbackAttempt > 0` and:
- Does not attempt rollback again (prevents infinite loop)
- Reports `status: "Failed"` to the cloud

## Deferred Update Result

The update result is written to `update-result.json` in the base directory. When the driver reconnects to the update channel, it reads and sends the deferred result, then deletes the file:

```json
{
  "deploymentId": "deploy-abc123",
  "status": "Succeeded",
  "errorMessage": null
}
```

Status values: `Succeeded`, `RolledBack`, `Failed`

## Configuration

The update transport uses a separate hub path:

```json
{
  "Driver": {
    "CloudUrl": "https://your-bizenergy-instance.com",
    "UpdateHubPath": "/hubs/updates"
  }
}
```

If `UpdateHubPath` is not configured or OTA is not needed, no second transport is created.

## Requirements for OTA

For OTA updates to work correctly, the driver must run under a process manager that restarts it after `Exit(0)`:

### systemd

```ini
[Service]
Restart=always
RestartSec=2
```

### Docker

```yaml
restart: always
```

Or with Docker Compose:

```yaml
services:
  my-driver:
    restart: always
```

### Manual Test

To test the update mechanism without a running cloud instance, you can manually create an `update-marker.json` in the application base directory and observe the startup behaviour.

## Disabling OTA

If you do not want OTA support, simply do not configure `UpdateHubPath`. No update transport is created and the `PrepareUpdate` command will never be received.

You can also override `CreateUpdateAgent` to return `null`:

```csharp
internal override UpdateAgent? CreateUpdateAgent(string baseDir) => null;
```

This disables the update agent entirely.

## See Also

- [Management Channel](management-channel.md) — how `PrepareUpdate` is routed
- [Deployment](deployment.md) — systemd and Docker configuration for auto-restart
