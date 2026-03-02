# BizEnergy Driver SDK

Build custom charger, meter, and inverter drivers for the [BizEnergy](https://bizenergy.ai) energy management platform.

[![Build](https://github.com/bizenergy/bizenergy-drivers/actions/workflows/build.yml/badge.svg)](https://github.com/bizenergy/bizenergy-drivers/actions/workflows/build.yml)
[![License](https://img.shields.io/badge/License-Apache%202.0-blue.svg)](LICENSE)

## Overview

The BizEnergy Driver SDK provides a .NET framework for building edge device drivers that communicate with the BizEnergy cloud platform. Drivers translate hardware-specific protocols (Modbus, RS485, CAN bus, HTTP APIs, etc.) into standard OCPP 1.6 messages.

**Key features:**
- Abstract `DriverBase` class with full lifecycle management
- Three message channels: OCPP, Vendor extensions, and Management
- SignalR transport with automatic reconnection
- Over-the-air (OTA) update support
- Docker-ready deployment

## Quick Start

### Prerequisites

- [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0) or later
- A BizEnergy cloud instance (or the local development stack)

### Build

```bash
# Clone
git clone https://github.com/bizenergy/bizenergy-drivers.git
cd bizenergy-drivers

# Build everything
dotnet build

# Run tests
dotnet test
```

### Create Your First Driver

1. Start from the skeleton template:
   ```bash
   cp -r examples/SkeletonDriver my-driver
   cd my-driver
   ```

2. Implement the abstract methods in your driver class:
   ```csharp
   public class MyDriver : DriverBase
   {
       public override string DriverId => "my-driver";
       public override string DriverVersion => "1.0.0";

       protected override Task InitializeAsync(CancellationToken ct)
       {
           // Connect to your hardware
           return Task.CompletedTask;
       }

       protected override Task<string?> HandleOcppCallAsync(
           OcppFrame frame, CancellationToken ct)
       {
           // Handle OCPP commands from the cloud
           return Task.FromResult<string?>(null);
       }

       protected override Task<VendorResponse?> HandleVendorCommandAsync(
           VendorCommand command, CancellationToken ct)
       {
           // Handle vendor-specific commands
           return Task.FromResult<VendorResponse?>(null);
       }
   }
   ```

3. Configure and run:
   ```bash
   export BIZENERGY__SITEID=YOUR_SITE_ID
   export BIZENERGY__DRIVERID=my-driver
   export BIZENERGY__APIKEY=YOUR_API_KEY
   export BIZENERGY__CLOUDURL=https://your-bizenergy-instance.com
   dotnet run
   ```

## Examples

### Getting Started

| Example | Description |
|---------|-------------|
| [SkeletonDriver](examples/SkeletonDriver/) | Minimal template — start here |
| [OcppSimulator](examples/OcppSimulator/) | Generates fake OCPP data for testing |
| [ModbusMeterDriver](examples/ModbusMeterDriver/) | Reads Modbus registers and sends MeterValues |

### Hardware Driver Examples

Production-grade reference implementations from Sprint 45, covering 6 charger vendors, 1 inverter, 1 meter, and 2 vehicle platforms.

| Example | Drivers | Protocols |
|---------|---------|-----------|
| [ChargerDrivers](examples/ChargerDrivers/) | Wallbox, Easee, OpenEVSE, Zaptec, Keba, Alfen | REST, SignalR+REST, LAN REST, UDP, Modbus TCP |
| [FroniusInverter](examples/FroniusInverter/) | Fronius Symo/Gen24 | LAN REST (Solar API v1) |
| [SchneiderMeter](examples/SchneiderMeter/) | Schneider PM5100 | Modbus TCP |
| [VehicleDrivers](examples/VehicleDrivers/) | BMW/MINI, VW/Audi/Skoda/SEAT | Cloud REST APIs |

These examples use the **Hardware interfaces** (`IChargerDriver`, `IInverterDriver`, `IMeterProvider`, `IVehicleDriver`) and **Bridge classes** (`ChargerDriverBridge`, `InverterDriverBridge`, `MeterDriverBridge`) added in SDK v0.2.0. The bridges wrap hardware drivers as `DriverBase` subclasses, translating device state into OCPP MeterValues.

## Architecture

```
┌─────────────────────────────────────────────┐
│              BizEnergy Cloud                │
│         (OCPP Central System)               │
└──────────────────┬──────────────────────────┘
                   │ SignalR (WebSocket)
┌──────────────────┴──────────────────────────┐
│            Driver SDK (this repo)            │
│  ┌─────────────┐ ┌──────────┐ ┌───────────┐ │
│  │    OCPP     │ │  Vendor  │ │Management │ │
│  │  Channel    │ │ Channel  │ │ Channel   │ │
│  └──────┬──────┘ └────┬─────┘ └─────┬─────┘ │
│         └──────────────┼─────────────┘       │
│                   DriverBase                 │
│              (your implementation)           │
└──────────────────┬──────────────────────────┘
                   │ Hardware Protocol
┌──────────────────┴──────────────────────────┐
│        Physical Device (charger/meter)       │
└─────────────────────────────────────────────┘
```

**Three message channels:**

- **OCPP Channel** — Standard OCPP 1.6 messages (BootNotification, StatusNotification, MeterValues, RemoteStartTransaction, etc.)
- **Vendor Channel** — Custom commands specific to your hardware (firmware updates, configuration, diagnostics)
- **Management Channel** — Driver lifecycle (discovery, registration, status reporting, health checks)

## Documentation

- [Getting Started](docs/getting-started.md) — 5-minute quick start
- [Architecture](docs/architecture.md) — SDK design and message flow
- [Driver Development Guide](docs/driver-development-guide.md) — Complete development guide
- [OCPP Reference](docs/ocpp-reference.md) — OCPP 1.6 actions and payloads
- [Deployment](docs/deployment.md) — Docker, Raspberry Pi, bare metal
- [Troubleshooting](docs/troubleshooting.md) — Common issues and solutions

## Contributing

We welcome contributions! See [CONTRIBUTING.md](CONTRIBUTING.md) for guidelines.

## Security

For security vulnerabilities, please see [SECURITY.md](SECURITY.md).

## License

This project is licensed under the Apache License 2.0 — see [LICENSE](LICENSE) for details.

Copyright 2026 Joyn Group / BizEnergy
