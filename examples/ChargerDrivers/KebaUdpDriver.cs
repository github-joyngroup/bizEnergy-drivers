using BizEnergy.Driver.Sdk.Hardware;
using Microsoft.Extensions.Logging;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BizEnergy.Driver.Examples.Chargers;

/// <summary>
/// UDP driver for Keba KeContact P30 EV chargers.
/// Communicates via Keba's UDP protocol on port 7090 using ASCII text commands.
/// Responses are JSON. No authentication is required on the local network.
///
/// Protocol overview:
///   Send ASCII command -> UDP port 7090 on charger IP
///   Receive JSON response  from charger on the same port
///
/// Key commands:
///   report 1           -- Firmware/product info, state, error, plug
///   report 2           -- Electrical data: voltage, current, power, energy, state, plug, limits
///   report 3           -- Metering data: U1/U2/U3 (mV), I1/I2/I3 (mA), P (mW), E_pres (0.1 Wh)
///   currtime {mA} 1    -- Set max charging current in mA; "1" = apply immediately
///   curr 0             -- Stop charging (set current to 0 mA)
///   ena 0 / ena 1      -- Disable / enable charging
///   display 0 0 0 0 $msg -- Show message on charger screen
/// </summary>
public sealed class KebaUdpDriver : IChargerDriver
{
    private readonly ILogger<KebaUdpDriver> _logger;
    private readonly UdpClient _udp;
    private readonly bool _ownsUdpClient;

    private IPEndPoint _remoteEndPoint = new(IPAddress.Loopback, KebaUdpPort);
    private bool _connected;

    private const int KebaUdpPort = 7090;
    private static readonly TimeSpan ReceiveTimeout = TimeSpan.FromSeconds(3);

    // -------------------------------------------------------------------------
    // Constructors
    // -------------------------------------------------------------------------

    public KebaUdpDriver(ILogger<KebaUdpDriver> logger)
        : this(logger, new UdpClient(), ownsUdpClient: true)
    {
    }

    /// <summary>Internal constructor for unit testing -- accepts an injected UdpClient.</summary>
    internal KebaUdpDriver(ILogger<KebaUdpDriver> logger, UdpClient udpClient, bool ownsUdpClient = false)
    {
        _logger = logger;
        _udp = udpClient;
        _ownsUdpClient = ownsUdpClient;
    }

    // -------------------------------------------------------------------------
    // IChargerDriver identity
    // -------------------------------------------------------------------------

    public string DriverId => "keba-udp";

    public ChargerCapabilities Capabilities => new()
    {
        SupportsSoC = false,
        SupportsScheduling = false,
        SupportsReboot = false,   // Keba UDP protocol does not expose a remote reboot command
        SupportsEmergencyStop = true,
        SupportsPhaseSwitching = false,
        MaxPhases = 3,
        MaxCurrentA = 32,
        MinCurrentA = 6
    };

    // -------------------------------------------------------------------------
    // ConnectAsync
    // -------------------------------------------------------------------------

    /// <summary>
    /// Initialises the UDP driver and verifies connectivity by querying report 1.
    /// Config.Address must be the charger's IP address (e.g. "CHARGER_IP_ADDRESS").
    /// No Extra keys are required.
    /// </summary>
    public async Task<bool> ConnectAsync(ChargerConnectionConfig config, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(config.Address))
        {
            _logger.LogError("KebaUdpDriver: Address (charger IP) is required in ChargerConnectionConfig");
            return false;
        }

        if (!IPAddress.TryParse(config.Address, out var ipAddress))
        {
            _logger.LogError("KebaUdpDriver: Address '{Address}' is not a valid IP address", config.Address);
            return false;
        }

        _remoteEndPoint = new IPEndPoint(ipAddress, KebaUdpPort);

        // Configure receive timeout on the underlying socket
        try
        {
            _udp.Client.ReceiveTimeout = (int)ReceiveTimeout.TotalMilliseconds;
        }
        catch (Exception ex)
        {
            // Socket may already be configured; log and continue
            _logger.LogDebug(ex, "KebaUdpDriver: Could not set socket ReceiveTimeout -- using task-based timeout instead");
        }

        // Verify connectivity with a report 1 query
        try
        {
            using var report = await SendCommandRawAsync("report 1", ct);
            if (report is null)
            {
                _logger.LogError(
                    "KebaUdpDriver: No response to 'report 1' from {Address}:{Port} -- charger unreachable",
                    ipAddress, KebaUdpPort);
                return false;
            }

            _connected = true;
            _logger.LogInformation(
                "KebaUdpDriver: Connected to Keba KeContact P30 at {Address}:{Port}",
                ipAddress, KebaUdpPort);

            var root = report.RootElement;

            // Log charger identity if available
            if (root.TryGetProperty("Serial", out var serial))
                _logger.LogInformation("KebaUdpDriver: Charger serial = {Serial}", serial.GetString());

            if (root.TryGetProperty("Product", out var product))
                _logger.LogInformation("KebaUdpDriver: Charger product = {Product}", product.GetString());

            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "KebaUdpDriver: ConnectAsync failed for {Address}", config.Address);
            return false;
        }
    }

    // -------------------------------------------------------------------------
    // GetStateAsync
    // -------------------------------------------------------------------------

    /// <summary>
    /// Queries report 2 (electrical state) and report 3 (metering) and merges them
    /// into a unified <see cref="ChargerState"/>.
    /// </summary>
    public async Task<ChargerState> GetStateAsync(CancellationToken ct = default)
    {
        EnsureConnected();

        try
        {
            // Issue report 2 and report 3 sequentially (Keba UDP is single-request/single-response)
            using var doc2 = await SendCommandRawAsync("report 2", ct);
            using var doc3 = await SendCommandRawAsync("report 3", ct);

            if (doc2 is null)
            {
                _logger.LogWarning("KebaUdpDriver: No response to 'report 2' from {EndPoint}", _remoteEndPoint);
                return OfflineState();
            }

            var r2 = doc2.RootElement;

            // --- Report 2 fields ---
            // State: 0=Startup, 1=NotReady, 2=Ready/Available, 3=Charging, 4=Error, 5=Interrupted/Paused
            var rawState = r2.TryGetInt("State");
            var rawError = r2.TryGetInt("Error1");
            var rawPlug = r2.TryGetInt("Plug");

            // Max curr is in mA in report 2
            var maxCurrMa = r2.TryGetFloat("Max curr");
            var maxAllowedAmps = maxCurrMa / 1000f;

            // Curr user (the user-set limit) in mA
            var currUserMa = r2.TryGetFloat("Curr user");
            var currentAmps = currUserMa / 1000f;

            // Power in mW in report 2 "P" field
            var powerMwR2 = r2.TryGetFloat("P");
            var powerWattsR2 = powerMwR2 / 1000f;

            // Session energy "E pres" in 0.1 Wh units
            var ePresR2 = r2.TryGetFloat("E pres");
            var energyWhR2 = ePresR2 * 0.1f;

            // Voltage per phase (mV in report 2)
            var vL1Mv = r2.TryGetFloat("Voltage L1");
            var vL2Mv = r2.TryGetFloat("Voltage L2");
            var vL3Mv = r2.TryGetFloat("Voltage L3");

            // Average non-zero voltage across phases (convert mV to V)
            var voltageV = AverageNonZero(vL1Mv, vL2Mv, vL3Mv) / 1000f;

            // --- Report 3 fields (more accurate metering) ---
            float powerWatts = powerWattsR2;
            float energyWh = energyWhR2;

            if (doc3 is not null)
            {
                var r3 = doc3.RootElement;

                // P in mW
                var pMw = r3.TryGetFloat("P");
                if (pMw > 0)
                    powerWatts = pMw / 1000f;

                // E pres in 0.1 Wh
                var ePres3 = r3.TryGetFloat("E pres");
                if (ePres3 > 0)
                    energyWh = ePres3 * 0.1f;

                // Voltage from report 3: U1/U2/U3 in mV
                var u1Mv = r3.TryGetFloat("U1");
                var u2Mv = r3.TryGetFloat("U2");
                var u3Mv = r3.TryGetFloat("U3");
                var v3 = AverageNonZero(u1Mv, u2Mv, u3Mv) / 1000f;
                if (v3 > 0)
                    voltageV = v3;

                // Current from report 3: I1/I2/I3 in mA
                var i1Ma = r3.TryGetFloat("I1");
                var i2Ma = r3.TryGetFloat("I2");
                var i3Ma = r3.TryGetFloat("I3");
                var measuredAmps = AverageNonZero(i1Ma, i2Ma, i3Ma) / 1000f;
                if (measuredAmps > 0)
                    currentAmps = measuredAmps;
            }

            var status = MapKebaState(rawState ?? 0, rawPlug ?? 0);
            var faultCode = (rawError.HasValue && rawError.Value != 0) ? rawError.Value : 0;

            _logger.LogDebug(
                "KebaUdpDriver: report2 State={State} Plug={Plug} Error1={Error} Power={Power}W Current={Current}A",
                rawState, rawPlug, rawError, powerWatts, currentAmps);

            return new ChargerState
            {
                Status = status,
                CurrentAmps = currentAmps,
                MaxAllowedAmps = maxAllowedAmps,
                PowerWatts = powerWatts,
                EnergyWh = energyWh,
                SocPercent = null,   // Not available via Keba UDP protocol
                VoltageV = voltageV,
                Temperature = 0f,    // Not exposed via UDP report commands
                FaultCode = faultCode,
                Timestamp = DateTimeOffset.UtcNow
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "KebaUdpDriver: GetStateAsync error for {EndPoint}", _remoteEndPoint);
            return OfflineState();
        }
    }

    // -------------------------------------------------------------------------
    // SetMaxCurrentAsync
    // -------------------------------------------------------------------------

    /// <summary>
    /// Sets the maximum charging current using the Keba "currtime {mA} 1" command.
    /// The "1" suffix causes the change to be applied immediately.
    /// </summary>
    public async Task<bool> SetMaxCurrentAsync(int amps, CancellationToken ct = default)
    {
        EnsureConnected();

        var clamped = Math.Clamp(amps, Capabilities.MinCurrentA, Capabilities.MaxCurrentA);
        if (clamped != amps)
        {
            _logger.LogWarning(
                "KebaUdpDriver: SetMaxCurrent clamped from {Requested}A to {Clamped}A",
                amps, clamped);
        }

        var milliAmps = clamped * 1000;
        var command = $"currtime {milliAmps} 1";

        try
        {
            var success = await SendControlCommandAsync(command, ct);

            if (success)
                _logger.LogInformation(
                    "KebaUdpDriver: Set max current to {Amps}A ({MilliAmps} mA) for {EndPoint}",
                    clamped, milliAmps, _remoteEndPoint);
            else
                _logger.LogWarning(
                    "KebaUdpDriver: currtime command rejected by charger at {EndPoint}", _remoteEndPoint);

            return success;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "KebaUdpDriver: SetMaxCurrentAsync error for {EndPoint}", _remoteEndPoint);
            return false;
        }
    }

    // -------------------------------------------------------------------------
    // PauseAsync
    // -------------------------------------------------------------------------

    /// <summary>
    /// Pauses charging by sending "curr 0" (set current to 0 mA).
    /// </summary>
    public async Task<bool> PauseAsync(CancellationToken ct = default)
    {
        EnsureConnected();

        try
        {
            var success = await SendControlCommandAsync("curr 0", ct);

            if (success)
                _logger.LogInformation("KebaUdpDriver: Paused charger at {EndPoint}", _remoteEndPoint);
            else
                _logger.LogWarning(
                    "KebaUdpDriver: Pause (curr 0) rejected by charger at {EndPoint}", _remoteEndPoint);

            return success;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "KebaUdpDriver: PauseAsync error for {EndPoint}", _remoteEndPoint);
            return false;
        }
    }

    // -------------------------------------------------------------------------
    // ResumeAsync
    // -------------------------------------------------------------------------

    /// <summary>
    /// Resumes charging by sending "ena 1" to re-enable the EVSE then restoring
    /// the maximum allowed current via "currtime {maxMa} 1".
    /// </summary>
    public async Task<bool> ResumeAsync(CancellationToken ct = default)
    {
        EnsureConnected();

        try
        {
            // Enable charging
            if (!await SendControlCommandAsync("ena 1", ct))
            {
                _logger.LogWarning(
                    "KebaUdpDriver: ena 1 rejected by charger at {EndPoint}", _remoteEndPoint);
                return false;
            }

            // Restore default max current (hardware max: 32A = 32000 mA)
            var maxMa = Capabilities.MaxCurrentA * 1000;
            var success = await SendControlCommandAsync($"currtime {maxMa} 1", ct);

            if (success)
                _logger.LogInformation("KebaUdpDriver: Resumed charger at {EndPoint}", _remoteEndPoint);
            else
                _logger.LogWarning(
                    "KebaUdpDriver: Resume current restore rejected by charger at {EndPoint}", _remoteEndPoint);

            return success;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "KebaUdpDriver: ResumeAsync error for {EndPoint}", _remoteEndPoint);
            return false;
        }
    }

    // -------------------------------------------------------------------------
    // EmergencyStopAsync
    // -------------------------------------------------------------------------

    /// <summary>
    /// Immediately stops charging by disabling the charger via "ena 0".
    /// More aggressive than Pause -- disables the EVSE output entirely.
    /// </summary>
    public async Task<bool> EmergencyStopAsync(CancellationToken ct = default)
    {
        EnsureConnected();
        _logger.LogWarning("KebaUdpDriver: Emergency stop requested for {EndPoint}", _remoteEndPoint);

        try
        {
            var success = await SendControlCommandAsync("ena 0", ct);

            if (success)
                _logger.LogWarning(
                    "KebaUdpDriver: Emergency stop applied (ena 0) for {EndPoint}", _remoteEndPoint);
            else
                _logger.LogError(
                    "KebaUdpDriver: Emergency stop (ena 0) rejected by charger at {EndPoint}", _remoteEndPoint);

            return success;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "KebaUdpDriver: EmergencyStopAsync error for {EndPoint}", _remoteEndPoint);
            return false;
        }
    }

    // -------------------------------------------------------------------------
    // RebootAsync
    // -------------------------------------------------------------------------

    /// <summary>
    /// The Keba KeContact P30 UDP protocol does not expose a remote reboot command.
    /// This method logs a warning and returns false.
    /// </summary>
    public Task<bool> RebootAsync(CancellationToken ct = default)
    {
        _logger.LogWarning(
            "KebaUdpDriver: RebootAsync called but Keba UDP protocol does not support remote reboot");
        return Task.FromResult(false);
    }

    // -------------------------------------------------------------------------
    // DisposeAsync
    // -------------------------------------------------------------------------

    public ValueTask DisposeAsync()
    {
        _connected = false;
        if (_ownsUdpClient)
            _udp.Dispose();
        return ValueTask.CompletedTask;
    }

    // -------------------------------------------------------------------------
    // Private: UDP communication
    // -------------------------------------------------------------------------

    /// <summary>
    /// Sends an ASCII command via UDP and returns the raw parsed JSON as a <see cref="JsonDocument"/>.
    /// The caller is responsible for disposing the returned document.
    /// Returns null if no response is received within the timeout or if JSON parsing fails.
    /// </summary>
    private async Task<JsonDocument?> SendCommandRawAsync(string command, CancellationToken ct)
    {
        var data = Encoding.ASCII.GetBytes(command);
        await _udp.SendAsync(data, data.Length, _remoteEndPoint);

        _logger.LogTrace("KebaUdpDriver: Sent '{Command}' to {EndPoint}", command, _remoteEndPoint);

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(ReceiveTimeout);

        try
        {
            var result = await _udp.ReceiveAsync(timeoutCts.Token);
            var json = Encoding.ASCII.GetString(result.Buffer);

            _logger.LogTrace("KebaUdpDriver: Received {Bytes} bytes from {EndPoint}: {Json}",
                result.Buffer.Length, result.RemoteEndPoint, json);

            return JsonDocument.Parse(json);
        }
        catch (OperationCanceledException)
        {
            _logger.LogWarning(
                "KebaUdpDriver: Receive timeout ({Timeout}s) waiting for response to '{Command}' from {EndPoint}",
                ReceiveTimeout.TotalSeconds, command, _remoteEndPoint);
            return null;
        }
        catch (JsonException ex)
        {
            _logger.LogWarning(ex,
                "KebaUdpDriver: Failed to parse JSON response to '{Command}' from {EndPoint}",
                command, _remoteEndPoint);
            return null;
        }
    }

    /// <summary>
    /// Sends a control command (e.g. "ena 0", "curr 0", "currtime 16000 1") and checks
    /// whether the charger acknowledged it with {"TCH-OK"}.
    /// Keba responds with {"TCH-OK"} on success and {"TCH-ERR"} on failure for control commands.
    /// </summary>
    private async Task<bool> SendControlCommandAsync(string command, CancellationToken ct)
    {
        var data = Encoding.ASCII.GetBytes(command);
        await _udp.SendAsync(data, data.Length, _remoteEndPoint);

        _logger.LogTrace("KebaUdpDriver: Sent control '{Command}' to {EndPoint}", command, _remoteEndPoint);

        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(ReceiveTimeout);

        try
        {
            var result = await _udp.ReceiveAsync(timeoutCts.Token);
            var response = Encoding.ASCII.GetString(result.Buffer).Trim();

            _logger.LogTrace("KebaUdpDriver: Control response '{Response}' from {EndPoint}",
                response, result.RemoteEndPoint);

            // Keba control responses: {"TCH-OK"} or {"TCH-ERR"}
            return response.Contains("TCH-OK", StringComparison.OrdinalIgnoreCase);
        }
        catch (OperationCanceledException)
        {
            _logger.LogWarning(
                "KebaUdpDriver: Receive timeout ({Timeout}s) waiting for ACK to '{Command}' from {EndPoint}",
                ReceiveTimeout.TotalSeconds, command, _remoteEndPoint);
            return false;
        }
    }

    // -------------------------------------------------------------------------
    // Private: State mapping
    // -------------------------------------------------------------------------

    /// <summary>
    /// Maps Keba report 2 State and Plug values to a unified <see cref="ChargerStatus"/>.
    /// State: 0=Startup, 1=NotReady, 2=Ready(Available), 3=Charging, 4=Error, 5=Interrupted(Paused)
    /// Plug:  0=Unplugged, 1=PluggedOnStation, 3=PluggedOnStationAndLocked,
    ///        5=PluggedOnStationAndVehicle, 7=PluggedLockedAndVehicle
    /// </summary>
    private static ChargerStatus MapKebaState(int state, int plug) => state switch
    {
        0 => ChargerStatus.Offline,       // Startup / initialising
        1 => ChargerStatus.Offline,       // Not ready (network not configured, etc.)
        2 => ChargerStatus.Available,     // Ready -- waiting for vehicle
        3 => ChargerStatus.Charging,      // Actively charging
        4 => ChargerStatus.Faulted,       // Error condition
        5 => ChargerStatus.Paused,        // Interrupted (charging paused by user or system)
        _ => ChargerStatus.Offline
    };

    // -------------------------------------------------------------------------
    // Private: helpers
    // -------------------------------------------------------------------------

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

    /// <summary>
    /// Returns the average of the non-zero values in the provided set.
    /// Used to average per-phase voltages/currents, ignoring inactive phases.
    /// </summary>
    private static float AverageNonZero(params float[] values)
    {
        var sum = 0f;
        var count = 0;

        foreach (var v in values)
        {
            if (v > 0f)
            {
                sum += v;
                count++;
            }
        }

        return count == 0 ? 0f : sum / count;
    }
}

// =============================================================================
// JsonElement extension helpers for Keba response parsing
// =============================================================================

internal static class KebaJsonExtensions
{
    /// <summary>
    /// Reads an integer value from a JSON property by name.
    /// Returns null if the property is absent or not numeric.
    /// Handles string-encoded numbers (some Keba firmware variants).
    /// </summary>
    public static int? TryGetInt(this JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out var prop))
            return null;

        if (prop.ValueKind == JsonValueKind.Number && prop.TryGetInt32(out var value))
            return value;

        if (prop.ValueKind == JsonValueKind.String &&
            int.TryParse(prop.GetString(), out var parsed))
            return parsed;

        return null;
    }

    /// <summary>
    /// Reads a float value from a JSON property by name.
    /// Returns 0 if the property is absent or not numeric.
    /// Handles string-encoded numbers.
    /// </summary>
    public static float TryGetFloat(this JsonElement element, string propertyName)
    {
        if (!element.TryGetProperty(propertyName, out var prop))
            return 0f;

        if (prop.ValueKind == JsonValueKind.Number)
            return (float)prop.GetDouble();

        if (prop.ValueKind == JsonValueKind.String &&
            float.TryParse(prop.GetString(),
                System.Globalization.NumberStyles.Float,
                System.Globalization.CultureInfo.InvariantCulture,
                out var parsed))
            return parsed;

        return 0f;
    }
}
