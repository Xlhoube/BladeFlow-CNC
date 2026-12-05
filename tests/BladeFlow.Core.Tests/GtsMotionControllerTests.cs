using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using BladeFlow.Core.Models;
using BladeFlow.Core.Motion;
using Xunit;

namespace BladeFlow.Core.Tests;

internal sealed class MockGtsApi : IGtsApi
{
    public bool IsOpen { get; private set; }
    public bool ClosedCalled { get; private set; }
    public int StopCalls { get; private set; }
    public short CardNo { get; private set; }
    public int DiGpiMask { get; set; } = 0xFFFE; // Bit 0=0 (NO collision clear), Bit 2=1 (NC E-Stop closed/safe)
    public int DoGpoMask { get; set; } = 0xFFFF; // All outputs high (OFF for active-low)
    public int LimitPosMask { get; set; }
    public int LimitNegMask { get; set; }
    public int HomeMask { get; set; }
    public int AlarmMask { get; set; }

    public readonly bool[] Servos = new bool[9];
    public readonly int[] AxisStatus = new int[9];
    public readonly double[] PrfPos = new double[9];
    public readonly int[] TargetPos = new int[9];
    public readonly double[] TargetVel = new double[9];
    public readonly List<short> HomedOrder = new();
    public readonly List<(int X, int Y, int Z, double Vel)> LnXyzCalls = new();
    public bool CrdInitialized { get; private set; }
    public int CrdStarts { get; private set; }
    public Action<MockGtsApi, short>? OnAxisUpdated { get; set; }

    public short SetCardNo(short cardNo) { CardNo = cardNo; return 0; }
    public short Open(short channel = 0, short param = 1) { IsOpen = true; return 0; }
    public short Close() { IsOpen = false; ClosedCalled = true; return 0; }
    public short Reset() => 0;
    public short LoadConfig(string configPath) => 0;
    public short ClrSts(short axis, short count = 1)
    {
        for (int i = axis; i < axis + count && i < AxisStatus.Length; i++)
            AxisStatus[i] &= ~GtsNativeBridge.STS_ALARM;
        return 0;
    }
    public short ZeroPos(short axis, short count = 1)
    {
        for (int i = axis; i < axis + count && i < PrfPos.Length; i++)
            PrfPos[i] = 0;
        return 0;
    }
    public short AxisOn(short axis) { Servos[axis] = true; AxisStatus[axis] |= GtsNativeBridge.STS_SERVO_ON; return 0; }
    public short AxisOff(short axis) { Servos[axis] = false; AxisStatus[axis] &= ~GtsNativeBridge.STS_SERVO_ON; return 0; }
    public short GetSts(short axis, out int status) { status = AxisStatus[axis]; return 0; }
    public short GetPrfPos(short profile, out double pos) { pos = PrfPos[profile]; return 0; }
    public short PrfTrap(short profile) => 0;
    public short GetTrapPrm(short profile, out GtsNativeBridge.TTrapPrm prm) { prm = default; return 0; }
    public short SetTrapPrm(short profile, ref GtsNativeBridge.TTrapPrm prm) => 0;
    public short SetVel(short profile, double vel) { TargetVel[profile] = vel; return 0; }
    public short SetPos(short profile, int pos) { TargetPos[profile] = pos; return 0; }
    public short Update(int mask)
    {
        for (short ax = 1; ax <= 8; ax++)
        {
            if ((mask & (1 << (ax - 1))) != 0)
            {
                PrfPos[ax] = TargetPos[ax];
                OnAxisUpdated?.Invoke(this, ax);
            }
        }
        return 0;
    }
    public short Stop(int mask, int option) { StopCalls++; return 0; }
    public short GetHomePrm(short axis, out GtsNativeBridge.THomePrm prm) { prm = default; return 0; }
    public short GoHome(short axis, ref GtsNativeBridge.THomePrm prm) { HomedOrder.Add(axis); return 0; }
    public short GetHomeStatus(short axis, out GtsNativeBridge.THomeStatus status)
    {
        status = new GtsNativeBridge.THomeStatus { Run = 0, Error = 0 };
        return 0;
    }
    public short GetDi(short diType, out int value)
    {
        value = diType switch
        {
            GtsNativeBridge.MC_GPI => DiGpiMask,
            GtsNativeBridge.MC_LIMIT_POSITIVE => LimitPosMask,
            GtsNativeBridge.MC_LIMIT_NEGATIVE => LimitNegMask,
            GtsNativeBridge.MC_HOME => HomeMask,
            GtsNativeBridge.MC_ALARM => AlarmMask,
            _ => 0
        };
        return 0;
    }
    public short GetDo(short doType, out int value) { value = DoGpoMask; return 0; }
    public short SetDoBit(short doType, short doIndex, short value)
    {
        int bit = 1 << (doIndex - 1);
        if (value != 0) DoGpoMask |= bit;
        else DoGpoMask &= ~bit;
        return 0;
    }

    public short SetCrdPrm(short crd, ref GtsNativeBridge.TCrdPrm crdPrm) { CrdInitialized = crdPrm.Dimension == 3; return 0; }
    public short CrdClear(short crd, short fifo = 0) => 0;
    public short CrdSpace(short crd, out int space, short fifo = 0) { space = 128; return 0; }
    public short InitLookAhead(short crd, short fifo, double t, double accMax, short n) => 0;
    public short CrdDataFlush(short crd, short fifo = 0) => 0;
    public short LnXY(short crd, int x, int y, double synVel, double synAcc, double velEnd = 0, short fifo = 0)
        => LnXYZ(crd, x, y, (int)PrfPos[3], synVel, synAcc, velEnd, fifo);
    public short LnXYZ(short crd, int x, int y, int z, double synVel, double synAcc, double velEnd = 0, short fifo = 0)
    {
        LnXyzCalls.Add((x, y, z, synVel));
        PrfPos[1] = x;
        PrfPos[2] = y;
        PrfPos[3] = z;
        return 0;
    }
    public short BufIO(short crd, ushort doType, ushort doMask, ushort doValue, short fifo = 0) => 0;
    public short BufDelay(short crd, ushort delayMs, short fifo = 0) => 0;
    public short CrdStart(short mask, short option = 0) { CrdStarts++; return 0; }
    public short CrdStatus(short crd, out short run, out int segment, short fifo = 0) { run = 0; segment = 0; return 0; }
}

public class GtsMotionControllerTests
{
    internal static MachineProfile CreateProfile() => new()
    {
        Name = "TPS X9 2516",
        TableWidthMm = 2500,
        TableHeightMm = 1600,
        AutoToolHeightX = 10,
        AutoToolHeightY = -40,
        Axes = new List<AxisConfig>
        {
            new() { Index = 0, Name = "X1", PulseStep = 120.0, DirFlag = 1, HomeDir = 1, HomingSpeed = 7, ManualAcc = 1, ManualDec = 0.8 },
            new() { Index = 1, Name = "Y", PulseStep = 200.0, DirFlag = 1, HomeDir = 1, HomingSpeed = 4, ManualAcc = 1, ManualDec = 0.8 },
            new() { Index = 2, Name = "Z", PulseStep = 200.0, DirFlag = 1, HomeDir = 1, HomingSpeed = 2, ManualAcc = 1, ManualDec = 0.8 },
            new() { Index = 3, Name = "A", PulseStep = 10.0, DirFlag = 1, HomeDir = 1, HomingSpeed = 5, ManualAcc = 0.5, ManualDec = 0.5 },
            new() { Index = 4, Name = "X2", PulseStep = 120.0, DirFlag = 1 },
            new() { Index = 5, Name = "Z2", PulseStep = 200.0, DirFlag = 1 },
            new() { Index = 6, Name = "A2", PulseStep = 10.0, DirFlag = 1 },
            new() { Index = 7, Name = "Conveyor", PulseStep = 10.0, DirFlag = 1, ManualAcc = 0.5, ManualDec = 0.5 }
        },
        Ports = new PortMapping
        {
            StopPort = 3,              // Bit 2
            CollisionAvoidancePort = 1,// Bit 0
            VacuumPumpPort = 1,        // DO 1
            SpindlePort = 5,           // DO 5
            PenPort = 16,              // DO 16
            AutoHeightPort = 8,        // Bit 7
            VacuumZonePorts = new List<int> { 6, 7 }
        }
    };

    [Fact]
    public async Task ConnectsInMonitorOnlyModeWithoutEnablingServosAndBlocksMotion()
    {
        var mock = new MockGtsApi();
        using var ctrl = new GtsMotionController(mock, new HardwareSafetyOptions { MonitorOnly = true, SpeedLimitPercent = 10 });

        Assert.True(await ctrl.ConnectAsync(CreateProfile()));
        var st = ctrl.GetState();
        Assert.Equal(MachineRunState.Idle, st.RunState);
        Assert.True(st.MonitorOnly);
        Assert.False(st.ServoEnabled);
        Assert.False(mock.Servos[1]);

        Assert.False(ctrl.SetServoEnabled(true));
        Assert.False(await ctrl.JogAsync("X", 10, 50));
    }

    [Fact]
    public async Task EnablesServosAndJogsWithExactPulseConversionAndSpeedCap()
    {
        var mock = new MockGtsApi();
        using var ctrl = new GtsMotionController(mock, new HardwareSafetyOptions { MonitorOnly = false, SpeedLimitPercent = 10 });
        await ctrl.ConnectAsync(CreateProfile());

        Assert.True(ctrl.SetServoEnabled(true));
        Assert.True(mock.Servos[1]);

        Assert.True(await ctrl.JogAsync("X", 10.0, 100.0));
        Assert.Equal(1200, mock.TargetPos[1]);
        Assert.Equal(1.2, mock.TargetVel[1], 3);
        Assert.Equal(10.0, ctrl.GetState().X, 2);
    }

    [Fact]
    public async Task JogRespectsFastNormalAndSlowSpeedTiers()
    {
        var mock = new MockGtsApi();
        using var ctrl = new GtsMotionController(mock, new HardwareSafetyOptions { MonitorOnly = false, SpeedLimitPercent = 50 });
        await ctrl.ConnectAsync(CreateProfile());
        Assert.True(ctrl.SetServoEnabled(true));

        Assert.True(await ctrl.JogAsync("X", 50.0, 200.0));
        Assert.Equal(6000, mock.TargetPos[1]);
        Assert.Equal(12.0, mock.TargetVel[1], 3);

        Assert.True(await ctrl.JogAsync("X", 10.0, 60.0));
        Assert.Equal(7200, mock.TargetPos[1]);
        Assert.Equal(3.6, mock.TargetVel[1], 3);

        Assert.True(await ctrl.JogAsync("X", 1.0, 15.0));
        Assert.Equal(7320, mock.TargetPos[1]);
        Assert.Equal(0.9, mock.TargetVel[1], 3);
    }

    [Fact]
    public async Task ClampsJogWithinMachineSoftLimits()
    {
        var mock = new MockGtsApi();
        using var ctrl = new GtsMotionController(mock, new HardwareSafetyOptions { MonitorOnly = false, SpeedLimitPercent = 50 });
        await ctrl.ConnectAsync(CreateProfile());
        ctrl.SetServoEnabled(true);

        Assert.True(await ctrl.JogAsync("X", 5000.0, 100.0));
        Assert.Equal(2500.0, ctrl.GetState().X, 2);

        Assert.True(await ctrl.JogAsync("Y", -500.0, 100.0));
        Assert.Equal(0.0, ctrl.GetState().Y, 2);
    }

    [Fact]
    public async Task HomesZAxisBeforeXAndYAxes()
    {
        var mock = new MockGtsApi();
        using var ctrl = new GtsMotionController(mock, new HardwareSafetyOptions { MonitorOnly = false, SpeedLimitPercent = 25 });
        await ctrl.ConnectAsync(CreateProfile());
        ctrl.SetServoEnabled(true);

        Assert.True(await ctrl.HomeAllAsync());
        Assert.Equal(new short[] { 3, 1, 2, 4 }, mock.HomedOrder.ToArray());
        Assert.True(ctrl.GetState().IsHomed);
    }

    [Fact]
    public async Task HomesScopedAxesXyZAndZaIndependently()
    {
        var mock = new MockGtsApi();
        using var ctrl = new GtsMotionController(mock, new HardwareSafetyOptions { MonitorOnly = false, SpeedLimitPercent = 25 });
        await ctrl.ConnectAsync(CreateProfile());
        ctrl.SetServoEnabled(true);

        mock.HomedOrder.Clear();
        Assert.True(await ctrl.HomeAxesAsync("Z"));
        Assert.Equal(new short[] { 3 }, mock.HomedOrder.ToArray());
        Assert.False(ctrl.GetState().IsHomed);

        mock.HomedOrder.Clear();
        Assert.True(await ctrl.HomeAxesAsync("ZA"));
        Assert.Equal(new short[] { 3, 4 }, mock.HomedOrder.ToArray());
        Assert.False(ctrl.GetState().IsHomed);

        mock.HomedOrder.Clear();
        Assert.True(await ctrl.HomeAxesAsync("XY"));
        Assert.Equal(new short[] { 3, 1, 2 }, mock.HomedOrder.ToArray());
        Assert.True(ctrl.GetState().IsHomed);
    }

    [Fact]
    public async Task WatchdogImmediatelyAbortsAndKillsOutputsOnEStop()
    {
        var mock = new MockGtsApi();
        using var ctrl = new GtsMotionController(mock, new HardwareSafetyOptions
        {
            MonitorOnly = false,
            EStopActiveLow = true,
            OutputsActiveLow = true
        });
        await ctrl.ConnectAsync(CreateProfile());
        ctrl.SetServoEnabled(true);
        ctrl.SetVacuumMaster(true);
        Assert.Equal(0, mock.DoGpoMask & 1);

        mock.DiGpiMask &= ~(1 << 2);
        ctrl.PollHardwareOnce();

        var st = ctrl.GetState();
        Assert.Equal(MachineRunState.EmergencyStop, st.RunState);
        Assert.True(st.Io.EStopActive);
        Assert.False(st.ServoEnabled);
        Assert.False(mock.Servos[1]);
        Assert.True(mock.StopCalls > 0);
        Assert.Equal(1, mock.DoGpoMask & 1);
    }

    [Fact]
    public async Task WatchdogTriggersAlarmOnCollisionOrServoFault()
    {
        var mock = new MockGtsApi();
        using var ctrl = new GtsMotionController(mock, new HardwareSafetyOptions
        {
            MonitorOnly = false,
            EStopActiveLow = true,
            CollisionActiveLow = false
        });
        await ctrl.ConnectAsync(CreateProfile());
        ctrl.SetServoEnabled(true);

        mock.AxisStatus[1] |= GtsNativeBridge.STS_ALARM;
        ctrl.PollHardwareOnce();

        Assert.Equal(MachineRunState.Alarm, ctrl.GetState().RunState);
        mock.AxisStatus[1] &= ~GtsNativeBridge.STS_ALARM;
        Assert.True(ctrl.ResetAlarm());
        Assert.Equal(MachineRunState.Idle, ctrl.GetState().RunState);
    }

    [Fact]
    public async Task ControlsVacuumZonesSpindleConveyorAndRespectsOutputPolarity()
    {
        var mock = new MockGtsApi();
        using var ctrl = new GtsMotionController(mock, new HardwareSafetyOptions
        {
            MonitorOnly = false,
            SpeedLimitPercent = 50,
            OutputsActiveLow = true
        });
        await ctrl.ConnectAsync(CreateProfile());
        ctrl.SetServoEnabled(true);

        ctrl.SetVacuumZone(0, true);
        Assert.Equal(0, mock.DoGpoMask & (1 << 5));

        ctrl.SetSpindle(true, 24000);
        Assert.Equal(0, mock.DoGpoMask & (1 << 4));
        Assert.Equal(24000, ctrl.GetState().Io.SpindleRpm);

        Assert.True(await ctrl.FeedConveyorAsync(200.0, 40.0));
        Assert.Equal(2000, mock.TargetPos[8]);
    }

    [Fact]
    public async Task DisconnectSafelyDisablesOutputsServosAndClosesCard()
    {
        var mock = new MockGtsApi();
        using var ctrl = new GtsMotionController(mock, new HardwareSafetyOptions { MonitorOnly = false, OutputsActiveLow = true });
        await ctrl.ConnectAsync(CreateProfile());
        ctrl.SetServoEnabled(true);
        ctrl.SetVacuumMaster(true);

        await ctrl.DisconnectAsync();

        Assert.True(mock.ClosedCalled);
        Assert.False(mock.Servos[1]);
        Assert.Equal(1, mock.DoGpoMask & 1);
        Assert.Equal(MachineRunState.Disconnected, ctrl.GetState().RunState);
    }
}
