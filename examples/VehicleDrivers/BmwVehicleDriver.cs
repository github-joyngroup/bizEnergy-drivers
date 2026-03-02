using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using BizEnergy.Driver.Sdk.Hardware;
using Microsoft.Extensions.Logging;

namespace BizEnergy.Driver.Examples.Vehicles;

/// <summary>
/// REST API driver for BMW and MINI vehicles using the BMW ConnectedDrive API (cocoapi).
/// Supports state polling, charging state, location, wake-up via climate-now remote command.
/// Auth: Bearer token from Extra["AccessToken"].
/// Region: Extra["Region"] (default "row").
/// Base URL: configurable via Extra["BaseUrl"], default https://cocoapi.bmwgroup.com/eadrax-vcs/v5/.
/// </summary>
public sealed class BmwVehicleDriver : IVehicleDriver
{
    private readonly ILogger<BmwVehicleDriver> _logger;
    private readonly HttpClient _http;
    private readonly bool _ownsHttpClient;

    private string _vin = "";
    private string _region = "row";
    private bool _connected;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    // BMW chargingStatus values that map to active charging
    private static readonly HashSet<string> ChargingActiveStatuses = new(StringComparer.OrdinalIgnoreCase)
    {
        "CHARGING"
    };

    // BMW chargingStatus values that indicate the charger is connected but not actively charging
    private static readonly HashSet<string> PluggedInStatuses = new(StringComparer.OrdinalIgnoreCase)
    {
        "WAITING_FOR_CHARGING",
        "PLUGGED_IN",
        "TARGET_REACHED",
        "FULLY_CHARGED",
        "COMPLETE"
    };

    public BmwVehicleDriver(ILogger<BmwVehicleDriver> logger)
        : this(logger, new HttpClient(), ownsHttpClient: true)
    {
    }

    internal BmwVehicleDriver(ILogger<BmwVehicleDriver> logger, HttpClient httpClient, bool ownsHttpClient = false)
    {
        _logger = logger;
        _http = httpClient;
        _ownsHttpClient = ownsHttpClient;
    }

    public string DriverType => "bmw-connected-drive";

    public VehicleDriverCapabilities Capabilities => new()
    {
        SupportsLocation = true,
        SupportsChargeState = true,
        SupportsClimate = true,
        SupportsCommands = true,
        SupportsStreaming = false
    };

    /// <summary>
    /// Configure the driver. Required Extra keys: "AccessToken".
    /// Optional Extra keys: "Region" (default "row"), "BaseUrl".
    /// </summary>
    public Task<bool> ConnectAsync(VehicleConnectionConfig config, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(config.Vin))
        {
            _logger.LogError("BmwVehicleDriver: VIN is required");
            return Task.FromResult(false);
        }

        if (!config.Extra.TryGetValue("AccessToken", out var accessToken) || string.IsNullOrWhiteSpace(accessToken))
        {
            _logger.LogError("BmwVehicleDriver: Missing required Extra key 'AccessToken'");
            return Task.FromResult(false);
        }

        _vin = config.Vin;

        _region = config.Extra.TryGetValue("Region", out var region) && !string.IsNullOrWhiteSpace(region)
            ? region
            : "row";

        var baseUrl = config.Extra.TryGetValue("BaseUrl", out var customBase) && !string.IsNullOrWhiteSpace(customBase)
            ? customBase.TrimEnd('/') + "/"
            : "https://cocoapi.bmwgroup.com/eadrax-vcs/v5/";

        _http.BaseAddress = new Uri(baseUrl);
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        _http.DefaultRequestHeaders.Accept.Clear();
        _http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        // BMW ConnectedDrive requires x-user-agent header
        _http.DefaultRequestHeaders.Remove("x-user-agent");
        _http.DefaultRequestHeaders.TryAddWithoutValidation("x-user-agent", $"android(v1.7.0);bmw;{_region}");

        _connected = true;
        _logger.LogInformation("BmwVehicleDriver initialized for VIN {Vin}, region={Region}, baseUrl={BaseUrl}",
            _vin, _region, baseUrl);
        return Task.FromResult(true);
    }

    /// <summary>
    /// Poll GET /vehicles/{vin}/state and return a unified VehicleState.
    /// </summary>
    public async Task<VehicleState> GetStateAsync(CancellationToken ct = default)
    {
        EnsureConnected();

        try
        {
            var dto = await FetchVehicleStateAsync(ct);
            if (dto is null)
                return OfflineState();

            var charging = dto.State?.ElectricChargingState;
            var doors = dto.State?.DoorsState;
            var climate = dto.State?.ClimateControlState;

            var chargingStatus = charging?.ChargingStatus ?? "UNKNOWN";
            var isCharging = ChargingActiveStatuses.Contains(chargingStatus);
            var isPluggedIn = isCharging || PluggedInStatuses.Contains(chargingStatus);

            return new VehicleState
            {
                Vin = _vin,
                Status = MapChargingStatusToVehicleStatus(chargingStatus),
                BatteryLevelPct = charging?.ChargingLevelPercent,
                BatteryRangeKm = charging?.Range,
                ChargingState = chargingStatus,
                ChargeRateKw = null,           // ConnectedDrive state endpoint does not expose charge rate
                ChargeLimitPct = charging?.ChargingTarget,
                MinutesToFullCharge = charging?.RemainingChargingMinutes,
                OdometerKm = dto.State?.CurrentMileage,
                IsLocked = MapLockState(doors?.CombinedSecurityState),
                FirmwareVersion = null,
                InsideTempC = null,
                OutsideTempC = null,
                LastSeen = DateTimeOffset.UtcNow
            };
        }
        catch (HttpRequestException ex)
        {
            _logger.LogError(ex, "BmwVehicleDriver: HTTP error polling state for VIN {Vin}", _vin);
            return OfflineState();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "BmwVehicleDriver: Unexpected error polling state for VIN {Vin}", _vin);
            return OfflineState();
        }
    }

    /// <summary>
    /// Poll GET /vehicles/{vin}/state and extract charging state.
    /// </summary>
    public async Task<VehicleChargingState> GetChargingStateAsync(CancellationToken ct = default)
    {
        EnsureConnected();

        try
        {
            var dto = await FetchVehicleStateAsync(ct);
            if (dto is null)
                return EmptyChargingState();

            var charging = dto.State?.ElectricChargingState;
            var chargingStatus = charging?.ChargingStatus ?? "UNKNOWN";
            var isPluggedIn = PluggedInStatuses.Contains(chargingStatus)
                              || ChargingActiveStatuses.Contains(chargingStatus);

            return new VehicleChargingState
            {
                State = chargingStatus,
                BatteryLevelPct = charging?.ChargingLevelPercent ?? 0,
                ChargeRateKw = null,           // Not provided by ConnectedDrive state endpoint
                ChargerVoltage = null,
                ChargerAmps = null,
                ChargeLimitPct = charging?.ChargingTarget ?? 100,
                MinutesToFullCharge = charging?.RemainingChargingMinutes,
                ChargePortOpen = isPluggedIn,
                EnergyAddedKwh = null
            };
        }
        catch (HttpRequestException ex)
        {
            _logger.LogError(ex, "BmwVehicleDriver: HTTP error polling charging state for VIN {Vin}", _vin);
            return EmptyChargingState();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "BmwVehicleDriver: Unexpected error polling charging state for VIN {Vin}", _vin);
            return EmptyChargingState();
        }
    }

    /// <summary>
    /// Poll GET /vehicles/{vin}/state and extract location coordinates.
    /// Returns null when location data is absent or unavailable.
    /// </summary>
    public async Task<VehicleLocationState?> GetLocationAsync(CancellationToken ct = default)
    {
        EnsureConnected();

        try
        {
            var dto = await FetchVehicleStateAsync(ct);
            var coords = dto?.State?.Location?.Coordinates;
            if (coords is null)
            {
                _logger.LogDebug("BmwVehicleDriver: No location data in state for VIN {Vin}", _vin);
                return null;
            }

            return new VehicleLocationState
            {
                Latitude = coords.Latitude,
                Longitude = coords.Longitude,
                SpeedKmh = null,
                Heading = dto!.State!.Location!.Heading,
                Timestamp = DateTimeOffset.UtcNow
            };
        }
        catch (HttpRequestException ex)
        {
            _logger.LogError(ex, "BmwVehicleDriver: HTTP error polling location for VIN {Vin}", _vin);
            return null;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "BmwVehicleDriver: Unexpected error polling location for VIN {Vin}", _vin);
            return null;
        }
    }

    /// <summary>
    /// Check vehicle connectivity by attempting a state poll.
    /// Returns true if the API responds with valid data.
    /// </summary>
    public async Task<bool> IsOnlineAsync(CancellationToken ct = default)
    {
        EnsureConnected();

        try
        {
            var dto = await FetchVehicleStateAsync(ct);
            return dto is not null;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "BmwVehicleDriver: IsOnline check failed for VIN {Vin}", _vin);
            return false;
        }
    }

    /// <summary>
    /// Wake the vehicle up by triggering a climate-now remote command.
    /// POST /vehicles/{vin}/remote-commands/climate-now
    /// </summary>
    public async Task<bool> WakeUpAsync(CancellationToken ct = default)
    {
        EnsureConnected();

        try
        {
            _logger.LogInformation("BmwVehicleDriver: Sending climate-now wake command for VIN {Vin}", _vin);
            var response = await _http.PostAsync(
                $"vehicles/{_vin}/remote-commands/climate-now",
                content: null,
                ct);
            response.EnsureSuccessStatusCode();

            _logger.LogInformation("BmwVehicleDriver: Wake-up command accepted for VIN {Vin}", _vin);
            return true;
        }
        catch (HttpRequestException ex)
        {
            _logger.LogError(ex, "BmwVehicleDriver: Wake-up command failed for VIN {Vin}", _vin);
            return false;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "BmwVehicleDriver: Unexpected error during wake-up for VIN {Vin}", _vin);
            return false;
        }
    }

    public ValueTask DisposeAsync()
    {
        _connected = false;
        if (_ownsHttpClient)
            _http.Dispose();
        return ValueTask.CompletedTask;
    }

    // --- Private helpers ---

    /// <summary>
    /// Shared HTTP call: GET /vehicles/{vin}/state — returns null on any error.
    /// </summary>
    private async Task<BmwVehicleStateResponse?> FetchVehicleStateAsync(CancellationToken ct)
    {
        var response = await _http.GetAsync($"vehicles/{_vin}/state", ct);
        if (!response.IsSuccessStatusCode)
        {
            _logger.LogWarning("BmwVehicleDriver: GET /vehicles/{Vin}/state returned {Status}",
                _vin, (int)response.StatusCode);
            return null;
        }

        var dto = await response.Content.ReadFromJsonAsync<BmwVehicleStateResponse>(JsonOptions, ct);
        if (dto is null)
        {
            _logger.LogWarning("BmwVehicleDriver: Null JSON body from GET /vehicles/{Vin}/state", _vin);
        }
        return dto;
    }

    private static string MapChargingStatusToVehicleStatus(string chargingStatus) => chargingStatus switch
    {
        "CHARGING" => "charging",
        "WAITING_FOR_CHARGING" => "plugged_in",
        "PLUGGED_IN" => "plugged_in",
        "NOT_CHARGING" => "online",
        "COMPLETE" => "plugged_in",
        "FULLY_CHARGED" => "plugged_in",
        "TARGET_REACHED" => "plugged_in",
        "ERROR" => "faulted",
        "INVALID" => "offline",
        _ => "online"
    };

    private static bool? MapLockState(string? combinedSecurityState) => combinedSecurityState switch
    {
        "LOCKED" => true,
        "SECURED" => true,
        "UNLOCKED" => false,
        "OPEN" => false,
        _ => null
    };

    private static VehicleState OfflineState() => new()
    {
        Status = "offline",
        LastSeen = DateTimeOffset.UtcNow
    };

    private static VehicleChargingState EmptyChargingState() => new()
    {
        State = "UNKNOWN",
        BatteryLevelPct = 0,
        ChargeLimitPct = 0,
        ChargePortOpen = false
    };

    private void EnsureConnected()
    {
        if (!_connected)
            throw new InvalidOperationException("BmwVehicleDriver not connected. Call ConnectAsync first.");
    }
}

// --- Internal response DTOs ---

/// <summary>Top-level response from GET /vehicles/{vin}/state.</summary>
internal sealed class BmwVehicleStateResponse
{
    [JsonPropertyName("state")]
    public BmwVehicleStateBody? State { get; init; }
}

/// <summary>The "state" object inside the vehicle state response.</summary>
internal sealed class BmwVehicleStateBody
{
    /// <summary>Electric charging state sub-object.</summary>
    [JsonPropertyName("electricChargingState")]
    public BmwElectricChargingState? ElectricChargingState { get; init; }

    /// <summary>Location sub-object.</summary>
    [JsonPropertyName("location")]
    public BmwLocationState? Location { get; init; }

    /// <summary>Total odometer reading in kilometres.</summary>
    [JsonPropertyName("currentMileage")]
    public double? CurrentMileage { get; init; }

    /// <summary>Climate control state sub-object.</summary>
    [JsonPropertyName("climateControlState")]
    public BmwClimateControlState? ClimateControlState { get; init; }

    /// <summary>Doors/security state sub-object.</summary>
    [JsonPropertyName("doorsState")]
    public BmwDoorsState? DoorsState { get; init; }
}

/// <summary>BMW electricChargingState block.</summary>
internal sealed class BmwElectricChargingState
{
    /// <summary>
    /// Charging status string.
    /// Values: CHARGING, WAITING_FOR_CHARGING, NOT_CHARGING, PLUGGED_IN, ERROR, COMPLETE,
    ///         FULLY_CHARGED, INVALID, TARGET_REACHED.
    /// </summary>
    [JsonPropertyName("chargingStatus")]
    public string? ChargingStatus { get; init; }

    /// <summary>State of charge as a percentage (0-100).</summary>
    [JsonPropertyName("chargingLevelPercent")]
    public double? ChargingLevelPercent { get; init; }

    /// <summary>Remaining electric range in kilometres.</summary>
    [JsonPropertyName("range")]
    public double? Range { get; init; }

    /// <summary>Configured charge target percentage (0-100).</summary>
    [JsonPropertyName("chargingTarget")]
    public int? ChargingTarget { get; init; }

    /// <summary>Estimated minutes until charge target is reached.</summary>
    [JsonPropertyName("remainingChargingMinutes")]
    public int? RemainingChargingMinutes { get; init; }

    /// <summary>True when a charger cable is connected to the vehicle.</summary>
    [JsonPropertyName("isChargerConnected")]
    public bool? IsChargerConnected { get; init; }
}

/// <summary>BMW location block.</summary>
internal sealed class BmwLocationState
{
    /// <summary>Coordinates sub-object with latitude/longitude.</summary>
    [JsonPropertyName("coordinates")]
    public BmwCoordinates? Coordinates { get; init; }

    /// <summary>Compass heading in degrees (0-359).</summary>
    [JsonPropertyName("heading")]
    public int? Heading { get; init; }
}

/// <summary>Latitude/longitude pair.</summary>
internal sealed class BmwCoordinates
{
    [JsonPropertyName("latitude")]
    public double Latitude { get; init; }

    [JsonPropertyName("longitude")]
    public double Longitude { get; init; }
}

/// <summary>BMW climate control state block.</summary>
internal sealed class BmwClimateControlState
{
    /// <summary>Activity status, e.g. "STANDBY", "COOLING", "HEATING", "VENTILATION".</summary>
    [JsonPropertyName("activity")]
    public string? Activity { get; init; }
}

/// <summary>BMW doors/security state block.</summary>
internal sealed class BmwDoorsState
{
    /// <summary>
    /// Combined security state string.
    /// Values include: "LOCKED", "SECURED", "UNLOCKED", "OPEN".
    /// </summary>
    [JsonPropertyName("combinedSecurityState")]
    public string? CombinedSecurityState { get; init; }
}
