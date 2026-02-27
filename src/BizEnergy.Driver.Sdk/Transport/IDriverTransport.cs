using BizEnergy.Driver.Sdk.Envelope;

namespace BizEnergy.Driver.Sdk.Transport;

public interface IDriverTransport : IAsyncDisposable
{
    TransportState State { get; }
    event Action<TransportState>? OnStateChanged;
    event Action<DriverEnvelope>? OnEnvelopeReceived;

    Task ConnectAsync(string siteId, string driverId, string apiKey, CancellationToken ct);
    Task SendEnvelopeAsync(DriverEnvelope envelope, CancellationToken ct);
    Task DisconnectAsync(CancellationToken ct);
}
