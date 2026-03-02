# Vehicle Drivers

Reference implementations for cloud-connected EV vehicle APIs.

## Supported Vehicles

| Vendor | API | Driver Class | Config Keys |
|--------|-----|-------------|-------------|
| BMW / MINI | ConnectedDrive (cocoapi) | `BmwVehicleDriver` | `AccessToken`, optional `Region`, `BaseUrl` |
| VW / Audi / Skoda / SEAT | WeConnect (CARIAD BFF) | `VwGroupVehicleDriver` | `AccessToken`, optional `BaseUrl` |

## Quick Start

```bash
cd examples/VehicleDrivers

export Vehicle__Vendor=bmw
export Vehicle__Vin=YOUR_VIN
export Vehicle__Extra__AccessToken=YOUR_ACCESS_TOKEN

dotnet run
```

## Architecture

Vehicle drivers are standalone — they implement `IVehicleDriver` directly and don't use `DriverBase`. Vehicles are cloud-to-cloud integrations (no edge hardware), so there's no OCPP bridge needed.

## Notes

- Both APIs require OAuth2 tokens; obtain them through the respective manufacturer's authentication flow
- BMW requires the `x-user-agent` header for ConnectedDrive API access
- VW Group uses the CARIAD BFF endpoint which covers all VAG brands
- Polling intervals should be 30+ seconds to avoid rate limiting
