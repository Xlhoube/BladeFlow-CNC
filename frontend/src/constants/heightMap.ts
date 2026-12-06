import type { HeightMapDto, MachineProfile } from '../types/cnc';

export function resolveActiveHeightMap(profile: MachineProfile | null | undefined): HeightMapDto | null {
  if (!profile) return null;
  const preferLocal =
    Boolean(profile.heightMap?.useTemporaryLocalMap) || Boolean(profile.localHeightMap?.enabled);
  if (preferLocal && profile.localHeightMap?.stats?.hasData) {
    return profile.localHeightMap;
  }
  return profile.heightMap ?? null;
}

export function sampleGridDeltaMm(grid: HeightMapDto | null | undefined, x: number, y: number, clampToBounds = true): number | null {
  if (!grid || !grid.stats?.hasData || !grid.zGrid || grid.countX <= 0 || grid.countY <= 0) {
    return null;
  }

  if (!clampToBounds && (x < grid.startX || x > grid.startX + grid.sizeX || y < grid.startY || y > grid.startY + grid.sizeY)) {
    return null;
  }

  const cx = Math.min(grid.countX, grid.zGrid.length);
  const cy = Math.min(grid.countY, grid.zGrid[0]?.length ?? 0);
  if (cx <= 0 || cy <= 0) return null;

  const refZ = Math.abs(grid.stats.referenceZ) > 1e-6 ? grid.stats.referenceZ : grid.stats.meanZ;
  const cellOrRef = (v: number) =>
    !Number.isFinite(v) || (Math.abs(v) <= 1e-6 && Math.abs(grid.stats.meanZ) > 1) ? refZ : v;

  const stepX = cx > 1 && grid.sizeX > 0 ? grid.sizeX / (cx - 1) : 1;
  const stepY = cy > 1 && grid.sizeY > 0 ? grid.sizeY / (cy - 1) : 1;

  const fx = Math.max(0, Math.min(cx - 1, (x - grid.startX) / stepX));
  const fy = Math.max(0, Math.min(cy - 1, (y - grid.startY) / stepY));

  const x0 = Math.floor(fx);
  const y0 = Math.floor(fy);
  const x1 = Math.min(x0 + 1, cx - 1);
  const y1 = Math.min(y0 + 1, cy - 1);
  const tx = fx - x0;
  const ty = fy - y0;

  const z00 = cellOrRef(grid.zGrid[x0]?.[y0] ?? refZ);
  const z10 = cellOrRef(grid.zGrid[x1]?.[y0] ?? refZ);
  const z01 = cellOrRef(grid.zGrid[x0]?.[y1] ?? refZ);
  const z11 = cellOrRef(grid.zGrid[x1]?.[y1] ?? refZ);

  const z0 = z00 + (z10 - z00) * tx;
  const z1 = z01 + (z11 - z01) * tx;
  const interp = z0 + (z1 - z0) * ty;
  return Math.max(-5, Math.min(5, interp - refZ));
}

export function sampleProfileHeightDeltaMm(profile: MachineProfile | null | undefined, x: number, y: number): number | null {
  if (!profile) return null;
  const preferLocal =
    Boolean(profile.heightMap?.useTemporaryLocalMap) || Boolean(profile.localHeightMap?.enabled);
  if (preferLocal && profile.localHeightMap?.stats?.hasData) {
    const localDelta = sampleGridDeltaMm(profile.localHeightMap, x, y, false);
    if (localDelta !== null) return localDelta;
  }
  return sampleGridDeltaMm(profile.heightMap, x, y, true);
}

/**
 * Maps signed Z deviation (deltaMm) to a clean RGBA color string:
 * Negative (low spot) -> Sky/Blue, ~0 -> Emerald, Positive (high spot) -> Amber/Red.
 */
export function heightDeltaToRgba(deltaMm: number, maxAbsDeltaMm = 0.5, alpha = 0.45): string {
  const span = Math.max(0.05, maxAbsDeltaMm);
  const norm = Math.max(-1, Math.min(1, deltaMm / span));
  let r: number;
  let g: number;
  let b: number;
  if (norm < 0) {
    const t = -norm; // 0 -> emerald, 1 -> blue
    r = Math.round(16 * (1 - t) + 59 * t);
    g = Math.round(185 * (1 - t) + 130 * t);
    b = Math.round(129 * (1 - t) + 246 * t);
  } else {
    const t = norm; // 0 -> emerald, 1 -> red/amber
    r = Math.round(16 * (1 - t) + 239 * t);
    g = Math.round(185 * (1 - t) + 68 * t);
    b = Math.round(129 * (1 - t) + 68 * t);
  }
  return `rgba(${r}, ${g}, ${b}, ${alpha})`;
}
