using BizEnergy.Driver.Sdk.Transport;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace BizEnergy.Driver.Sdk.Base;

public static class DriverHostExtensions
{
    public static IHostBuilder UseDriverSdk<TDriver>(this IHostBuilder builder, string configSection = "Driver")
        where TDriver : DriverBase
    {
        return builder.ConfigureServices((context, services) =>
        {
            services.Configure<DriverOptions>(context.Configuration.GetSection(configSection));

            services.AddSingleton<IDriverTransport>(sp =>
            {
                var options = context.Configuration.GetSection(configSection).Get<DriverOptions>() ?? new DriverOptions();
                var logger = sp.GetRequiredService<ILoggerFactory>().CreateLogger<SignalRDriverTransport>();
                var hubUrl = $"{options.CloudUrl.TrimEnd('/')}{options.HubPath}";
                return new SignalRDriverTransport(hubUrl, logger);
            });

            services.AddHostedService<TDriver>();
        });
    }
}
