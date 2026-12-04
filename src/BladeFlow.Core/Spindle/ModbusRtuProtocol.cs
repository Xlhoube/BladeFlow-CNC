using System;

namespace BladeFlow.Core.Spindle;

/// <summary>
/// Pure managed Modbus RTU frame builder and CRC-16 verifier (no native DLL dependency).
/// </summary>
public static class ModbusRtuProtocol
{
    public static ushort ComputeCrc16(ReadOnlySpan<byte> data)
    {
        ushort crc = 0xFFFF;
        for (int i = 0; i < data.Length; i++)
        {
            crc ^= data[i];
            for (int bit = 0; bit < 8; bit++)
            {
                if ((crc & 0x0001) != 0)
                    crc = (ushort)((crc >> 1) ^ 0xA001);
                else
                    crc >>= 1;
            }
        }
        return crc;
    }

    /// <summary>
    /// Builds an 8-byte Modbus RTU Function 0x06 (Write Single Register) frame with little-endian CRC-16.
    /// </summary>
    public static byte[] BuildWriteSingleRegisterFrame(byte slaveAddr, ushort regAddr, ushort value)
    {
        byte[] frame = new byte[8];
        frame[0] = slaveAddr;
        frame[1] = 0x06;
        frame[2] = (byte)(regAddr >> 8);
        frame[3] = (byte)(regAddr & 0xFF);
        frame[4] = (byte)(value >> 8);
        frame[5] = (byte)(value & 0xFF);
        ushort crc = ComputeCrc16(frame.AsSpan(0, 6));
        frame[6] = (byte)(crc & 0xFF);
        frame[7] = (byte)(crc >> 8);
        return frame;
    }

    public static bool VerifyCrc(ReadOnlySpan<byte> frame)
    {
        if (frame.Length < 4) return false;
        ushort expected = ComputeCrc16(frame[..^2]);
        ushort actual = (ushort)(frame[^2] | (frame[^1] << 8));
        return expected == actual;
    }

    public static ushort RpmToFrequencyRegisterValue(int rpm, SpindleConfig cfg)
    {
        int maxRpm = Math.Max(1000, cfg.MaxRpm);
        int clampedRpm = Math.Clamp(rpm, 0, maxRpm);
        double hz = (double)clampedRpm / maxRpm * cfg.MaxFreqHz;
        int scaled = (int)Math.Round(hz * cfg.FreqScale);
        return (ushort)Math.Clamp(scaled, 0, ushort.MaxValue);
    }
}
