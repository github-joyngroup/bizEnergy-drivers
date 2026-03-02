using BizEnergy.Driver.Examples.Inverters;
using BizEnergy.Driver.Sdk.Base;
using BizEnergy.Driver.Sdk.Bridge;
using BizEnergy.Driver.Sdk.Hardware;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

var builder = Host.CreateDefaultBuilder(args)
    .ConfigureServices((context, services) =>
    {
        var config = new InverterConnectionConfig
        {
            Host = context.Configuration.GetValue<string>("Inverter:Host") ?? "",
            Port = context.Configuration.GetValue<int>("Inverter:Port"),
            Extra = context.Configuration.GetSection("Inverter:Extra").Get<Dictionary<string, string>>() ?? new()
        };

        services.AddSingleton<IInverterDriver>(sp =>
            new FroniusSolarApiDriver(sp.GetRequiredService<ILogger<FroniusSolarApiDriver>>()));
        services.AddSingleton(config);
    })
    .UseDriverSdk<InverterDriverBridge>("Driver")
    .ConfigureLogging(logging =>
    {
        logging.SetMinimumLevel(LogLevel.Information);
        logging.AddConsole();
    });

var host = builder.Build();

var bridge = host.Services.GetServices<IHostedService>().OfType<InverterDriverBridge>().First();
var connConfig = host.Services.GetRequiredService<InverterConnectionConfig>();
bridge.SetConnectionConfig(connConfig);

await host.RunAsync();
