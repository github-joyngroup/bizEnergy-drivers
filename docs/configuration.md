# Configuration Reference

The SDK is configured through the `DriverOptions` class, which is bound from the `"Driver"` section of the .NET configuration system.

## DriverOptions Properties

| Property | Type | Default | Description |
|----------|------|---------|-------------|
| `SiteId` | string | `""` | Unique identifier for the site this driver is attached to |
| `DriverId` | string | `""` | Unique identifier for this driver instance |
| `ApiKey` | string | `""` | Authentication key for the BizEnergy cloud API |
| `CloudUrl` | string | `"http://localhost:5000"` | Base URL of the BizEnergy cloud instance |
| `HubPath` | string | `"/hubs/driver"` | SignalR hub path for the main driver connection |
| `UpdateHubPath` | string | `"/hubs/updates"` | SignalR hub path for the OTA update channel |
| `PollIntervalMs` | int | `5000` | Polling interval in milliseconds (used in `RunPollingLoopAsync`) |
| `ManifestPath` | string? | `null` | Optional path to a deployment manifest file |

## Configuration Sources

.NET configuration is loaded from multiple sources in priority order (last wins):

1. `appsettings.json`
2. `appsettings.{Environment}.json`
3. Environment variables
4. Command-line arguments

### appsettings.json

```json
{
  "Driver": {
    "SiteId": "YOUR_SITE_ID",
    "DriverId": "YOUR_DRIVER_ID",
    "ApiKey": "YOUR_API_KEY",
    "CloudUrl": "https://your-bizenergy-instance.com",
    "HubPath": "/hubs/driver",
    "UpdateHubPath": "/hubs/updates",
    "PollIntervalMs": 5000
  },
  "Logging": {
    "LogLevel": {
      "Default": "Information",
      "Microsoft": "Warning"
    }
  }
}
```

### Environment Variables

Use double underscores (`__`) as the section separator:

```bash
Driver__SiteId=YOUR_SITE_ID
Driver__DriverId=YOUR_DRIVER_ID
Driver__ApiKey=YOUR_API_KEY
Driver__CloudUrl=https://your-bizenergy-instance.com
Driver__PollIntervalMs=10000
```

Environment variables override `appsettings.json` values, making them ideal for production deployments via Docker or systemd.

### .env File (Docker Compose)

```env
Driver__SiteId=YOUR_SITE_ID
Driver__DriverId=YOUR_DRIVER_ID
Driver__ApiKey=YOUR_API_KEY
Driver__CloudUrl=https://your-bizenergy-instance.com
```

Reference in `docker-compose.yml`:

```yaml
services:
  my-driver:
    env_file:
      - .env
```

Never commit `.env` files to version control. Use `.env.example` as a template.

### Command-Line Arguments

```bash
dotnet run --Driver:SiteId=YOUR_SITE_ID --Driver:ApiKey=YOUR_API_KEY
```

## Custom Configuration Section

By default, `UseDriverSdk<T>()` binds from the `"Driver"` section. Override this with the `configSection` parameter:

```csharp
Host.CreateDefaultBuilder(args)
    .UseDriverSdk<MyDriver>(configSection: "MyDriver")
    .Build()
    .RunAsync();
```

```json
{
  "MyDriver": {
    "SiteId": "YOUR_SITE_ID",
    "DriverId": "YOUR_DRIVER_ID"
  }
}
```

## Accessing Configuration in Your Driver

Your driver receives `IOptions<DriverOptions>` via constructor injection. Access values through the `Options` property:

```csharp
protected override async Task RunPollingLoopAsync(CancellationToken ct)
{
    while (!ct.IsCancellationRequested)
    {
        await PollAsync(ct);
        await Task.Delay(Options.PollIntervalMs, ct);
    }
}
```

Available properties: `Options.SiteId`, `Options.DriverId`, `Options.ApiKey`, `Options.CloudUrl`, `Options.HubPath`, `Options.UpdateHubPath`, `Options.PollIntervalMs`, `Options.ManifestPath`.

## Adding Custom Configuration

To add driver-specific configuration (e.g., hardware device paths, bus addresses), create your own options class:

```csharp
public class MyDriverOptions
{
    public string DevicePath { get; set; } = "/dev/ttyUSB0";
    public int BaudRate { get; set; } = 9600;
    public int[] DeviceAddresses { get; set; } = Array.Empty<int>();
}
```

Register it in `Program.cs`:

```csharp
await Host.CreateDefaultBuilder(args)
    .UseDriverSdk<MyDriver>()
    .ConfigureServices((context, services) =>
    {
        services.Configure<MyDriverOptions>(context.Configuration.GetSection("Hardware"));
    })
    .Build()
    .RunAsync();
```

Inject in your driver:

```csharp
public class MyDriver : DriverBase
{
    private readonly MyDriverOptions _hwOptions;

    public MyDriver(
        IDriverTransport transport,
        IOptions<DriverOptions> options,
        IOptions<MyDriverOptions> hwOptions,
        ILogger<MyDriver> logger)
        : base(transport, options, logger)
    {
        _hwOptions = hwOptions.Value;
    }
}
```

```json
{
  "Driver": {
    "SiteId": "YOUR_SITE_ID",
    "DriverId": "YOUR_DRIVER_ID",
    "ApiKey": "YOUR_API_KEY",
    "CloudUrl": "https://your-bizenergy-instance.com"
  },
  "Hardware": {
    "DevicePath": "/dev/ttyUSB0",
    "BaudRate": 9600,
    "DeviceAddresses": [1, 2, 3]
  }
}
```

## Configuration Validation

Add validation to catch missing or invalid configuration at startup:

```csharp
services.AddOptions<DriverOptions>()
    .Bind(context.Configuration.GetSection("Driver"))
    .Validate(o => !string.IsNullOrEmpty(o.SiteId), "Driver:SiteId is required")
    .Validate(o => !string.IsNullOrEmpty(o.ApiKey), "Driver:ApiKey is required")
    .ValidateOnStart();
```

## Secrets Management

**Never** commit real credentials to version control. Recommended approaches:

| Environment | Secrets Management |
|-------------|-------------------|
| Development | User Secrets (`dotnet user-secrets`) |
| Docker | `.env` file excluded from git |
| Linux server | systemd environment file (`EnvironmentFile=`) |
| Kubernetes | Kubernetes Secrets |
| Cloud | Secret manager service (AWS Secrets Manager, Azure Key Vault, etc.) |

### User Secrets (development only)

```bash
dotnet user-secrets set "Driver:ApiKey" "YOUR_API_KEY"
dotnet user-secrets set "Driver:SiteId" "YOUR_SITE_ID"
```

User secrets override `appsettings.json` locally without modifying the file.
