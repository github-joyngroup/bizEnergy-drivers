using System.Text.Json.Serialization;

namespace BizEnergy.Driver.Sdk.Envelope;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum Channel
{
    Ocpp,
    Vendor,
    Management
}
