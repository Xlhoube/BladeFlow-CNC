import React, { useCallback, useEffect, useRef, useState } from 'react';
import { Eye, EyeOff, X } from 'lucide-react';
import type { ControllerState, CutPlan, CutterHeadConfig, MachineProfile, VectorDocument } from '../types/cnc';
import { getContrastText, getToolColor, getToolShortLabel, resolveLayerTool, TPS_TOOLS } from '../constants/tools';
import { getVacuumZoneLabel, resolveProfileVacuumGrid } from '../constants/vacuum';
import {
  computeLayerBounds,
  hitTestLayerAtScreen,
  type LayerToolTarget,
} from '../constants/canvasHitTest';
import {
  heightDeltaToRgba,
  resolveActiveHeightMap,
  sampleGridDeltaMm,
  sampleProfileHeightDeltaMm,
} from '../constants/heightMap';
import type { KeyboardJogTier } from '../constants/jog';

interface BedCanvasProps {
  profile: MachineProfile;
  document: VectorDocument;
  plan: CutPlan;
  state: ControllerState;
  showToolpath: boolean;
  showVacuumZones: boolean;
  fitSignal: number;
  activeJogTier?: KeyboardJogTier | null;
  nestingSheet?: { widthMm: number; heightMm: number } | null;
  selectedLayerId?: string | null;
  onSelectLayer?: (layerId: string | null) => void;
  onAssignLayerTool?: (layerId: string, target: LayerToolTarget) => void;
  onToggleLayerVisible?: (layerId: string) => void;
  onSetVacuumZone: (zoneIndex: number, enabled: boolean) => void;
  onFileDropped: (fileName: string, contentBase64: string) => void;
}

export const BedCanvas: React.FC<BedCanvasProps> = ({
  profile,
  document,
  plan,
  state,
  showToolpath,
  showVacuumZones,
  fitSignal,
  activeJogTier = null,
  nestingSheet = null,
  selectedLayerId = null,
  onSelectLayer,
  onAssignLayerTool,
  onToggleLayerVisible,
  onSetVacuumZone,
  onFileDropped,
}) => {
  const containerRef = useRef<HTMLDivElement | null>(null);
  const canvasRef = useRef<HTMLCanvasElement | null>(null);
  const [size, setSize] = useState({ width: 900, height: 600 });
  const [view, setView] = useState({ scale: 0.35, offsetX: 80, offsetY: 80 });
  const [cursorMm, setCursorMm] = useState({ x: 0, y: 0 });
  const [dragging, setDragging] = useState(false);
  const dragStartRef = useRef({ x: 0, y: 0, ox: 0, oy: 0, moved: false, button: 0 });
  const [dragOver, setDragOver] = useState(false);
  const [hoveredLayerId, setHoveredLayerId] = useState<string | null>(null);
  const vacuumZonesOnRef = useRef(state.io.vacuumZonesOn);
  vacuumZonesOnRef.current = state.io.vacuumZonesOn;
  const vacuumPaintRef = useRef<{
    active: boolean;
    targetState: boolean | null;
    visited: Set<number>;
  }>({ active: false, targetState: null, visited: new Set() });
  const [vacuumPaintMode, setVacuumPaintMode] = useState<'on' | 'off' | null>(null);
  const [hoveredZone, setHoveredZone] = useState<number | null>(null);

  const originPos = profile.originPosition || 'RightBottom';
  const isRight = originPos === 'RightBottom' || originPos === 'RightTop';
  const isTop = originPos === 'LeftTop' || originPos === 'RightTop';
  const xSign = isRight ? -1 : 1;
  const ySign = isTop ? 1 : -1;
  const { cols: vacCols, rows: vacRows } = resolveProfileVacuumGrid(profile);

  const fitBed = useCallback(() => {
    const pad = 48;
    const availW = Math.max(200, size.width - pad * 2);
    const availH = Math.max(200, size.height - pad * 2);
    const scale = Math.min(availW / profile.tableWidthMm, availH / profile.tableHeightMm);
    const ox = (size.width - profile.tableWidthMm * scale) * 0.5;
    const oy = (size.height - profile.tableHeightMm * scale) * 0.5;
    setView({ scale, offsetX: ox, offsetY: oy });
  }, [profile.tableWidthMm, profile.tableHeightMm, size.width, size.height]);

  useEffect(() => {
    const el = containerRef.current;
    if (!el) return;
    const ro = new ResizeObserver((entries) => {
      for (const entry of entries) {
        setSize({
          width: Math.max(300, Math.floor(entry.contentRect.width)),
          height: Math.max(240, Math.floor(entry.contentRect.height)),
        });
      }
    });
    ro.observe(el);
    return () => ro.disconnect();
  }, []);

  useEffect(() => {
    fitBed();
  }, [fitBed, fitSignal, profile.id]);

  // Coordinate conversions: machine mm (anchored at profile.originPosition) <-> canvas px (view.offset = bed top-left)
  const toScreen = useCallback(
    (mx: number, my: number) => ({
      sx: view.offsetX + (isRight ? profile.tableWidthMm - mx : mx) * view.scale,
      sy: view.offsetY + (isTop ? my : profile.tableHeightMm - my) * view.scale,
    }),
    [view, isRight, isTop, profile.tableWidthMm, profile.tableHeightMm]
  );

  const toMachine = useCallback(
    (sx: number, sy: number) => {
      const u = (sx - view.offsetX) / view.scale;
      const v = (sy - view.offsetY) / view.scale;
      return {
        mx: isRight ? profile.tableWidthMm - u : u,
        my: isTop ? v : profile.tableHeightMm - v,
      };
    },
    [view, isRight, isTop, profile.tableWidthMm, profile.tableHeightMm]
  );

  useEffect(() => {
    const canvas = canvasRef.current;
    if (!canvas) return;
    const dpr = window.devicePixelRatio || 1;
    canvas.width = size.width * dpr;
    canvas.height = size.height * dpr;
    const ctx = canvas.getContext('2d');
    if (!ctx) return;

    ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
    ctx.fillStyle = '#090d14';
    ctx.fillRect(0, 0, size.width, size.height);

    const bedLeft = view.offsetX;
    const bedTop = view.offsetY;
    const bedW = profile.tableWidthMm * view.scale;
    const bedH = profile.tableHeightMm * view.scale;

    // Machine bed surface
    ctx.fillStyle = '#111927';
    ctx.fillRect(bedLeft, bedTop, bedW, bedH);

    // Table surface HeightMap heatmap overlay (when model supports sensor & displayOnBed is enabled)
    const activeHm = profile.features.hasHeightMapSensor ? resolveActiveHeightMap(profile) : null;
    if (activeHm && activeHm.displayOnBed && activeHm.stats?.hasData && activeHm.zGrid?.length > 0) {
      const cx = Math.min(activeHm.countX, activeHm.zGrid.length);
      const cy = Math.min(activeHm.countY, activeHm.zGrid[0]?.length ?? 0);
      if (cx >= 2 && cy >= 2) {
        const refZ = Math.abs(activeHm.stats.referenceZ) > 1e-6 ? activeHm.stats.referenceZ : activeHm.stats.meanZ;
        const maxAbs = Math.max(0.15, activeHm.stats.rangeMm * 0.5);
        const stepX = activeHm.sizeX / (cx - 1);
        const stepY = activeHm.sizeY / (cy - 1);
        for (let ix = 0; ix < cx; ix++) {
          const x0 = Math.max(activeHm.startX, activeHm.startX + (ix - 0.5) * stepX);
          const x1 = Math.min(activeHm.startX + activeHm.sizeX, activeHm.startX + (ix + 0.5) * stepX);
          for (let iy = 0; iy < cy; iy++) {
            const raw = activeHm.zGrid[ix]?.[iy] ?? refZ;
            const val = Math.abs(raw) <= 1e-6 && Math.abs(activeHm.stats.meanZ) > 1 ? refZ : raw;
            const delta = Math.max(-5, Math.min(5, val - refZ));
            const y0 = Math.max(activeHm.startY, activeHm.startY + (iy - 0.5) * stepY);
            const y1 = Math.min(activeHm.startY + activeHm.sizeY, activeHm.startY + (iy + 0.5) * stepY);
            const pA = toScreen(x0, y0);
            const pB = toScreen(x1, y1);
            const rx = Math.min(pA.sx, pB.sx);
            const ry = Math.min(pA.sy, pB.sy);
            const rw = Math.max(1, Math.abs(pB.sx - pA.sx));
            const rh = Math.max(1, Math.abs(pB.sy - pA.sy));
            ctx.fillStyle = heightDeltaToRgba(delta, maxAbs, 0.36);
            ctx.fillRect(rx, ry, rw, rh);
          }
        }

        if (activeHm.useTemporaryLocalMap) {
          const lA = toScreen(activeHm.startX, activeHm.startY);
          const lB = toScreen(activeHm.startX + activeHm.sizeX, activeHm.startY + activeHm.sizeY);
          ctx.save();
          ctx.setLineDash([5, 4]);
          ctx.strokeStyle = 'rgba(245, 158, 11, 0.85)';
          ctx.lineWidth = 1.5;
          ctx.strokeRect(
            Math.min(lA.sx, lB.sx),
            Math.min(lA.sy, lB.sy),
            Math.abs(lB.sx - lA.sx),
            Math.abs(lB.sy - lA.sy)
          );
          ctx.restore();
        }
      }
    }

    // Vacuum zones (dynamic cols x rows across bed: row 0 = Frente, row vacRows-1 = Trás)
    if (showVacuumZones || vacuumPaintMode !== null) {
      const zw = bedW / vacCols;
      const zh = bedH / vacRows;
      const compactLabel = zw < 105;
      for (let row = 0; row < vacRows; row++) {
        for (let col = 0; col < vacCols; col++) {
          const idx = row * vacCols + col;
          const zx = bedLeft + col * zw;
          const zy = bedTop + (vacRows - 1 - row) * zh;
          const active = Boolean(state.io.vacuumZonesOn[idx]);
          const isHoveredDuringPaint = vacuumPaintMode !== null && hoveredZone === idx;

          ctx.fillStyle = active ? 'rgba(16, 185, 129, 0.14)' : 'rgba(30, 41, 59, 0.25)';
          ctx.fillRect(zx + 2, zy + 2, Math.max(2, zw - 4), Math.max(2, zh - 4));
          ctx.strokeStyle = isHoveredDuringPaint
            ? vacuumPaintMode === 'on'
              ? '#34d399'
              : '#f59e0b'
            : active
              ? 'rgba(16, 185, 129, 0.5)'
              : 'rgba(51, 65, 85, 0.5)';
          ctx.lineWidth = isHoveredDuringPaint ? 2 : 1;
          ctx.strokeRect(zx + 2, zy + 2, Math.max(2, zw - 4), Math.max(2, zh - 4));

          const label = getVacuumZoneLabel(idx, col, row, vacCols, vacRows, compactLabel);
          ctx.fillStyle = active ? '#34d399' : '#64748b';
          ctx.font = compactLabel ? '10px Inter, system-ui, sans-serif' : '11px Inter, system-ui, sans-serif';
          ctx.fillText(
            `${label} ${active ? (compactLabel ? '●' : '● ON') : (compactLabel ? '○' : '○ OFF')}`,
            zx + 8,
            zy + 18
          );
        }
      }
    }

    // Dynamic grid (100mm or 50mm) anchored at machine (0,0)
    const stepMm = view.scale > 0.7 ? 50 : 100;
    ctx.strokeStyle = 'rgba(51, 65, 85, 0.38)';
    ctx.lineWidth = 1;
    ctx.beginPath();
    for (let x = 0; x <= profile.tableWidthMm; x += stepMm) {
      const a = toScreen(x, 0);
      const b = toScreen(x, profile.tableHeightMm);
      ctx.moveTo(a.sx, a.sy);
      ctx.lineTo(b.sx, b.sy);
    }
    for (let y = 0; y <= profile.tableHeightMm; y += stepMm) {
      const a = toScreen(0, y);
      const b = toScreen(profile.tableWidthMm, y);
      ctx.moveTo(a.sx, a.sy);
      ctx.lineTo(b.sx, b.sy);
    }
    ctx.stroke();

    // Bed border
    ctx.strokeStyle = '#38bdf8';
    ctx.lineWidth = 1.5;
    ctx.strokeRect(bedLeft, bedTop, bedW, bedH);

    // Table dimensions centered above top edge
    ctx.fillStyle = '#94a3b8';
    ctx.font = '11px monospace';
    ctx.textAlign = 'center';
    ctx.fillText(`${profile.tableWidthMm} × ${profile.tableHeightMm} mm`, bedLeft + bedW * 0.5, bedTop - 10);
    ctx.textAlign = 'left';

    // Optional Nesting Sheet Boundary Overlay
    if (nestingSheet && nestingSheet.widthMm > 10 && nestingSheet.heightMm > 10) {
      const sw = Math.min(profile.tableWidthMm, nestingSheet.widthMm);
      const sh = Math.min(profile.tableHeightMm, nestingSheet.heightMm);
      const s0 = toScreen(0, 0);
      const s1 = toScreen(sw, sh);
      const sx0 = Math.min(s0.sx, s1.sx);
      const sy0 = Math.min(s0.sy, s1.sy);
      const srw = Math.max(4, Math.abs(s1.sx - s0.sx));
      const srh = Math.max(4, Math.abs(s1.sy - s0.sy));
      ctx.save();
      ctx.setLineDash([6, 4]);
      ctx.strokeStyle = 'rgba(16, 185, 129, 0.85)';
      ctx.lineWidth = 1.6;
      ctx.strokeRect(sx0, sy0, srw, srh);
      ctx.setLineDash([]);
      ctx.fillStyle = '#34d399';
      ctx.font = 'bold 10px monospace';
      ctx.fillText(`Chapa Nesting: ${nestingSheet.widthMm} × ${nestingSheet.heightMm} mm`, sx0 + 6, sy0 + 14);
      ctx.restore();
    }

    // Real (0,0) Origin Corner Marker + X+ / Y+ Axis Arrows
    const originPt = toScreen(0, 0);
    const axisLen = 40;
    const xEnd = originPt.sx + xSign * axisLen;
    const yEnd = originPt.sy + ySign * axisLen;

    // X+ axis (red)
    ctx.strokeStyle = '#ef4444';
    ctx.fillStyle = '#ef4444';
    ctx.lineWidth = 2;
    ctx.beginPath();
    ctx.moveTo(originPt.sx, originPt.sy);
    ctx.lineTo(xEnd, originPt.sy);
    ctx.stroke();
    ctx.beginPath();
    ctx.moveTo(xEnd, originPt.sy);
    ctx.lineTo(xEnd - xSign * 7, originPt.sy - 3.5);
    ctx.lineTo(xEnd - xSign * 7, originPt.sy + 3.5);
    ctx.closePath();
    ctx.fill();
    ctx.font = 'bold 10px monospace';
    ctx.fillText('X+', xEnd + xSign * 6 - (isRight ? 12 : 0), originPt.sy + (isTop ? 13 : -6));

    // Y+ axis (emerald)
    ctx.strokeStyle = '#10b981';
    ctx.fillStyle = '#10b981';
    ctx.lineWidth = 2;
    ctx.beginPath();
    ctx.moveTo(originPt.sx, originPt.sy);
    ctx.lineTo(originPt.sx, yEnd);
    ctx.stroke();
    ctx.beginPath();
    ctx.moveTo(originPt.sx, yEnd);
    ctx.lineTo(originPt.sx - 3.5, yEnd - ySign * 7);
    ctx.lineTo(originPt.sx + 3.5, yEnd - ySign * 7);
    ctx.closePath();
    ctx.fill();
    ctx.fillText('Y+', originPt.sx + (isRight ? -18 : 6), yEnd + ySign * 10);

    // Origin bullseye dot
    ctx.fillStyle = '#22d3ee';
    ctx.beginPath();
    ctx.arc(originPt.sx, originPt.sy, 5, 0, Math.PI * 2);
    ctx.fill();
    ctx.strokeStyle = '#090d14';
    ctx.lineWidth = 1.5;
    ctx.stroke();

    const originCornerLabel =
      originPos === 'LeftBottom'
        ? 'Inf. Esq.'
        : originPos === 'RightBottom'
          ? 'Inf. Dir.'
          : originPos === 'LeftTop'
            ? 'Sup. Esq.'
            : 'Sup. Dir.';
    ctx.fillStyle = '#22d3ee';
    ctx.font = 'bold 11px monospace';
    ctx.textAlign = isRight ? 'right' : 'left';
    ctx.fillText(
      `0, 0 (${originCornerLabel})`,
      originPt.sx,
      isTop ? originPt.sy - 10 : originPt.sy + 18
    );
    ctx.textAlign = 'left';

    // Draw Vector Layers (non-selected first, hovered/selected highlighted on top)
    const hasSelection = Boolean(selectedLayerId && document.layers.some((l) => l.id === selectedLayerId && l.visible));
    const orderedDrawLayers = [...document.layers].sort((a, b) => {
      if (a.id === selectedLayerId) return 1;
      if (b.id === selectedLayerId) return -1;
      if (a.id === hoveredLayerId) return 1;
      if (b.id === hoveredLayerId) return -1;
      return 0;
    });

    for (const layer of orderedDrawLayers) {
      if (!layer.visible) continue;
      const isSelected = layer.id === selectedLayerId;
      const isHovered = layer.id === hoveredLayerId;
      const resolvedColor = resolveLayerTool(layer, profile).colorHex;
      const baseColor = layer.operation === 'Ignore' ? '#64748b' : resolvedColor;

      ctx.save();
      if (hasSelection && !isSelected) {
        ctx.globalAlpha = isHovered ? 0.85 : 0.42;
      }

      if (layer.operation === 'CreasingWheel') ctx.setLineDash([6, 4]);
      else ctx.setLineDash([]);

      for (const path of layer.paths) {
        if (path.points.length < 2) continue;
        ctx.beginPath();
        const p0 = toScreen(path.points[0].x, path.points[0].y);
        ctx.moveTo(p0.sx, p0.sy);
        for (let i = 1; i < path.points.length; i++) {
          const pi = toScreen(path.points[i].x, path.points[i].y);
          ctx.lineTo(pi.sx, pi.sy);
        }

        if (isSelected) {
          ctx.strokeStyle = 'rgba(255, 255, 255, 0.32)';
          ctx.lineWidth = 6.5;
          ctx.stroke();
        } else if (isHovered) {
          ctx.strokeStyle = 'rgba(56, 189, 248, 0.35)';
          ctx.lineWidth = 5;
          ctx.stroke();
        }

        ctx.strokeStyle = baseColor;
        ctx.lineWidth = isSelected ? 3 : isHovered ? 2.6 : layer.operation === 'Ignore' ? 1.2 : 2;
        ctx.stroke();
      }

      if (isSelected) {
        const bounds = computeLayerBounds(layer);
        if (bounds) {
          const b0 = toScreen(bounds.minX, bounds.minY);
          const b1 = toScreen(bounds.maxX, bounds.maxY);
          const rx = Math.min(b0.sx, b1.sx) - 5;
          const ry = Math.min(b0.sy, b1.sy) - 5;
          const rw = Math.max(8, Math.abs(b1.sx - b0.sx) + 10);
          const rh = Math.max(8, Math.abs(b1.sy - b0.sy) + 10);
          ctx.setLineDash([5, 4]);
          ctx.strokeStyle = '#38bdf8';
          ctx.lineWidth = 1.4;
          ctx.strokeRect(rx, ry, rw, rh);
        }
      }
      ctx.restore();
    }
    ctx.setLineDash([]);

    // Draw Registration Marks
    for (const mark of document.registrationMarks) {
      const m = toScreen(mark.x, mark.y);
      ctx.fillStyle = mark.detected ? '#10b981' : '#f59e0b';
      ctx.beginPath();
      ctx.arc(m.sx, m.sy, Math.max(4, mark.radiusMm * view.scale), 0, Math.PI * 2);
      ctx.fill();
      ctx.strokeStyle = '#0b0f17';
      ctx.lineWidth = 1.5;
      ctx.stroke();
    }

    // Draw Planned Toolpath & Tangential Arrows
    if (showToolpath && plan.segments.length > 0) {
      for (let i = 0; i < plan.segments.length; i++) {
        const seg = plan.segments[i];
        if (seg.type === 'Rapid') {
          const a = toScreen(seg.x1, seg.y1);
          const b = toScreen(seg.x2, seg.y2);
          ctx.strokeStyle = 'rgba(245, 158, 11, 0.55)';
          ctx.lineWidth = 1;
          ctx.setLineDash([4, 4]);
          ctx.beginPath();
          ctx.moveTo(a.sx, a.sy);
          ctx.lineTo(b.sx, b.sy);
          ctx.stroke();
          ctx.setLineDash([]);
        } else if (seg.type === 'Cut') {
          const a = toScreen(seg.x1, seg.y1);
          const b = toScreen(seg.x2, seg.y2);
          const done = state.activeSegmentIndex >= i && state.runState === 'Running';
          if (done) {
            ctx.strokeStyle = '#34d399';
            ctx.lineWidth = 3;
            ctx.beginPath();
            ctx.moveTo(a.sx, a.sy);
            ctx.lineTo(b.sx, b.sy);
            ctx.stroke();
          }

          // Midpoint tangential arrow
          const mx = (a.sx + b.sx) * 0.5;
          const my = (a.sy + b.sy) * 0.5;
          const rad = Math.atan2(b.sy - a.sy, b.sx - a.sx);
          ctx.save();
          ctx.translate(mx, my);
          ctx.rotate(rad);
          ctx.fillStyle = '#06b6d4';
          ctx.beginPath();
          ctx.moveTo(5, 0);
          ctx.lineTo(-4, -3.5);
          ctx.lineTo(-4, 3.5);
          ctx.closePath();
          ctx.fill();
          ctx.restore();
        }
      }
    }

    // Draw Laser Area Preview Frame when laser pointer or preview mode is active
    if (state.laserPreviewActive || state.io.laserOn) {
      let minX = Infinity;
      let minY = Infinity;
      let maxX = -Infinity;
      let maxY = -Infinity;
      for (const layer of document.layers) {
        if (!layer.visible || layer.operation === 'Ignore') continue;
        for (const p of layer.paths) {
          for (const pt of p.points) {
            if (pt.x < minX) minX = pt.x;
            if (pt.y < minY) minY = pt.y;
            if (pt.x > maxX) maxX = pt.x;
            if (pt.y > maxY) maxY = pt.y;
          }
        }
      }
      if (Number.isFinite(minX)) {
        const bx0 = Math.max(0, Math.min(profile.tableWidthMm, state.workOriginX + minX));
        const by0 = Math.max(0, Math.min(profile.tableHeightMm, state.workOriginY + minY));
        const bx1 = Math.max(0, Math.min(profile.tableWidthMm, state.workOriginX + maxX));
        const by1 = Math.max(0, Math.min(profile.tableHeightMm, state.workOriginY + maxY));
        const p0 = toScreen(bx0, by0);
        const p1 = toScreen(bx1, by1);
        const rx = Math.min(p0.sx, p1.sx);
        const ry = Math.min(p0.sy, p1.sy);
        const rectW = Math.max(2, Math.abs(p1.sx - p0.sx));
        const rectH = Math.max(2, Math.abs(p1.sy - p0.sy));

        ctx.save();
        ctx.fillStyle = 'rgba(239, 68, 68, 0.08)';
        ctx.fillRect(rx, ry, rectW, rectH);
        ctx.strokeStyle = '#ef4444';
        ctx.lineWidth = 2;
        ctx.setLineDash([7, 4]);
        ctx.strokeRect(rx, ry, rectW, rectH);
        ctx.setLineDash([]);
        ctx.fillStyle = '#fca5a5';
        ctx.font = 'bold 11px Inter, sans-serif';
        ctx.fillText(
          `Área Laser: ${(bx1 - bx0).toFixed(0)} × ${(by1 - by0).toFixed(0)} mm`,
          rx + 4,
          Math.max(14, ry - 6)
        );
        ctx.restore();
      }
    }

    // Draw Live Cutting Head Crosshair (glows red when laser is active)
    const head = toScreen(state.x, state.y);
    ctx.save();
    ctx.translate(head.sx, head.sy);
    if (state.laserPreviewActive || state.io.laserOn) {
      const grad = ctx.createRadialGradient(0, 0, 1, 0, 0, 16);
      grad.addColorStop(0, 'rgba(255, 46, 46, 0.95)');
      grad.addColorStop(0.45, 'rgba(239, 68, 68, 0.45)');
      grad.addColorStop(1, 'rgba(239, 68, 68, 0)');
      ctx.fillStyle = grad;
      ctx.beginPath();
      ctx.arc(0, 0, 16, 0, Math.PI * 2);
      ctx.fill();
    }
    ctx.strokeStyle = state.laserPreviewActive || state.io.laserOn
      ? '#ff3b3b'
      : state.io.penDown
        ? '#10b981'
        : '#f59e0b';
    ctx.lineWidth = 2;
    ctx.beginPath();
    ctx.arc(0, 0, 10, 0, Math.PI * 2);
    ctx.moveTo(-15, 0);
    ctx.lineTo(15, 0);
    ctx.moveTo(0, -15);
    ctx.lineTo(0, 15);
    ctx.stroke();

    // Blade angle indicator aligned with machine origin orientation
    const theta = (state.angleDeg * Math.PI) / 180;
    const bladeScreenRad = Math.atan2(ySign * Math.sin(theta), xSign * Math.cos(theta));
    ctx.rotate(bladeScreenRad);
    ctx.fillStyle = '#ef4444';
    ctx.beginPath();
    ctx.moveTo(14, 0);
    ctx.lineTo(5, -4);
    ctx.lineTo(5, 4);
    ctx.closePath();
    ctx.fill();
    ctx.restore();
  }, [size, view, profile, document, plan, state, showToolpath, showVacuumZones, vacuumPaintMode, hoveredZone, nestingSheet, selectedLayerId, hoveredLayerId, toScreen, originPos, isRight, isTop, xSign, ySign, vacCols, vacRows]);

  const getVacuumZoneAtScreen = useCallback(
    (sx: number, sy: number): number | null => {
      const u = (sx - view.offsetX) / view.scale;
      const v = (sy - view.offsetY) / view.scale;
      if (u < 0 || u > profile.tableWidthMm || v < 0 || v > profile.tableHeightMm) {
        return null;
      }
      const col = Math.min(vacCols - 1, Math.max(0, Math.floor((u / profile.tableWidthMm) * vacCols)));
      const screenRow = Math.min(vacRows - 1, Math.max(0, Math.floor((v / profile.tableHeightMm) * vacRows)));
      const row = vacRows - 1 - screenRow;
      return row * vacCols + col;
    },
    [view, profile.tableWidthMm, profile.tableHeightMm, vacCols, vacRows]
  );

  const applyVacuumPaintAt = useCallback(
    (sx: number, sy: number) => {
      const paint = vacuumPaintRef.current;
      if (!paint.active) return;
      const zone = getVacuumZoneAtScreen(sx, sy);
      if (zone === null || paint.visited.has(zone)) return;

      const currentOn = Boolean(vacuumZonesOnRef.current[zone]);
      const target = paint.targetState !== null ? paint.targetState : !currentOn;
      paint.targetState = target;
      paint.visited.add(zone);
      setVacuumPaintMode(target ? 'on' : 'off');

      if (currentOn !== target) {
        onSetVacuumZone(zone, target);
      }
    },
    [getVacuumZoneAtScreen, onSetVacuumZone]
  );

  const endPointerGestures = useCallback(() => {
    setDragging(false);
    vacuumPaintRef.current = { active: false, targetState: null, visited: new Set() };
    setVacuumPaintMode(null);
  }, []);

  useEffect(() => {
    window.addEventListener('mouseup', endPointerGestures);
    window.addEventListener('blur', endPointerGestures);
    return () => {
      window.removeEventListener('mouseup', endPointerGestures);
      window.removeEventListener('blur', endPointerGestures);
    };
  }, [endPointerGestures]);

  const handleWheel = (e: React.WheelEvent<HTMLCanvasElement>) => {
    e.preventDefault();
    const rect = e.currentTarget.getBoundingClientRect();
    const sx = e.clientX - rect.left;
    const sy = e.clientY - rect.top;
    const factor = e.deltaY < 0 ? 1.15 : 1 / 1.15;
    const nextScale = Math.max(0.08, Math.min(8, view.scale * factor));
    const u = (sx - view.offsetX) / view.scale;
    const v = (sy - view.offsetY) / view.scale;
    setView({
      scale: nextScale,
      offsetX: sx - u * nextScale,
      offsetY: sy - v * nextScale,
    });
  };

  const handleMouseDown = (e: React.MouseEvent<HTMLCanvasElement>) => {
    if (e.button === 2) {
      e.preventDefault();
      const rect = e.currentTarget.getBoundingClientRect();
      const sx = e.clientX - rect.left;
      const sy = e.clientY - rect.top;
      vacuumPaintRef.current = { active: true, targetState: null, visited: new Set() };
      applyVacuumPaintAt(sx, sy);
      return;
    }

    if (e.button === 0 || e.button === 1) {
      setDragging(true);
      dragStartRef.current = {
        x: e.clientX,
        y: e.clientY,
        ox: view.offsetX,
        oy: view.offsetY,
        moved: e.button === 1,
        button: e.button,
      };
    }
  };

  const handleMouseMove = (e: React.MouseEvent<HTMLCanvasElement>) => {
    const rect = e.currentTarget.getBoundingClientRect();
    const sx = e.clientX - rect.left;
    const sy = e.clientY - rect.top;
    const { mx, my } = toMachine(sx, sy);
    setCursorMm({ x: mx, y: my });

    const hovered = getVacuumZoneAtScreen(sx, sy);
    setHoveredZone((prev) => (prev === hovered ? prev : hovered));

    if (vacuumPaintRef.current.active) {
      if ((e.buttons & 2) === 0) {
        endPointerGestures();
        return;
      }
      applyVacuumPaintAt(sx, sy);
      return;
    }

    if (dragging) {
      if ((e.buttons & 1) === 0 && (e.buttons & 4) === 0) {
        endPointerGestures();
        return;
      }
      const dx = e.clientX - dragStartRef.current.x;
      const dy = e.clientY - dragStartRef.current.y;
      if (!dragStartRef.current.moved && Math.hypot(dx, dy) >= 4) {
        dragStartRef.current.moved = true;
      }
      if (dragStartRef.current.moved) {
        setView((prev) => ({
          ...prev,
          offsetX: dragStartRef.current.ox + dx,
          offsetY: dragStartRef.current.oy + dy,
        }));
      }
      return;
    }

    const hitId = hitTestLayerAtScreen(document.layers, toScreen, sx, sy, 10);
    setHoveredLayerId((prev) => (prev === hitId ? prev : hitId));
  };

  const handleCanvasMouseUp = (e: React.MouseEvent<HTMLCanvasElement>) => {
    if (e.button === 0 && dragging && !dragStartRef.current.moved) {
      const rect = e.currentTarget.getBoundingClientRect();
      const sx = e.clientX - rect.left;
      const sy = e.clientY - rect.top;
      const hitId = hitTestLayerAtScreen(document.layers, toScreen, sx, sy, 10);
      onSelectLayer?.(hitId);
    }
    endPointerGestures();
  };

  const handleDrop = async (e: React.DragEvent<HTMLDivElement>) => {
    e.preventDefault();
    setDragOver(false);
    const file = e.dataTransfer.files?.[0];
    if (!file) return;
    const buf = await file.arrayBuffer();
    const bytes = new Uint8Array(buf);
    let bin = '';
    bytes.forEach((b) => (bin += String.fromCharCode(b)));
    onFileDropped(file.name, btoa(bin));
  };

  return (
    <div
      ref={containerRef}
      onDragOver={(e) => {
        e.preventDefault();
        setDragOver(true);
      }}
      onDragLeave={() => setDragOver(false)}
      onDrop={handleDrop}
      className="flex-1 relative bg-[#090d14] overflow-hidden"
    >
      <canvas
        ref={canvasRef}
        onWheel={handleWheel}
        onMouseDown={handleMouseDown}
        onMouseMove={handleMouseMove}
        onMouseUp={handleCanvasMouseUp}
        onMouseLeave={() => {
          setHoveredZone(null);
          setHoveredLayerId(null);
        }}
        onContextMenu={(e) => e.preventDefault()}
        className={`w-full h-full block ${
          dragging && dragStartRef.current.moved
            ? 'cursor-grabbing'
            : hoveredLayerId
              ? 'cursor-pointer'
              : 'cursor-crosshair'
        }`}
      />

      {/* Floating Quick-Assign Layer Bar */}
      {(() => {
        const selectedLayer = selectedLayerId
          ? document.layers.find((l) => l.id === selectedLayerId) ?? null
          : null;
        if (selectedLayer) {
          const resolved = resolveLayerTool(selectedLayer, profile);
          const mountedSlots = [0, 1, 2]
            .map((idx) => profile.cutters.find((c) => c.index === idx))
            .filter((c): c is CutterHeadConfig => Boolean(c));
          const mountedToolCodes = new Set(mountedSlots.map((c) => c.currentTool));
          const selectValue =
            resolved.operation === 'Ignore'
              ? 'ignore'
              : resolved.mountedHeadIndex >= 0
                ? `slot:${resolved.mountedHeadIndex}:${resolved.toolCode}`
                : `tool:${resolved.toolCode}`;

          return (
            <div
              data-testid="layer-quick-assign-bar"
              onMouseDown={(e) => e.stopPropagation()}
              className="absolute top-3 left-1/2 -translate-x-1/2 z-20 bg-[#111827]/95 backdrop-blur-md border border-cyan-500/50 rounded-xl px-3 py-2 shadow-2xl flex flex-wrap items-center gap-2.5 max-w-[92%]"
            >
              <div className="flex items-center gap-2 min-w-0">
                <span
                  className="w-3 h-3 rounded-full shrink-0 border border-white/30"
                  style={{ backgroundColor: resolved.colorHex }}
                />
                <span className="text-xs font-bold text-slate-100 truncate max-w-[140px]">
                  {selectedLayer.name}
                </span>
                <span className="text-[11px] text-slate-400 shrink-0">
                  · {selectedLayer.paths.length} {selectedLayer.paths.length === 1 ? 'linha' : 'linhas'}
                </span>
              </div>

              <div className="h-4 w-px bg-[#263248] hidden sm:block" />

              {onAssignLayerTool && (
                <div className="flex items-center gap-1.5 flex-wrap">
                  {mountedSlots.map((slot) => {
                    const slotColor = getToolColor(profile.toolColors, slot.currentTool, slot.colorHex);
                    const isCurrent =
                      resolved.operation !== 'Ignore' && resolved.mountedHeadIndex === slot.index;
                    return (
                      <button
                        key={slot.index}
                        type="button"
                        onClick={() =>
                          onAssignLayerTool(selectedLayer.id, { kind: 'slot', headIndex: slot.index })
                        }
                        title={`Atribuir '${selectedLayer.name}' à cabeça T${slot.index + 1} (${getToolShortLabel(slot.currentTool)})`}
                        style={{
                          backgroundColor: isCurrent ? slotColor : '#161f30',
                          color: isCurrent ? getContrastText(slotColor) : '#e2e8f0',
                          borderColor: isCurrent ? '#f8fafc' : slotColor,
                        }}
                        className={`px-2 py-1 rounded-md text-[11px] font-bold border-2 transition flex items-center gap-1 ${
                          isCurrent ? 'ring-2 ring-cyan-400/50' : 'hover:brightness-110'
                        }`}
                      >
                        <span>T{slot.index + 1}</span>
                        <span className="font-normal opacity-90 hidden md:inline">
                          · {getToolShortLabel(slot.currentTool)}
                        </span>
                      </button>
                    );
                  })}

                  <select
                    aria-label={`Atribuir ferramenta à camada ${selectedLayer.name}`}
                    value={selectValue}
                    onChange={(e) => {
                      const val = e.target.value;
                      if (val === 'ignore') {
                        onAssignLayerTool(selectedLayer.id, { kind: 'ignore' });
                      } else if (val.startsWith('slot:')) {
                        const [, headStr] = val.split(':');
                        onAssignLayerTool(selectedLayer.id, { kind: 'slot', headIndex: Number(headStr) });
                      } else if (val.startsWith('tool:')) {
                        onAssignLayerTool(selectedLayer.id, { kind: 'tool', toolCode: Number(val.slice(5)) });
                      }
                    }}
                    className="bg-[#0b0f17] border border-[#2d3b55] rounded-md px-2 py-1 text-[11px] text-slate-100"
                  >
                    {mountedSlots.length > 0 && (
                      <optgroup label="Cabeças Montadas (T1–T3)">
                        {mountedSlots.map((slot) => (
                          <option
                            key={`qslot:${slot.index}:${slot.currentTool}`}
                            value={`slot:${slot.index}:${slot.currentTool}`}
                          >
                            T{slot.index + 1} · {getToolShortLabel(slot.currentTool)}
                          </option>
                        ))}
                      </optgroup>
                    )}
                    <optgroup label="Outras Ferramentas TPS">
                      {TPS_TOOLS.filter((t) => !mountedToolCodes.has(t.code)).map((t) => (
                        <option key={`qtool:${t.code}`} value={`tool:${t.code}`}>
                          {t.shortLabel} ({t.label})
                        </option>
                      ))}
                    </optgroup>
                    <option value="ignore">Ignorar (não cortar)</option>
                  </select>
                </div>
              )}

              <div className="flex items-center gap-1 ml-1">
                {onToggleLayerVisible && (
                  <button
                    type="button"
                    onClick={() => onToggleLayerVisible(selectedLayer.id)}
                    title={selectedLayer.visible ? 'Ocultar camada' : 'Mostrar camada'}
                    className="p-1 rounded text-slate-300 hover:text-white hover:bg-[#1f293d]"
                  >
                    {selectedLayer.visible ? <Eye size={14} /> : <EyeOff size={14} />}
                  </button>
                )}
                {onSelectLayer && (
                  <button
                    type="button"
                    onClick={() => onSelectLayer(null)}
                    title="Limpar selecção (Esc)"
                    className="p-1 rounded text-slate-400 hover:text-white hover:bg-[#1f293d]"
                  >
                    <X size={14} />
                  </button>
                )}
              </div>
            </div>
          );
        }

        const hoveredLayer = hoveredLayerId
          ? document.layers.find((l) => l.id === hoveredLayerId) ?? null
          : null;
        if (hoveredLayer && vacuumPaintMode === null) {
          const resolved = resolveLayerTool(hoveredLayer, profile);
          return (
            <div className="absolute top-3 left-1/2 -translate-x-1/2 z-20 bg-[#111827]/90 border border-[#2d3b55] rounded-lg px-3 py-1 text-[11px] text-slate-200 pointer-events-none flex items-center gap-2 shadow-lg">
              <span
                className="w-2.5 h-2.5 rounded-full shrink-0"
                style={{ backgroundColor: resolved.colorHex }}
              />
              <span className="font-semibold">{hoveredLayer.name}</span>
              <span className="text-slate-400">
                · {resolved.mountedHeadIndex >= 0 ? `T${resolved.mountedHeadIndex + 1} · ` : ''}
                {resolved.shortLabel} — clica para seleccionar
              </span>
            </div>
          );
        }
        return null;
      })()}

      {vacuumPaintMode !== null && (
        <div
          className={`absolute top-3 left-3 px-3 py-1.5 rounded-lg border text-xs font-semibold pointer-events-none z-20 ${
            vacuumPaintMode === 'on'
              ? 'bg-emerald-950/90 border-emerald-500/60 text-emerald-300'
              : 'bg-amber-950/90 border-amber-500/60 text-amber-300'
          }`}
        >
          {vacuumPaintMode === 'on'
            ? 'Vácuo: a activar zonas (arraste com o botão direito)'
            : 'Vácuo: a desactivar zonas (arraste com o botão direito)'}
        </div>
      )}

      {vacuumPaintMode === null && activeJogTier !== null && (
        <div
          className={`absolute top-3 left-3 px-3 py-1.5 rounded-lg border text-xs font-semibold pointer-events-none z-20 ${
            activeJogTier === 'fast'
              ? 'bg-amber-950/90 border-amber-500/60 text-amber-300'
              : activeJogTier === 'slow'
                ? 'bg-emerald-950/90 border-emerald-500/60 text-emerald-300'
                : 'bg-cyan-950/90 border-cyan-500/60 text-cyan-300'
          }`}
        >
          {activeJogTier === 'fast'
            ? 'Jog Teclado: Rápido (Shift · 50 mm · 200 mm/s)'
            : activeJogTier === 'slow'
              ? 'Jog Teclado: Lento / Fino (Ctrl · 1 mm · 15 mm/s)'
              : 'Jog Teclado: Normal (10 mm · 60 mm/s)'}
        </div>
      )}

      {dragOver && (
        <div className="absolute inset-0 bg-cyan-500/15 border-2 border-dashed border-cyan-400 flex items-center justify-center pointer-events-none z-30">
          <div className="bg-[#111827] px-5 py-3 rounded-xl border border-cyan-500/40 text-sm font-semibold text-cyan-300">
            Larga aqui o ficheiro DXF, PLT, SVG, PDF, AI ou G-Code
          </div>
        </div>
      )}

      {/* HUD Bottom-Left Control Hint */}
      <div className="absolute bottom-3 left-3 bg-[#111827]/85 border border-[#263248] rounded-lg px-2.5 py-1 text-[11px] text-slate-400 pointer-events-none">
        Clique esq.: seleccionar camada (arrastar: mover) · Botão dir.: vácuo · Setas: cabeça (Shift: rápido · Ctrl: lento · PgUp/PgDn: Z)
      </div>

      {/* HUD Bottom-Right Coordinates */}
      {(() => {
        const hmOverlay = profile.features.hasHeightMapSensor ? resolveActiveHeightMap(profile) : null;
        const showHmOverlay = Boolean(hmOverlay?.displayOnBed && hmOverlay?.stats?.hasData);
        const cursorDz =
          showHmOverlay && hmOverlay
            ? hmOverlay.useTemporaryLocalMap
              ? sampleGridDeltaMm(hmOverlay, cursorMm.x, cursorMm.y, false)
              : sampleProfileHeightDeltaMm(profile, cursorMm.x, cursorMm.y)
            : null;
        return (
          <div className="absolute bottom-3 right-3 bg-[#111827]/90 border border-[#263248] rounded-lg px-3 py-1.5 text-[11px] font-mono text-slate-300 flex items-center gap-4">
            <span>
              Rato: X {cursorMm.x.toFixed(1)} · Y {cursorMm.y.toFixed(1)} mm
              {cursorDz !== null && (
                <span className="ml-2 text-emerald-300">
                  · ΔZ {cursorDz >= 0 ? '+' : ''}{cursorDz.toFixed(2)} mm
                </span>
              )}
            </span>
            {showHmOverlay && hmOverlay?.stats && (
              <span className="text-amber-300">
                Mapa: Δ {hmOverlay.stats.rangeMm.toFixed(2)} mm
              </span>
            )}
            <span className="text-cyan-400">
              Cabeça: X {state.x.toFixed(1)} · Y {state.y.toFixed(1)} · Z {state.z.toFixed(1)} · A {state.angleDeg.toFixed(0)}°
            </span>
          </div>
        );
      })()}
    </div>
  );
};
