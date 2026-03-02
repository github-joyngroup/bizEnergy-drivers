using BizEnergy.Driver.Examples.Vehicles;
using BizEnergy.Driver.Sdk.Hardware;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

// Vehicle drivers are standalone — they implement IVehicleDriver but don't use DriverBase
// because vehicles are cloud-to-cloud (no edge hardware, no OCPP translation needed).
// This example demonstrates how to use the vehicle driver interfaces directly.

var builder = Host.CreateDefaultBuilder(args)
    .ConfigureServices((context, services) =>
    {
        var vendor = context.Configuration.GetValue<string>("Vehicle:Vendor") ?? "bmw";

        IVehicleDriver driver = vendor.ToLowerInvariant() switch
        {
            "bmw" => new BmwVehicleDriver(
                services.BuildServiceProvider().GetRequiredService<ILogger<BmwVehicleDriver>>()),
            "vw" or "audi" or "skoda" or "seat" => new VwGroupVehicleDriver(
                services.BuildServiceProvider().GetRequiredService<ILogger<VwGroupVehicleDriver>>()),
            _ => throw new ArgumentException($"Unknown vehicle vendor: {vendor}")
        };

        services.AddSingleton(driver);
    })
    .ConfigureLogging(logging =>
    {
        logging.SetMinimumLevel(LogLevel.Information);
        logging.AddConsole();
    });

var host = builder.Build();
var config = host.Services.GetRequiredService<IConfiguration>();
var logger = host.Services.GetRequiredService<ILogger<Program>>();
var driver = host.Services.GetRequiredService<IVehicleDriver>();

var vehicleConfig = new VehicleConnectionConfig
{
    Vin = config.GetValue<string>("Vehicle:Vin") ?? "",
    Extra = config.GetSection("Vehicle:Extra").Get<Dictionary<string, string>>() ?? new()
};

logger.LogInformation("Connecting to {DriverType} for VIN {Vin}...", driver.DriverType, vehicleConfig.Vin);
var connected = await driver.ConnectAsync(vehicleConfig);
if (!connected)
{
    logger.LogError("Failed to connect vehicle driver");
    return;
}

// Poll vehicle state in a loop
var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };

var pollInterval = config.GetValue<int>("Vehicle:PollIntervalMs");
if (pollInterval <= 0) pollInterval = 30000;

logger.LogInformation("Polling vehicle state every {Interval}ms. Press Ctrl+C to stop.", pollInterval);

while (!cts.Token.IsCancellationRequested)
{
    try
    {
        var state = await driver.GetStateAsync(cts.Token);
        logger.LogInformation(
            "VIN={Vin} Status={Status} SoC={SoC}% Range={Range}km Charging={Charging}",
            state.Vin, state.Status, state.BatteryLevelPct, state.BatteryRangeKm, state.ChargingState);

        var location = await driver.GetLocationAsync(cts.Token);
        if (location is not null)
            logger.LogInformation("Location: {Lat}, {Lng}", location.Latitude, location.Longitude);
    }
    catch (Exception ex)
    {
        logger.LogWarning(ex, "Polling error — will retry");
    }

    await Task.Delay(pollInterval, cts.Token);
}

await driver.DisposeAsync();
