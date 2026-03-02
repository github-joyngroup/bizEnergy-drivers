# Charger Drivers

Reference implementations for 6 EV charger vendors using the BizEnergy Driver SDK.

## Supported Chargers

| Vendor | Protocol | Driver Class | Config Keys |
|--------|----------|-------------|-------------|
| Wallbox | Cloud REST API | `WallboxRestDriver` | `ApiToken`, `ChargerId` |
| Easee | Cloud REST + SignalR | `EaseeRestDriver` | `AccessToken`, `ChargerId` |
| OpenEVSE | LAN REST | `OpenEvseRestDriver` | `Address` (IP), optional `Username`/`Password` |
| Zaptec | Cloud REST API | `ZaptecRestDriver` | `AccessToken`, `ChargerId` (GUID) |
| Keba | UDP port 7090 | `KebaUdpDriver` | `Address` (IP only) |
| Alfen | Modbus TCP | `AlfenModbusDriver` | `Address` (host:port), optional `UnitId` |

## Quick Start

```bash
cd examples/ChargerDrivers

# Set BizEnergy cloud credentials
export Driver__SiteId=YOUR_SITE_ID
export Driver__ApiKey=YOUR_API_KEY
export Driver__CloudUrl=https://your-bizenergy-instance.com

# Select vendor and configure
export Charger__Vendor=wallbox
export Charger__Extra__ChargerId=YOUR_CHARGER_ID
export Charger__Extra__ApiToken=YOUR_API_TOKEN

dotnet run
```

## Architecture

Each driver implements `IChargerDriver` from `BizEnergy.Driver.Sdk.Hardware`. The `ChargerDriverBridge` wraps it as a `DriverBase`, translating hardware state to OCPP MeterValues.

```
Cloud <-> ChargerDriverBridge (DriverBase) <-> IChargerDriver <-> Hardware
```

## Notes

- **Easee** requires `Microsoft.AspNetCore.SignalR.Client` for real-time state updates
- **Keba** uses raw UDP -- no HTTP, no auth; LAN access only
- **Alfen** requires an `IModbusClient` implementation (e.g., FluentModbus adapter); write operations (FC 0x06) are pending
- **OpenEVSE** is single-phase only (`MaxPhases = 1`)
