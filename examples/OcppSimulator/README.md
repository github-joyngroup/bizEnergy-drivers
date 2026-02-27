# OCPP Simulator Driver

Simulates an OCPP 1.6 EV charger — generates realistic fake data for testing and development. No physical hardware required.

## What It Does

- Sends `BootNotification` and `StatusNotification` on connection
- Handles `RemoteStartTransaction` / `RemoteStopTransaction` — simulates charging sessions
- Sends periodic `MeterValues` while charging (power, energy, current)
- Accepts `SetChargingProfile` — adjusts simulated current
- Generates realistic power values based on configured current limit

## Quick Start

```bash
cd examples/OcppSimulator

export Driver__SiteId=YOUR_SITE_ID
export Driver__ApiKey=YOUR_API_KEY
export Driver__CloudUrl=https://your-bizenergy-instance.com

dotnet run
```

## Use Cases

- **Integration testing** — Test your cloud setup without a physical charger
- **Load testing** — Run multiple simulators to test scaling
- **UI development** — Generate real-time data for dashboard development
- **Demo environments** — Show platform capabilities without hardware
