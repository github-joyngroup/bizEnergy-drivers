# Fronius Inverter Driver

Reference implementation for Fronius Symo/Gen24 inverters via the local Solar API v1.

## Overview

Communicates directly with the inverter on the LAN — no Fronius cloud account required. Reads power flow (solar, grid, battery, consumption) and energy totals, then sends them as OCPP MeterValues to the BizEnergy cloud.

## Quick Start

```bash
cd examples/FroniusInverter

export Driver__SiteId=YOUR_SITE_ID
export Driver__ApiKey=YOUR_API_KEY
export Driver__CloudUrl=https://your-bizenergy-instance.com
export Inverter__Host=INVERTER_IP_ADDRESS
export Inverter__Port=80

dotnet run
```

## Endpoints Used

| Endpoint | Data |
|----------|------|
| `GetPowerFlowRealtimeData.fcgi` | P_PV, P_Grid, P_Load, P_Akku, E_Day, E_Total |
| `GetInverterRealtimeData.cgi` | IAC/UAC per phase, DeviceStatus.StatusCode |
| `GetInverterInfo.cgi` | Connectivity check (ping) |

## Limitations

- Battery SoC and voltage are not available via Solar API v1
- Grid import/export daily totals are not disaggregated
- Read-only — no inverter control commands
