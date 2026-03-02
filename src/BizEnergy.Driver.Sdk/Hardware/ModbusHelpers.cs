namespace BizEnergy.Driver.Sdk.Hardware;

/// <summary>
/// Interface for Modbus TCP client communication.
/// Implement this interface using a Modbus library such as FluentModbus or NModbus4.
/// </summary>
public interface IModbusClient : IDisposable
{
    bool IsConnected { get; }
    Task ConnectAsync(string host, int port, CancellationToken ct = default);
    void Disconnect();

    /// <summary>Read holding registers (FC 0x03).</summary>
    Task<ushort[]> ReadHoldingRegistersAsync(byte unitId, ushort startAddress, ushort count, CancellationToken ct = default);

    /// <summary>Read input registers (FC 0x04).</summary>
    Task<ushort[]> ReadInputRegistersAsync(byte unitId, ushort startAddress, ushort count, CancellationToken ct = default);
}

/// <summary>
/// Helper methods for decoding Modbus register values.
/// </summary>
public static class ModbusHelper
{
    /// <summary>Convert two consecutive 16-bit registers to IEEE 754 float32 (big-endian word order).</summary>
    public static float ToFloat32(ushort highWord, ushort lowWord)
    {
        var bytes = new byte[4];
        bytes[0] = (byte)(highWord >> 8);
        bytes[1] = (byte)(highWord & 0xFF);
        bytes[2] = (byte)(lowWord >> 8);
        bytes[3] = (byte)(lowWord & 0xFF);
        if (BitConverter.IsLittleEndian)
            Array.Reverse(bytes);
        return BitConverter.ToSingle(bytes, 0);
    }

    /// <summary>Convert single 16-bit register to signed int16.</summary>
    public static short ToInt16(ushort register) => unchecked((short)register);

    /// <summary>Convert two consecutive registers to uint32 (big-endian).</summary>
    public static uint ToUInt32(ushort highWord, ushort lowWord) =>
        ((uint)highWord << 16) | lowWord;

    /// <summary>Convert two consecutive registers to float32 (little-endian word order).</summary>
    public static float ToFloat32LE(ushort lowWord, ushort highWord) => ToFloat32(highWord, lowWord);
}
