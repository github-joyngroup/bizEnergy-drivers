namespace BizEnergy.Driver.Sdk.Hardware;

public enum ChargerStatus
{
    Offline,
    Available,
    Charging,
    Paused,
    Faulted,
    Finishing
}

public enum InverterStatus
{
    Offline,
    Online,
    Producing,
    Charging,
    Discharging,
    Standby,
    Faulted
}

public enum MeterRole
{
    GridImport,
    Solar,
    Battery,
    EvTotal,
    Site
}
