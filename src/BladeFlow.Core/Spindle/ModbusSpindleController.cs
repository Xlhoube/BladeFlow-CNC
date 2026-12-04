using System;
using System.IO.Ports;
using System.Threading.Tasks;

namespace BladeFlow.Core.Spindle;

/// <summary>
/// Controls a CNC router VFD spindle over RS-485 Modbus RTU using System.IO.Ports.
/// Safely tracks state without throwing when Modbus is disabled (allowing GTS DO relay fallback).
/// </summary>
public sealed class ModbusSpindleController : ISpindleController
{
    private readonly object _lock = new();
    private SerialPort? _port;

    public SpindleConfig Config { get; private set; } = new();
    public bool IsRunning { get; private set; }
    public int CurrentRpm { get; private set; }

    public void Configure(SpindleConfig config)
    {
        lock (_lock)
        {
            ClosePortLocked();
            Config = config ?? new SpindleConfig();
        }
    }

    public Task<bool> StartAsync(int rpm)
    {
        int clamped = Math.Clamp(rpm, 3000, Math.Max(3000, Config.MaxRpm));
        if (!Config.Enabled || string.IsNullOrWhiteSpace(Config.ComPort))
        {
            IsRunning = true;
            CurrentRpm = clamped;
            return Task.FromResult(true);
        }

        lock (_lock)
        {
            ushort freqVal = ModbusRtuProtocol.RpmToFrequencyRegisterValue(clamped, Config);
            byte[] freqFrame = ModbusRtuProtocol.BuildWriteSingleRegisterFrame(Config.SlaveAddress, Config.FrequencyRegister, freqVal);
            byte[] startFrame = ModbusRtuProtocol.BuildWriteSingleRegisterFrame(Config.SlaveAddress, Config.ControlRegister, Config.StartCommand);

            SendFrameLocked(freqFrame);
            SendFrameLocked(startFrame);

            IsRunning = true;
            CurrentRpm = clamped;
            return Task.FromResult(true);
        }
    }

    public Task<bool> StopAsync()
    {
        if (!Config.Enabled || string.IsNullOrWhiteSpace(Config.ComPort))
        {
            IsRunning = false;
            CurrentRpm = 0;
            return Task.FromResult(true);
        }

        lock (_lock)
        {
            byte[] stopFrame = ModbusRtuProtocol.BuildWriteSingleRegisterFrame(Config.SlaveAddress, Config.ControlRegister, Config.StopCommand);
            SendFrameLocked(stopFrame);

            IsRunning = false;
            CurrentRpm = 0;
            return Task.FromResult(true);
        }
    }

    private void SendFrameLocked(byte[] frame)
    {
        if (_port == null || !_port.IsOpen)
        {
            _port = new SerialPort(Config.ComPort, Config.BaudRate, Parity.None, 8, StopBits.One)
            {
                ReadTimeout = 250,
                WriteTimeout = 250
            };
            _port.Open();
        }
        _port.DiscardInBuffer();
        _port.Write(frame, 0, frame.Length);
    }

    private void ClosePortLocked()
    {
        if (_port != null)
        {
            try { if (_port.IsOpen) _port.Close(); } catch { }
            _port.Dispose();
            _port = null;
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            ClosePortLocked();
        }
    }
}
