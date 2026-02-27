namespace BizEnergy.Driver.Sdk.Ocpp;

/// <summary>
/// OCPP JSON-RPC 2.0 frame types.
/// Call:       [2, "uniqueId", "action", {payload}]
/// CallResult: [3, "uniqueId", {payload}]
/// CallError:  [4, "uniqueId", "errorCode", "description", {details}]
/// </summary>
public enum OcppMessageType
{
    Call = 2,
    CallResult = 3,
    CallError = 4
}

public sealed record OcppCall(string UniqueId, string Action, object Payload)
{
    public OcppMessageType MessageType => OcppMessageType.Call;
}

public sealed record OcppCallResult(string UniqueId, object Payload)
{
    public OcppMessageType MessageType => OcppMessageType.CallResult;
}

public sealed record OcppCallError(string UniqueId, string ErrorCode, string Description, object? Details = null)
{
    public OcppMessageType MessageType => OcppMessageType.CallError;
}

/// <summary>Parsed frame that can be any of the three types.</summary>
public sealed record OcppFrame
{
    public OcppMessageType MessageType { get; init; }
    public string UniqueId { get; init; } = "";
    public string? Action { get; init; }
    public object? Payload { get; init; }
    public string? ErrorCode { get; init; }
    public string? ErrorDescription { get; init; }
    public object? ErrorDetails { get; init; }

    public static OcppFrame FromCall(OcppCall call) => new()
    {
        MessageType = OcppMessageType.Call,
        UniqueId = call.UniqueId,
        Action = call.Action,
        Payload = call.Payload
    };

    public static OcppFrame FromCallResult(OcppCallResult result) => new()
    {
        MessageType = OcppMessageType.CallResult,
        UniqueId = result.UniqueId,
        Payload = result.Payload
    };

    public static OcppFrame FromCallError(OcppCallError error) => new()
    {
        MessageType = OcppMessageType.CallError,
        UniqueId = error.UniqueId,
        ErrorCode = error.ErrorCode,
        ErrorDescription = error.Description,
        ErrorDetails = error.Details
    };

    public OcppCall AsCall() => new(UniqueId, Action!, Payload!);
    public OcppCallResult AsCallResult() => new(UniqueId, Payload!);
    public OcppCallError AsCallError() => new(UniqueId, ErrorCode!, ErrorDescription!, ErrorDetails);
}
