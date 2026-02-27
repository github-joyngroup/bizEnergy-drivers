# Skeleton Driver

Minimal driver template — copy this to start building your own BizEnergy driver.

## What It Does

- Sends `BootNotification` and `StatusNotification` on connection
- Responds to `RemoteStartTransaction`, `RemoteStopTransaction`, `SetChargingProfile`, `Reset`
- Runs a polling loop (placeholder for reading hardware data)

## Quick Start

```bash
# From the repo root
cd examples/SkeletonDriver

# Configure
export Driver__SiteId=YOUR_SITE_ID
export Driver__DriverId=my-driver
export Driver__ApiKey=YOUR_API_KEY
export Driver__CloudUrl=https://your-bizenergy-instance.com

# Run
dotnet run
```

## Docker

```bash
# From repo root
docker build -f examples/SkeletonDriver/Dockerfile -t my-driver .
docker run -e Driver__SiteId=YOUR_SITE_ID \
           -e Driver__ApiKey=YOUR_API_KEY \
           -e Driver__CloudUrl=https://your-bizenergy-instance.com \
           my-driver
```

## Customization

1. Rename `SkeletonDriver.cs` to match your hardware
2. Implement `InitializeAsync()` — connect to your hardware
3. Implement `HandleOcppCallAsync()` — translate OCPP commands to hardware commands
4. Implement `RunPollingLoopAsync()` — read data from hardware and send MeterValues
5. Update `appsettings.json` with your configuration
