using BizEnergy.Driver.Examples.ModbusMeter;
using BizEnergy.Driver.Sdk.Base;

var builder = Host.CreateDefaultBuilder(args)
    .UseDriverSdk<ModbusMeterDriver>("Driver")
    .ConfigureLogging(logging =>
    {
        logging.SetMinimumLevel(LogLevel.Information);
        logging.AddConsole();
    });

var host = builder.Build();
await host.RunAsync();
