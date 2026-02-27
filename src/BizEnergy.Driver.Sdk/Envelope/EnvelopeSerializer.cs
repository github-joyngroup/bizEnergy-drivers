using System.Text.Json;
using System.Text.Json.Serialization;

namespace BizEnergy.Driver.Sdk.Envelope;

public static class EnvelopeSerializer
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    public static string Serialize(DriverEnvelope envelope)
        => JsonSerializer.Serialize(envelope, Options);

    public static DriverEnvelope? Deserialize(string json)
        => JsonSerializer.Deserialize<DriverEnvelope>(json, Options);

    public static DriverEnvelope CreateEnvelope(
        Channel channel,
        object payload,
        MessageEndpoint source,
        MessageEndpoint destination,
        AuthInfo? auth = null,
        string? correlationId = null,
        string? ocppVersion = null)
    {
        var payloadElement = JsonSerializer.SerializeToElement(payload, Options);

        return new DriverEnvelope
        {
            Channel = channel,
            Payload = payloadElement,
            Source = source,
            Destination = destination,
            Auth = auth,
            CorrelationId = correlationId,
            OcppVersion = ocppVersion
        };
    }

    public static T? GetPayload<T>(DriverEnvelope envelope)
    {
        if (envelope.Payload is null)
            return default;
        return envelope.Payload.Value.Deserialize<T>(Options);
    }
}
