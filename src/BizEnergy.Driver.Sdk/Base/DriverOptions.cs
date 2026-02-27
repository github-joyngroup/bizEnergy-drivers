namespace BizEnergy.Driver.Sdk.Base;

public class DriverOptions
{
    public string SiteId { get; set; } = "";
    public string DriverId { get; set; } = "";
    public string ApiKey { get; set; } = "";
    public string CloudUrl { get; set; } = "http://localhost:5000";
    public string HubPath { get; set; } = "/hubs/driver";
    public int PollIntervalMs { get; set; } = 5000;
    public string UpdateHubPath { get; set; } = "/hubs/updates";
    public string? ManifestPath { get; set; }
}
