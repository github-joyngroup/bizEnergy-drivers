namespace BizEnergy.Driver.Sdk.Ocpp;

public static class OcppActions
{
    // Charge Point ? Central System
    public const string BootNotification = "BootNotification";
    public const string Heartbeat = "Heartbeat";
    public const string StatusNotification = "StatusNotification";
    public const string MeterValues = "MeterValues";
    public const string Authorize = "Authorize";
    public const string StartTransaction = "StartTransaction";
    public const string StopTransaction = "StopTransaction";
    public const string DataTransfer = "DataTransfer";

    // Central System ? Charge Point
    public const string RemoteStartTransaction = "RemoteStartTransaction";
    public const string RemoteStopTransaction = "RemoteStopTransaction";
    public const string SetChargingProfile = "SetChargingProfile";
    public const string ClearChargingProfile = "ClearChargingProfile";
    public const string Reset = "Reset";
    public const string ChangeConfiguration = "ChangeConfiguration";
    public const string GetConfiguration = "GetConfiguration";
}
