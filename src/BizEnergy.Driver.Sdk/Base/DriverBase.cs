using System.Text.Json;
using BizEnergy.Driver.Sdk.Envelope;
using BizEnergy.Driver.Sdk.Management;
using BizEnergy.Driver.Sdk.Ocpp;
using BizEnergy.Driver.Sdk.Transport;
using BizEnergy.Driver.Sdk.Update;
using BizEnergy.Driver.Sdk.Vendor;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace BizEnergy.Driver.Sdk.Base;

public abstract class DriverBase : BackgroundService
{
    private readonly IDriverTransport _transport;
    private readonly IDriverTransport? _updateTransport;
    private readonly DriverOptions _options;
    private readonly ILogger _logger;
    private readonly DateTimeOffset _startTime = DateTimeOffset.UtcNow;
    private UpdateAgent? _updateAgent;
    protected IDriverTransport Transport => _transport;
    protected DriverOptions Options => _options;

    public abstract string DriverId { get; }
    public abstract string DriverVersion { get; }

    protected DriverBase(
        IDriverTransport transport,
        IOptions<DriverOptions> options,
        ILogger logger,
        IDriverTransport? updateTransport = null)
    {
        _transport = transport;
        _updateTransport = updateTransport;
        _options = options.Value;
        _logger = logger;
    }

    // --- Abstract methods drivers must implement ---

    protected abstract Task InitializeAsync(CancellationToken ct);
    protected abstract Task<OcppFrame> HandleOcppCallAsync(OcppCall call, CancellationToken ct);
    protected abstract Task<VendorResponse> HandleVendorCommandAsync(VendorCommand cmd, CancellationToken ct);

    // --- Virtual methods with standard defaults ---

    protected virtual Task<ManagementResponse> HandleManagementAsync(ManagementRequest req, CancellationToken ct)
    {
        return req.Action switch
        {
            ManagementActions.GetDriverStatus => Task.FromResult(ManagementResponse.Success(
                req.Action,
                new DriverStatusInfo
                {
                    DriverId = DriverId,
                    Version = DriverVersion,
                    Uptime = DateTimeOffset.UtcNow - _startTime,
                    TransportState = _transport.State.ToString()
                })),
            ManagementActions.Heartbeat => Task.FromResult(ManagementResponse.Success(req.Action)),
            ManagementActions.GetLogs => HandleGetLogs(req),
            _ => Task.FromResult(ManagementResponse.Failed(req.Action, $"Unknown management action: {req.Action}"))
        };
    }

    private Task<ManagementResponse> HandleGetLogs(ManagementRequest req)
    {
        var count = 200;
        if (req.Params.HasValue && req.Params.Value.TryGetProperty("count", out var countEl))
            count = countEl.GetInt32();
        var logs = DriverLogRing.Instance.GetRecent(count);
        return Task.FromResult(ManagementResponse.Success(req.Action, logs));
    }

    protected virtual Task OnConnectedAsync(CancellationToken ct) => Task.CompletedTask;
    protected virtual Task OnDisconnectedAsync(CancellationToken ct) => Task.CompletedTask;
    protected virtual Task RunPollingLoopAsync(CancellationToken ct) => Task.CompletedTask;

    // --- BackgroundService lifecycle ---

    protected sealed override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Driver {Id} v{Version} starting...", DriverId, DriverVersion);

        try
        {
            // Phase 0: Detect pending update
            var baseDir = AppContext.BaseDirectory;
            _updateAgent = CreateUpdateAgent(baseDir);
            var marker = _updateAgent?.DetectPendingUpdate();

            if (marker is not null)
                _logger.LogInformation("Detected pending update: {DeploymentId} → v{Version} (attempt {Attempt})",
                    marker.DeploymentId, marker.TargetVersion, marker.RollbackAttempt);

            // Phase 1: Initialize hardware (with rollback on failure if post-update)
            try
            {
                await InitializeAsync(stoppingToken);
                _logger.LogInformation("Driver {Id} initialized", DriverId);

                // If we just updated and init succeeded, confirm
                if (marker is not null && _updateAgent is not null)
                {
                    _logger.LogInformation("Post-update initialization succeeded — confirming update");
                    await _updateAgent.ConfirmUpdateSuccessAsync(marker);
                }
            }
            catch (Exception ex) when (marker is not null && _updateAgent is not null)
            {
                _logger.LogError(ex, "Initialization failed after update to v{Version}", marker.TargetVersion);

                if (marker.RollbackAttempt == 0)
                {
                    _logger.LogWarning("Rolling back to v{Version}", marker.PreviousVersion);
                    await _updateAgent.RollbackAsync(marker);
                    return; // RollbackAsync calls Exit(0), but in tests the mock doesn't exit
                }
                else
                {
                    _logger.LogError("Rollback already attempted — reporting Failed");
                    await _updateAgent.RollbackAsync(marker); // Will detect attempt>0 and just report Failed
                    // Continue running on the restored (working) version
                }
            }

            // Phase 2: Connect to cloud
            _transport.OnEnvelopeReceived += envelope => _ = RouteEnvelopeAsync(envelope, stoppingToken);
            _transport.OnStateChanged += state =>
            {
                _logger.LogInformation("Transport state: {State}", state);
                if (state == TransportState.Connected)
                    _ = OnConnectedAsync(stoppingToken);
                else if (state == TransportState.Disconnected)
                    _ = OnDisconnectedAsync(stoppingToken);
            };

            await _transport.ConnectAsync(_options.SiteId, _options.DriverId, _options.ApiKey, stoppingToken);

            // Connect update channel (if available)
            if (_updateTransport is not null)
            {
                _updateTransport.OnEnvelopeReceived += envelope => _ = RouteUpdateEnvelopeAsync(envelope, stoppingToken);
                _updateTransport.OnStateChanged += state =>
                {
                    _logger.LogInformation("Update transport state: {State}", state);
                    if (state == TransportState.Connected)
                        _ = OnUpdateChannelConnectedAsync(stoppingToken);
                };

                await _updateTransport.ConnectAsync(_options.SiteId, _options.DriverId, _options.ApiKey, stoppingToken);
            }

            // Phase 3: Run polling loop
            await RunPollingLoopAsync(stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            _logger.LogInformation("Driver {Id} shutting down", DriverId);
        }
        catch (Exception ex)
        {
            _logger.LogCritical(ex, "Driver {Id} failed", DriverId);
            throw;
        }
    }

    // --- Update channel handling ---

    internal virtual UpdateAgent? CreateUpdateAgent(string baseDir)
    {
        return new UpdateAgent(baseDir, _logger);
    }

    private async Task OnUpdateChannelConnectedAsync(CancellationToken ct)
    {
        // Send any deferred update result
        if (_updateAgent is null) return;

        var result = _updateAgent.ReadDeferredResult();
        if (result is null) return;

        _logger.LogInformation("Sending deferred update result: {Status} for deployment {Id}", result.Status, result.DeploymentId);

        try
        {
            var statusReport = new UpdateStatusReport
            {
                DeploymentId = result.DeploymentId,
                Status = result.Status,
                ErrorMessage = result.ErrorMessage
            };

            var envelope = EnvelopeSerializer.CreateEnvelope(
                Channel.Management,
                statusReport,
                MessageEndpoint.Driver(DriverId),
                MessageEndpoint.Cloud(),
                new AuthInfo { SiteId = _options.SiteId, DriverId = _options.DriverId, ApiKey = _options.ApiKey });

            if (_updateTransport is not null)
                await _updateTransport.SendEnvelopeAsync(envelope, ct);

            _updateAgent.DeleteDeferredResult();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to send deferred update result");
        }
    }

    private async Task RouteUpdateEnvelopeAsync(DriverEnvelope envelope, CancellationToken ct)
    {
        try
        {
            if (envelope.Channel == Channel.Management)
            {
                var req = EnvelopeSerializer.GetPayload<ManagementRequest>(envelope) ?? new ManagementRequest();
                if (req.Action == ManagementActions.PrepareUpdate)
                {
                    var response = await HandlePrepareUpdateAsync(envelope, ct);
                    if (_updateTransport is not null && response is not null)
                        await _updateTransport.SendEnvelopeAsync(response, ct);
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error routing update envelope {Id}", envelope.Id);
        }
    }

    private Task<DriverEnvelope?> HandlePrepareUpdateAsync(DriverEnvelope envelope, CancellationToken ct)
    {
        var req = EnvelopeSerializer.GetPayload<ManagementRequest>(envelope);
        PrepareUpdateParams? updateParams = null;
        if (req?.Params is not null)
        {
            updateParams = req.Params.Value.Deserialize<PrepareUpdateParams>(
                new System.Text.Json.JsonSerializerOptions { PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase });
        }

        if (updateParams is null || string.IsNullOrEmpty(updateParams.DownloadUrl) || string.IsNullOrEmpty(updateParams.Sha256Hash))
        {
            _logger.LogWarning("PrepareUpdate rejected — missing required parameters");
            var rejected = EnvelopeSerializer.CreateEnvelope(
                Channel.Management,
                ManagementResponse.Failed(ManagementActions.PrepareUpdate, "Missing required parameters"),
                MessageEndpoint.Driver(DriverId),
                envelope.Source,
                correlationId: envelope.Id);
            return Task.FromResult<DriverEnvelope?>(rejected);
        }

        _logger.LogInformation("PrepareUpdate accepted: deployment={Id}, version={Version}",
            updateParams.DeploymentId, updateParams.TargetVersion);

        // Kick off update on background thread
        _ = Task.Run(async () =>
        {
            try
            {
                if (_updateAgent is not null)
                {
                    await _updateAgent.ExecuteUpdateAsync(
                        updateParams,
                        DriverVersion,
                        _options.ApiKey,
                        status => _logger.LogInformation("Update status: {Status}", status));
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Background update execution failed");
            }
        }, ct);

        var ack = EnvelopeSerializer.CreateEnvelope(
            Channel.Management,
            ManagementResponse.Success(ManagementActions.PrepareUpdate),
            MessageEndpoint.Driver(DriverId),
            envelope.Source,
            correlationId: envelope.Id);

        return Task.FromResult<DriverEnvelope?>(ack);
    }

    // --- Envelope routing ---

    private async Task RouteEnvelopeAsync(DriverEnvelope envelope, CancellationToken ct)
    {
        _logger.LogDebug("RouteEnvelope: ch={Channel}, id={Id}", envelope.Channel, envelope.Id);
        try
        {
            DriverEnvelope? response = envelope.Channel switch
            {
                Channel.Ocpp => await HandleOcppEnvelopeAsync(envelope, ct),
                Channel.Vendor => await HandleVendorEnvelopeAsync(envelope, ct),
                Channel.Management => await HandleManagementEnvelopeAsync(envelope, ct),
                _ => null
            };

            if (response is not null)
                await _transport.SendEnvelopeAsync(response, ct);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error routing envelope {Id} on channel {Channel}", envelope.Id, envelope.Channel);
        }
    }

    private async Task<DriverEnvelope?> HandleOcppEnvelopeAsync(DriverEnvelope envelope, CancellationToken ct)
    {
        if (envelope.Payload is null) return null;

        var json = envelope.Payload.Value.GetRawText();
        var frame = OcppFrameSerializer.Deserialize(json);

        if (frame.MessageType != OcppMessageType.Call)
            return null; // Only handle incoming Calls

        var call = frame.AsCall();
        var responseFrame = await HandleOcppCallAsync(call, ct);

        var responseJson = OcppFrameSerializer.Serialize(responseFrame);
        var responsePayload = JsonSerializer.Deserialize<JsonElement>(responseJson);

        return new DriverEnvelope
        {
            CorrelationId = envelope.Id,
            Channel = Channel.Ocpp,
            OcppVersion = envelope.OcppVersion,
            Source = MessageEndpoint.Driver(DriverId),
            Destination = envelope.Source,
            Payload = responsePayload
        };
    }

    private async Task<DriverEnvelope> HandleVendorEnvelopeAsync(DriverEnvelope envelope, CancellationToken ct)
    {
        var cmd = EnvelopeSerializer.GetPayload<VendorCommand>(envelope) ?? new VendorCommand();
        var response = await HandleVendorCommandAsync(cmd, ct);

        return EnvelopeSerializer.CreateEnvelope(
            Channel.Vendor,
            response,
            MessageEndpoint.Driver(DriverId),
            envelope.Source,
            correlationId: envelope.Id);
    }

    private async Task<DriverEnvelope> HandleManagementEnvelopeAsync(DriverEnvelope envelope, CancellationToken ct)
    {
        var req = EnvelopeSerializer.GetPayload<ManagementRequest>(envelope) ?? new ManagementRequest();
        _logger.LogDebug("Management request: action={MgmtAction}", req.Action);
        var response = await HandleManagementAsync(req, ct);

        return EnvelopeSerializer.CreateEnvelope(
            Channel.Management,
            response,
            MessageEndpoint.Driver(DriverId),
            envelope.Source,
            correlationId: envelope.CorrelationId ?? envelope.Id);
    }

    // --- Helpers for sending messages to cloud ---

    protected Task SendOcppCallAsync(string action, object payload, CancellationToken ct)
        => SendOcppCallAsync(action, payload, tag: null, ct);

    protected async Task SendOcppCallAsync(string action, object payload, string? tag, CancellationToken ct)
    {
        var uniqueId = Guid.NewGuid().ToString("N")[..8];
        var call = new OcppCall(uniqueId, action, payload);
        var frame = OcppFrame.FromCall(call);
        var json = OcppFrameSerializer.Serialize(frame);
        var payloadElement = JsonSerializer.Deserialize<JsonElement>(json);

        var envelope = new DriverEnvelope
        {
            Channel = Channel.Ocpp,
            OcppVersion = OcppVersion.V16,
            Source = MessageEndpoint.Driver(DriverId),
            Destination = MessageEndpoint.Cloud(),
            Auth = new AuthInfo { SiteId = _options.SiteId, DriverId = _options.DriverId, ApiKey = _options.ApiKey },
            Payload = payloadElement,
            Tag = tag
        };

        await _transport.SendEnvelopeAsync(envelope, ct);
    }

    protected async Task SendOcppCallResultAsync(string uniqueId, object payload, CancellationToken ct)
    {
        var result = new OcppCallResult(uniqueId, payload);
        var frame = OcppFrame.FromCallResult(result);
        var json = OcppFrameSerializer.Serialize(frame);
        var payloadElement = JsonSerializer.Deserialize<JsonElement>(json);

        var envelope = new DriverEnvelope
        {
            Channel = Channel.Ocpp,
            OcppVersion = OcppVersion.V16,
            Source = MessageEndpoint.Driver(DriverId),
            Destination = MessageEndpoint.Cloud(),
            Auth = new AuthInfo { SiteId = _options.SiteId, DriverId = _options.DriverId, ApiKey = _options.ApiKey },
            Payload = payloadElement
        };

        await _transport.SendEnvelopeAsync(envelope, ct);
    }

    protected async Task SendVendorResponseAsync(string correlationId, VendorResponse response, CancellationToken ct)
    {
        var envelope = EnvelopeSerializer.CreateEnvelope(
            Channel.Vendor,
            response,
            MessageEndpoint.Driver(DriverId),
            MessageEndpoint.Cloud(),
            new AuthInfo { SiteId = _options.SiteId, DriverId = _options.DriverId, ApiKey = _options.ApiKey },
            correlationId: correlationId);

        await _transport.SendEnvelopeAsync(envelope, ct);
    }

    protected async Task SendManagementResponseAsync(string correlationId, ManagementResponse response, CancellationToken ct)
    {
        var envelope = EnvelopeSerializer.CreateEnvelope(
            Channel.Management,
            response,
            MessageEndpoint.Driver(DriverId),
            MessageEndpoint.Cloud(),
            new AuthInfo { SiteId = _options.SiteId, DriverId = _options.DriverId, ApiKey = _options.ApiKey },
            correlationId: correlationId);

        await _transport.SendEnvelopeAsync(envelope, ct);
    }
}
