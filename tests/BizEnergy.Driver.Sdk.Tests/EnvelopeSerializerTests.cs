using System.Text.Json;
using BizEnergy.Driver.Sdk.Envelope;
using BizEnergy.Driver.Sdk.Ocpp.Payloads;

namespace BizEnergy.Driver.Sdk.Tests;

public class EnvelopeSerializerTests
{
    [Fact]
    public void Serialize_RoundTrips_Envelope()
    {
        var envelope = new DriverEnvelope
        {
            Channel = Channel.Ocpp,
            Source = MessageEndpoint.Driver("test-driver"),
            Destination = MessageEndpoint.Cloud(),
            OcppVersion = "1.6"
        };

        var json = EnvelopeSerializer.Serialize(envelope);
        var deserialized = EnvelopeSerializer.Deserialize(json);

        Assert.NotNull(deserialized);
        Assert.Equal(Channel.Ocpp, deserialized.Channel);
        Assert.Equal("1.6", deserialized.OcppVersion);
    }

    [Fact]
    public void CreateEnvelope_SetsAllFields()
    {
        var payload = new BootNotificationRequest
        {
            ChargePointVendor = "TestVendor",
            ChargePointModel = "TestModel"
        };

        var envelope = EnvelopeSerializer.CreateEnvelope(
            Channel.Ocpp,
            payload,
            MessageEndpoint.Driver("test-driver"),
            MessageEndpoint.Cloud());

        Assert.Equal(Channel.Ocpp, envelope.Channel);
        Assert.NotNull(envelope.Source);
        Assert.NotNull(envelope.Destination);
        Assert.NotNull(envelope.Payload);
    }

    [Fact]
    public void GetPayload_Deserializes_Correctly()
    {
        var original = new BootNotificationRequest
        {
            ChargePointVendor = "TestVendor",
            ChargePointModel = "TestModel",
            FirmwareVersion = "1.0.0"
        };

        var envelope = EnvelopeSerializer.CreateEnvelope(
            Channel.Ocpp,
            original,
            MessageEndpoint.Driver("test"),
            MessageEndpoint.Cloud());

        var result = EnvelopeSerializer.GetPayload<BootNotificationRequest>(envelope);

        Assert.NotNull(result);
        Assert.Equal("TestVendor", result.ChargePointVendor);
        Assert.Equal("TestModel", result.ChargePointModel);
    }

    [Fact]
    public void Serialize_UsesCamelCase()
    {
        var envelope = new DriverEnvelope
        {
            Channel = Channel.Vendor,
            Source = MessageEndpoint.Driver("test"),
            Destination = MessageEndpoint.Cloud()
        };

        var json = EnvelopeSerializer.Serialize(envelope);
        Assert.Contains("\"ch\"", json);
        Assert.Contains("\"src\"", json);
    }

    [Fact]
    public void MessageEndpoint_Driver_SetsCorrectType()
    {
        var endpoint = MessageEndpoint.Driver("my-driver");
        Assert.Equal("driver", endpoint.Type);
        Assert.Equal("my-driver", endpoint.Id);
    }

    [Fact]
    public void MessageEndpoint_Cloud_SetsCorrectType()
    {
        var endpoint = MessageEndpoint.Cloud();
        Assert.Equal("cloud", endpoint.Type);
        Assert.Equal("api", endpoint.Id);
    }
}
