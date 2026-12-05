import type { MachineProfile } from '../types/cnc';

export const MIN_VACUUM_ZONES_X = 1;
export const MAX_VACUUM_ZONES_X = 8;
export const MIN_VACUUM_ZONES_Y = 1;
export const MAX_VACUUM_ZONES_Y = 4;

export function normalizeVacuumGrid(cols: number, rows: number): { cols: number; rows: number } {
  const c = Math.max(MIN_VACUUM_ZONES_X, Math.min(MAX_VACUUM_ZONES_X, Math.round(cols) || 1));
  const r = Math.max(MIN_VACUUM_ZONES_Y, Math.min(MAX_VACUUM_ZONES_Y, Math.round(rows) || 1));
  return { cols: c, rows: r };
}

export function computeDefaultVacuumGrid(widthMm: number, heightMm: number): { cols: number; rows: number } {
  const cols =
    widthMm < 800
      ? 1
      : widthMm < 1800
        ? 2
        : widthMm < 2800
          ? 3
          : widthMm < 3800
            ? 4
            : widthMm < 4800
              ? 5
              : 6;

  const rows =
    heightMm < 900
      ? 1
      : heightMm < 2100
        ? 2
        : heightMm < 3200
          ? 3
          : 4;

  return { cols, rows };
}

export function resolveProfileVacuumGrid(profile: Pick<MachineProfile, 'tableWidthMm' | 'tableHeightMm' | 'vacuumZonesX' | 'vacuumZonesY'>): {
  cols: number;
  rows: number;
  count: number;
} {
  const fallback = computeDefaultVacuumGrid(profile.tableWidthMm, profile.tableHeightMm);
  const rawCols = typeof profile.vacuumZonesX === 'number' && profile.vacuumZonesX > 0 ? profile.vacuumZonesX : fallback.cols;
  const rawRows = typeof profile.vacuumZonesY === 'number' && profile.vacuumZonesY > 0 ? profile.vacuumZonesY : fallback.rows;
  const { cols, rows } = normalizeVacuumGrid(rawCols, rawRows);
  return { cols, rows, count: cols * rows };
}

export function getVacuumZoneLabel(
  idx: number,
  col: number,
  row: number,
  cols: number,
  rows: number,
  compact = false
): string {
  if (compact) return `Z${idx + 1}`;
  if (cols === 1 && rows === 1) return 'Z1 Mesa Completa';
  if (cols === 2 && rows === 2) {
    return ['Z1 Frente-Esq', 'Z2 Frente-Dir', 'Z3 Trás-Esq', 'Z4 Trás-Dir'][idx] ?? `Z${idx + 1}`;
  }
  if (rows === 1 && cols === 2) {
    return col === 0 ? 'Z1 Esq' : 'Z2 Dir';
  }
  if (cols === 1 && rows === 2) {
    return row === 0 ? 'Z1 Frente' : 'Z2 Trás';
  }
  if (rows === 1) {
    return `Z${idx + 1}`;
  }
  const rowTag = row === 0 ? 'Frente' : row === rows - 1 ? 'Trás' : `F${row + 1}`;
  return `Z${idx + 1} ${rowTag}`;
}
