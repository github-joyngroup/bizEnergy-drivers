# Getting Started

Build and deploy your first BizEnergy driver in under 5 minutes.

## Prerequisites

- [.NET 9 SDK](https://dotnet.microsoft.com/download/dotnet/9.0)
- A BizEnergy cloud instance (self-hosted or managed)
- A registered site with a site ID and API key

## Step 1: Create a new project

```bash
mkdir MyDriver
cd MyDriver
dotnet new console
```

Add the SDK reference to your `.csproj`:

```xml
<ItemGroup>
  <PackageReference Include="BizEnergy.Driver.Sdk" Version="*" />
  <PackageReference Include="Microsoft.Extensions.Hosting" Version="9.*" />
</ItemGroup>
```

Or install from the NuGet CLI:

```bash
dotnet add package BizEnergy.Driver.Sdk
```

## Step 2: Implement your driver

Create `MyDriver.cs`:

```csharp
using BizEnergy.Driver.Sdk.Base;
using BizEnergy.Driver.Sdk.Envelope;
using BizEnergy.Driver.Sdk.Management;
using BizEnergy.Driver.Sdk.Ocpp;
using BizEnergy.Driver.Sdk.Ocpp.Payloads;
using BizEnergy.Driver.Sdk.Transport;
using BizEnergy.Driver.Sdk.Vendor;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

public class MyDriver : DriverBase
{
    private readonly ILogger<MyDriver> _log;

    public override string DriverId => "my-driver";
    public override string DriverVersion => "0.1.0";

    public MyDriver(
        IDriverTransport transport,
        IOptions<DriverOptions> options,
        ILogger<MyDriver> logger)
        : base(transport, options, logger)
    {
        _log = logger;
    }

    protected override async Task InitializeAsync(CancellationToken ct)
    {
        // Connect to your hardware here (serial port, TCP, etc.)
        _log.LogInformation("Hardware initialized");
        await Task.CompletedTask;
    }

    protected override async Task<OcppFrame> HandleOcppCallAsync(OcppCall call, CancellationToken ct)
    {
        _log.LogInformation("OCPP call: {Action}", call.Action);

        // Handle commands from the cloud (e.g. RemoteStartTransaction)
        return OcppFrame.FromCallResult(new OcppCallResult(call.UniqueId, new { status = "Accepted" }));
    }

    protected override async Task<VendorResponse> HandleVendorCommandAsync(VendorCommand cmd, CancellationToken ct)
    {
        _log.LogInformation("Vendor command: {Command}", cmd.Command);
        return VendorResponse.Ok(cmd.Command);
    }

    protected override async Task RunPollingLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            // Poll your hardware and send OCPP messages
            await SendOcppCallAsync(OcppActions.Heartbeat, new HeartbeatRequest(), ct);
            await Task.Delay(Options.PollIntervalMs, ct);
        }
    }
}
```

## Step 3: Configure the host

Update `Program.cs`:

```csharp
using BizEnergy.Driver.Sdk.Base;
using Microsoft.Extensions.Hosting;

await Host.CreateDefaultBuilder(args)
    .UseDriverSdk<MyDriver>()
    .Build()
    .RunAsync();
```

## Step 4: Add configuration

Create `appsettings.json`:

```json
{
  "Driver": {
    "SiteId": "YOUR_SITE_ID",
    "DriverId": "my-driver",
    "ApiKey": "YOUR_API_KEY",
    "CloudUrl": "https://your-bizenergy-instance.com",
    "HubPath": "/hubs/driver",
    "PollIntervalMs": 5000
  }
}
```

Or use environment variables (recommended for production):

```bash
export Driver__SiteId=YOUR_SITE_ID
export Driver__DriverId=my-driver
export Driver__ApiKey=YOUR_API_KEY
export Driver__CloudUrl=https://your-bizenergy-instance.com
```

## Step 5: Run

```bash
dotnet run
```

You should see output like:

```
info: MyDriver[0] Hardware initialized
info: SignalRDriverTransport[0] Connected to DriverHub as my-driver for site YOUR_SITE_ID
info: MyDriver[0] Driver my-driver v0.1.0 starting...
```

## Next Steps

- See [Driver Development Guide](driver-development-guide.md) for a full walkthrough
- See [OCPP Reference](ocpp-reference.md) for all supported actions and payloads
- See [Configuration Reference](configuration.md) for all DriverOptions
- See [Deployment Guide](deployment.md) for Docker, Raspberry Pi, and systemd setups

## Example Drivers

The `examples/` directory contains working reference implementations:

| Example | Description |
|---------|-------------|
| `examples/SkeletonDriver` | Minimal template to clone and extend |
| `examples/OcppSimulator` | Generates fake OCPP data for cloud testing |
| `examples/ModbusMeterDriver` | Reads Modbus registers and sends MeterValues |
