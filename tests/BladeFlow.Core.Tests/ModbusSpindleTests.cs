using BladeFlow.Core.Spindle;
using Xunit;

namespace BladeFlow.Core.Tests;

public class ModbusSpindleTests
{
    [Fact]
    public void ComputesStandardModbusCrc16Accurately()
    {
        // Known Modbus RTU Write Single Register frame: Slave 01, Func 06, Reg 0x2000, Val 0x0001 -> CRC 0x420A (LO 0x0A, HI 0x42)? Let's verify via known vector:
        // Standard Modbus manual example: 01 03 00 00 00 02 -> CRC = C4 0B (0x0BC4)
        byte[] sample = { 0x01, 0x03, 0x00, 0x00, 0x00, 0x02 };
        ushort crc = ModbusRtuProtocol.ComputeCrc16(sample);
        Assert.Equal(0x0BC4, crc);
    }

    [Fact]
    public void BuildsValidWriteSingleRegisterFramesForStartStopAndRpm()
    {
        var cfg = new SpindleConfig
        {
            SlaveAddress = 1,
            MaxRpm = 60000,
            MaxFreqHz = 1000.0,
            FreqScale = 10.0,
            FrequencyRegister = 0x2001,
            ControlRegister = 0x2000,
            StartCommand = 0x0001,
            StopCommand = 0x0006
        };

        // 24000 RPM = 400.0 Hz * 10 = 4000 (0x0FA0)
        ushort freqVal = ModbusRtuProtocol.RpmToFrequencyRegisterValue(24000, cfg);
        Assert.Equal(4000, freqVal);

        var freqFrame = ModbusRtuProtocol.BuildWriteSingleRegisterFrame(cfg.SlaveAddress, cfg.FrequencyRegister, freqVal);
        Assert.Equal(8, freqFrame.Length);
        Assert.Equal(0x06, freqFrame[1]);
        Assert.True(ModbusRtuProtocol.VerifyCrc(freqFrame));

        var startFrame = ModbusRtuProtocol.BuildWriteSingleRegisterFrame(cfg.SlaveAddress, cfg.ControlRegister, cfg.StartCommand);
        Assert.True(ModbusRtuProtocol.VerifyCrc(startFrame));
    }
}
