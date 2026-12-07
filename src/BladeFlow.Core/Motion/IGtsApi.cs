using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

namespace BladeFlow.Core.Motion;

/// <summary>
/// Testable abstraction over Googoltech gts.dll calls.
/// </summary>
public interface IGtsApi
{
    short SetCardNo(short cardNo);
    short Open(short channel = 0, short param = 1);
    short Close();
    short Reset();
    short LoadConfig(string configPath);
    short OpenExtMdl(string dllName = "gts.dll") => 0;
    short CloseExtMdl() => 0;
    short LoadExtConfig(string configPath) => 0;
    short GetExtIoValue(short mdl, out ushort value) { value = 0; return 0; }
    short GetExtDoValue(short mdl, out ushort value) { value = 0; return 0; }
    short SetExtIoBit(short mdl, short index, ushort value) => 0;
    short ClrSts(short axis, short count = 1);
    short ZeroPos(short axis, short count = 1);
    short AxisOn(short axis);
    short AxisOff(short axis);
    short GetSts(short axis, out int status);
    short GetPrfPos(short profile, out double pos);
    short PrfTrap(short profile);
    short GetTrapPrm(short profile, out GtsNativeBridge.TTrapPrm prm);
    short SetTrapPrm(short profile, ref GtsNativeBridge.TTrapPrm prm);
    short SetVel(short profile, double vel);
    short SetPos(short profile, int pos);
    short Update(int mask);
    short Stop(int mask, int option);
    short HomeInit() => 0;
    short GetHomePrm(short axis, out GtsNativeBridge.THomePrm prm);
    short GoHome(short axis, ref GtsNativeBridge.THomePrm prm);
    short GetHomeStatus(short axis, out GtsNativeBridge.THomeStatus status);
    short GetDi(short diType, out int value);
    short GetDo(short doType, out int value);
    short SetDoBit(short doType, short doIndex, short value);

    // Coordinate interpolation & Look-Ahead
    short SetCrdPrm(short crd, ref GtsNativeBridge.TCrdPrm crdPrm);
    short CrdClear(short crd, short fifo = 0);
    short CrdSpace(short crd, out int space, short fifo = 0);
    short InitLookAhead(short crd, short fifo, double t, double accMax, short n);
    short CrdDataFlush(short crd, short fifo = 0);
    short LnXY(short crd, int x, int y, double synVel, double synAcc, double velEnd = 0, short fifo = 0);
    short LnXYZ(short crd, int x, int y, int z, double synVel, double synAcc, double velEnd = 0, short fifo = 0);
    short BufIO(short crd, ushort doType, ushort doMask, ushort doValue, short fifo = 0);
    short BufDelay(short crd, ushort delayMs, short fifo = 0);
    short CrdStart(short mask, short option = 0);
    short CrdStatus(short crd, out short run, out int segment, short fifo = 0);
}

/// <summary>
/// Direct P/Invoke implementation forwarding to 64-bit Googoltech gts.dll.
/// </summary>
public sealed class NativeGtsApi : IGtsApi
{
    private readonly string? _hintFolder;
    private readonly IReadOnlyList<string>? _additionalTpsFolders;
    private IntPtr _lookAheadBuf = IntPtr.Zero;
    private int _lookAheadCapacity;

    public NativeGtsApi(string? profileSourceFolder = null, IEnumerable<string>? additionalTpsFolders = null)
    {
        _hintFolder = profileSourceFolder;
        _additionalTpsFolders = additionalTpsFolders?.ToList();
    }

    public bool EnsureLoaded(out string? resolvedPath)
    {
        resolvedPath = GtsNativeBridge.FindGtsDllPath(_hintFolder, _additionalTpsFolders);
        if (resolvedPath == null) return false;
        return NativeLibrary.TryLoad(resolvedPath, out _);
    }

    public short SetCardNo(short cardNo) => GtsNativeBridge.GT_SetCardNo(cardNo);
    public short Open(short channel = 0, short param = 1) => GtsNativeBridge.GT_Open(channel, param);
    public short Close() => GtsNativeBridge.GT_Close();
    public short Reset() => GtsNativeBridge.GT_Reset();
    public short LoadConfig(string configPath) => GtsNativeBridge.GT_LoadConfig(configPath);

    public short OpenExtMdl(string dllName = "gts.dll")
    {
        try { return GtsNativeBridge.GT_OpenExtMdl(dllName); }
        catch (EntryPointNotFoundException) { return 0; }
    }

    public short CloseExtMdl()
    {
        try { return GtsNativeBridge.GT_CloseExtMdl(); }
        catch (EntryPointNotFoundException) { return 0; }
    }

    public short LoadExtConfig(string configPath)
    {
        try { return GtsNativeBridge.GT_LoadExtConfig(configPath); }
        catch (EntryPointNotFoundException) { return 0; }
    }

    public short GetExtIoValue(short mdl, out ushort value)
    {
        try { return GtsNativeBridge.GT_GetExtIoValue(mdl, out value); }
        catch (EntryPointNotFoundException) { value = 0; return 0; }
    }

    public short GetExtDoValue(short mdl, out ushort value)
    {
        try { return GtsNativeBridge.GT_GetExtDoValue(mdl, out value); }
        catch (EntryPointNotFoundException) { value = 0; return 0; }
    }

    public short SetExtIoBit(short mdl, short index, ushort value)
    {
        try { return GtsNativeBridge.GT_SetExtIoBit(mdl, index, value); }
        catch (EntryPointNotFoundException) { return 0; }
    }
    public short ClrSts(short axis, short count = 1) => GtsNativeBridge.GT_ClrSts(axis, count);
    public short ZeroPos(short axis, short count = 1) => GtsNativeBridge.GT_ZeroPos(axis, count);
    public short AxisOn(short axis) => GtsNativeBridge.GT_AxisOn(axis);
    public short AxisOff(short axis) => GtsNativeBridge.GT_AxisOff(axis);
    public short GetSts(short axis, out int status) => GtsNativeBridge.GT_GetSts(axis, out status, 1, out _);
    public short GetPrfPos(short profile, out double pos) => GtsNativeBridge.GT_GetPrfPos(profile, out pos, 1, out _);
    public short PrfTrap(short profile) => GtsNativeBridge.GT_PrfTrap(profile);
    public short GetTrapPrm(short profile, out GtsNativeBridge.TTrapPrm prm) => GtsNativeBridge.GT_GetTrapPrm(profile, out prm);
    public short SetTrapPrm(short profile, ref GtsNativeBridge.TTrapPrm prm) => GtsNativeBridge.GT_SetTrapPrm(profile, ref prm);
    public short SetVel(short profile, double vel) => GtsNativeBridge.GT_SetVel(profile, vel);
    public short SetPos(short profile, int pos) => GtsNativeBridge.GT_SetPos(profile, pos);
    public short Update(int mask) => GtsNativeBridge.GT_Update(mask);
    public short Stop(int mask, int option) => GtsNativeBridge.GT_Stop(mask, option);

    public short HomeInit()
    {
        try { return GtsNativeBridge.GT_HomeInit(); }
        catch (EntryPointNotFoundException) { return 0; }
    }

    public short GetHomePrm(short axis, out GtsNativeBridge.THomePrm prm) => GtsNativeBridge.GT_GetHomePrm(axis, out prm);
    public short GoHome(short axis, ref GtsNativeBridge.THomePrm prm) => GtsNativeBridge.GT_GoHome(axis, ref prm);
    public short GetHomeStatus(short axis, out GtsNativeBridge.THomeStatus status) => GtsNativeBridge.GT_GetHomeStatus(axis, out status);
    public short GetDi(short diType, out int value) => GtsNativeBridge.GT_GetDi(diType, out value);
    public short GetDo(short doType, out int value) => GtsNativeBridge.GT_GetDo(doType, out value);
    public short SetDoBit(short doType, short doIndex, short value) => GtsNativeBridge.GT_SetDoBit(doType, doIndex, value);

    public short SetCrdPrm(short crd, ref GtsNativeBridge.TCrdPrm crdPrm) => GtsNativeBridge.GT_SetCrdPrm(crd, ref crdPrm);
    public short CrdClear(short crd, short fifo = 0) => GtsNativeBridge.GT_CrdClear(crd, fifo);
    public short CrdSpace(short crd, out int space, short fifo = 0) => GtsNativeBridge.GT_CrdSpace(crd, out space, fifo);
    public short InitLookAhead(short crd, short fifo, double t, double accMax, short n)
    {
        int cap = Math.Max((int)n, 1);
        if (_lookAheadBuf == IntPtr.Zero || cap > _lookAheadCapacity)
        {
            if (_lookAheadBuf != IntPtr.Zero)
                Marshal.FreeHGlobal(_lookAheadBuf);
            _lookAheadBuf = Marshal.AllocHGlobal(cap * 512);
            _lookAheadCapacity = cap;
        }
        return GtsNativeBridge.GT_InitLookAhead(crd, fifo, t, accMax, n, _lookAheadBuf);
    }
    public short CrdDataFlush(short crd, short fifo = 0) => GtsNativeBridge.GT_CrdData(crd, IntPtr.Zero, fifo);
    public short LnXY(short crd, int x, int y, double synVel, double synAcc, double velEnd = 0, short fifo = 0) => GtsNativeBridge.GT_LnXY(crd, x, y, synVel, synAcc, velEnd, fifo);
    public short LnXYZ(short crd, int x, int y, int z, double synVel, double synAcc, double velEnd = 0, short fifo = 0) => GtsNativeBridge.GT_LnXYZ(crd, x, y, z, synVel, synAcc, velEnd, fifo);
    public short BufIO(short crd, ushort doType, ushort doMask, ushort doValue, short fifo = 0) => GtsNativeBridge.GT_BufIO(crd, doType, doMask, doValue, fifo);
    public short BufDelay(short crd, ushort delayMs, short fifo = 0) => GtsNativeBridge.GT_BufDelay(crd, delayMs, fifo);
    public short CrdStart(short mask, short option = 0) => GtsNativeBridge.GT_CrdStart(mask, option);
    public short CrdStatus(short crd, out short run, out int segment, short fifo = 0) => GtsNativeBridge.GT_CrdStatus(crd, out run, out segment, fifo);
}
