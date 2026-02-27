using BizEnergy.Driver.Sdk.Envelope;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.Logging;

namespace BizEnergy.Driver.Sdk.Transport;

public sealed class SignalRDriverTransport : IDriverTransport
{
    private readonly string _hubUrl;
    private readonly ILogger<SignalRDriverTransport> _logger;
    private HubConnection? _hub;
    private TransportState _state = TransportState.Disconnected;
    private string? _siteId;
    private string? _driverId;

    public TransportState State => _state;
    public event Action<TransportState>? OnStateChanged;
    public event Action<DriverEnvelope>? OnEnvelopeReceived;

    public SignalRDriverTransport(string hubUrl, ILogger<SignalRDriverTransport> logger)
    {
        _hubUrl = hubUrl;
        _logger = logger;
    }

    public async Task ConnectAsync(string siteId, string driverId, string apiKey, CancellationToken ct)
    {
        SetState(TransportState.Connecting);

        _hub = new HubConnectionBuilder()
            .WithUrl(_hubUrl, Microsoft.AspNetCore.Http.Connections.HttpTransportType.LongPolling, options =>
            {
                options.Headers.Add("X-Api-Key", apiKey);
                options.Headers.Add("X-Driver-Id", driverId);
                options.Headers.Add("X-Site-Id", siteId);
            })
            .WithAutomaticReconnect(new ExponentialBackoffPolicy())
            .Build();

        _hub.Closed += OnClosed;
        _hub.Reconnecting += _ => { SetState(TransportState.Reconnecting); return Task.CompletedTask; };
        _hub.Reconnected += OnReconnected;

        _hub.On<string>("ReceiveEnvelope", json =>
        {
            try
            {
                var envelope = EnvelopeSerializer.Deserialize(json!);
                if (envelope is not null)
                    OnEnvelopeReceived?.Invoke(envelope);
                else
                    _logger.LogWarning("Deserialized envelope was null");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to deserialize incoming envelope");
            }
        });

        _siteId = siteId;
        _driverId = driverId;

        await StartWithRetryAsync(siteId, driverId, ct);
    }

    private async Task StartWithRetryAsync(string siteId, string driverId, CancellationToken ct)
    {
        var delays = new[] { 1000, 2000, 4000, 8000, 16000, 30000, 60000 };
        int attempt = 0;

        while (!ct.IsCancellationRequested)
        {
            try
            {
                await _hub!.StartAsync(ct);
                await _hub.InvokeAsync("RegisterDriver", siteId, driverId, ct);
                SetState(TransportState.Connected);
                _logger.LogInformation("Connected to DriverHub as {DriverId} for site {SiteId}", driverId, siteId);
                return;
            }
            catch (Exception ex) when (!ct.IsCancellationRequested)
            {
                var delay = delays[Math.Min(attempt, delays.Length - 1)];
                _logger.LogWarning(ex, "Failed to connect (attempt {Attempt}), retrying in {Delay}ms", attempt + 1, delay);
                await Task.Delay(delay, ct);
                attempt++;
            }
        }
    }

    public async Task SendEnvelopeAsync(DriverEnvelope envelope, CancellationToken ct)
    {
        if (_hub?.State != HubConnectionState.Connected)
        {
            _logger.LogWarning("Cannot send envelope - not connected (state: {State})", _state);
            return;
        }

        var json = EnvelopeSerializer.Serialize(envelope);
        await _hub.InvokeAsync("SendEnvelope", json, ct);
    }

    public async Task DisconnectAsync(CancellationToken ct)
    {
        if (_hub is not null)
        {
            _hub.Closed -= OnClosed;
            await _hub.StopAsync(ct);
            await _hub.DisposeAsync();
            _hub = null;
        }
        SetState(TransportState.Disconnected);
    }

    public async ValueTask DisposeAsync()
    {
        await DisconnectAsync(CancellationToken.None);
    }

    private Task OnClosed(Exception? ex)
    {
        SetState(TransportState.Disconnected);
        if (ex is not null)
            _logger.LogWarning(ex, "DriverHub connection closed with error");
        return Task.CompletedTask;
    }

    private async Task OnReconnected(string? connectionId)
    {
        // Re-register with the hub so the tracker knows about the new connection ID
        if (_hub is not null && _siteId is not null && _driverId is not null)
        {
            try
            {
                await _hub.InvokeAsync("RegisterDriver", _siteId, _driverId);
                _logger.LogInformation("Re-registered with DriverHub after reconnect (id={Id})", connectionId);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to re-register after reconnect");
            }
        }

        SetState(TransportState.Connected);
        _logger.LogInformation("Reconnected to DriverHub (id={Id})", connectionId);
    }

    private void SetState(TransportState state)
    {
        if (_state == state) return;
        _state = state;
        OnStateChanged?.Invoke(state);
    }
}

internal sealed class ExponentialBackoffPolicy : IRetryPolicy
{
    private static readonly TimeSpan[] Delays =
    {
        TimeSpan.FromSeconds(1),
        TimeSpan.FromSeconds(2),
        TimeSpan.FromSeconds(4),
        TimeSpan.FromSeconds(8),
        TimeSpan.FromSeconds(16),
        TimeSpan.FromSeconds(30),
        TimeSpan.FromSeconds(60),
    };

    public TimeSpan? NextRetryDelay(RetryContext retryContext)
    {
        var idx = Math.Min(retryContext.PreviousRetryCount, Delays.Length - 1);
        return Delays[idx];
    }
}
