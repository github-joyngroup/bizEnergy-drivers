using BizEnergy.Driver.Examples.Skeleton;
using BizEnergy.Driver.Sdk.Base;

var builder = Host.CreateDefaultBuilder(args)
    .UseDriverSdk<SkeletonDriver>("Driver")
    .ConfigureLogging(logging =>
    {
        logging.SetMinimumLevel(LogLevel.Information);
        logging.AddConsole();
    });

var host = builder.Build();
await host.RunAsync();
