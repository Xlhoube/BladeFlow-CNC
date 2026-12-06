using System;
using System.Collections.Generic;
using System.Linq;
using BladeFlow.Core.Models;

namespace BladeFlow.Core.Config;

public sealed record TpsToolDefinition(
    int Code,
    string Label,
    string ShortLabel,
    CutOperationType Operation,
    string DefaultColorHex);

/// <summary>
/// Canonical catalog of TPS tools, their default colors, operation mappings,
/// and synchronization helpers ensuring colors belong to tools rather than slots.
/// </summary>
public static class TpsToolCatalog
{
    public const int IgnoreToolCode = -1;
    public const string IgnoreColorHex = "#64748B";

    public static readonly IReadOnlyList<TpsToolDefinition> AllTools = new List<TpsToolDefinition>
    {
        new(0, "Faca Oscilante (EOT)", "Faca Oscilante", CutOperationType.OscillatingKnife, "#EF4444"),
        new(1, "Caneta / Traço (Pen)", "Caneta", CutOperationType.Pen, "#22C55E"),
        new(2, "Roda de Vinco (Creasing)", "Vinco", CutOperationType.CreasingWheel, "#F59E0B"),
        new(3, "Marcador / Caneta 2", "Marcador / Caneta 2", CutOperationType.Pen, "#EC4899"),
        new(4, "Meio Corte (Half Cut)", "Meio Corte", CutOperationType.KissCut, "#A855F7"),
        new(5, "Furador (Punch)", "Furador (Punch)", CutOperationType.OscillatingKnife, "#F43F5E"),
        new(6, "Faca de Arrasto / Kiss-Cut (Drag Knife)", "Drag Knife", CutOperationType.KissCut, "#3B82F6"),
        new(7, "Fresa / Router", "Fresa / Router", CutOperationType.Router, "#06B6D4"),
        new(8, "Cortador de Fita (Tape cutter)", "Cortador de Fita", CutOperationType.OscillatingKnife, "#14B8A6"),
        new(9, "Faca Pneumática (POT)", "Faca Pneumática", CutOperationType.OscillatingKnife, "#F97316"),
        new(10, "Faca Rotativa (DRT)", "Faca Rotativa", CutOperationType.OscillatingKnife, "#EAB308"),
        new(13, "V-Cut 45°", "V-Cut 45°", CutOperationType.OscillatingKnife, "#8B5CF6"),
    };

    private static readonly Dictionary<int, TpsToolDefinition> ByCode =
        AllTools.ToDictionary(t => t.Code);

    public static bool IsValidHexColor(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex))
            return false;

        string trimmed = hex.Trim();
        if (trimmed.Length != 7 || trimmed[0] != '#')
            return false;

        for (int i = 1; i < 7; i++)
        {
            char c = trimmed[i];
            bool isHex = (c >= '0' && c <= '9')
                         || (c >= 'a' && c <= 'f')
                         || (c >= 'A' && c <= 'F');
            if (!isHex)
                return false;
        }

        return true;
    }

    public static string NormalizeHexColor(string? hex, string fallback = "#22D3EE")
    {
        if (IsValidHexColor(hex))
            return hex!.Trim().ToUpperInvariant();

        return IsValidHexColor(fallback)
            ? fallback.Trim().ToUpperInvariant()
            : "#22D3EE";
    }

    public static string GetDefaultColor(int toolCode)
    {
        if (toolCode == IgnoreToolCode)
            return IgnoreColorHex;

        return ByCode.TryGetValue(toolCode, out var def)
            ? def.DefaultColorHex
            : "#22D3EE";
    }

    public static Dictionary<int, string> BuildDefaultToolColors()
    {
        var map = new Dictionary<int, string>(AllTools.Count);
        foreach (var tool in AllTools)
            map[tool.Code] = tool.DefaultColorHex;
        return map;
    }

    public static string ResolveToolColor(IDictionary<int, string>? toolColors, int toolCode)
    {
        if (toolCode == IgnoreToolCode)
            return IgnoreColorHex;

        if (toolColors != null &&
            toolColors.TryGetValue(toolCode, out var hex) &&
            IsValidHexColor(hex))
        {
            return hex.Trim().ToUpperInvariant();
        }

        return GetDefaultColor(toolCode);
    }

    public static int DefaultToolCodeForOperation(CutOperationType op) => op switch
    {
        CutOperationType.OscillatingKnife => 0,
        CutOperationType.Pen => 1,
        CutOperationType.CreasingWheel => 2,
        CutOperationType.KissCut => 6,
        CutOperationType.Router => 7,
        CutOperationType.Ignore => IgnoreToolCode,
        _ => 0
    };

    public static CutOperationType ToOperationType(int toolCode)
    {
        if (toolCode == IgnoreToolCode)
            return CutOperationType.Ignore;

        return ByCode.TryGetValue(toolCode, out var def)
            ? def.Operation
            : CutOperationType.OscillatingKnife;
    }

    public static string GetLabel(int toolCode)
    {
        if (toolCode == IgnoreToolCode)
            return "Ignorar";

        return ByCode.TryGetValue(toolCode, out var def)
            ? def.Label
            : $"Ferramenta {toolCode}";
    }

    /// <summary>
    /// O sensor de altura automático AKI apenas pode ser utilizado com EOT (0), Drag Knife (6) e POT (9).
    /// </summary>
    public static bool SupportsAki(int toolCode) => toolCode is 0 or 6 or 9;

    public static int? FindFirstAkiCompatibleHeadIndex(MachineProfile profile)
    {
        if (profile?.Cutters == null)
            return null;

        var compatible = profile.Cutters
            .Where(c => c.Index >= 0 && c.Index <= 2 && SupportsAki(c.CurrentTool))
            .OrderByDescending(c => c.Active)
            .ThenBy(c => c.Index)
            .FirstOrDefault();

        return compatible?.Index;
    }

    public static void SyncProfileToolColors(MachineProfile profile, IDictionary<int, string>? savedOverrides = null)
    {
        profile.ToolColors ??= new Dictionary<int, string>();

        foreach (var tool in AllTools)
        {
            if (!profile.ToolColors.TryGetValue(tool.Code, out var existing) || !IsValidHexColor(existing))
                profile.ToolColors[tool.Code] = tool.DefaultColorHex;
            else
                profile.ToolColors[tool.Code] = existing.Trim().ToUpperInvariant();
        }

        if (savedOverrides != null)
        {
            foreach (var (code, hex) in savedOverrides)
            {
                if (code >= 0 && IsValidHexColor(hex))
                    profile.ToolColors[code] = hex.Trim().ToUpperInvariant();
            }
        }

        if (profile.Cutters == null)
            return;

        foreach (var cutter in profile.Cutters)
        {
            string resolved = ResolveToolColor(profile.ToolColors, cutter.CurrentTool);
            if (cutter.CurrentTool >= 0)
                profile.ToolColors[cutter.CurrentTool] = resolved;
            cutter.ColorHex = resolved;
        }
    }

    public static void SyncDocumentLayersWithProfile(VectorDocument doc, MachineProfile profile)
    {
        if (doc?.Layers == null)
            return;

        var mountedSlots = (profile.Cutters ?? new List<CutterHeadConfig>())
            .Where(c => c.Index >= 0 && c.Index <= 2)
            .OrderBy(c => c.Index)
            .ToList();

        foreach (var layer in doc.Layers)
        {
            if (layer.Operation == CutOperationType.Ignore || layer.ToolCode == IgnoreToolCode)
            {
                layer.Operation = CutOperationType.Ignore;
                layer.ToolCode = IgnoreToolCode;
                layer.HeadIndex = -1;
                layer.ColorHex = IgnoreColorHex;
                continue;
            }

            int toolCode = layer.ToolCode is >= 0
                ? layer.ToolCode.Value
                : DefaultToolCodeForOperation(layer.Operation);

            layer.ToolCode = toolCode;
            layer.Operation = ToOperationType(toolCode);

            var exactSlot = mountedSlots.FirstOrDefault(c => c.Index == layer.HeadIndex && c.CurrentTool == toolCode);
            var match = exactSlot
                        ?? mountedSlots.FirstOrDefault(c => c.Active && c.CurrentTool == toolCode)
                        ?? mountedSlots.FirstOrDefault(c => c.CurrentTool == toolCode);

            layer.HeadIndex = match != null ? match.Index : -1;
            layer.ColorHex = ResolveToolColor(profile.ToolColors, toolCode);
        }
    }
}
