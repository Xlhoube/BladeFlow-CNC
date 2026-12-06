import type { MachineProfile, VectorLayer } from '../types/cnc';
import {
  getToolColor,
  IGNORE_COLOR_HEX,
  IGNORE_TOOL_CODE,
  toolCodeToOperation,
} from './tools';

export type LayerToolTarget =
  | { kind: 'slot'; headIndex: number }
  | { kind: 'tool'; toolCode: number }
  | { kind: 'ignore' };

export function pointToSegmentDistancePx(
  px: number,
  py: number,
  ax: number,
  ay: number,
  bx: number,
  by: number
): number {
  const dx = bx - ax;
  const dy = by - ay;
  const lenSq = dx * dx + dy * dy;
  if (lenSq <= 1e-6) return Math.hypot(px - ax, py - ay);
  const t = Math.max(0, Math.min(1, ((px - ax) * dx + (py - ay) * dy) / lenSq));
  return Math.hypot(px - (ax + t * dx), py - (ay + t * dy));
}

export function hitTestLayerAtScreen(
  layers: VectorLayer[],
  toScreen: (mx: number, my: number) => { sx: number; sy: number },
  sx: number,
  sy: number,
  tolerancePx = 10
): string | null {
  let bestId: string | null = null;
  let bestDist = tolerancePx;

  for (const layer of layers) {
    if (!layer.visible) continue;
    for (const path of layer.paths) {
      if (path.points.length < 2) continue;
      let prev = toScreen(path.points[0].x, path.points[0].y);
      for (let i = 1; i < path.points.length; i++) {
        const next = toScreen(path.points[i].x, path.points[i].y);
        const d = pointToSegmentDistancePx(sx, sy, prev.sx, prev.sy, next.sx, next.sy);
        if (d <= bestDist) {
          bestDist = d;
          bestId = layer.id;
        }
        prev = next;
      }
    }
  }

  return bestId;
}

export function segmentIntersectsRectPx(
  ax: number,
  ay: number,
  bx: number,
  by: number,
  minX: number,
  minY: number,
  maxX: number,
  maxY: number
): boolean {
  if (
    Math.max(ax, bx) < minX ||
    Math.min(ax, bx) > maxX ||
    Math.max(ay, by) < minY ||
    Math.min(ay, by) > maxY
  ) {
    return false;
  }

  const dx = bx - ax;
  const dy = by - ay;
  let t0 = 0;
  let t1 = 1;

  const checks: [number, number][] = [
    [-dx, ax - minX],
    [dx, maxX - ax],
    [-dy, ay - minY],
    [dy, maxY - ay],
  ];

  for (const [p, q] of checks) {
    if (Math.abs(p) <= 1e-9) {
      if (q < 0) return false;
    } else {
      const r = q / p;
      if (p < 0) {
        if (r > t1) return false;
        if (r > t0) t0 = r;
      } else {
        if (r < t0) return false;
        if (r < t1) t1 = r;
      }
    }
  }

  return t0 <= t1;
}

export function hitTestLayersInScreenRect(
  layers: VectorLayer[],
  toScreen: (mx: number, my: number) => { sx: number; sy: number },
  x1: number,
  y1: number,
  x2: number,
  y2: number
): string[] {
  const minX = Math.min(x1, x2);
  const maxX = Math.max(x1, x2);
  const minY = Math.min(y1, y2);
  const maxY = Math.max(y1, y2);
  const matched: string[] = [];

  for (const layer of layers) {
    if (!layer.visible) continue;
    let hit = false;
    for (const path of layer.paths) {
      if (path.points.length < 2) continue;
      let prev = toScreen(path.points[0].x, path.points[0].y);
      for (let i = 1; i < path.points.length; i++) {
        const next = toScreen(path.points[i].x, path.points[i].y);
        if (segmentIntersectsRectPx(prev.sx, prev.sy, next.sx, next.sy, minX, minY, maxX, maxY)) {
          hit = true;
          break;
        }
        prev = next;
      }
      if (hit) break;
    }
    if (hit && !matched.includes(layer.id)) {
      matched.push(layer.id);
    }
  }

  return matched;
}

export function computeLayerBounds(
  layer: VectorLayer
): { minX: number; minY: number; maxX: number; maxY: number } | null {
  return computeCombinedLayersBounds([layer]);
}

export function computeCombinedLayersBounds(
  layers: VectorLayer[]
): { minX: number; minY: number; maxX: number; maxY: number } | null {
  let minX = Infinity;
  let minY = Infinity;
  let maxX = -Infinity;
  let maxY = -Infinity;
  for (const layer of layers) {
    for (const path of layer.paths) {
      for (const pt of path.points) {
        if (pt.x < minX) minX = pt.x;
        if (pt.y < minY) minY = pt.y;
        if (pt.x > maxX) maxX = pt.x;
        if (pt.y > maxY) maxY = pt.y;
      }
    }
  }
  if (!Number.isFinite(minX)) return null;
  return { minX, minY, maxX, maxY };
}

export function buildLayerToolUpdate(
  layer: VectorLayer,
  profile: MachineProfile,
  target: LayerToolTarget
): VectorLayer {
  if (target.kind === 'ignore') {
    return {
      ...layer,
      toolCode: IGNORE_TOOL_CODE,
      headIndex: -1,
      operation: 'Ignore',
      colorHex: IGNORE_COLOR_HEX,
    };
  }

  const mountedCutters = [0, 1, 2]
    .map((idx) => profile.cutters.find((c) => c.index === idx))
    .filter((c): c is NonNullable<typeof c> => Boolean(c));

  if (target.kind === 'slot') {
    const slot = mountedCutters.find((c) => c.index === target.headIndex);
    const fallbackCode = target.headIndex === 0 ? 0 : target.headIndex === 1 ? 6 : 7;
    const toolCode = slot?.currentTool ?? fallbackCode;
    return {
      ...layer,
      toolCode,
      headIndex: target.headIndex,
      operation: toolCodeToOperation(toolCode),
      colorHex: getToolColor(profile.toolColors, toolCode, slot?.colorHex),
    };
  }

  const mountedForCode = mountedCutters.find((c) => c.currentTool === target.toolCode);
  return {
    ...layer,
    toolCode: target.toolCode,
    headIndex: mountedForCode ? mountedForCode.index : -1,
    operation: toolCodeToOperation(target.toolCode),
    colorHex: getToolColor(profile.toolColors, target.toolCode, mountedForCode?.colorHex),
  };
}
