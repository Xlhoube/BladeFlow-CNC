using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using BladeFlow.Core.Models;
using BladeFlow.Core.Motion;
using BladeFlow.Core.Planning;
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
    public readonly Dictionary<short, GtsNativeBridge.THomePrm> LastHomePrm = new();
    public int HomeInitCalls { get; private set; }
    public short FailAxisOnForAxis { get; set; } = -1;
    public readonly List<(int X, int Y, int Z, double Vel)> LnXyzCalls = new();
    public bool CrdInitialized { get; private set; }
    public int CrdStarts { get; private set; }
    public Action<MockGtsApi, short>? OnAxisUpdated { get; set; }
    public bool ExtMdlOpened { get; private set; }
    public string? ExtConfigLoaded { get; private set; }
    public readonly Dictionary<short, ushort> ExtDoMasks = new();
    public readonly List<(short Mdl, short BitIndex, ushort Value)> ExtIoCalls = new();

    public short OpenExtMdl(string dllName = "gts.dll") { ExtMdlOpened = true; return 0; }
    public short CloseExtMdl() { ExtMdlOpened = false; return 0; }
    public short LoadExtConfig(string configPath) { ExtConfigLoaded = configPath; return 0; }
    public short GetExtIoValue(short mdl, out ushort value) { value = ExtDoMasks.GetValueOrDefault(mdl); return 0; }
    public short GetExtDoValue(short mdl, out ushort value) { value = ExtDoMasks.GetValueOrDefault(mdl); return 0; }
    public short SetExtIoBit(short mdl, short index, ushort value)
    {
        ExtIoCalls.Add((mdl, index, value));
        ushort cur = ExtDoMasks.GetValueOrDefault(mdl);
        ushort bit = (ushort)(1 << index);
        ExtDoMasks[mdl] = value != 0 ? (ushort)(cur | bit) : (ushort)(cur & ~bit);
        return 0;
    }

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
    public short AxisOn(short axis)
    {
        if (axis == FailAxisOnForAxis) return -1;
        Servos[axis] = true;
        AxisStatus[axis] |= GtsNativeBridge.STS_SERVO_ON;
        return 0;
    }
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
    public short HomeInit() { HomeInitCalls++; return 0; }
    public short GetHomePrm(short axis, out GtsNativeBridge.THomePrm prm) { prm = default; return 0; }
    public short GoHome(short axis, ref GtsNativeBridge.THomePrm prm)
    {
        HomedOrder.Add(axis);
        LastHomePrm[axis] = prm;
        return 0;
    }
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
        await ctrl.HomeAllAsync();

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

    [Fact]
    public async Task ExtMdlVacuumZonesRouteToSetExtIoBitWithoutTouchingMainGpoOrDustCover()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "BladeFlowExtMdlVac_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            File.WriteAllText(
                Path.Combine(tempDir, "tps_extmdl.cfg"),
                """
                [module0]
                type=3
                address=0
                defaultoutput=0xffff
                [module1]
                type=3
                address=1
                defaultoutput=0xffff
                """);

            var profile = CreateProfile();
            profile.SourceFolderPath = tempDir;
            profile.Ports.VacuumPumpPort = 4;
            profile.Ports.LaserPort = 5;
            profile.Ports.SpindlePort = 6;
            profile.Ports.TapeCutPort = 1;
            profile.Ports.PotPort = 8;
            profile.Ports.DustCoverPort = 2;
            profile.Ports.UseExtendIo = true;
            profile.Ports.VacuumZonesUseExtIo = true;
            profile.Ports.VacuumExtModuleIndex = 0;
            profile.Ports.VacuumZonePorts = new List<int> { 1, 2, 3, 4, 5, 6, 7, 8 };
            profile.VacuumZonesX = 4;
            profile.VacuumZonesY = 2;

            var mock = new MockGtsApi();
            mock.ExtDoMasks[0] = 0xFFFF;
            using var ctrl = new GtsMotionController(mock, new HardwareSafetyOptions { MonitorOnly = false, OutputsActiveLow = true });
            Assert.True(await ctrl.ConnectAsync(profile));
            Assert.True(mock.ExtMdlOpened);

            int initialMainGpo = mock.DoGpoMask;

            // Toggling zones 1..8 must ONLY write to ExtMdl0 bits 0..7 (Active-Low -> 0 = ON) and NEVER alter main MC_GPO
            for (int z = 0; z < 8; z++)
                ctrl.SetVacuumZone(z, true);

            Assert.Equal(initialMainGpo, mock.DoGpoMask);
            for (int z = 0; z < 8; z++)
                Assert.True(ctrl.GetState().Io.VacuumZonesOn[z]);
            Assert.Equal(0xFF00, mock.ExtDoMasks[0]);

            // StopAsync & EmergencyStop must turn off ExtMdl bits (write 1) and still leave main board non-pump outputs untouched
            await ctrl.StopAsync();
            Assert.Equal(initialMainGpo, mock.DoGpoMask);
            Assert.Equal(0xFFFF, mock.ExtDoMasks[0]);

            ctrl.SetVacuumZone(1, true);
            Assert.Equal(initialMainGpo, mock.DoGpoMask);
            ctrl.EmergencyStop();
            Assert.Equal(initialMainGpo, mock.DoGpoMask);
            Assert.Equal(0xFFFF, mock.ExtDoMasks[0]);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task ExtMdlDefaultOutputZeroUsesActiveHighPolarity()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "BladeFlowExtMdlZero_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            File.WriteAllText(
                Path.Combine(tempDir, "tps_extmdl.cfg"),
                """
                [module0]
                type=3
                address=0
                defaultoutput=0
                """);

            var profile = CreateProfile();
            profile.SourceFolderPath = tempDir;
            profile.Ports.VacuumZonesUseExtIo = true;
            profile.Ports.VacuumZonePorts = new List<int> { 1, 2 };

            var mock = new MockGtsApi();
            using var ctrl = new GtsMotionController(mock, new HardwareSafetyOptions { MonitorOnly = false, OutputsActiveLow = true });
            await ctrl.ConnectAsync(profile);

            int initialMainGpo = mock.DoGpoMask;
            ctrl.SetVacuumZone(1, true);

            Assert.Equal(initialMainGpo, mock.DoGpoMask);
            Assert.Contains((short)0, mock.ExtIoCalls.ConvertAll(c => c.Mdl));
            Assert.Equal(((short)0, (short)1, (ushort)1), mock.ExtIoCalls[^1]);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task ExtMdlClosedBlocksVacuumZoneWithoutFallingBackToMainBoard()
    {
        var profile = CreateProfile();
        profile.SourceFolderPath = string.Empty; // No tps_extmdl.cfg opened
        profile.Ports.VacuumZonesUseExtIo = true;
        profile.Ports.VacuumZonePorts = new List<int> { 1, 2 };

        var mock = new MockGtsApi();
        using var ctrl = new GtsMotionController(mock, new HardwareSafetyOptions { MonitorOnly = false, OutputsActiveLow = true });
        await ctrl.ConnectAsync(profile);

        int initialMainGpo = mock.DoGpoMask;
        ctrl.SetVacuumZone(1, true);

        Assert.Equal(initialMainGpo, mock.DoGpoMask);
        Assert.Empty(mock.ExtIoCalls);
        Assert.False(ctrl.GetState().Io.VacuumZonesOn[1]);
        Assert.Contains("expansão", ctrl.GetState().StatusMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task MainBoardModeBlocksVacuumZoneMappedOntoReservedActuatorPort()
    {
        var profile = CreateProfile();
        profile.Ports.VacuumZonesUseExtIo = false;
        profile.Ports.SpindlePort = 6;
        profile.Ports.DustCoverPort = 7;
        profile.Ports.VacuumZonePorts = new List<int> { 6, 7 };

        var mock = new MockGtsApi();
        using var ctrl = new GtsMotionController(mock, new HardwareSafetyOptions { MonitorOnly = false, OutputsActiveLow = true });
        await ctrl.ConnectAsync(profile);

        int initialMainGpo = mock.DoGpoMask;
        ctrl.SetVacuumZone(0, true);
        ctrl.SetVacuumZone(1, true);

        Assert.Equal(initialMainGpo, mock.DoGpoMask);
        Assert.False(ctrl.GetState().Io.VacuumZonesOn[0]);
        Assert.False(ctrl.GetState().Io.VacuumZonesOn[1]);
        Assert.Contains("reservada", ctrl.GetState().StatusMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task RequireHomingBeforeCutBlocksExecutionUntilHomed()
    {
        var mock = new MockGtsApi();
        using var ctrl = new GtsMotionController(
            mock,
            new HardwareSafetyOptions
            {
                MonitorOnly = false,
                SpeedLimitPercent = 100,
                RequireHomingBeforeCut = true
            });

        var profile = CreateProfile();
        await ctrl.ConnectAsync(profile);
        Assert.True(ctrl.SetServoEnabled(true));
        Assert.False(ctrl.GetState().IsHomed);

        var doc = new VectorDocument
        {
            Layers = new List<VectorLayer>
            {
                new()
                {
                    Operation = CutOperationType.Router,
                    SpeedMmPerSec = 40,
                    DepthMm = 2.0,
                    Passes = 1,
                    Paths = new List<VectorPath>
                    {
                        new() { Points = new List<Point2D> { new(10, 10), new(60, 10) } }
                    }
                }
            }
        };
        var plan = ToolpathPlanner.Generate(doc, profile);

        Assert.False(await ctrl.ExecutePlanAsync(plan, new JobExecutionOptions { DryRun = false }));
        Assert.Equal(0, mock.CrdStarts);
        Assert.Contains("Reset obrigatório", ctrl.GetState().StatusMessage, StringComparison.OrdinalIgnoreCase);

        Assert.True(await ctrl.HomeAllAsync());
        Assert.True(ctrl.GetState().IsHomed);

        Assert.True(await ctrl.ExecutePlanAsync(plan, new JobExecutionOptions { DryRun = false }));
        Assert.True(mock.CrdStarts > 0);
    }

    [Fact]
    public async Task ConnectAsyncPopulatesExtMdlDiagnosticSnapshotFields()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "BladeFlowExtDiag_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            File.WriteAllText(
                Path.Combine(tempDir, "tps_extmdl.cfg"),
                """
                [module0]
                type=3
                address=0
                defaultoutput=0xffff
                """);

            var profileWithCfg = CreateProfile();
            profileWithCfg.SourceFolderPath = tempDir;
            profileWithCfg.Ports.VacuumZonesUseExtIo = true;
            profileWithCfg.Ports.VacuumExtModuleIndex = 0;

            var mock = new MockGtsApi();
            using var ctrl = new GtsMotionController(mock, new HardwareSafetyOptions { MonitorOnly = false, OutputsActiveLow = true });
            Assert.True(await ctrl.ConnectAsync(profileWithCfg));

            var ioOk = ctrl.GetState().Io;
            Assert.True(ioOk.ExtMdlConfigFound);
            Assert.True(ioOk.ExtMdlOpened);
            Assert.True(ioOk.ExtMdlActiveLow);
            Assert.Contains("tps_extmdl.cfg", ioOk.ExtMdlStatusDetail ?? string.Empty);

            var profileMissing = CreateProfile();
            profileMissing.SourceFolderPath = string.Empty;
            profileMissing.Ports.VacuumZonesUseExtIo = true;

            Assert.True(await ctrl.ConnectAsync(profileMissing));
            var ioMissing = ctrl.GetState().Io;
            Assert.False(ioMissing.ExtMdlConfigFound);
            Assert.False(ioMissing.ExtMdlOpened);
            Assert.Contains("ausente", ioMissing.ExtMdlStatusDetail ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task UnusedSecondaryAxesAlarmsDoNotTripAlarmOrKillVacuumPump()
    {
        var mock = new MockGtsApi();
        using var ctrl = new GtsMotionController(mock, new HardwareSafetyOptions { MonitorOnly = false, OutputsActiveLow = true });
        await ctrl.ConnectAsync(CreateProfile());

        ctrl.SetVacuumMaster(true);
        Assert.True(ctrl.GetState().Io.VacuumMasterOn);

        // Axis 6 (unused secondary axis) alarm bit must NOT trip safety or turn off vacuum pump
        mock.AxisStatus[6] |= GtsNativeBridge.STS_ALARM;
        ctrl.PollHardwareOnce();
        Assert.Equal(MachineRunState.Idle, ctrl.GetState().RunState);
        Assert.Equal(0, mock.DoGpoMask & 1); // VacuumPumpPort=1 Active-Low stays ON (0)

        // Axis 1 (primary X) alarm bit MUST trip safety and turn off outputs
        mock.AxisStatus[1] |= GtsNativeBridge.STS_ALARM;
        ctrl.PollHardwareOnce();
        Assert.Equal(MachineRunState.Alarm, ctrl.GetState().RunState);
        Assert.Equal(1, mock.DoGpoMask & 1); // VacuumPumpPort=1 turned OFF (1)
        Assert.Contains("Eixo 1", ctrl.GetState().StatusMessage);
    }

    [Fact]
    public async Task PreHomingJogAllowsNegativeRelativeMoveUntilHomed()
    {
        var mock = new MockGtsApi();
        using var ctrl = new GtsMotionController(mock, new HardwareSafetyOptions { MonitorOnly = false, SpeedLimitPercent = 50 });
        await ctrl.ConnectAsync(CreateProfile());
        Assert.True(ctrl.SetServoEnabled(true));
        Assert.False(ctrl.GetState().IsHomed);

        // Pre-homing: X-5 and Y-5 are allowed in both directions
        Assert.True(await ctrl.JogAsync("X", -5.0, 15.0));
        Assert.Equal(-5.0, ctrl.GetState().X, 2);
        Assert.True(await ctrl.JogAsync("Y", -5.0, 15.0));
        Assert.Equal(-5.0, ctrl.GetState().Y, 2);

        // After Homing: clamped strictly to [0, TableWidth]
        Assert.True(await ctrl.HomeAllAsync());
        Assert.True(ctrl.GetState().IsHomed);
        Assert.True(await ctrl.JogAsync("X", -5.0, 15.0));
        Assert.Equal(0.0, ctrl.GetState().X, 2);
    }

    [Fact]
    public async Task HomeAllCallsHomeInitAndAssignsValidHomeModes()
    {
        var mock = new MockGtsApi();
        using var ctrl = new GtsMotionController(mock, new HardwareSafetyOptions { MonitorOnly = false, SpeedLimitPercent = 10 });
        await ctrl.ConnectAsync(CreateProfile());
        Assert.True(ctrl.SetServoEnabled(true));

        Assert.True(await ctrl.HomeAllAsync());
        Assert.True(mock.HomeInitCalls >= 4);
        Assert.Equal((short)11, mock.LastHomePrm[1].Mode);
        Assert.Equal((short)11, mock.LastHomePrm[2].Mode);
        Assert.Equal((short)20, mock.LastHomePrm[3].Mode);
        Assert.Equal((short)20, mock.LastHomePrm[4].Mode);
    }

    [Fact]
    public async Task SetServoEnabledSucceedsWhenUnusedSecondaryAxisFailsAxisOn()
    {
        var mock = new MockGtsApi { FailAxisOnForAxis = 6 };
        using var ctrl = new GtsMotionController(mock, new HardwareSafetyOptions { MonitorOnly = false, SpeedLimitPercent = 10 });
        await ctrl.ConnectAsync(CreateProfile());

        Assert.True(ctrl.SetServoEnabled(true));
        Assert.True(mock.Servos[1]);
        Assert.True(mock.Servos[2]);
        Assert.True(mock.Servos[3]);
        Assert.True(mock.Servos[4]);
        Assert.False(mock.Servos[6]);
    }

    [Fact]
    public async Task TripleHeadProfileJogsZ1Z2Z3AndHomesAllActiveZAxesFirst()
    {
        var mock = new MockGtsApi();
        using var ctrl = new GtsMotionController(mock, new HardwareSafetyOptions
        {
            MonitorOnly = false,
            SpeedLimitPercent = 25,
            EStopActiveLow = true
        });

        var profile = new MachineProfile
        {
            Id = "x9-triple-z",
            Name = "X9 Triple Z",
            TableWidthMm = 1200,
            TableHeightMm = 1600,
            AutoToolHeightX = 29,
            AutoToolHeightY = -61,
            Ports = new PortMapping { StopPort = 3, CollisionAvoidancePort = 1, AutoHeightPort = 1 },
            Axes = new List<AxisConfig>
            {
                new() { Index = 0, Name = "X", PulseStep = 100, DirFlag = 1, HomeDir = 1, MaxTravel = 1250, HomingSpeed = 4 },
                new() { Index = 1, Name = "Y", PulseStep = 100, DirFlag = 1, HomeDir = 1, MaxTravel = 1880, HomingSpeed = 4 },
                new() { Index = 2, Name = "Z1 (T1)", PulseStep = 100, DirFlag = 1, HomeDir = 1, MaxTravel = 50, HomingSpeed = 2 },
                new() { Index = 3, Name = "A1 (T1)", PulseStep = 100, DirFlag = 1, HomeDir = 1, MaxTravel = 100000, MinTravel = -100000, HomingSpeed = 5 },
                new() { Index = 4, Name = "Z2 (T2)", PulseStep = 100, DirFlag = 1, HomeDir = 1, MaxTravel = 20, HomingSpeed = 2 },
                new() { Index = 5, Name = "A2 (T2)", PulseStep = 100, DirFlag = 1, HomeDir = 1, MaxTravel = 100000, MinTravel = -100000, HomingSpeed = 5 },
                new() { Index = 6, Name = "Z3 (T3)", PulseStep = 100, DirFlag = 1, HomeDir = 1, MaxTravel = 65, HomingSpeed = 2 },
                new() { Index = 7, Name = "A3 (T3)", PulseStep = 100, DirFlag = 1, HomeDir = 1, MaxTravel = 100000, MinTravel = -100000, HomingSpeed = 5 },
            }
        };

        await ctrl.ConnectAsync(profile);
        Assert.True(ctrl.SetServoEnabled(true));

        // Jog Z1 (GTS axis 3), Z2 (GTS axis 5), Z3 (GTS axis 7) independently
        Assert.True(await ctrl.JogAsync("Z", 5.0, 15.0));
        Assert.Equal(500, mock.PrfPos[3]);
        Assert.Equal(5.0, ctrl.GetState().Z, 2);

        Assert.True(await ctrl.JogAsync("Z2", 6.0, 15.0));
        Assert.Equal(600, mock.PrfPos[5]);
        Assert.Equal(6.0, ctrl.GetState().Z2, 2);

        Assert.True(await ctrl.JogAsync("Z3", 7.0, 15.0));
        Assert.Equal(700, mock.PrfPos[7]);
        Assert.Equal(7.0, ctrl.GetState().Z3, 2);

        // Homing ALL lifts all 3 Z axes (3, 5, 7) BEFORE X (1) and Y (2), then A1/A2/A3 (4, 6, 8)
        mock.HomedOrder.Clear();
        Assert.True(await ctrl.HomeAllAsync());
        Assert.Equal(new short[] { 3, 5, 7, 1, 2, 4, 6, 8 }, mock.HomedOrder.ToArray());

        // Scoped Z homing homes all 3 Z axes
        mock.HomedOrder.Clear();
        Assert.True(await ctrl.HomeAxesAsync("Z"));
        Assert.Equal(new short[] { 3, 5, 7 }, mock.HomedOrder.ToArray());

        // AKI for headIndex 1 (T2) probes Z2 (GTS axis 5)
        mock.PrfPos[5] = 0;
        mock.PrfPos[3] = 0;
        Assert.True(await ctrl.MeasureToolHeightAsync(headIndex: 1));
        Assert.Equal(1000, mock.PrfPos[5]); // Retracted Z2 to +10.0 mm
    }
}
