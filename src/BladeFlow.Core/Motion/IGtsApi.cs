using System;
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
    short GetHomePrm(short axis, out GtsNativeBridge.THomePrm prm);
    short GoHome(short axis, ref GtsNativeBridge.THomePrm prm);
    short GetHomeStatus(short axis, out GtsNativeBridge.THomeStatus status);
    short GetDi(short diType, out int value);
    short GetDo(short doType, out int value);
    short SetDoBit(short doType, short doIndex, short value);
}

/// <summary>
/// Direct P/Invoke implementation forwarding to 64-bit Googoltech gts.dll.
/// </summary>
public sealed class NativeGtsApi : IGtsApi
{
    private readonly string? _hintFolder;

    public NativeGtsApi(string? profileSourceFolder = null)
    {
        _hintFolder = profileSourceFolder;
    }

    public bool EnsureLoaded(out string? resolvedPath)
    {
        resolvedPath = GtsNativeBridge.FindGtsDllPath(_hintFolder);
        if (resolvedPath == null) return false;
        return NativeLibrary.TryLoad(resolvedPath, out _);
    }

    public short SetCardNo(short cardNo) => GtsNativeBridge.GT_SetCardNo(cardNo);
    public short Open(short channel = 0, short param = 1) => GtsNativeBridge.GT_Open(channel, param);
    public short Close() => GtsNativeBridge.GT_Close();
    public short Reset() => GtsNativeBridge.GT_Reset();
    public short LoadConfig(string configPath) => GtsNativeBridge.GT_LoadConfig(configPath);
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
    public short GetHomePrm(short axis, out GtsNativeBridge.THomePrm prm) => GtsNativeBridge.GT_GetHomePrm(axis, out prm);
    public short GoHome(short axis, ref GtsNativeBridge.THomePrm prm) => GtsNativeBridge.GT_GoHome(axis, ref prm);
    public short GetHomeStatus(short axis, out GtsNativeBridge.THomeStatus status) => GtsNativeBridge.GT_GetHomeStatus(axis, out status);
    public short GetDi(short diType, out int value) => GtsNativeBridge.GT_GetDi(diType, out value);
    public short GetDo(short doType, out int value) => GtsNativeBridge.GT_GetDo(doType, out value);
    public short SetDoBit(short doType, short doIndex, short value) => GtsNativeBridge.GT_SetDoBit(doType, doIndex, value);
}
