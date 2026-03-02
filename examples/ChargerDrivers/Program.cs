using BizEnergy.Driver.Examples.Chargers;
using BizEnergy.Driver.Sdk.Base;
using BizEnergy.Driver.Sdk.Bridge;
using BizEnergy.Driver.Sdk.Hardware;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

// Factory pattern: config selects vendor, instantiates hardware driver, wraps with ChargerDriverBridge
var builder = Host.CreateDefaultBuilder(args)
    .ConfigureServices((context, services) =>
    {
        var vendor = context.Configuration.GetValue<string>("Charger:Vendor") ?? "wallbox";
        var config = new ChargerConnectionConfig
        {
            Address = context.Configuration.GetValue<string>("Charger:Address") ?? "",
            Extra = context.Configuration.GetSection("Charger:Extra").Get<Dictionary<string, string>>() ?? new()
        };

        // Register the hardware driver based on vendor selection
        switch (vendor.ToLowerInvariant())
        {
            case "wallbox":
                services.AddSingleton<IChargerDriver>(sp =>
                {
                    var driver = new WallboxRestDriver(sp.GetRequiredService<ILogger<WallboxRestDriver>>());
                    return driver;
                });
                break;
            case "easee":
                services.AddSingleton<IChargerDriver>(sp =>
                    new EaseeRestDriver(sp.GetRequiredService<ILogger<EaseeRestDriver>>()));
                break;
            case "openevse":
                services.AddSingleton<IChargerDriver>(sp =>
                    new OpenEvseRestDriver(sp.GetRequiredService<ILogger<OpenEvseRestDriver>>()));
                break;
            case "zaptec":
                services.AddSingleton<IChargerDriver>(sp =>
                    new ZaptecRestDriver(sp.GetRequiredService<ILogger<ZaptecRestDriver>>()));
                break;
            case "keba":
                services.AddSingleton<IChargerDriver>(sp =>
                    new KebaUdpDriver(sp.GetRequiredService<ILogger<KebaUdpDriver>>()));
                break;
            case "alfen":
                services.AddSingleton<IChargerDriver>(sp =>
                {
                    // In production, inject a real IModbusClient (e.g. FluentModbus TcpClient wrapper)
                    throw new NotImplementedException(
                        "AlfenModbusDriver requires an IModbusClient implementation. " +
                        "Install FluentModbus or NModbus4 and provide an adapter.");
                });
                break;
            default:
                throw new ArgumentException($"Unknown charger vendor: {vendor}");
        }

        services.AddSingleton(config);
    })
    .UseDriverSdk<ChargerDriverBridge>("Driver")
    .ConfigureLogging(logging =>
    {
        logging.SetMinimumLevel(LogLevel.Information);
        logging.AddConsole();
    });

var host = builder.Build();

// Wire up the connection config to the bridge before starting
var bridge = host.Services.GetServices<IHostedService>().OfType<ChargerDriverBridge>().First();
var connConfig = host.Services.GetRequiredService<ChargerConnectionConfig>();
bridge.SetConnectionConfig(connConfig);

await host.RunAsync();
