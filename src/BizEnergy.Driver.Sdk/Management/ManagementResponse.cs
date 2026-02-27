using System.Text.Json.Serialization;

namespace BizEnergy.Driver.Sdk.Management;

public sealed record ManagementResponse
{
    [JsonPropertyName("action")]
    public string Action { get; init; } = "";

    [JsonPropertyName("status")]
    public string Status { get; init; } = "Accepted";

    [JsonPropertyName("data")]
    public object? Data { get; init; }

    [JsonPropertyName("error")]
    public string? Error { get; init; }

    public static ManagementResponse Success(string action, object? data = null)
        => new() { Action = action, Status = "Accepted", Data = data };

    public static ManagementResponse Failed(string action, string error)
        => new() { Action = action, Status = "Rejected", Error = error };
}
