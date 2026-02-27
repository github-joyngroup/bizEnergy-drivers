using System.Text.Json;
using System.Text.Json.Serialization;

namespace BizEnergy.Driver.Sdk.Management;

public sealed record ManagementRequest
{
    [JsonPropertyName("action")]
    public string Action { get; init; } = "";

    [JsonPropertyName("params")]
    public JsonElement? Params { get; init; }
}
