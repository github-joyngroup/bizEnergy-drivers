using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using BizEnergy.Driver.Sdk.Hardware;
using Microsoft.Extensions.Logging;

namespace BizEnergy.Driver.Examples.Chargers;

/// <summary>
/// REST API driver for Zaptec Go/Pro EV chargers.
/// Uses the Zaptec cloud API (api.zaptec.com/api/) with Bearer token auth.
/// Supports pause/resume/stop via sendCommand, and current limiting via SetMaxCurrent command.
/// </summary>
public sealed class ZaptecRestDriver : IChargerDriver
{
    private readonly ILogger<ZaptecRestDriver> _logger;
    private readonly HttpClient _http;
    private string _chargerId = "";
    private bool _connected;
    private bool _ownsHttpClient;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    // Zaptec sendCommand command IDs
    private const int CommandResume = 501;
    private const int CommandStop = 502;
    private const int CommandSetMaxCurrent = 503;
    private const int CommandRestart = 504;

    public ZaptecRestDriver(ILogger<ZaptecRestDriver> logger)
        : this(logger, new HttpClient(), ownsHttpClient: true)
    {
    }

    internal ZaptecRestDriver(ILogger<ZaptecRestDriver> logger, HttpClient httpClient, bool ownsHttpClient = false)
    {
        _logger = logger;
        _http = httpClient;
        _ownsHttpClient = ownsHttpClient;
    }

    public string DriverId => "zaptec-rest";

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
    /// Expected Extra keys: "AccessToken" (Bearer token), "ChargerId" (Zaptec charger GUID).
    /// </summary>
    public Task<bool> ConnectAsync(ChargerConnectionConfig config, CancellationToken ct = default)
    {
        if (!config.Extra.TryGetValue("ChargerId", out var chargerId) || string.IsNullOrWhiteSpace(chargerId))
        {
            _logger.LogError("ZaptecRestDriver: Missing required Extra key 'ChargerId'");
            return Task.FromResult(false);
        }

        if (!config.Extra.TryGetValue("AccessToken", out var accessToken) || string.IsNullOrWhiteSpace(accessToken))
        {
            _logger.LogError("ZaptecRestDriver: Missing required Extra key 'AccessToken'");
            return Task.FromResult(false);
        }

        _chargerId = chargerId;

        var baseUrl = string.IsNullOrWhiteSpace(config.Address)
            ? "https://api.zaptec.com/api/"
            : config.Address.TrimEnd('/') + "/";

        _http.BaseAddress = new Uri(baseUrl);
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        _http.DefaultRequestHeaders.Accept.Clear();
        _http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        _connected = true;
        _logger.LogInformation("Zaptec REST driver initialized for charger {ChargerId} at {BaseUrl}",
            _chargerId, baseUrl);
        return Task.FromResult(true);
    }

    /// <summary>
    /// Poll GET /chargers/{id} and map to a unified ChargerState.
    /// </summary>
    public async Task<ChargerState> GetStateAsync(CancellationToken ct = default)
    {
        EnsureConnected();

        try
        {
            var response = await _http.GetAsync($"chargers/{_chargerId}", ct);
            response.EnsureSuccessStatusCode();

            var dto = await response.Content.ReadFromJsonAsync<ZaptecChargerResponse>(JsonOptions, ct);
            if (dto is null)
            {
                _logger.LogWarning("Zaptec: Null response from GET /chargers/{Id}", _chargerId);
                return OfflineState();
            }

            _logger.LogDebug(
                "Zaptec: Raw operatingMode={Mode} isOnline={Online} power={Power}kW energy={Energy}kWh",
                dto.OperatingMode, dto.IsOnline, dto.TotalChargePower, dto.TotalChargePowerSession);

            // Derive aggregate current from per-phase readings (use max phase as effective current)
            var currentAmps = Math.Max(dto.CurrentPhase1, Math.Max(dto.CurrentPhase2, dto.CurrentPhase3));

            // Derive representative voltage (average of non-zero phase voltages)
            var voltages = new[] { dto.VoltagePhase1, dto.VoltagePhase2, dto.VoltagePhase3 }
                .Where(v => v > 0f)
                .ToArray();
            var voltageV = voltages.Length > 0 ? voltages.Average() : 0f;

            return new ChargerState
            {
                Status = MapZaptecStatus(dto.OperatingMode, dto.IsOnline),
                CurrentAmps = currentAmps,
                MaxAllowedAmps = 0f,                            // Not returned by /chargers/{id}
                PowerWatts = dto.TotalChargePower * 1000f,      // API returns kW
                EnergyWh = dto.TotalChargePowerSession * 1000f, // API returns kWh
                SocPercent = null,
                VoltageV = voltageV,
                Temperature = 0f,                               // Not exposed by Zaptec cloud API
                FaultCode = 0,
                Timestamp = DateTimeOffset.UtcNow
            };
        }
        catch (HttpRequestException ex)
        {
            _logger.LogError(ex, "Zaptec: HTTP error polling charger {Id}", _chargerId);
            return OfflineState();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Zaptec: Unexpected error polling charger {Id}", _chargerId);
            return OfflineState();
        }
    }

    /// <summary>
    /// Send command 503 (SetMaxCurrent) via POST /chargers/{id}/sendCommand/503.
    /// Body: {"availableCurrent": N}
    /// </summary>
    public async Task<bool> SetMaxCurrentAsync(int amps, CancellationToken ct = default)
    {
        EnsureConnected();

        var clamped = Math.Clamp(amps, Capabilities.MinCurrentA, Capabilities.MaxCurrentA);
        if (clamped != amps)
        {
            _logger.LogWarning("Zaptec: SetMaxCurrent clamped from {Requested}A to {Clamped}A",
                amps, clamped);
        }

        try
        {
            var payload = new { availableCurrent = clamped };
            var response = await _http.PostAsJsonAsync(
                $"chargers/{_chargerId}/sendCommand/{CommandSetMaxCurrent}", payload, JsonOptions, ct);
            response.EnsureSuccessStatusCode();

            _logger.LogInformation("Zaptec: Set max current to {Amps}A for charger {Id}", clamped, _chargerId);
            return true;
        }
        catch (HttpRequestException ex)
        {
            _logger.LogError(ex, "Zaptec: Failed to set max current for charger {Id}", _chargerId);
            return false;
        }
    }

    /// <summary>
    /// Pause charging via command 502 (StopCharging).
    /// Zaptec does not have a dedicated "pause" -- StopCharging is the closest equivalent.
    /// </summary>
    public async Task<bool> PauseAsync(CancellationToken ct = default)
    {
        EnsureConnected();

        var result = await SendCommandAsync(CommandStop, ct);
        if (result)
            _logger.LogInformation("Zaptec: Paused (StopCharging) charger {Id}", _chargerId);
        return result;
    }

    /// <summary>
    /// Resume charging via command 501 (Resume).
    /// </summary>
    public async Task<bool> ResumeAsync(CancellationToken ct = default)
    {
        EnsureConnected();

        var result = await SendCommandAsync(CommandResume, ct);
        if (result)
            _logger.LogInformation("Zaptec: Resumed charger {Id}", _chargerId);
        return result;
    }

    /// <summary>
    /// Emergency stop -- send StopCharging command immediately.
    /// </summary>
    public async Task<bool> EmergencyStopAsync(CancellationToken ct = default)
    {
        EnsureConnected();

        _logger.LogWarning("Zaptec: Emergency stop requested for charger {Id}", _chargerId);
        return await SendCommandAsync(CommandStop, ct);
    }

    /// <summary>
    /// Reboot the charger via command 504 (Restart).
    /// </summary>
    public async Task<bool> RebootAsync(CancellationToken ct = default)
    {
        EnsureConnected();

        _logger.LogWarning("Zaptec: Reboot requested for charger {Id}", _chargerId);
        return await SendCommandAsync(CommandRestart, ct);
    }

    public ValueTask DisposeAsync()
    {
        _connected = false;
        if (_ownsHttpClient)
            _http.Dispose();
        return ValueTask.CompletedTask;
    }

    // --- Private helpers ---

    private async Task<bool> SendCommandAsync(int commandId, CancellationToken ct)
    {
        try
        {
            var response = await _http.PostAsync(
                $"chargers/{_chargerId}/sendCommand/{commandId}", null, ct);
            response.EnsureSuccessStatusCode();
            return true;
        }
        catch (HttpRequestException ex)
        {
            _logger.LogError(ex, "Zaptec: Command {CommandId} failed for charger {Id}", commandId, _chargerId);
            return false;
        }
    }

    private static ChargerStatus MapZaptecStatus(int operatingMode, bool isOnline)
    {
        if (!isOnline)
            return ChargerStatus.Offline;

        return operatingMode switch
        {
            1 => ChargerStatus.Offline,      // Unknown
            2 => ChargerStatus.Available,    // Disconnected (cable not plugged in)
            3 => ChargerStatus.Available,    // Connected_Requesting (vehicle connected, not yet authorised/charging)
            4 => ChargerStatus.Charging,     // Connected_Charging
            5 => ChargerStatus.Finishing,    // Connected_Finished (session complete, cable still connected)
            _ => ChargerStatus.Offline
        };
    }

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

/// <summary>Response from GET /chargers/{id}.</summary>
internal sealed class ZaptecChargerResponse
{
    /// <summary>
    /// Zaptec operating mode.
    /// 1=Unknown, 2=Disconnected, 3=Connected_Requesting, 4=Connected_Charging, 5=Connected_Finished.
    /// </summary>
    [JsonPropertyName("OperatingMode")]
    public int OperatingMode { get; init; }

    /// <summary>Whether the charger is online and reachable.</summary>
    [JsonPropertyName("IsOnline")]
    public bool IsOnline { get; init; }

    /// <summary>Phase 1 current in amperes.</summary>
    [JsonPropertyName("CurrentPhase1")]
    public float CurrentPhase1 { get; init; }

    /// <summary>Phase 2 current in amperes.</summary>
    [JsonPropertyName("CurrentPhase2")]
    public float CurrentPhase2 { get; init; }

    /// <summary>Phase 3 current in amperes.</summary>
    [JsonPropertyName("CurrentPhase3")]
    public float CurrentPhase3 { get; init; }

    /// <summary>Phase 1 voltage in volts.</summary>
    [JsonPropertyName("VoltagePhase1")]
    public float VoltagePhase1 { get; init; }

    /// <summary>Phase 2 voltage in volts.</summary>
    [JsonPropertyName("VoltagePhase2")]
    public float VoltagePhase2 { get; init; }

    /// <summary>Phase 3 voltage in volts.</summary>
    [JsonPropertyName("VoltagePhase3")]
    public float VoltagePhase3 { get; init; }

    /// <summary>Total active charge power in kW.</summary>
    [JsonPropertyName("TotalChargePower")]
    public float TotalChargePower { get; init; }

    /// <summary>Total energy delivered in the current session, in kWh.</summary>
    [JsonPropertyName("TotalChargePowerSession")]
    public float TotalChargePowerSession { get; init; }

    /// <summary>Zaptec charger GUID.</summary>
    [JsonPropertyName("ChargerId")]
    public string? ChargerId { get; init; }

    /// <summary>Device ID (serial number).</summary>
    [JsonPropertyName("DeviceId")]
    public string? DeviceId { get; init; }

    /// <summary>Human-readable charger name.</summary>
    [JsonPropertyName("Name")]
    public string? Name { get; init; }
}
