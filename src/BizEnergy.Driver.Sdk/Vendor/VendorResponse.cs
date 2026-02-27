using System.Text.Json.Serialization;

namespace BizEnergy.Driver.Sdk.Vendor;

public sealed record VendorResponse
{
    [JsonPropertyName("status")]
    public string Status { get; init; } = "Accepted";

    [JsonPropertyName("vendorId")]
    public string VendorId { get; init; } = "";

    [JsonPropertyName("data")]
    public object? Data { get; init; }

    [JsonPropertyName("error")]
    public string? Error { get; init; }

    public static VendorResponse Success(string vendorId, object? data = null)
        => new() { Status = "Accepted", VendorId = vendorId, Data = data };

    public static VendorResponse Failed(string vendorId, string error)
        => new() { Status = "Rejected", VendorId = vendorId, Error = error };
}
