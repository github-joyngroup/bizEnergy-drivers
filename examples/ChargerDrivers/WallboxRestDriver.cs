using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using BizEnergy.Driver.Sdk.Hardware;
using Microsoft.Extensions.Logging;

namespace BizEnergy.Driver.Examples.Chargers;

/// <summary>
/// REST API driver for Wallbox Pulsar/Commander EV chargers.
/// Uses the Wallbox cloud API (api.wall-box.com) with Bearer token auth.
/// Supports pause/resume via remote-action, current limiting via PUT /v2/charger/{id}.
/// </summary>
public sealed class WallboxRestDriver : IChargerDriver
{
    private readonly ILogger<WallboxRestDriver> _logger;
    private readonly HttpClient _http;
    private string _chargerId = "";
    private bool _connected;
    private bool _ownsHttpClient;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    // Wallbox remote action IDs
    private const int ActionResume = 1;
    private const int ActionPause = 2;
    private const int ActionReboot = 3;

    public WallboxRestDriver(ILogger<WallboxRestDriver> logger)
        : this(logger, new HttpClient(), ownsHttpClient: true)
    {
    }

    internal WallboxRestDriver(ILogger<WallboxRestDriver> logger, HttpClient httpClient, bool ownsHttpClient = false)
    {
        _logger = logger;
        _http = httpClient;
        _ownsHttpClient = ownsHttpClient;
    }

    public string DriverId => "wallbox-rest";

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
    /// Configure the driver from connection config.
    /// Expected Extra keys: "ApiToken" (Bearer token), "ChargerId" (charger serial/ID).
    /// </summary>
    public Task<bool> ConnectAsync(ChargerConnectionConfig config, CancellationToken ct = default)
    {
        if (!config.Extra.TryGetValue("ChargerId", out var chargerId) || string.IsNullOrWhiteSpace(chargerId))
        {
            _logger.LogError("WallboxRestDriver: Missing required Extra key 'ChargerId'");
            return Task.FromResult(false);
        }

        if (!config.Extra.TryGetValue("ApiToken", out var apiToken) || string.IsNullOrWhiteSpace(apiToken))
        {
            _logger.LogError("WallboxRestDriver: Missing required Extra key 'ApiToken'");
            return Task.FromResult(false);
        }

        _chargerId = chargerId;

        var baseUrl = string.IsNullOrWhiteSpace(config.Address)
            ? "https://api.wall-box.com/"
            : config.Address.TrimEnd('/') + "/";

        _http.BaseAddress = new Uri(baseUrl);
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", apiToken);
        _http.DefaultRequestHeaders.Accept.Clear();
        _http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        _connected = true;
        _logger.LogInformation("Wallbox REST driver initialized for charger {ChargerId} at {BaseUrl}",
            _chargerId, baseUrl);
        return Task.FromResult(true);
    }

    /// <summary>
    /// Poll GET /v3/chargers/{id} and map to a unified ChargerState.
    /// </summary>
    public async Task<ChargerState> GetStateAsync(CancellationToken ct = default)
    {
        EnsureConnected();

        try
        {
            var response = await _http.GetAsync($"v3/chargers/{_chargerId}", ct);
            response.EnsureSuccessStatusCode();

            var dto = await response.Content.ReadFromJsonAsync<WallboxChargerResponse>(JsonOptions, ct);
            if (dto is null)
            {
                _logger.LogWarning("Wallbox: Null response from GET /v3/chargers/{Id}", _chargerId);
                return OfflineState();
            }

            _logger.LogDebug("Wallbox: Raw status_id={StatusId} power={Power}W current={Current}A",
                dto.StatusId, dto.ChargingPower, dto.MaxChargingCurrent);

            return new ChargerState
            {
                Status = MapWallboxStatus(dto.StatusId),
                CurrentAmps = dto.MaxChargingCurrent,
                MaxAllowedAmps = dto.MaxAvailablePower,
                PowerWatts = dto.ChargingPower * 1000f,   // API returns kW
                EnergyWh = dto.AddedEnergy * 1000f,        // API returns kWh
                SocPercent = null,
                VoltageV = 0f,
                Temperature = dto.Temperature,
                FaultCode = dto.StatusId == 7 ? 1 : 0,
                Timestamp = DateTimeOffset.UtcNow
            };
        }
        catch (HttpRequestException ex)
        {
            _logger.LogError(ex, "Wallbox: HTTP error polling charger {Id}", _chargerId);
            return OfflineState();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Wallbox: Unexpected error polling charger {Id}", _chargerId);
            return OfflineState();
        }
    }

    /// <summary>
    /// Update the max charging current via PUT /v2/charger/{id}.
    /// </summary>
    public async Task<bool> SetMaxCurrentAsync(int amps, CancellationToken ct = default)
    {
        EnsureConnected();

        var clamped = Math.Clamp(amps, Capabilities.MinCurrentA, Capabilities.MaxCurrentA);
        if (clamped != amps)
        {
            _logger.LogWarning("Wallbox: SetMaxCurrent clamped from {Requested}A to {Clamped}A",
                amps, clamped);
        }

        try
        {
            var payload = new { maxChargingCurrent = clamped };
            var response = await _http.PutAsJsonAsync($"v2/charger/{_chargerId}", payload, JsonOptions, ct);
            response.EnsureSuccessStatusCode();

            _logger.LogInformation("Wallbox: Set max current to {Amps}A for charger {Id}", clamped, _chargerId);
            return true;
        }
        catch (HttpRequestException ex)
        {
            _logger.LogError(ex, "Wallbox: Failed to set max current for charger {Id}", _chargerId);
            return false;
        }
    }

    /// <summary>
    /// Pause charging via POST /v3/chargers/{id}/remote-action with action=2.
    /// </summary>
    public async Task<bool> PauseAsync(CancellationToken ct = default)
    {
        EnsureConnected();

        var result = await SendRemoteActionAsync(ActionPause, ct);
        if (result)
            _logger.LogInformation("Wallbox: Paused charger {Id}", _chargerId);
        return result;
    }

    /// <summary>
    /// Resume charging via POST /v3/chargers/{id}/remote-action with action=1.
    /// </summary>
    public async Task<bool> ResumeAsync(CancellationToken ct = default)
    {
        EnsureConnected();

        var result = await SendRemoteActionAsync(ActionResume, ct);
        if (result)
            _logger.LogInformation("Wallbox: Resumed charger {Id}", _chargerId);
        return result;
    }

    /// <summary>
    /// Emergency stop -- pause immediately via remote-action.
    /// </summary>
    public async Task<bool> EmergencyStopAsync(CancellationToken ct = default)
    {
        EnsureConnected();

        _logger.LogWarning("Wallbox: Emergency stop requested for charger {Id}", _chargerId);
        return await SendRemoteActionAsync(ActionPause, ct);
    }

    /// <summary>
    /// Reboot the charger via POST /v3/chargers/{id}/remote-action with action=3.
    /// </summary>
    public async Task<bool> RebootAsync(CancellationToken ct = default)
    {
        EnsureConnected();

        _logger.LogWarning("Wallbox: Reboot requested for charger {Id}", _chargerId);
        return await SendRemoteActionAsync(ActionReboot, ct);
    }

    public ValueTask DisposeAsync()
    {
        _connected = false;
        if (_ownsHttpClient)
            _http.Dispose();
        return ValueTask.CompletedTask;
    }

    // --- Private helpers ---

    private async Task<bool> SendRemoteActionAsync(int action, CancellationToken ct)
    {
        try
        {
            var payload = new { action };
            var response = await _http.PostAsJsonAsync(
                $"v3/chargers/{_chargerId}/remote-action", payload, JsonOptions, ct);
            response.EnsureSuccessStatusCode();
            return true;
        }
        catch (HttpRequestException ex)
        {
            _logger.LogError(ex, "Wallbox: Remote action {Action} failed for charger {Id}", action, _chargerId);
            return false;
        }
    }

    private static ChargerStatus MapWallboxStatus(int statusId) => statusId switch
    {
        0 => ChargerStatus.Offline,       // Disconnected
        1 => ChargerStatus.Available,     // Waiting
        2 => ChargerStatus.Charging,      // Charging
        3 => ChargerStatus.Available,     // Ready (connected, not charging)
        4 => ChargerStatus.Paused,        // Paused
        5 => ChargerStatus.Available,     // Scheduled (treat as available)
        7 => ChargerStatus.Faulted,       // Error
        8 => ChargerStatus.Charging,      // Discharging (V2G)
        10 => ChargerStatus.Paused,       // In Queue
        162 => ChargerStatus.Paused,      // Queue by Power Sharing
        163 => ChargerStatus.Paused,      // Mid-circuit Queueing
        164 => ChargerStatus.Paused,      // In Queue
        165 => ChargerStatus.Finishing,   // End Queue
        166 => ChargerStatus.Paused,      // Queue by Eco Smart
        _ => ChargerStatus.Offline
    };

    private static ChargerState OfflineState() => new()
    {
        Status = ChargerStatus.Offline,
        Timestamp = DateTimeOffset.UtcNow
    };

    private void EnsureConnected()
    {
        if (!_connected)
            throw new InvalidOperationException("Driver not connected. Call ConnectAsync first.");
    }
}

// --- Internal response DTOs ---

/// <summary>Response from GET /v3/chargers/{id}.</summary>
internal sealed class WallboxChargerResponse
{
    /// <summary>Wallbox status ID. 0=Disconnected, 1=Waiting, 2=Charging, 3=Ready, 4=Paused, 5=Scheduled, 7=Error, 8=Discharging, etc.</summary>
    [JsonPropertyName("status_id")]
    public int StatusId { get; init; }

    /// <summary>Current charging power in kW.</summary>
    [JsonPropertyName("charging_power")]
    public float ChargingPower { get; init; }

    /// <summary>Maximum available power in amperes.</summary>
    [JsonPropertyName("max_available_power")]
    public float MaxAvailablePower { get; init; }

    /// <summary>Current active charging current limit in amperes.</summary>
    [JsonPropertyName("max_charging_current")]
    public float MaxChargingCurrent { get; init; }

    /// <summary>Energy added in this session, in kWh.</summary>
    [JsonPropertyName("added_energy")]
    public float AddedEnergy { get; init; }

    /// <summary>Charger internal temperature in degrees Celsius.</summary>
    [JsonPropertyName("temperature")]
    public float Temperature { get; init; }

    /// <summary>Charger serial number / unique ID.</summary>
    [JsonPropertyName("uid")]
    public string? Uid { get; init; }

    /// <summary>Human-readable charger name.</summary>
    [JsonPropertyName("name")]
    public string? Name { get; init; }
}

/// <summary>Response from POST /v3/chargers/{id}/remote-action.</summary>
internal sealed class WallboxRemoteActionResponse
{
    [JsonPropertyName("success")]
    public bool Success { get; init; }

    [JsonPropertyName("message")]
    public string? Message { get; init; }
}
