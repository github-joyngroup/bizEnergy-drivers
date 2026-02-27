using System.Text.Json;
using System.Text.Json.Serialization;

namespace BizEnergy.Driver.Sdk.Vendor;

public sealed record VendorCommand
{
    [JsonPropertyName("vendorId")]
    public string VendorId { get; init; } = "";

    [JsonPropertyName("command")]
    public string Command { get; init; } = "";

    [JsonPropertyName("params")]
    public JsonElement? Params { get; init; }
}
