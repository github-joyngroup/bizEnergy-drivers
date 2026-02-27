# Modbus Meter Driver

Example driver that reads energy data from a Modbus TCP meter and sends it to BizEnergy as OCPP MeterValues.

## What It Does

- Connects to a Modbus TCP meter (e.g., Eastron SDM630, Schneider PM5xxx)
- Reads voltage, current, power, and energy registers periodically
- Translates Modbus data into OCPP 1.6 MeterValues with per-phase breakdown
- Reports to BizEnergy cloud for energy monitoring

## Prerequisites

For real hardware usage, add a Modbus library:

```bash
dotnet add package FluentModbus
# or
dotnet add package NModbus4
```

## Quick Start

```bash
cd examples/ModbusMeterDriver

export Driver__SiteId=YOUR_SITE_ID
export Driver__ApiKey=YOUR_API_KEY
export Driver__CloudUrl=https://your-bizenergy-instance.com

dotnet run
```

## Adapting to Your Meter

1. Install a Modbus library (FluentModbus recommended)
2. Update `InitializeAsync()` to connect to your meter's IP and port
3. Update `ReadMeterData()` with your meter's register addresses
4. Update `SendMeterValues()` if your meter provides different measurands

### Common Meter Register Maps

| Meter | Voltage L1 | Current L1 | Total Power | Total Energy |
|-------|-----------|-----------|------------|-------------|
| Eastron SDM630 | 0x0000 | 0x0006 | 0x0034 | 0x0156 |
| Schneider PM5xxx | 0x0BD4 | 0x0BB8 | 0x0BF2 | 0x0C56 |
| ABB B23/B24 | 0x5B00 | 0x5B0C | 0x5B14 | 0x5000 |

*Register addresses vary by model — always consult your meter's documentation.*
