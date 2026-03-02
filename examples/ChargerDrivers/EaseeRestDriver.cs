using BizEnergy.Driver.Sdk.Hardware;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.Logging;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace BizEnergy.Driver.Examples.Chargers;

/// <summary>
/// Easee Charge / Easee Home REST + SignalR driver.
/// Uses the Easee Cloud REST API for commands and SignalR streams for real-time state.
/// Config Extra keys: "AccessToken", "ChargerId".
/// </summary>
public sealed class EaseeRestDriver : IChargerDriver
{
    private readonly ILogger<EaseeRestDriver> _logger;

    // REST client
    private HttpClient? _http;

    // SignalR hub
    private HubConnection? _hub;

    // Identity
    private string _chargerId = "";
    private string _accessToken = "";
    private bool _connected;

    // Cached real-time state (written by SignalR, read by GetStateAsync)
    private readonly EaseeInternalState _state = new();

    private const string BaseUrl = "https://api.easee.com/api/";
    private const string HubUrl = "https://streams.easee.com/hubs/chargers";

    public EaseeRestDriver(ILogger<EaseeRestDriver> logger)
    {
        _logger = logger;
    }

    // -------------------------------------------------------------------------
    // IChargerDriver
    // -------------------------------------------------------------------------

    public string DriverId => "easee-rest";

    public ChargerCapabilities Capabilities => new()
    {
        SupportsSoC = false,
        SupportsScheduling = false,
        SupportsReboot = true,
        SupportsEmergencyStop = true,
        SupportsPhaseSwitching = false,
        MaxPhases = 3,
        MaxCurrentA = 32,
        MinCurrentA = 6
    };

    /// <summary>
    /// Initialises the REST client and starts the SignalR connection for real-time updates.
    /// Expects config.Extra["AccessToken"] and config.Extra["ChargerId"].
    /// </summary>
    public async Task<bool> ConnectAsync(ChargerConnectionConfig config, CancellationToken ct = default)
    {
        if (!config.Extra.TryGetValue("AccessToken", out var token) || string.IsNullOrWhiteSpace(token))
        {
            _logger.LogError("EaseeRestDriver: missing 'AccessToken' in config.Extra");
            return false;
        }

        if (!config.Extra.TryGetValue("ChargerId", out var chargerId) || string.IsNullOrWhiteSpace(chargerId))
        {
            _logger.LogError("EaseeRestDriver: missing 'ChargerId' in config.Extra");
            return false;
        }

        _accessToken = token;
        _chargerId = chargerId;

        // Build HTTP client
        _http = new HttpClient { BaseAddress = new Uri(BaseUrl) };
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _accessToken);
        _http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        // Build and start SignalR hub connection
        _hub = new HubConnectionBuilder()
            .WithUrl(HubUrl, options =>
            {
                options.AccessTokenProvider = () => Task.FromResult<string?>(_accessToken);
            })
            .WithAutomaticReconnect()
            .Build();

        _hub.On<string, int, string?>("ProductUpdate", OnProductUpdate);

        _hub.Reconnected += async connectionId =>
        {
            _logger.LogInformation("EaseeRestDriver: SignalR reconnected ({Id}), re-subscribing to {ChargerId}", connectionId, _chargerId);
            await SubscribeSignalRAsync(ct);
        };

        _hub.Closed += ex =>
        {
            _logger.LogWarning(ex, "EaseeRestDriver: SignalR connection closed for {ChargerId}", _chargerId);
            _state.SignalRConnected = false;
            return Task.CompletedTask;
        };

        try
        {
            await _hub.StartAsync(ct);
            await SubscribeSignalRAsync(ct);
            _state.SignalRConnected = true;
            _logger.LogInformation("EaseeRestDriver: connected to charger {ChargerId} via REST + SignalR", _chargerId);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "EaseeRestDriver: SignalR start failed for {ChargerId}, will fall back to REST polling", _chargerId);
            _state.SignalRConnected = false;
        }

        _connected = true;
        return true;
    }

    /// <summary>
    /// Returns cached state if SignalR is connected, otherwise polls the REST API.
    /// </summary>
    public async Task<ChargerState> GetStateAsync(CancellationToken ct = default)
    {
        EnsureConnected();

        if (_state.SignalRConnected && _state.LastUpdate != DateTimeOffset.MinValue)
        {
            return BuildChargerState();
        }

        // Fall back to REST
        return await FetchStateFromRestAsync(ct);
    }

    public async Task<bool> SetMaxCurrentAsync(int amps, CancellationToken ct = default)
    {
        EnsureConnected();

        _logger.LogInformation("EaseeRestDriver: SetMaxCurrent {Amps}A for {ChargerId}", amps, _chargerId);

        var payload = new { dynamicChargerCurrent = amps };
        var response = await _http!.PostAsJsonAsync($"chargers/{_chargerId}/settings", payload, ct);

        if (!response.IsSuccessStatusCode)
        {
            _logger.LogWarning("EaseeRestDriver: SetMaxCurrent failed ({Status}) for {ChargerId}",
                (int)response.StatusCode, _chargerId);
            return false;
        }

        _state.MaxAllowedAmps = amps;
        return true;
    }

    public async Task<bool> PauseAsync(CancellationToken ct = default)
    {
        EnsureConnected();
        _logger.LogInformation("EaseeRestDriver: Pause for {ChargerId}", _chargerId);
        return await PostCommandAsync("pause_charging", ct);
    }

    public async Task<bool> ResumeAsync(CancellationToken ct = default)
    {
        EnsureConnected();
        _logger.LogInformation("EaseeRestDriver: Resume for {ChargerId}", _chargerId);
        return await PostCommandAsync("resume_charging", ct);
    }

    public async Task<bool> EmergencyStopAsync(CancellationToken ct = default)
    {
        EnsureConnected();
        _logger.LogWarning("EaseeRestDriver: EmergencyStop for {ChargerId}", _chargerId);
        return await PostCommandAsync("stop_charging", ct);
    }

    public async Task<bool> RebootAsync(CancellationToken ct = default)
    {
        EnsureConnected();
        _logger.LogWarning("EaseeRestDriver: Reboot for {ChargerId}", _chargerId);
        return await PostCommandAsync("reboot", ct);
    }

    public async ValueTask DisposeAsync()
    {
        _connected = false;
        _state.SignalRConnected = false;

        if (_hub is not null)
        {
            try { await _hub.DisposeAsync(); }
            catch (Exception ex) { _logger.LogDebug(ex, "EaseeRestDriver: error disposing SignalR hub"); }
        }

        _http?.Dispose();
    }

    // -------------------------------------------------------------------------
    // SignalR
    // -------------------------------------------------------------------------

    private async Task SubscribeSignalRAsync(CancellationToken ct)
    {
        await _hub!.InvokeAsync("SubscribeWithCurrentState", _chargerId, ct);
        _logger.LogDebug("EaseeRestDriver: subscribed to SignalR stream for {ChargerId}", _chargerId);
    }

    /// <summary>
    /// Handles "ProductUpdate" messages from the Easee SignalR hub.
    /// Observation IDs: 11=TotalPower, 48=SessionEnergy, 52=chargerOpMode, 68=DynamicCircuitCurrentP1.
    /// </summary>
    private void OnProductUpdate(string id, int observationId, string? value)
    {
        if (id != _chargerId || value is null) return;

        _logger.LogTrace("EaseeRestDriver: ProductUpdate obs={ObsId} val={Val} for {ChargerId}", observationId, value, _chargerId);

        switch (observationId)
        {
            case EaseeObservation.TotalPower:
                if (float.TryParse(value, System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out var power))
                    _state.PowerWatts = power * 1000f; // kW -> W
                break;

            case EaseeObservation.SessionEnergy:
                if (float.TryParse(value, System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out var energy))
                    _state.EnergyWh = energy * 1000f; // kWh -> Wh
                break;

            case EaseeObservation.ChargerOpMode:
                if (int.TryParse(value, out var mode))
                    _state.OpMode = mode;
                break;

            case EaseeObservation.DynamicCircuitCurrentP1:
                if (float.TryParse(value, System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out var current))
                    _state.CurrentAmps = current;
                break;
        }

        _state.LastUpdate = DateTimeOffset.UtcNow;
    }

    // -------------------------------------------------------------------------
    // REST fallback
    // -------------------------------------------------------------------------

    private async Task<ChargerState> FetchStateFromRestAsync(CancellationToken ct)
    {
        try
        {
            var dto = await _http!.GetFromJsonAsync<EaseeStateDto>($"chargers/{_chargerId}/state", ct);
            if (dto is null) return BuildChargerState();

            _state.PowerWatts = (dto.TotalPower ?? 0f) * 1000f;           // kW -> W
            _state.EnergyWh = (dto.SessionEnergy ?? 0f) * 1000f;          // kWh -> Wh
            _state.CurrentAmps = dto.DynamicCircuitCurrentP1 ?? 0f;
            _state.MaxAllowedAmps = dto.DynamicCircuitCurrentP1 ?? _state.MaxAllowedAmps;
            _state.VoltageV = dto.Voltage ?? 0f;
            _state.OpMode = dto.ChargerOpMode ?? 0;
            _state.LastUpdate = DateTimeOffset.UtcNow;

            _logger.LogDebug("EaseeRestDriver: REST state fetched for {ChargerId}, opMode={Mode}", _chargerId, _state.OpMode);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "EaseeRestDriver: REST state fetch failed for {ChargerId}", _chargerId);
        }

        return BuildChargerState();
    }

    // -------------------------------------------------------------------------
    // Helpers
    // -------------------------------------------------------------------------

    private async Task<bool> PostCommandAsync(string command, CancellationToken ct)
    {
        var response = await _http!.PostAsync($"chargers/{_chargerId}/commands/{command}", null, ct);

        if (!response.IsSuccessStatusCode)
        {
            _logger.LogWarning("EaseeRestDriver: command '{Command}' failed ({Status}) for {ChargerId}",
                command, (int)response.StatusCode, _chargerId);
            return false;
        }

        return true;
    }

    private ChargerState BuildChargerState() => new()
    {
        Status = MapOpMode(_state.OpMode),
        CurrentAmps = _state.CurrentAmps,
        MaxAllowedAmps = _state.MaxAllowedAmps,
        PowerWatts = _state.PowerWatts,
        EnergyWh = _state.EnergyWh,
        SocPercent = null, // Easee does not expose SoC
        VoltageV = _state.VoltageV,
        Temperature = _state.Temperature,
        FaultCode = _state.OpMode == EaseeOpMode.Error ? 1 : 0,
        Timestamp = _state.LastUpdate == DateTimeOffset.MinValue ? DateTimeOffset.UtcNow : _state.LastUpdate
    };

    private static ChargerStatus MapOpMode(int mode) => mode switch
    {
        EaseeOpMode.Disconnected => ChargerStatus.Offline,
        EaseeOpMode.AwaitingStart => ChargerStatus.Available,
        EaseeOpMode.Charging => ChargerStatus.Charging,
        EaseeOpMode.Completed => ChargerStatus.Finishing,
        EaseeOpMode.Error => ChargerStatus.Faulted,
        EaseeOpMode.ReadyToCharge => ChargerStatus.Available,
        _ => ChargerStatus.Offline
    };

    private void EnsureConnected()
    {
        if (!_connected)
            throw new InvalidOperationException("Driver not connected. Call ConnectAsync first.");
    }
}

// -------------------------------------------------------------------------
// Easee constants
// -------------------------------------------------------------------------

internal static class EaseeOpMode
{
    public const int Disconnected = 1;
    public const int AwaitingStart = 2;
    public const int Charging = 3;
    public const int Completed = 4;
    public const int Error = 5;
    public const int ReadyToCharge = 6;
}

internal static class EaseeObservation
{
    public const int TotalPower = 11;
    public const int SessionEnergy = 48;
    public const int ChargerOpMode = 52;
    public const int DynamicCircuitCurrentP1 = 68;
}

// -------------------------------------------------------------------------
// Internal mutable state (written by SignalR thread, read by GetStateAsync)
// -------------------------------------------------------------------------

internal sealed class EaseeInternalState
{
    public int OpMode { get; set; } = EaseeOpMode.Disconnected;
    public float CurrentAmps { get; set; }
    public float MaxAllowedAmps { get; set; } = 32f;
    public float PowerWatts { get; set; }
    public float EnergyWh { get; set; }
    public float VoltageV { get; set; }
    public float Temperature { get; set; }
    public bool SignalRConnected { get; set; }
    public DateTimeOffset LastUpdate { get; set; } = DateTimeOffset.MinValue;
}

// -------------------------------------------------------------------------
// REST response DTOs
// -------------------------------------------------------------------------

internal sealed class EaseeStateDto
{
    /// <summary>Total charging power in kW.</summary>
    [JsonPropertyName("totalPower")]
    public float? TotalPower { get; init; }

    /// <summary>Dynamic circuit current phase 1 in Amperes.</summary>
    [JsonPropertyName("dynamicCircuitCurrentP1")]
    public float? DynamicCircuitCurrentP1 { get; init; }

    /// <summary>Dynamic circuit current phase 2 in Amperes.</summary>
    [JsonPropertyName("dynamicCircuitCurrentP2")]
    public float? DynamicCircuitCurrentP2 { get; init; }

    /// <summary>Dynamic circuit current phase 3 in Amperes.</summary>
    [JsonPropertyName("dynamicCircuitCurrentP3")]
    public float? DynamicCircuitCurrentP3 { get; init; }

    /// <summary>Charger operational mode (1-6).</summary>
    [JsonPropertyName("chargerOpMode")]
    public int? ChargerOpMode { get; init; }

    /// <summary>Energy delivered in the current session in kWh.</summary>
    [JsonPropertyName("sessionEnergy")]
    public float? SessionEnergy { get; init; }

    /// <summary>Lifetime energy delivered in kWh.</summary>
    [JsonPropertyName("lifetimeEnergy")]
    public float? LifetimeEnergy { get; init; }

    /// <summary>Voltage in Volts.</summary>
    [JsonPropertyName("voltage")]
    public float? Voltage { get; init; }
}
