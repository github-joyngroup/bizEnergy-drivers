# Troubleshooting

This guide covers the most common issues encountered when developing, deploying, and running BizEnergy drivers.

---

## Connection Issues

### Driver cannot connect to the cloud

**Symptom**: Logs show repeated `Failed to connect (attempt N), retrying in Xms`

**Diagnosis checklist**:

1. **Verify `CloudUrl`** — ensure it points to a reachable BizEnergy instance:
   ```bash
   curl -v https://your-bizenergy-instance.com/health
   ```

2. **Verify the hub path** — try connecting to the hub directly:
   ```bash
   curl -v https://your-bizenergy-instance.com/hubs/driver/negotiate
   ```
   Expected: HTTP 200 with a negotiate response.

3. **Check API key** — an invalid key returns HTTP 401 or 403 during negotiation.

4. **Check firewall** — the driver uses HTTPS (port 443). Ensure outbound HTTPS is allowed from the device.

5. **Check DNS** — on edge devices, DNS failures are common:
   ```bash
   nslookup your-bizenergy-instance.com
   ```

6. **Check system clock** — TLS certificates fail if the clock is wrong:
   ```bash
   date
   timedatectl status
   ```

---

### Driver connects but immediately disconnects

**Symptom**: State flips `Connected → Disconnected` in a loop

**Likely cause**: The `RegisterDriver` hub method is failing server-side (invalid site ID, driver ID not registered in the platform, or API key mismatch).

**Fix**: Verify that the `SiteId`, `DriverId`, and `ApiKey` in your configuration match exactly what is configured in the BizEnergy platform.

---

### Transport stays in `Reconnecting` state

**Symptom**: `Transport state: Reconnecting` logged repeatedly, never reaches `Connected`

**Likely cause**: Network instability or server-side overload.

**Fix**: Check the server-side SignalR hub logs. Enable debug logging on the driver:

```json
{
  "Logging": {
    "LogLevel": {
      "Microsoft.AspNetCore.SignalR": "Debug"
    }
  }
}
```

---

## OCPP Issues

### Cloud commands are not reaching the driver

**Symptom**: RemoteStartTransaction sent from cloud UI, but driver never receives it

**Diagnosis**:
1. Confirm the driver is registered (`Connected` state, `RegisterDriver` called)
2. Check that `DriverId` matches what is registered in the platform
3. Enable debug logging: `"BizEnergy.Driver.Sdk": "Debug"`
4. Look for `RouteEnvelope: ch=ocpp` in the logs — if missing, the envelope is not being delivered

---

### `HandleOcppCallAsync` returns but no response reaches the cloud

**Symptom**: Cloud times out waiting for a response to an OCPP command

**Likely causes**:
- Transport not connected when sending the response
- Exception thrown after the response is constructed but before it is sent
- Response returned `null` (not possible from the current SDK, but check for compiler warnings)

**Fix**: Enable debug logging and look for `Error routing envelope` log entries.

---

### OCPP payload deserialization fails

**Symptom**: `call.GetPayload<T>()` returns `null`

**Fix**: Verify the payload property names match the OCPP 1.6 spec (camelCase). The SDK uses `JsonNamingPolicy.CamelCase`. Example:

```csharp
// Correct: uses the SDK-provided type
var req = call.GetPayload<RemoteStartTransactionRequest>();

// Manual: specify camelCase policy
var req = call.Payload.Deserialize<MyType>(
    new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });
```

---

## Hardware Issues

### `InitializeAsync` times out or fails

**Symptom**: Driver logs `Initialization failed after update` or does not start

**Diagnosis**:
1. **Serial port permissions**: ensure the process user is in the `dialout` group
   ```bash
   ls -la /dev/ttyUSB0
   groups $(whoami)
   ```
2. **Device path**: verify the device path exists
   ```bash
   ls /dev/ttyUSB0
   dmesg | grep tty
   ```
3. **Port in use**: another process may have the port open
   ```bash
   fuser /dev/ttyUSB0
   ```
4. **Baud rate / parity**: verify hardware communication settings match your device's specifications

**If this occurs after an OTA update**: the SDK will automatically roll back to the previous version. Check the `update-result.json` file in the application directory for the rollback reason.

---

### Poll loop reports hardware errors intermittently

**Symptom**: `Hardware timeout (attempt N)` logged occasionally

**Likely cause**: Normal hardware communication glitch, RF interference, or loose cable.

**Fix**:
- Wrap the poll body in a try/catch (see [Driver Development Guide](driver-development-guide.md))
- Increase the timeout in your hardware library
- Check physical connections and cable shielding
- If using RS-485, verify termination resistors are installed

---

### Serial port device path changes after reboot

**Symptom**: `/dev/ttyUSB0` works but becomes `/dev/ttyUSB1` after reboot

**Fix**: Use a udev rule to assign a persistent symlink based on the device's USB serial number:

```bash
# Find the serial number
udevadm info /dev/ttyUSB0 | grep ID_SERIAL

# Create a rule at /etc/udev/rules.d/99-my-device.rules
SUBSYSTEM=="tty", ATTRS{idVendor}=="xxxx", ATTRS{idSerial}=="SERIAL_NUMBER_HERE", SYMLINK+="ttyMyDevice"
```

Then use `/dev/ttyMyDevice` in your configuration.

---

## OTA Update Issues

### Update fails with "SHA256 mismatch"

**Cause**: The downloaded package is corrupt or the hash value is incorrect.

**Fix**:
- Verify the SHA256 hash configured on the cloud side matches the actual file
- Check for proxy servers that may be modifying the download stream
- Verify sufficient disk space for the download

---

### Driver does not restart after update

**Cause**: The process manager is not configured to restart on `Exit(0)`.

**Fix**:
- Docker Compose: add `restart: always`
- systemd: add `Restart=always` and `RestartSec=2`

---

### Driver rolls back on every update attempt

**Symptom**: Update installs, driver restarts, rolls back, reports `Failed`

**Cause**: `InitializeAsync` fails on the new version.

**Fix**:
1. Check the update-result.json error message for the specific exception
2. Test the new driver version manually with `dotnet run` before deploying via OTA
3. Ensure hardware remains accessible while the driver is updating

---

### update-marker.json left after successful update

**Symptom**: Driver reports "Detected pending update" on every startup

**Cause**: The marker is normally deleted after confirming success. If it persists, `ConfirmUpdateSuccessAsync` may have failed.

**Fix**: Delete `update-marker.json` from the application directory manually. This is safe to do while the driver is stopped.

---

## Logging Issues

### No logs from the driver

**Symptom**: Driver runs but produces no output

**Fix**: Verify the log level is not set to `None` or too restrictive:

```json
{
  "Logging": {
    "LogLevel": {
      "Default": "Information"
    }
  }
}
```

For Docker, ensure stdout logging is enabled (it is by default with `dotnet run` / `dotnet MyDriver.dll`).

---

### `GetLogs` management command returns empty

**Cause**: The `DriverLogRing` is only populated when the SDK's built-in log provider is registered. This happens automatically when using `Host.CreateDefaultBuilder()`.

**Fix**: Use the standard host builder and do not replace the default logging configuration.

---

## DI / Startup Issues

### Driver does not start: "No service of type IDriverTransport found"

**Fix**: Ensure `UseDriverSdk<T>()` is called:

```csharp
await Host.CreateDefaultBuilder(args)
    .UseDriverSdk<MyDriver>()  // This registers IDriverTransport
    .Build()
    .RunAsync();
```

---

### Configuration values are empty at runtime

**Fix**: Check the configuration section name. The default is `"Driver"`:

```json
{
  "Driver": {              // <-- must match configSection parameter
    "SiteId": "...",
    "ApiKey": "..."
  }
}
```

If you used `UseDriverSdk<T>(configSection: "MySection")`, update your JSON accordingly.

For environment variables, use `__` (double underscore) as the separator:

```bash
Driver__SiteId=YOUR_SITE_ID   # NOT Driver:SiteId or Driver.SiteId
```

---

## Getting Help

If you cannot resolve an issue:

1. Enable full debug logging and collect the log output
2. Check the [GitHub Issues](https://github.com/bizenergy/bizenergy-drivers/issues) for similar reports
3. Open a new issue with:
   - Driver SDK version
   - Platform and OS
   - Relevant log output
   - Steps to reproduce
4. For security-related issues, email [security@bizenergy.ai](mailto:security@bizenergy.ai) instead of opening a public issue
