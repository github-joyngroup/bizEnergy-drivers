using BizEnergy.Driver.Examples.Meters;
using BizEnergy.Driver.Sdk.Base;
using BizEnergy.Driver.Sdk.Bridge;
using BizEnergy.Driver.Sdk.Hardware;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

var builder = Host.CreateDefaultBuilder(args)
    .ConfigureServices((context, services) =>
    {
        var config = new MeterConnectionConfig
        {
            Host = context.Configuration.GetValue<string>("Meter:Host") ?? "",
            Port = context.Configuration.GetValue<int>("Meter:Port"),
            ModbusAddress = context.Configuration.GetValue<int>("Meter:ModbusAddress"),
            Role = Enum.Parse<MeterRole>(context.Configuration.GetValue<string>("Meter:Role") ?? "GridImport")
        };

        // In production, inject a real IModbusClient (e.g. FluentModbus TcpClient wrapper)
        // services.AddSingleton<IModbusClient>(sp => new FluentModbusAdapter());
        services.AddSingleton<IMeterProvider>(sp =>
        {
            throw new NotImplementedException(
                "SchneiderPm5100ModbusDriver requires an IModbusClient implementation. " +
                "Install FluentModbus or NModbus4 and provide an adapter.");
        });
        services.AddSingleton(config);
    })
    .UseDriverSdk<MeterDriverBridge>("Driver")
    .ConfigureLogging(logging =>
    {
        logging.SetMinimumLevel(LogLevel.Information);
        logging.AddConsole();
    });

var host = builder.Build();

var bridge = host.Services.GetServices<IHostedService>().OfType<MeterDriverBridge>().First();
var connConfig = host.Services.GetRequiredService<MeterConnectionConfig>();
bridge.SetConnectionConfig(connConfig);

await host.RunAsync();
