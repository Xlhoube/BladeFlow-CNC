import type { CutOperationType, MachineProfile, VectorLayer } from '../types/cnc';

export interface TpsToolDef {
  code: number;
  label: string;
  shortLabel: string;
  operation: CutOperationType;
  defaultColorHex: string;
}

export const IGNORE_TOOL_CODE = -1;
export const IGNORE_COLOR_HEX = '#64748B';

export const TPS_TOOLS: TpsToolDef[] = [
  { code: 0, label: 'Faca Oscilante (EOT)', shortLabel: 'Faca Oscilante', operation: 'OscillatingKnife', defaultColorHex: '#EF4444' },
  { code: 1, label: 'Caneta / Traço (Pen)', shortLabel: 'Caneta', operation: 'Pen', defaultColorHex: '#22C55E' },
  { code: 2, label: 'Roda de Vinco (Creasing)', shortLabel: 'Vinco', operation: 'CreasingWheel', defaultColorHex: '#F59E0B' },
  { code: 3, label: 'Marcador / Caneta 2', shortLabel: 'Marcador / Caneta 2', operation: 'Pen', defaultColorHex: '#EC4899' },
  { code: 4, label: 'Meio Corte (Half Cut)', shortLabel: 'Meio Corte', operation: 'KissCut', defaultColorHex: '#A855F7' },
  { code: 5, label: 'Furador (Punch)', shortLabel: 'Furador (Punch)', operation: 'OscillatingKnife', defaultColorHex: '#F43F5E' },
  { code: 6, label: 'Faca de Arrasto / Kiss-Cut (Drag Knife)', shortLabel: 'Drag Knife', operation: 'KissCut', defaultColorHex: '#3B82F6' },
  { code: 7, label: 'Fresa / Router', shortLabel: 'Fresa / Router', operation: 'Router', defaultColorHex: '#06B6D4' },
  { code: 8, label: 'Cortador de Fita (Tape cutter)', shortLabel: 'Cortador de Fita', operation: 'OscillatingKnife', defaultColorHex: '#14B8A6' },
  { code: 9, label: 'Faca Pneumática (POT)', shortLabel: 'Faca Pneumática', operation: 'OscillatingKnife', defaultColorHex: '#F97316' },
  { code: 10, label: 'Faca Rotativa (DRT)', shortLabel: 'Faca Rotativa', operation: 'OscillatingKnife', defaultColorHex: '#EAB308' },
  { code: 13, label: 'V-Cut 45°', shortLabel: 'V-Cut 45°', operation: 'OscillatingKnife', defaultColorHex: '#8B5CF6' },
];

const BY_CODE = new Map<number, TpsToolDef>(TPS_TOOLS.map((t) => [t.code, t]));

export function isValidHexColor(hex?: string | null): hex is string {
  return Boolean(hex && /^#[0-9a-fA-F]{6}$/.test(hex.trim()));
}

export function normalizeHexColor(hex?: string | null, fallback = '#22D3EE'): string {
  if (isValidHexColor(hex)) {
    return hex.trim().toUpperCase();
  }
  return isValidHexColor(fallback) ? fallback.trim().toUpperCase() : '#22D3EE';
}

export function getToolDef(toolCode: number): TpsToolDef | undefined {
  return BY_CODE.get(toolCode);
}

export function getToolLabel(toolCode: number): string {
  if (toolCode === IGNORE_TOOL_CODE) return 'Ignorar';
  return BY_CODE.get(toolCode)?.label ?? `Ferramenta ${toolCode}`;
}

export function getToolShortLabel(toolCode: number): string {
  if (toolCode === IGNORE_TOOL_CODE) return 'Ignorar';
  return BY_CODE.get(toolCode)?.shortLabel ?? `Ferramenta ${toolCode}`;
}

export function getDefaultToolColor(toolCode: number): string {
  if (toolCode === IGNORE_TOOL_CODE) return IGNORE_COLOR_HEX;
  return BY_CODE.get(toolCode)?.defaultColorHex ?? '#22D3EE';
}

export function getToolColor(
  toolColors: Record<string, string> | Record<number, string> | undefined,
  toolCode: number,
  fallback?: string
): string {
  if (toolCode === IGNORE_TOOL_CODE) return IGNORE_COLOR_HEX;
  if (toolColors) {
    const raw = (toolColors as Record<string, string | undefined>)[String(toolCode)];
    if (isValidHexColor(raw)) {
      return raw.trim().toUpperCase();
    }
  }
  if (isValidHexColor(fallback)) {
    return fallback.trim().toUpperCase();
  }
  return getDefaultToolColor(toolCode);
}

export function buildToolColorMap(
  toolColors?: Record<string, string> | Record<number, string>
): Record<number, string> {
  const map: Record<number, string> = {};
  for (const t of TPS_TOOLS) {
    map[t.code] = t.defaultColorHex;
  }
  if (toolColors) {
    for (const [k, v] of Object.entries(toolColors)) {
      const code = Number(k);
      if (Number.isInteger(code) && code >= 0 && isValidHexColor(v)) {
        map[code] = v.trim().toUpperCase();
      }
    }
  }
  return map;
}

export function defaultToolCodeForOperation(op: CutOperationType): number {
  switch (op) {
    case 'OscillatingKnife':
      return 0;
    case 'Pen':
      return 1;
    case 'CreasingWheel':
      return 2;
    case 'KissCut':
      return 6;
    case 'Router':
      return 7;
    case 'Ignore':
      return IGNORE_TOOL_CODE;
    default:
      return 0;
  }
}

export function toolCodeToOperation(toolCode: number): CutOperationType {
  if (toolCode === IGNORE_TOOL_CODE) return 'Ignore';
  return BY_CODE.get(toolCode)?.operation ?? 'OscillatingKnife';
}

export const AKI_SUPPORTED_TOOL_CODES = new Set<number>([0, 6, 9]);

export function toolSupportsAki(toolCode: number): boolean {
  return AKI_SUPPORTED_TOOL_CODES.has(toolCode);
}

export function getContrastText(hex: string): string {
  const clean = hex.replace('#', '');
  if (clean.length !== 6) return '#f8fafc';
  const r = parseInt(clean.slice(0, 2), 16);
  const g = parseInt(clean.slice(2, 4), 16);
  const b = parseInt(clean.slice(4, 6), 16);
  if (Number.isNaN(r) || Number.isNaN(g) || Number.isNaN(b)) return '#f8fafc';
  const luma = 0.299 * r + 0.587 * g + 0.114 * b;
  return luma > 145 ? '#090d14' : '#f8fafc';
}

export interface ResolvedLayerTool {
  toolCode: number;
  operation: CutOperationType;
  colorHex: string;
  shortLabel: string;
  mountedHeadIndex: number;
}

export function resolveLayerTool(layer: VectorLayer, profile: MachineProfile): ResolvedLayerTool {
  if (layer.operation === 'Ignore' || layer.toolCode === IGNORE_TOOL_CODE) {
    return {
      toolCode: IGNORE_TOOL_CODE,
      operation: 'Ignore',
      colorHex: IGNORE_COLOR_HEX,
      shortLabel: 'Ignorar',
      mountedHeadIndex: -1,
    };
  }

  const toolCode =
    typeof layer.toolCode === 'number' && layer.toolCode >= 0
      ? layer.toolCode
      : defaultToolCodeForOperation(layer.operation);

  const mountedSlots = (profile.cutters || [])
    .filter((c) => c.index >= 0 && c.index <= 2)
    .sort((a, b) => a.index - b.index);

  const exactSlot = mountedSlots.find(
    (c) => c.index === layer.headIndex && c.currentTool === toolCode
  );
  const match =
    exactSlot ||
    mountedSlots.find((c) => c.active && c.currentTool === toolCode) ||
    mountedSlots.find((c) => c.currentTool === toolCode);

  const mountedHeadIndex = match ? match.index : -1;
  const colorHex = getToolColor(profile.toolColors, toolCode, match?.colorHex);

  return {
    toolCode,
    operation: toolCodeToOperation(toolCode),
    colorHex,
    shortLabel: getToolShortLabel(toolCode),
    mountedHeadIndex,
  };
}
