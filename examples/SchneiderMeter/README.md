# Schneider PM5100 Meter Driver

Reference implementation for the Schneider Electric PowerLogic PM5100 energy meter via Modbus TCP.

## Overview

Reads per-phase voltage, current, power, frequency, power factor, and energy counters via Modbus TCP holding registers. Values are IEEE 754 float32 (big-endian, 2 registers each). Energy counters at registers 3203/3219 are int64 (4 registers, big-endian, Wh).

## Quick Start

```bash
cd examples/SchneiderMeter

export Driver__SiteId=YOUR_SITE_ID
export Driver__ApiKey=YOUR_API_KEY
export Driver__CloudUrl=https://your-bizenergy-instance.com
export Meter__Host=METER_IP_ADDRESS
export Meter__Port=502

dotnet run
```

**Note:** Requires an `IModbusClient` implementation. Install a Modbus library:

```bash
dotnet add package FluentModbus
```

Then provide an adapter class implementing `IModbusClient`.

## Register Map

| Register | Type | Unit | Description |
|----------|------|------|-------------|
| 2999-3003 | float32 | A | Current L1/L2/L3 |
| 3027-3031 | float32 | V | Voltage L1-N/L2-N/L3-N |
| 3053-3059 | float32 | W | Power L1/L2/L3/Total |
| 3083 | float32 | — | Power Factor Total |
| 3109 | float32 | Hz | Frequency |
| 3203 | int64 | Wh | Energy Import Total |
| 3219 | int64 | Wh | Energy Export Total |
