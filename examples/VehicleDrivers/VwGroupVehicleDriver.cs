using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using BizEnergy.Driver.Sdk.Hardware;
using Microsoft.Extensions.Logging;

namespace BizEnergy.Driver.Examples.Vehicles;

/// <summary>
/// Vehicle driver for Volkswagen Group vehicles (VW, Audi, Skoda, SEAT) via the WeConnect REST API.
/// Connects to the CARIAD BFF endpoint: https://emea.bff.cariad.digital/ (configurable).
/// Authentication: OAuth2 Bearer token supplied via Extra["AccessToken"].
/// </summary>
public sealed class VwGroupVehicleDriver : IVehicleDriver
{
    private readonly ILogger<VwGroupVehicleDriver> _logger;
    private readonly HttpClient _http;
    private readonly bool _ownsHttpClient;

    private string _vin = "";
    private bool _connected;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        NumberHandling = JsonNumberHandling.AllowReadingFromString
    };

    // Default EMEA base URL — overridable via Extra["BaseUrl"]
    private const string DefaultBaseUrl = "https://emea.bff.cariad.digital/";

    public VwGroupVehicleDriver(ILogger<VwGroupVehicleDriver> logger)
        : this(logger, new HttpClient(), ownsHttpClient: true)
    {
    }

    internal VwGroupVehicleDriver(ILogger<VwGroupVehicleDriver> logger, HttpClient httpClient, bool ownsHttpClient = false)
    {
        _logger = logger;
        _http = httpClient;
        _ownsHttpClient = ownsHttpClient;
    }

    /// <inheritdoc />
    public string DriverType => "vw-group-weconnect";

    /// <inheritdoc />
    public VehicleDriverCapabilities Capabilities => new()
    {
        SupportsLocation = true,
        SupportsChargeState = true,
        SupportsClimate = true,
        SupportsCommands = true,
        SupportsStreaming = false   // WeConnect is poll-based; no streaming endpoint
    };

    /// <summary>
    /// Configure the driver from the connection config.
    /// Required Extra keys: "AccessToken" (OAuth2 Bearer token).
    /// Optional Extra keys: "BaseUrl" (defaults to EMEA CARIAD BFF).
    /// </summary>
    public Task<bool> ConnectAsync(VehicleConnectionConfig config, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(config.Vin))
        {
            _logger.LogError("VwGroupVehicleDriver: VIN is required");
            return Task.FromResult(false);
        }

        if (!config.Extra.TryGetValue("AccessToken", out var accessToken) || string.IsNullOrWhiteSpace(accessToken))
        {
            _logger.LogError("VwGroupVehicleDriver: Missing required Extra key 'AccessToken'");
            return Task.FromResult(false);
        }

        _vin = config.Vin;

        var baseUrl = config.Extra.TryGetValue("BaseUrl", out var customUrl) && !string.IsNullOrWhiteSpace(customUrl)
            ? customUrl.TrimEnd('/') + "/"
            : DefaultBaseUrl;

        _http.BaseAddress = new Uri(baseUrl);
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        _http.DefaultRequestHeaders.Accept.Clear();
        _http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        _connected = true;
        _logger.LogInformation("VW Group WeConnect driver initialized for VIN {Vin} at {BaseUrl}", _vin, baseUrl);
        return Task.FromResult(true);
    }

    /// <summary>
    /// Fetch the combined vehicle state from selectivestatus endpoint.
    /// Polls: charging (battery + charging status), climatisation, measurements (odometer).
    /// </summary>
    public async Task<VehicleState> GetStateAsync(CancellationToken ct = default)
    {
        EnsureConnected();

        try
        {
            var url = $"vehicle/v1/vehicles/{_vin}/selectivestatus" +
                      "?jobs=charging,chargingProfiles,climatisation,fuelStatus,vehicleHealthWarnings,measurements";

            var response = await _http.GetAsync(url, ct);
            response.EnsureSuccessStatusCode();

            var dto = await response.Content.ReadFromJsonAsync<VwSelectiveStatusResponse>(JsonOptions, ct);
            if (dto is null)
            {
                _logger.LogWarning("VW Group: Null response from selectivestatus for VIN {Vin}", _vin);
                return OfflineState();
            }

            var batteryStatus = dto.Charging?.BatteryStatus;
            var chargingStatus = dto.Charging?.ChargingStatus;
            var climatisationStatus = dto.Climatisation?.ClimatisationStatus;
            var odometerStatus = dto.Measurements?.OdometerStatus;

            var rawChargingState = chargingStatus?.ChargingState;
            var mappedChargingState = MapChargingState(rawChargingState);

            _logger.LogDebug(
                "VW Group: VIN={Vin} SoC={SoC}% Range={Range}km ChargingState={State} Power={Power}kW",
                _vin,
                batteryStatus?.CurrentSocPct,
                batteryStatus?.CruisingRangeElectricKm,
                rawChargingState,
                chargingStatus?.ChargePowerKw);

            return new VehicleState
            {
                Vin = _vin,
                Status = DeriveVehicleStatus(mappedChargingState, climatisationStatus?.ClimatisationState),
                BatteryLevelPct = batteryStatus?.CurrentSocPct,
                BatteryRangeKm = batteryStatus?.CruisingRangeElectricKm,
                ChargingState = mappedChargingState,
                ChargeRateKw = chargingStatus?.ChargePowerKw,
                ChargeLimitPct = null,   // WeConnect selectivestatus does not expose charge limit in this call
                MinutesToFullCharge = chargingStatus?.RemainingChargingTimeToCompleteMin,
                OdometerKm = odometerStatus?.OdometerKm,
                IsLocked = null,         // Not exposed by WeConnect selectivestatus
                FirmwareVersion = null,  // Not exposed by WeConnect selectivestatus
                InsideTempC = null,      // Not exposed by WeConnect selectivestatus
                OutsideTempC = null,     // Not exposed by WeConnect selectivestatus
                LastSeen = DateTimeOffset.UtcNow
            };
        }
        catch (HttpRequestException ex)
        {
            _logger.LogError(ex, "VW Group: HTTP error fetching state for VIN {Vin}", _vin);
            return OfflineState();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "VW Group: Unexpected error fetching state for VIN {Vin}", _vin);
            return OfflineState();
        }
    }

    /// <summary>
    /// Fetch the charging state for the vehicle. Reuses the selectivestatus endpoint,
    /// scoping to charging data only for a lighter response.
    /// </summary>
    public async Task<VehicleChargingState> GetChargingStateAsync(CancellationToken ct = default)
    {
        EnsureConnected();

        try
        {
            var url = $"vehicle/v1/vehicles/{_vin}/selectivestatus?jobs=charging";

            var response = await _http.GetAsync(url, ct);
            response.EnsureSuccessStatusCode();

            var dto = await response.Content.ReadFromJsonAsync<VwSelectiveStatusResponse>(JsonOptions, ct);
            if (dto?.Charging is null)
            {
                _logger.LogWarning("VW Group: Null charging response for VIN {Vin}", _vin);
                return UnknownChargingState();
            }

            var batteryStatus = dto.Charging.BatteryStatus;
            var chargingStatus = dto.Charging.ChargingStatus;

            return new VehicleChargingState
            {
                State = MapChargingState(chargingStatus?.ChargingState),
                BatteryLevelPct = batteryStatus?.CurrentSocPct ?? 0,
                ChargeRateKw = chargingStatus?.ChargePowerKw,
                ChargerVoltage = null,   // Not reported by WeConnect charging status
                ChargerAmps = null,      // Not reported by WeConnect charging status
                ChargeLimitPct = 100,    // WeConnect does not expose limit in selectivestatus charging job
                MinutesToFullCharge = chargingStatus?.RemainingChargingTimeToCompleteMin,
                ChargePortOpen = IsPortOpen(chargingStatus?.ChargingState),
                EnergyAddedKwh = null    // Not reported by WeConnect selectivestatus
            };
        }
        catch (HttpRequestException ex)
        {
            _logger.LogError(ex, "VW Group: HTTP error fetching charging state for VIN {Vin}", _vin);
            return UnknownChargingState();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "VW Group: Unexpected error fetching charging state for VIN {Vin}", _vin);
            return UnknownChargingState();
        }
    }

    /// <summary>
    /// Fetch the vehicle's last known parking position.
    /// Returns null if parking position is unavailable (e.g. vehicle is moving or position not shared).
    /// </summary>
    public async Task<VehicleLocationState?> GetLocationAsync(CancellationToken ct = default)
    {
        EnsureConnected();

        try
        {
            var url = $"vehicle/v1/vehicles/{_vin}/parkingposition";

            var response = await _http.GetAsync(url, ct);

            // 204 No Content or 404 means no position available (vehicle moving or not shared)
            if (response.StatusCode == System.Net.HttpStatusCode.NoContent ||
                response.StatusCode == System.Net.HttpStatusCode.NotFound)
            {
                _logger.LogDebug("VW Group: No parking position available for VIN {Vin}", _vin);
                return null;
            }

            response.EnsureSuccessStatusCode();

            var dto = await response.Content.ReadFromJsonAsync<VwParkingPositionResponse>(JsonOptions, ct);
            if (dto is null)
            {
                _logger.LogWarning("VW Group: Null parking position response for VIN {Vin}", _vin);
                return null;
            }

            return new VehicleLocationState
            {
                Latitude = dto.Lat,
                Longitude = dto.Lng,
                SpeedKmh = null,     // Parking position does not include speed
                Heading = dto.Heading,
                Timestamp = DateTimeOffset.UtcNow
            };
        }
        catch (HttpRequestException ex)
        {
            _logger.LogError(ex, "VW Group: HTTP error fetching parking position for VIN {Vin}", _vin);
            return null;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "VW Group: Unexpected error fetching parking position for VIN {Vin}", _vin);
            return null;
        }
    }

    /// <summary>
    /// Check whether the vehicle is reachable by attempting to fetch battery status.
    /// Returns true if the API responds with a valid SoC value.
    /// </summary>
    public async Task<bool> IsOnlineAsync(CancellationToken ct = default)
    {
        EnsureConnected();

        try
        {
            var url = $"vehicle/v1/vehicles/{_vin}/selectivestatus?jobs=charging";
            var response = await _http.GetAsync(url, ct);

            if (!response.IsSuccessStatusCode)
            {
                _logger.LogDebug("VW Group: IsOnline check failed (HTTP {Status}) for VIN {Vin}",
                    (int)response.StatusCode, _vin);
                return false;
            }

            var dto = await response.Content.ReadFromJsonAsync<VwSelectiveStatusResponse>(JsonOptions, ct);
            return dto?.Charging?.BatteryStatus is not null;
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "VW Group: IsOnline check threw for VIN {Vin}", _vin);
            return false;
        }
    }

    /// <summary>
    /// Wake up the vehicle by starting the climatisation (lowest-impact remote command available).
    /// WeConnect does not have an explicit wake-up command; starting climatisation forces connectivity.
    /// Returns true if the command was accepted (HTTP 2xx).
    /// </summary>
    public async Task<bool> WakeUpAsync(CancellationToken ct = default)
    {
        EnsureConnected();

        try
        {
            var url = $"vehicle/v1/vehicles/{_vin}/climatisation/start";

            // Empty JSON body — WeConnect climatisation/start requires a POST with no payload
            var response = await _http.PostAsJsonAsync(url, new { }, JsonOptions, ct);
            var success = response.IsSuccessStatusCode;

            if (success)
                _logger.LogInformation("VW Group: Wake-up (climatisation start) sent to VIN {Vin}", _vin);
            else
                _logger.LogWarning("VW Group: Wake-up command rejected (HTTP {Status}) for VIN {Vin}",
                    (int)response.StatusCode, _vin);

            return success;
        }
        catch (HttpRequestException ex)
        {
            _logger.LogError(ex, "VW Group: HTTP error during wake-up for VIN {Vin}", _vin);
            return false;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "VW Group: Unexpected error during wake-up for VIN {Vin}", _vin);
            return false;
        }
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync()
    {
        _connected = false;
        if (_ownsHttpClient)
            _http.Dispose();
        return ValueTask.CompletedTask;
    }

    // --- Private helpers ---

    private void EnsureConnected()
    {
        if (!_connected)
            throw new InvalidOperationException("Driver not connected. Call ConnectAsync first.");
    }

    /// <summary>
    /// Map WeConnect chargingState values to simplified strings.
    /// WeConnect states: "charging", "chargePurposeReachedAndNotConservationCharging",
    /// "notReadyForCharging", "readyForCharging", "conservationCharging".
    /// </summary>
    private static string MapChargingState(string? rawState) => rawState switch
    {
        "charging"                                          => "Charging",
        "conservationCharging"                              => "Charging",
        "chargePurposeReachedAndNotConservationCharging"    => "Complete",
        "readyForCharging"                                  => "Connected",
        "notReadyForCharging"                               => "Disconnected",
        null or ""                                          => "Unknown",
        _                                                   => "Unknown"
    };

    /// <summary>
    /// The charge port is considered open when the vehicle is actively connected
    /// (readyForCharging, charging, conservationCharging, or target reached).
    /// </summary>
    private static bool IsPortOpen(string? rawState) => rawState switch
    {
        "charging"                                          => true,
        "conservationCharging"                              => true,
        "chargePurposeReachedAndNotConservationCharging"    => true,
        "readyForCharging"                                  => true,
        _                                                   => false
    };

    /// <summary>
    /// Derive a human-readable overall vehicle status string from the charging and climatisation states.
    /// </summary>
    private static string DeriveVehicleStatus(string mappedChargingState, string? climatisationState)
    {
        if (!string.IsNullOrEmpty(climatisationState) && climatisationState != "off")
            return "Climatising";

        return mappedChargingState switch
        {
            "Charging"      => "Charging",
            "Complete"      => "Parked",
            "Connected"     => "Parked",
            "Disconnected"  => "Parked",
            _               => "Unknown"
        };
    }

    private VehicleState OfflineState() => new()
    {
        Vin = _vin,
        Status = "Unknown",
        LastSeen = DateTimeOffset.UtcNow
    };

    private static VehicleChargingState UnknownChargingState() => new()
    {
        State = "Unknown",
        BatteryLevelPct = 0,
        ChargeLimitPct = 100,
        ChargePortOpen = false
    };
}

// ============================================================
// Internal response DTOs for WeConnect REST API
// ============================================================

/// <summary>
/// Root response from GET /vehicle/v1/vehicles/{vin}/selectivestatus.
/// Only properties requested via the `jobs` query parameter are populated.
/// </summary>
internal sealed class VwSelectiveStatusResponse
{
    [JsonPropertyName("charging")]
    public VwChargingSection? Charging { get; init; }

    [JsonPropertyName("climatisation")]
    public VwClimatisationSection? Climatisation { get; init; }

    [JsonPropertyName("measurements")]
    public VwMeasurementsSection? Measurements { get; init; }
}

/// <summary>Charging section within selectivestatus response.</summary>
internal sealed class VwChargingSection
{
    [JsonPropertyName("batteryStatus")]
    public VwBatteryStatus? BatteryStatus { get; init; }

    [JsonPropertyName("chargingStatus")]
    public VwChargingStatus? ChargingStatus { get; init; }
}

/// <summary>Battery state reported by the WeConnect charging job.</summary>
internal sealed class VwBatteryStatus
{
    /// <summary>State of charge in percent (0-100).</summary>
    [JsonPropertyName("currentSOC_pct")]
    public double? CurrentSocPct { get; init; }

    /// <summary>Estimated electric cruising range in kilometres.</summary>
    [JsonPropertyName("cruisingRangeElectric_km")]
    public double? CruisingRangeElectricKm { get; init; }
}

/// <summary>Active charging session data reported by the WeConnect charging job.</summary>
internal sealed class VwChargingStatus
{
    /// <summary>
    /// Raw WeConnect charging state.
    /// Known values: "charging", "chargePurposeReachedAndNotConservationCharging",
    /// "notReadyForCharging", "readyForCharging", "conservationCharging".
    /// </summary>
    [JsonPropertyName("chargingState")]
    public string? ChargingState { get; init; }

    /// <summary>Active charge mode (e.g. "manual", "timerBased").</summary>
    [JsonPropertyName("chargeMode")]
    public string? ChargeMode { get; init; }

    /// <summary>Current charge power in kW.</summary>
    [JsonPropertyName("chargePower_kW")]
    public double? ChargePowerKw { get; init; }

    /// <summary>Current charge rate in km/h of range added.</summary>
    [JsonPropertyName("chargeRate_kmph")]
    public double? ChargeRateKmph { get; init; }

    /// <summary>Remaining time to reach charge target in minutes.</summary>
    [JsonPropertyName("remainingChargingTimeToComplete_min")]
    public int? RemainingChargingTimeToCompleteMin { get; init; }
}

/// <summary>Climatisation section within selectivestatus response.</summary>
internal sealed class VwClimatisationSection
{
    [JsonPropertyName("climatisationStatus")]
    public VwClimatisationStatus? ClimatisationStatus { get; init; }
}

/// <summary>Climatisation system state.</summary>
internal sealed class VwClimatisationStatus
{
    /// <summary>Climatisation state (e.g. "cooling", "heating", "ventilation", "off").</summary>
    [JsonPropertyName("climatisationState")]
    public string? ClimatisationState { get; init; }

    /// <summary>Remaining climatisation time in minutes.</summary>
    [JsonPropertyName("remainingClimatisationTime_min")]
    public int? RemainingClimatisationTimeMin { get; init; }
}

/// <summary>Measurements section within selectivestatus response.</summary>
internal sealed class VwMeasurementsSection
{
    [JsonPropertyName("odometerStatus")]
    public VwOdometerStatus? OdometerStatus { get; init; }
}

/// <summary>Odometer reading from the measurements job.</summary>
internal sealed class VwOdometerStatus
{
    /// <summary>Total odometer reading in kilometres.</summary>
    [JsonPropertyName("odometer")]
    public double? OdometerKm { get; init; }
}

/// <summary>
/// Response from GET /vehicle/v1/vehicles/{vin}/parkingposition.
/// Returns the last known GPS coordinates where the vehicle was parked.
/// </summary>
internal sealed class VwParkingPositionResponse
{
    /// <summary>WGS-84 latitude.</summary>
    [JsonPropertyName("lat")]
    public double Lat { get; init; }

    /// <summary>WGS-84 longitude.</summary>
    [JsonPropertyName("lng")]
    public double Lng { get; init; }

    /// <summary>Vehicle heading in degrees (0-359), if available.</summary>
    [JsonPropertyName("heading")]
    public int? Heading { get; init; }
}
