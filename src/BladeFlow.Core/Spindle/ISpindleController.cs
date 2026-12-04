using System;
using System.Threading.Tasks;

namespace BladeFlow.Core.Spindle;

public sealed class SpindleConfig
{
    public bool Enabled { get; set; }
    public string ComPort { get; set; } = "COM3";
    public int BaudRate { get; set; } = 9600;
    public byte SlaveAddress { get; set; } = 1;
    public int MaxRpm { get; set; } = 60000;
    public double MaxFreqHz { get; set; } = 1000.0;
    public ushort ControlRegister { get; set; } = 0x2000;
    public ushort FrequencyRegister { get; set; } = 0x2001;
    public ushort StartCommand { get; set; } = 0x0001;
    public ushort StopCommand { get; set; } = 0x0006;
    public double FreqScale { get; set; } = 10.0;
}

public interface ISpindleController : IDisposable
{
    SpindleConfig Config { get; }
    bool IsRunning { get; }
    int CurrentRpm { get; }

    void Configure(SpindleConfig config);
    Task<bool> StartAsync(int rpm);
    Task<bool> StopAsync();
}
