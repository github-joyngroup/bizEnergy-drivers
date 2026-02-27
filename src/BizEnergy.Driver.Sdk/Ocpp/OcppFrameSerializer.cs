using System.Text.Json;
using System.Text.Json.Serialization;

namespace BizEnergy.Driver.Sdk.Ocpp;

/// <summary>
/// Serializes/deserializes OCPP JSON-RPC 2.0 arrays:
///   Call:       [2, "id", "action", {payload}]
///   CallResult: [3, "id", {payload}]
///   CallError:  [4, "id", "code", "desc", {details}]
/// </summary>
public static class OcppFrameSerializer
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };

    public static string Serialize(OcppFrame frame)
    {
        return frame.MessageType switch
        {
            OcppMessageType.Call => SerializeCall(frame),
            OcppMessageType.CallResult => SerializeCallResult(frame),
            OcppMessageType.CallError => SerializeCallError(frame),
            _ => throw new ArgumentOutOfRangeException(nameof(frame))
        };
    }

    public static OcppFrame Deserialize(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var arr = doc.RootElement;
        if (arr.ValueKind != JsonValueKind.Array)
            throw new JsonException("OCPP frame must be a JSON array");

        var messageType = (OcppMessageType)arr[0].GetInt32();
        var uniqueId = arr[1].GetString()!;

        return messageType switch
        {
            OcppMessageType.Call => new OcppFrame
            {
                MessageType = OcppMessageType.Call,
                UniqueId = uniqueId,
                Action = arr[2].GetString(),
                Payload = arr[3].Clone()
            },
            OcppMessageType.CallResult => new OcppFrame
            {
                MessageType = OcppMessageType.CallResult,
                UniqueId = uniqueId,
                Payload = arr[2].Clone()
            },
            OcppMessageType.CallError => new OcppFrame
            {
                MessageType = OcppMessageType.CallError,
                UniqueId = uniqueId,
                ErrorCode = arr[2].GetString(),
                ErrorDescription = arr[3].GetString(),
                ErrorDetails = arr.GetArrayLength() > 4 ? arr[4].Clone() : null
            },
            _ => throw new JsonException($"Unknown OCPP message type: {messageType}")
        };
    }

    public static string SerializeCall(OcppCall call)
        => SerializeCall(OcppFrame.FromCall(call));

    public static string SerializeCallResult(OcppCallResult result)
        => SerializeCallResult(OcppFrame.FromCallResult(result));

    public static string SerializeCallError(OcppCallError error)
        => SerializeCallError(OcppFrame.FromCallError(error));

    private static string SerializeCall(OcppFrame frame)
    {
        var payload = frame.Payload is JsonElement el
            ? el
            : JsonSerializer.SerializeToElement(frame.Payload, Options);
        return JsonSerializer.Serialize(new object[]
        {
            (int)OcppMessageType.Call, frame.UniqueId, frame.Action!, payload
        });
    }

    private static string SerializeCallResult(OcppFrame frame)
    {
        var payload = frame.Payload is JsonElement el
            ? el
            : JsonSerializer.SerializeToElement(frame.Payload ?? new { }, Options);
        return JsonSerializer.Serialize(new object[]
        {
            (int)OcppMessageType.CallResult, frame.UniqueId, payload
        });
    }

    private static string SerializeCallError(OcppFrame frame)
    {
        var details = frame.ErrorDetails is JsonElement el
            ? el
            : JsonSerializer.SerializeToElement(frame.ErrorDetails ?? new { }, Options);
        return JsonSerializer.Serialize(new object[]
        {
            (int)OcppMessageType.CallError, frame.UniqueId, frame.ErrorCode!, frame.ErrorDescription!, details
        });
    }
}
