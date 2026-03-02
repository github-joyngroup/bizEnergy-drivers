using BizEnergy.Driver.Sdk.Hardware;
using Microsoft.Extensions.Logging;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace BizEnergy.Driver.Examples.Chargers;

/// <summary>
/// OpenEVSE REST driver for OpenEVSE-compatible charge controllers.
/// Communicates via the local HTTP REST API (no TLS, LAN only).
/// MQTT support for real-time updates is reserved for a future extension.
/// </summary>
public sealed class OpenEvseRestDriver : IChargerDriver
{
    private readonly ILogger<OpenEvseRestDriver> _logger;
    private readonly HttpClient _http;

    private string _address = "";
    private bool _connected;
    private OpenEvseInternalState _state = new();

    // Max current reported by /config (service setting)
    private int _configMaxAmps = 32;

    public OpenEvseRestDriver(ILogger<OpenEvseRestDriver> logger)
        : this(logger, new HttpClient())
    {
    }

    internal OpenEvseRestDriver(ILogger<OpenEvseRestDriver> logger, HttpClient http)
    {
        _logger = logger;
        _http = http;
    }

    public string DriverId => "openevse-rest";

    public ChargerCapabilities Capabilities => new()
    {
        SupportsSoC = false,
        SupportsScheduling = false,
        SupportsReboot = true,
        SupportsEmergencyStop = true,
        SupportsPhaseSwitching = false,
        MaxPhases = 1,
        MaxCurrentA = _configMaxAmps,
        MinCurrentA = 6
    };

    // -------------------------------------------------------------------------
    // Connect
    // -------------------------------------------------------------------------

    public async Task<bool> ConnectAsync(ChargerConnectionConfig config, CancellationToken ct = default)
    {
        _address = config.Address.TrimEnd('/');
        _http.BaseAddress = new Uri($"http://{_address}/");
        _http.Timeout = TimeSpan.FromSeconds(10);

        // Optional basic auth
        if (config.Extra.TryGetValue("Username", out var username) &&
            config.Extra.TryGetValue("Password", out var password))
        {
            var credentials = Convert.ToBase64String(
                System.Text.Encoding.ASCII.GetBytes($"{username}:{password}"));
            _http.DefaultRequestHeaders.Authorization =
                new AuthenticationHeaderValue("Basic", credentials);
        }

        try
        {
            // Fetch config to determine max current rating
            var cfg = await _http.GetFromJsonAsync<OpenEvseConfigResponse>("/config", ct);
            if (cfg is not null && cfg.Service > 0)
                _configMaxAmps = cfg.Service;

            // Fetch initial status
            var status = await _http.GetFromJsonAsync<OpenEvseStatusResponse>("/status", ct);
            if (status is not null)
                ApplyStatusResponse(status);

            _connected = true;
            _logger.LogInformation(
                "OpenEVSE REST driver connected to {Address} (maxAmps={Max}A, state={State})",
                _address, _configMaxAmps, _state.RawState);
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "OpenEVSE REST driver failed to connect to {Address}", _address);
            return false;
        }
    }

    // -------------------------------------------------------------------------
    // GetState
    // -------------------------------------------------------------------------

    public async Task<ChargerState> GetStateAsync(CancellationToken ct = default)
    {
        EnsureConnected();

        try
        {
            var response = await _http.GetFromJsonAsync<OpenEvseStatusResponse>("/status", ct);
            if (response is not null)
                ApplyStatusResponse(response);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "OpenEVSE: /status poll failed for {Address}", _address);
            // Return last known state rather than throwing
        }

        return new ChargerState
        {
            Status = MapOpenEvseState(_state.RawState),
            CurrentAmps = _state.CurrentAmps,
            MaxAllowedAmps = _state.MaxAllowedAmps,
            PowerWatts = _state.CurrentAmps * _state.VoltageV,
            EnergyWh = _state.EnergyWh,
            SocPercent = null, // Not supported
            VoltageV = _state.VoltageV,
            Temperature = _state.Temperature,
            FaultCode = _state.RawState == OpenEvseState.Error ? 1 : 0,
            Timestamp = _state.LastUpdate
        };
    }

    // -------------------------------------------------------------------------
    // SetMaxCurrent
    // -------------------------------------------------------------------------

    public async Task<bool> SetMaxCurrentAsync(int amps, CancellationToken ct = default)
    {
        EnsureConnected();

        try
        {
            var payload = new OpenEvseOverrideRequest
            {
                State = "active",
                ChargeCurrent = amps,
                MaxCurrent = amps
            };

            var response = await _http.PostAsJsonAsync("/override", payload, ct);
            if (response.IsSuccessStatusCode)
            {
                _state = _state with { MaxAllowedAmps = amps };
                _logger.LogInformation(
                    "OpenEVSE: SetMaxCurrent={Amps}A for {Address}", amps, _address);
                return true;
            }

            _logger.LogWarning(
                "OpenEVSE: SetMaxCurrent failed HTTP {StatusCode} for {Address}",
                (int)response.StatusCode, _address);
            return false;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "OpenEVSE: SetMaxCurrentAsync error for {Address}", _address);
            return false;
        }
    }

    // -------------------------------------------------------------------------
    // Pause / Resume / EmergencyStop
    // -------------------------------------------------------------------------

    public async Task<bool> PauseAsync(CancellationToken ct = default)
    {
        EnsureConnected();

        try
        {
            var payload = new OpenEvseOverrideRequest { State = "disabled" };
            var response = await _http.PostAsJsonAsync("/override", payload, ct);
            if (response.IsSuccessStatusCode)
            {
                _logger.LogInformation("OpenEVSE: Paused {Address}", _address);
                return true;
            }

            _logger.LogWarning(
                "OpenEVSE: PauseAsync failed HTTP {StatusCode} for {Address}",
                (int)response.StatusCode, _address);
            return false;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "OpenEVSE: PauseAsync error for {Address}", _address);
            return false;
        }
    }

    public async Task<bool> ResumeAsync(CancellationToken ct = default)
    {
        EnsureConnected();

        try
        {
            // DELETE /override clears any manual override, returning to schedule/automatic
            var response = await _http.DeleteAsync("/override", ct);
            if (response.IsSuccessStatusCode)
            {
                _logger.LogInformation("OpenEVSE: Resumed (cleared override) for {Address}", _address);
                return true;
            }

            // If no override was set, fall back to explicitly enabling
            var payload = new OpenEvseOverrideRequest { State = "active" };
            var postResponse = await _http.PostAsJsonAsync("/override", payload, ct);
            if (postResponse.IsSuccessStatusCode)
            {
                _logger.LogInformation("OpenEVSE: Resumed (active override) for {Address}", _address);
                return true;
            }

            _logger.LogWarning(
                "OpenEVSE: ResumeAsync failed HTTP {StatusCode} for {Address}",
                (int)postResponse.StatusCode, _address);
            return false;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "OpenEVSE: ResumeAsync error for {Address}", _address);
            return false;
        }
    }

    public async Task<bool> EmergencyStopAsync(CancellationToken ct = default)
    {
        EnsureConnected();
        _logger.LogWarning("OpenEVSE: Emergency stop for {Address}", _address);

        try
        {
            // Disable immediately via override
            var payload = new OpenEvseOverrideRequest { State = "disabled", ChargeCurrent = 0 };
            var response = await _http.PostAsJsonAsync("/override", payload, ct);
            if (response.IsSuccessStatusCode)
            {
                _logger.LogWarning("OpenEVSE: Emergency stop applied for {Address}", _address);
                return true;
            }

            _logger.LogError(
                "OpenEVSE: EmergencyStopAsync failed HTTP {StatusCode} for {Address}",
                (int)response.StatusCode, _address);
            return false;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "OpenEVSE: EmergencyStopAsync error for {Address}", _address);
            return false;
        }
    }

    // -------------------------------------------------------------------------
    // Reboot
    // -------------------------------------------------------------------------

    public async Task<bool> RebootAsync(CancellationToken ct = default)
    {
        EnsureConnected();
        _logger.LogWarning("OpenEVSE: Reboot requested for {Address}", _address);

        try
        {
            var response = await _http.PostAsync("/restart", null, ct);
            if (response.IsSuccessStatusCode)
            {
                _connected = false; // Will reconnect after reboot
                _logger.LogWarning("OpenEVSE: Reboot command accepted for {Address}", _address);
                return true;
            }

            _logger.LogError(
                "OpenEVSE: RebootAsync failed HTTP {StatusCode} for {Address}",
                (int)response.StatusCode, _address);
            return false;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "OpenEVSE: RebootAsync error for {Address}", _address);
            return false;
        }
    }

    // -------------------------------------------------------------------------
    // Dispose
    // -------------------------------------------------------------------------

    public ValueTask DisposeAsync()
    {
        _connected = false;
        _http.Dispose();
        return ValueTask.CompletedTask;
    }

    // -------------------------------------------------------------------------
    // Internal helpers
    // -------------------------------------------------------------------------

    private void ApplyStatusResponse(OpenEvseStatusResponse r)
    {
        _state = _state with
        {
            RawState = (OpenEvseState)r.State,
            CurrentAmps = r.Amp / 1000f,           // OpenEVSE reports mA
            MaxAllowedAmps = r.Pilot,
            VoltageV = r.Voltage > 0 ? r.Voltage : _state.VoltageV,
            EnergyWh = r.Wh,
            Temperature = r.Temp1,
            LastUpdate = DateTimeOffset.UtcNow
        };
    }

    private static ChargerStatus MapOpenEvseState(OpenEvseState state) => state switch
    {
        OpenEvseState.NotConnected => ChargerStatus.Available,
        OpenEvseState.Connected => ChargerStatus.Available,
        OpenEvseState.Charging => ChargerStatus.Charging,
        OpenEvseState.Error => ChargerStatus.Faulted,
        OpenEvseState.Sleeping => ChargerStatus.Paused,
        OpenEvseState.Disabled => ChargerStatus.Paused,
        _ => ChargerStatus.Offline
    };

    private void EnsureConnected()
    {
        if (!_connected)
            throw new InvalidOperationException("Driver not connected. Call ConnectAsync first.");
    }
}

// =============================================================================
// Internal state
// =============================================================================

internal record OpenEvseInternalState
{
    public OpenEvseState RawState { get; init; } = OpenEvseState.NotConnected;
    public float CurrentAmps { get; init; }
    public float MaxAllowedAmps { get; init; }
    public float VoltageV { get; init; } = 230f;
    public float EnergyWh { get; init; }
    public float Temperature { get; init; }
    public DateTimeOffset LastUpdate { get; init; } = DateTimeOffset.UtcNow;
}

/// <summary>
/// Raw state codes returned by OpenEVSE /status endpoint (state field).
/// </summary>
internal enum OpenEvseState
{
    NotConnected = 1,   // No vehicle connected -- Available
    Connected = 2,      // Vehicle connected, not charging -- Available
    Charging = 3,       // Actively charging
    Error = 4,          // Fault / error condition
    Sleeping = 254,     // Sleeping (paused by schedule / override)
    Disabled = 255      // Disabled (manual stop)
}

// =============================================================================
// REST API response DTOs
// =============================================================================

/// <summary>
/// Maps the JSON response from GET /status on an OpenEVSE controller.
/// </summary>
internal sealed class OpenEvseStatusResponse
{
    /// <summary>Current draw in milliamps.</summary>
    [JsonPropertyName("amp")]
    public float Amp { get; init; }

    /// <summary>Pilot current limit in amps.</summary>
    [JsonPropertyName("pilot")]
    public float Pilot { get; init; }

    /// <summary>Mains voltage in volts.</summary>
    [JsonPropertyName("voltage")]
    public float Voltage { get; init; }

    /// <summary>Energy delivered this session in Wh.</summary>
    [JsonPropertyName("wh")]
    public float Wh { get; init; }

    /// <summary>Temperature sensor 1 in degrees Celsius.</summary>
    [JsonPropertyName("temp1")]
    public float Temp1 { get; init; }

    /// <summary>
    /// EVSE state: 1=NotConnected, 2=Connected, 3=Charging, 4=Error,
    /// 254=Sleeping, 255=Disabled.
    /// </summary>
    [JsonPropertyName("state")]
    public int State { get; init; }

    /// <summary>Vehicle connection state: 0=NotConnected, 1=Connected, 2=Charging.</summary>
    [JsonPropertyName("vehicle")]
    public int Vehicle { get; init; }

    /// <summary>Session elapsed time in seconds.</summary>
    [JsonPropertyName("elapsed")]
    public int Elapsed { get; init; }
}

/// <summary>
/// Maps the relevant fields from GET /config on an OpenEVSE controller.
/// </summary>
internal sealed class OpenEvseConfigResponse
{
    /// <summary>Maximum service current in amps (hardware rating).</summary>
    [JsonPropertyName("service")]
    public int Service { get; init; }
}

/// <summary>
/// Request body for POST /override on an OpenEVSE controller.
/// </summary>
internal sealed class OpenEvseOverrideRequest
{
    /// <summary>"active" to enable charging, "disabled" to stop.</summary>
    [JsonPropertyName("state")]
    public string State { get; init; } = "active";

    /// <summary>Target charge current in amps. Omit to use device default.</summary>
    [JsonPropertyName("charge_current")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? ChargeCurrent { get; init; }

    /// <summary>Maximum allowed current in amps. Omit to use device default.</summary>
    [JsonPropertyName("max_current")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? MaxCurrent { get; init; }
}
