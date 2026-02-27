using BizEnergy.Driver.Sdk.Ocpp;

namespace BizEnergy.Driver.Sdk.Tests;

public class OcppFrameTests
{
    [Fact]
    public void FromCall_CreatesCallFrame()
    {
        var call = new OcppCall("abc123", "BootNotification", new { vendor = "Test" });
        var frame = OcppFrame.FromCall(call);

        Assert.Equal(OcppMessageType.Call, frame.MessageType);
        Assert.Equal("abc123", frame.UniqueId);
        Assert.Equal("BootNotification", frame.Action);
    }

    [Fact]
    public void FromCallResult_CreatesResultFrame()
    {
        var result = new OcppCallResult("abc123", new { status = "Accepted" });
        var frame = OcppFrame.FromCallResult(result);

        Assert.Equal(OcppMessageType.CallResult, frame.MessageType);
        Assert.Equal("abc123", frame.UniqueId);
    }

    [Fact]
    public void FromCallError_CreatesErrorFrame()
    {
        var error = new OcppCallError("abc123", "NotSupported", "Action not supported");
        var frame = OcppFrame.FromCallError(error);

        Assert.Equal(OcppMessageType.CallError, frame.MessageType);
        Assert.Equal("abc123", frame.UniqueId);
        Assert.Equal("NotSupported", frame.ErrorCode);
        Assert.Equal("Action not supported", frame.ErrorDescription);
    }

    [Fact]
    public void AsCall_ConvertsBack()
    {
        var original = new OcppCall("id1", "Heartbeat", new { });
        var frame = OcppFrame.FromCall(original);
        var call = frame.AsCall();

        Assert.Equal("id1", call.UniqueId);
        Assert.Equal("Heartbeat", call.Action);
    }

    [Fact]
    public void AsCallResult_ConvertsBack()
    {
        var original = new OcppCallResult("id2", new { status = "ok" });
        var frame = OcppFrame.FromCallResult(original);
        var result = frame.AsCallResult();

        Assert.Equal("id2", result.UniqueId);
    }

    [Fact]
    public void Serialize_Deserialize_RoundTrip()
    {
        var call = new OcppCall("roundtrip", "StatusNotification", new { status = "Available" });
        var frame = OcppFrame.FromCall(call);

        var json = OcppFrameSerializer.Serialize(frame);
        var deserialized = OcppFrameSerializer.Deserialize(json);

        Assert.Equal(OcppMessageType.Call, deserialized.MessageType);
        Assert.Equal("roundtrip", deserialized.UniqueId);
        Assert.Equal("StatusNotification", deserialized.Action);
    }

    [Fact]
    public void OcppActions_HasExpectedConstants()
    {
        Assert.Equal("BootNotification", OcppActions.BootNotification);
        Assert.Equal("Heartbeat", OcppActions.Heartbeat);
        Assert.Equal("StatusNotification", OcppActions.StatusNotification);
        Assert.Equal("MeterValues", OcppActions.MeterValues);
        Assert.Equal("RemoteStartTransaction", OcppActions.RemoteStartTransaction);
        Assert.Equal("RemoteStopTransaction", OcppActions.RemoteStopTransaction);
        Assert.Equal("SetChargingProfile", OcppActions.SetChargingProfile);
    }
}
