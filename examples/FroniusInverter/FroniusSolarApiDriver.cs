using System.Text.Json;
using System.Text.Json.Serialization;
using BizEnergy.Driver.Sdk.Hardware;
using Microsoft.Extensions.Logging;

namespace BizEnergy.Driver.Examples.Inverters;

/// <summary>
/// Driver for Fronius Symo / Gen24 inverters via the local Solar API v1.
/// Communicates directly with the inverter on the LAN — no Fronius cloud required.
/// Base URL: http://{host}/solar_api/v1/
/// READ-ONLY: queries CommonInverterData and PowerFlowRealtimeData only.
/// </summary>
public sealed class FroniusSolarApiDriver : IInverterDriver
{
    private readonly ILogger<FroniusSolarApiDriver>? _logger;
    private readonly HttpClient _http;
    private readonly bool _ownsHttpClient;

    private string _deviceId = "1";
    private bool _connected;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    // Fronius DeviceStatus.StatusCode meanings:
    //   0-6  = startup / self-test phases
    //   7    = running (producing)
    //   8    = standby
    //   9    = boot loading
    //   10   = error / fault
    private const int StatusCodeRunning = 7;
    private const int StatusCodeStandby = 8;
    private const int StatusCodeError = 10;

    public FroniusSolarApiDriver(ILogger<FroniusSolarApiDriver>? logger = null)
        : this(new HttpClient(), ownsHttpClient: true, logger)
    {
    }

    internal FroniusSolarApiDriver(HttpClient httpClient, bool ownsHttpClient, ILogger<FroniusSolarApiDriver>? logger = null)
    {
        _http = httpClient;
        _ownsHttpClient = ownsHttpClient;
        _logger = logger;
    }

    public string DriverId => "fronius-solar-api";

    /// <summary>
    /// Initialise the driver.
    /// Extra keys supported:
    ///   "DeviceId" — Fronius device ID (default "1")
    /// </summary>
    public Task<bool> ConnectAsync(InverterConnectionConfig config, CancellationToken ct = default)
    {
        var host = config.Host;
        if (string.IsNullOrWhiteSpace(host))
        {
            _logger?.LogError("FroniusSolarApiDriver: Host is required");
            return Task.FromResult(false);
        }

        // Optional DeviceId override (defaults to "1")
        if (config.Extra.TryGetValue("DeviceId", out var deviceId) && !string.IsNullOrWhiteSpace(deviceId))
            _deviceId = deviceId;

        var port = config.Port > 0 ? config.Port : 80;
        var scheme = port == 443 ? "https" : "http";
        var baseUrl = $"{scheme}://{host}:{port}/solar_api/v1/";

        _http.BaseAddress = new Uri(baseUrl);
        _http.Timeout = TimeSpan.FromSeconds(10);

        _connected = true;
        _logger?.LogInformation(
            "FroniusSolarApiDriver: connected to {BaseUrl}, DeviceId={DeviceId}",
            baseUrl, _deviceId);

        return Task.FromResult(true);
    }

    /// <summary>
    /// Reads the current inverter state by polling both PowerFlowRealtimeData
    /// (preferred — gives site-level power flows) and CommonInverterData
    /// (per-device AC measurements: voltage, current, frequency).
    /// Returns an offline state on any HTTP or JSON error.
    /// </summary>
    public async Task<InverterState> ReadStateAsync(CancellationToken ct = default)
    {
        EnsureConnected();

        try
        {
            // 1. Site-level power flow (P_PV, P_Grid, P_Load, P_Akku)
            using var flowDoc = await FetchJsonAsync(
                "GetPowerFlowRealtimeData.fcgi", ct);

            // 2. Per-device AC measurements (IAC, UAC, FAC, DeviceStatus)
            using var inverterDoc = await FetchJsonAsync(
                $"GetInverterRealtimeData.cgi?Scope=Device&DeviceId={_deviceId}&DataCollection=CommonInverterData", ct);

            var site = GetSiteElement(flowDoc);
            var deviceData = GetDeviceDataElement(inverterDoc);
            var statusCode = GetDeviceStatusCode(inverterDoc);

            // --- Power flows (W) ---
            float solarW = GetFloatFromSite(site, "P_PV");
            float gridW = GetFloatFromSite(site, "P_Grid");     // positive = import, negative = export
            float loadW = Math.Abs(GetFloatFromSite(site, "P_Load")); // always positive consumption
            float batteryW = GetFloatFromSite(site, "P_Akku");  // positive = charging, negative = discharging

            // --- AC per-phase measurements from CommonInverterData ---
            // Fronius single-phase reports IAC/UAC; three-phase uses IAC_L1..L3/UAC_L1..L3
            float uacL1 = GetValueFromData(deviceData, "UAC_L1") ?? GetValueFromData(deviceData, "UAC") ?? 0f;
            float uacL2 = GetValueFromData(deviceData, "UAC_L2") ?? 0f;
            float uacL3 = GetValueFromData(deviceData, "UAC_L3") ?? 0f;
            float iacL1 = GetValueFromData(deviceData, "IAC_L1") ?? GetValueFromData(deviceData, "IAC") ?? 0f;
            float iacL2 = GetValueFromData(deviceData, "IAC_L2") ?? 0f;
            float iacL3 = GetValueFromData(deviceData, "IAC_L3") ?? 0f;

            // Per-phase grid power: V * I (approximate, no power factor correction available)
            float gridL1W = uacL1 * iacL1;
            float gridL2W = uacL2 * iacL2;
            float gridL3W = uacL3 * iacL3;

            var status = MapStatusCode(statusCode, solarW, batteryW);

            _logger?.LogDebug(
                "Fronius: status={Status} solar={Solar}W grid={Grid}W load={Load}W battery={Battery}W",
                status, solarW, gridW, loadW, batteryW);

            return new InverterState
            {
                Status = status,
                SolarPowerW = solarW,
                GridPowerW = gridW,
                ConsumptionW = loadW,
                BatteryPowerW = batteryW,
                BatterySocPct = null,       // Not available in Solar API v1 without additional calls
                BatteryVoltage = null,      // Not available in Solar API v1
                GridL1PowerW = gridL1W,
                GridL2PowerW = gridL2W,
                GridL3PowerW = gridL3W,
                GridL1Voltage = uacL1,
                GridL2Voltage = uacL2,
                GridL3Voltage = uacL3,
                GridL1Current = iacL1,
                GridL2Current = iacL2,
                GridL3Current = iacL3,
                Timestamp = DateTimeOffset.UtcNow
            };
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "FroniusSolarApiDriver: ReadStateAsync failed for device {DeviceId}", _deviceId);
            return OfflineState();
        }
    }

    /// <summary>
    /// Reads energy totals and today's values.
    /// Prefers PowerFlowRealtimeData site-level energy (E_Day, E_Year, E_Total) and supplements
    /// with CommonInverterData TOTAL_ENERGY / DAY_ENERGY when site-level data is missing.
    /// Grid import/export breakdowns are not available from Solar API v1 directly — grid total
    /// is reported as GridPowerW sign convention; these fields remain zero.
    /// </summary>
    public async Task<InverterEnergy> ReadEnergyAsync(CancellationToken ct = default)
    {
        EnsureConnected();

        try
        {
            using var flowDoc = await FetchJsonAsync("GetPowerFlowRealtimeData.fcgi", ct);
            using var inverterDoc = await FetchJsonAsync(
                $"GetInverterRealtimeData.cgi?Scope=Device&DeviceId={_deviceId}&DataCollection=CommonInverterData", ct);

            var site = GetSiteElement(flowDoc);
            var deviceData = GetDeviceDataElement(inverterDoc);

            // Site-level energy (Wh from API — convert to kWh)
            float eDayWh = GetFloatFromSite(site, "E_Day");
            float eTotalWh = GetFloatFromSite(site, "E_Total");

            // Fallback to per-device values when site-level are zero / missing
            if (eTotalWh == 0f)
                eTotalWh = GetValueFromData(deviceData, "TOTAL_ENERGY") ?? 0f;
            if (eDayWh == 0f)
                eDayWh = GetValueFromData(deviceData, "DAY_ENERGY") ?? 0f;

            float totalSolarKwh = eTotalWh / 1000f;
            float todaySolarKwh = eDayWh / 1000f;

            _logger?.LogDebug(
                "Fronius: energy total={Total}kWh today={Today}kWh",
                totalSolarKwh, todaySolarKwh);

            return new InverterEnergy
            {
                TotalSolarKwh = totalSolarKwh,
                TodaySolarKwh = todaySolarKwh,
                TotalGridImportKwh = 0f,        // Not disaggregated by Solar API v1
                TotalGridExportKwh = 0f,        // Not disaggregated by Solar API v1
                TodayGridImportKwh = 0f,
                TodayGridExportKwh = 0f,
                TotalBatteryChargeKwh = 0f,     // Requires additional Fronius Battery API calls
                TotalBatteryDischargeKwh = 0f,
                Timestamp = DateTimeOffset.UtcNow
            };
        }
        catch (Exception ex)
        {
            _logger?.LogError(ex, "FroniusSolarApiDriver: ReadEnergyAsync failed for device {DeviceId}", _deviceId);
            return new InverterEnergy { Timestamp = DateTimeOffset.UtcNow };
        }
    }

    /// <summary>
    /// Verifies connectivity by calling GetInverterInfo.cgi and checking for a successful HTTP response.
    /// </summary>
    public async Task<bool> PingAsync(CancellationToken ct = default)
    {
        if (!_connected)
            return false;

        try
        {
            var response = await _http.GetAsync("GetInverterInfo.cgi", ct);
            return response.IsSuccessStatusCode;
        }
        catch (Exception ex)
        {
            _logger?.LogDebug(ex, "FroniusSolarApiDriver: PingAsync failed");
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

    // -------------------------------------------------------------------------
    // Private helpers
    // -------------------------------------------------------------------------

    private async Task<JsonDocument> FetchJsonAsync(string relativeUrl, CancellationToken ct)
    {
        var response = await _http.GetAsync(relativeUrl, ct);
        response.EnsureSuccessStatusCode();
        var stream = await response.Content.ReadAsStreamAsync(ct);
        return await JsonDocument.ParseAsync(stream, cancellationToken: ct);
    }

    /// <summary>
    /// Navigates Body.Data.Site from a PowerFlowRealtimeData response.
    /// Returns an empty JsonElement (Undefined) if the path does not exist.
    /// </summary>
    private JsonElement GetSiteElement(JsonDocument doc)
    {
        if (doc.RootElement.TryGetProperty("Body", out var body) &&
            body.TryGetProperty("Data", out var data) &&
            data.TryGetProperty("Site", out var site))
        {
            return site;
        }

        _logger?.LogWarning("FroniusSolarApiDriver: PowerFlowRealtimeData missing Body.Data.Site");
        return default;
    }

    /// <summary>
    /// Navigates Body.Data from a CommonInverterData (device scope) response.
    /// Returns an empty JsonElement (Undefined) if the path does not exist.
    /// </summary>
    private JsonElement GetDeviceDataElement(JsonDocument doc)
    {
        if (doc.RootElement.TryGetProperty("Body", out var body) &&
            body.TryGetProperty("Data", out var data))
        {
            return data;
        }

        _logger?.LogWarning("FroniusSolarApiDriver: CommonInverterData missing Body.Data");
        return default;
    }

    /// <summary>
    /// Reads DeviceStatus.StatusCode from a CommonInverterData response.
    /// Returns -1 if the path is missing or cannot be parsed.
    /// </summary>
    private static int GetDeviceStatusCode(JsonDocument doc)
    {
        try
        {
            if (doc.RootElement.TryGetProperty("Body", out var body) &&
                body.TryGetProperty("Data", out var data) &&
                data.TryGetProperty("DeviceStatus", out var deviceStatus) &&
                deviceStatus.TryGetProperty("StatusCode", out var statusCode))
            {
                return statusCode.GetInt32();
            }
        }
        catch
        {
            // Ignore — will fall through to -1
        }

        return -1;
    }

    /// <summary>
    /// Reads a float value directly from the Site element of PowerFlowRealtimeData.
    /// Site properties are flat floats (not Value-wrapped), e.g. "P_PV": 3200.5.
    /// Returns 0 if the property is absent or null.
    /// </summary>
    private float GetFloatFromSite(JsonElement site, string key)
    {
        if (site.ValueKind == JsonValueKind.Undefined)
            return 0f;

        if (site.TryGetProperty(key, out var prop))
        {
            return prop.ValueKind switch
            {
                JsonValueKind.Number => prop.GetSingle(),
                JsonValueKind.Null => 0f,
                _ => 0f
            };
        }

        return 0f;
    }

    /// <summary>
    /// Reads a float value from Body.Data.{key}.Value in CommonInverterData format.
    /// Fronius wraps each measurement as {"Value": number, "Unit": "W"}.
    /// Returns null if the key is absent, null, or the Value sub-key is missing.
    /// </summary>
    private float? GetValueFromData(JsonElement data, string key)
    {
        if (data.ValueKind == JsonValueKind.Undefined)
            return null;

        if (!data.TryGetProperty(key, out var wrapper))
            return null;

        if (wrapper.ValueKind == JsonValueKind.Null)
            return null;

        if (wrapper.TryGetProperty("Value", out var valueEl))
        {
            return valueEl.ValueKind switch
            {
                JsonValueKind.Number => valueEl.GetSingle(),
                JsonValueKind.Null => null,
                _ => null
            };
        }

        return null;
    }

    /// <summary>
    /// Maps a Fronius DeviceStatus.StatusCode to the unified InverterStatus.
    /// Also considers real-time power flows to distinguish Producing vs Online.
    /// </summary>
    private static InverterStatus MapStatusCode(int statusCode, float solarW, float batteryW) =>
        statusCode switch
        {
            StatusCodeError => InverterStatus.Faulted,
            StatusCodeStandby => InverterStatus.Standby,
            StatusCodeRunning when solarW > 0f && batteryW > 0f => InverterStatus.Producing,   // solar + charging
            StatusCodeRunning when solarW > 0f => InverterStatus.Producing,
            StatusCodeRunning when batteryW < 0f => InverterStatus.Discharging,
            StatusCodeRunning when batteryW > 0f => InverterStatus.Charging,
            StatusCodeRunning => InverterStatus.Online,
            >= 0 and < StatusCodeRunning => InverterStatus.Standby,    // startup phases 0-6
            _ => InverterStatus.Offline
        };

    private static InverterState OfflineState() => new()
    {
        Status = InverterStatus.Offline,
        Timestamp = DateTimeOffset.UtcNow
    };

    private void EnsureConnected()
    {
        if (!_connected)
            throw new InvalidOperationException("Driver not connected. Call ConnectAsync first.");
    }
}
