using BizEnergy.Driver.Examples.OcppSimulator;
using BizEnergy.Driver.Sdk.Base;

var builder = Host.CreateDefaultBuilder(args)
    .UseDriverSdk<OcppSimulatorDriver>("Driver")
    .ConfigureLogging(logging =>
    {
        logging.SetMinimumLevel(LogLevel.Information);
        logging.AddConsole();
    });

var host = builder.Build();
await host.RunAsync();
