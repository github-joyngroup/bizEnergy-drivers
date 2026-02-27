using BizEnergy.Driver.Sdk.Base;

namespace BizEnergy.Driver.Sdk.Tests;

public class DriverOptionsTests
{
    [Fact]
    public void Defaults_AreReasonable()
    {
        var options = new DriverOptions();

        Assert.Equal("", options.SiteId);
        Assert.Equal("", options.DriverId);
        Assert.Equal("", options.ApiKey);
        Assert.Equal("http://localhost:5000", options.CloudUrl);
        Assert.Equal("/hubs/driver", options.HubPath);
        Assert.Equal(5000, options.PollIntervalMs);
        Assert.Equal("/hubs/updates", options.UpdateHubPath);
        Assert.Null(options.ManifestPath);
    }

    [Fact]
    public void Properties_CanBeSet()
    {
        var options = new DriverOptions
        {
            SiteId = "site-1",
            DriverId = "driver-1",
            ApiKey = "key-1",
            CloudUrl = "https://example.com",
            PollIntervalMs = 10000
        };

        Assert.Equal("site-1", options.SiteId);
        Assert.Equal("driver-1", options.DriverId);
        Assert.Equal("key-1", options.ApiKey);
        Assert.Equal("https://example.com", options.CloudUrl);
        Assert.Equal(10000, options.PollIntervalMs);
    }
}
