import React, { useCallback, useEffect, useRef, useState } from 'react';
import type { ControllerState, CutPlan, MachineProfile, VectorDocument } from '../types/cnc';

interface BedCanvasProps {
  profile: MachineProfile;
  document: VectorDocument;
  plan: CutPlan;
  state: ControllerState;
  showToolpath: boolean;
  showVacuumZones: boolean;
  fitSignal: number;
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
  onSetVacuumZone,
  onFileDropped,
}) => {
  const containerRef = useRef<HTMLDivElement | null>(null);
  const canvasRef = useRef<HTMLCanvasElement | null>(null);
  const [size, setSize] = useState({ width: 900, height: 600 });
  const [view, setView] = useState({ scale: 0.35, offsetX: 80, offsetY: 540 });
  const [cursorMm, setCursorMm] = useState({ x: 0, y: 0 });
  const [dragging, setDragging] = useState(false);
  const dragStartRef = useRef({ x: 0, y: 0, ox: 0, oy: 0 });
  const [dragOver, setDragOver] = useState(false);
  const vacuumZonesOnRef = useRef(state.io.vacuumZonesOn);
  vacuumZonesOnRef.current = state.io.vacuumZonesOn;
  const vacuumPaintRef = useRef<{
    active: boolean;
    targetState: boolean | null;
    visited: Set<number>;
  }>({ active: false, targetState: null, visited: new Set() });
  const [vacuumPaintMode, setVacuumPaintMode] = useState<'on' | 'off' | null>(null);
  const [hoveredZone, setHoveredZone] = useState<number | null>(null);

  const fitBed = useCallback(() => {
    const pad = 48;
    const availW = Math.max(200, size.width - pad * 2);
    const availH = Math.max(200, size.height - pad * 2);
    const scale = Math.min(availW / profile.tableWidthMm, availH / profile.tableHeightMm);
    const ox = (size.width - profile.tableWidthMm * scale) * 0.5;
    const oy = (size.height + profile.tableHeightMm * scale) * 0.5;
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

  // Coordinate conversions: machine mm (0,0 bottom-left -> Y+ up) <-> canvas px
  const toScreen = useCallback(
    (mx: number, my: number) => ({
      sx: view.offsetX + mx * view.scale,
      sy: view.offsetY - my * view.scale,
    }),
    [view]
  );

  const toMachine = useCallback(
    (sx: number, sy: number) => ({
      mx: (sx - view.offsetX) / view.scale,
      my: (view.offsetY - sy) / view.scale,
    }),
    [view]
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

    const bedTL = toScreen(0, profile.tableHeightMm);
    const bedW = profile.tableWidthMm * view.scale;
    const bedH = profile.tableHeightMm * view.scale;

    // Machine bed surface
    ctx.fillStyle = '#111927';
    ctx.fillRect(bedTL.sx, bedTL.sy, bedW, bedH);

    // Vacuum zones (2x2 clickable grid across bed)
    if (showVacuumZones || vacuumPaintMode !== null) {
      const zoneLabels = ['Z1 Frente-Esq', 'Z2 Frente-Dir', 'Z3 Trás-Esq', 'Z4 Trás-Dir'];
      for (let idx = 0; idx < 4; idx++) {
        const col = idx % 2;
        const row = Math.floor(idx / 2);
        const zx = col * (profile.tableWidthMm / 2);
        const zy = (row + 1) * (profile.tableHeightMm / 2);
        const p = toScreen(zx, zy);
        const zw = (profile.tableWidthMm / 2) * view.scale;
        const zh = (profile.tableHeightMm / 2) * view.scale;
        const active = state.io.vacuumZonesOn[idx];
        const isHoveredDuringPaint = vacuumPaintMode !== null && hoveredZone === idx;

        ctx.fillStyle = active ? 'rgba(16, 185, 129, 0.14)' : 'rgba(30, 41, 59, 0.25)';
        ctx.fillRect(p.sx + 2, p.sy + 2, zw - 4, zh - 4);
        ctx.strokeStyle = isHoveredDuringPaint
          ? vacuumPaintMode === 'on'
            ? '#34d399'
            : '#f59e0b'
          : active
            ? 'rgba(16, 185, 129, 0.5)'
            : 'rgba(51, 65, 85, 0.5)';
        ctx.lineWidth = isHoveredDuringPaint ? 2 : 1;
        ctx.strokeRect(p.sx + 2, p.sy + 2, zw - 4, zh - 4);

        ctx.fillStyle = active ? '#34d399' : '#64748b';
        ctx.font = '11px Inter, system-ui, sans-serif';
        ctx.fillText(`${zoneLabels[idx]} ${active ? '● ON' : '○ OFF'}`, p.sx + 10, p.sy + 20);
      }
    }

    // Dynamic grid (100mm or 50mm)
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
    ctx.strokeRect(bedTL.sx, bedTL.sy, bedW, bedH);

    // Bed labels (mm)
    ctx.fillStyle = '#94a3b8';
    ctx.font = '11px monospace';
    ctx.fillText(`0, 0 (${profile.originPosition})`, bedTL.sx, bedTL.sy + bedH + 16);
    ctx.fillText(`${profile.tableWidthMm} × ${profile.tableHeightMm} mm`, bedTL.sx, bedTL.sy - 8);

    // Draw Vector Layers
    for (const layer of document.layers) {
      if (!layer.visible) continue;
      ctx.strokeStyle = layer.operation === 'Ignore' ? '#475569' : layer.colorHex;
      ctx.lineWidth = layer.operation === 'Ignore' ? 1 : 2;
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
        ctx.stroke();
      }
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
          const rad = (-seg.tangentialAngleDeg * Math.PI) / 180;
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
        const pTL = toScreen(bx0, by1);
        const pBR = toScreen(bx1, by0);
        const rectW = Math.max(2, pBR.sx - pTL.sx);
        const rectH = Math.max(2, pBR.sy - pTL.sy);

        ctx.save();
        ctx.fillStyle = 'rgba(239, 68, 68, 0.08)';
        ctx.fillRect(pTL.sx, pTL.sy, rectW, rectH);
        ctx.strokeStyle = '#ef4444';
        ctx.lineWidth = 2;
        ctx.setLineDash([7, 4]);
        ctx.strokeRect(pTL.sx, pTL.sy, rectW, rectH);
        ctx.setLineDash([]);
        ctx.fillStyle = '#fca5a5';
        ctx.font = 'bold 11px Inter, sans-serif';
        ctx.fillText(
          `Área Laser: ${(bx1 - bx0).toFixed(0)} × ${(by1 - by0).toFixed(0)} mm`,
          pTL.sx + 4,
          Math.max(14, pTL.sy - 6)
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

    // Blade angle indicator
    ctx.rotate((-state.angleDeg * Math.PI) / 180);
    ctx.fillStyle = '#ef4444';
    ctx.beginPath();
    ctx.moveTo(14, 0);
    ctx.lineTo(5, -4);
    ctx.lineTo(5, 4);
    ctx.closePath();
    ctx.fill();
    ctx.restore();
  }, [size, view, profile, document, plan, state, showToolpath, showVacuumZones, vacuumPaintMode, hoveredZone, toScreen]);

  const getVacuumZoneAt = useCallback(
    (mx: number, my: number): number | null => {
      if (mx < 0 || mx > profile.tableWidthMm || my < 0 || my > profile.tableHeightMm) {
        return null;
      }
      const col = mx < profile.tableWidthMm / 2 ? 0 : 1;
      const row = my < profile.tableHeightMm / 2 ? 0 : 1;
      return row * 2 + col;
    },
    [profile.tableWidthMm, profile.tableHeightMm]
  );

  const applyVacuumPaintAt = useCallback(
    (mx: number, my: number) => {
      const paint = vacuumPaintRef.current;
      if (!paint.active) return;
      const zone = getVacuumZoneAt(mx, my);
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
    [getVacuumZoneAt, onSetVacuumZone]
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
    const { mx, my } = toMachine(sx, sy);
    setView({
      scale: nextScale,
      offsetX: sx - mx * nextScale,
      offsetY: sy + my * nextScale,
    });
  };

  const handleMouseDown = (e: React.MouseEvent<HTMLCanvasElement>) => {
    if (e.button === 2) {
      e.preventDefault();
      const rect = e.currentTarget.getBoundingClientRect();
      const { mx, my } = toMachine(e.clientX - rect.left, e.clientY - rect.top);
      vacuumPaintRef.current = { active: true, targetState: null, visited: new Set() };
      applyVacuumPaintAt(mx, my);
      return;
    }

    if (e.button === 0 || e.button === 1) {
      setDragging(true);
      dragStartRef.current = { x: e.clientX, y: e.clientY, ox: view.offsetX, oy: view.offsetY };
    }
  };

  const handleMouseMove = (e: React.MouseEvent<HTMLCanvasElement>) => {
    const rect = e.currentTarget.getBoundingClientRect();
    const { mx, my } = toMachine(e.clientX - rect.left, e.clientY - rect.top);
    setCursorMm({ x: mx, y: my });

    const hovered = getVacuumZoneAt(mx, my);
    setHoveredZone((prev) => (prev === hovered ? prev : hovered));

    if (vacuumPaintRef.current.active) {
      if ((e.buttons & 2) === 0) {
        endPointerGestures();
        return;
      }
      applyVacuumPaintAt(mx, my);
      return;
    }

    if (dragging) {
      if ((e.buttons & 1) === 0 && (e.buttons & 4) === 0) {
        endPointerGestures();
        return;
      }
      setView((prev) => ({
        ...prev,
        offsetX: dragStartRef.current.ox + (e.clientX - dragStartRef.current.x),
        offsetY: dragStartRef.current.oy + (e.clientY - dragStartRef.current.y),
      }));
    }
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
        onMouseUp={endPointerGestures}
        onMouseLeave={() => setHoveredZone(null)}
        onContextMenu={(e) => e.preventDefault()}
        className="w-full h-full block cursor-crosshair"
      />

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

      {dragOver && (
        <div className="absolute inset-0 bg-cyan-500/15 border-2 border-dashed border-cyan-400 flex items-center justify-center pointer-events-none z-30">
          <div className="bg-[#111827] px-5 py-3 rounded-xl border border-cyan-500/40 text-sm font-semibold text-cyan-300">
            Larga aqui o ficheiro DXF, PLT, SVG, PDF, AI ou G-Code
          </div>
        </div>
      )}

      {/* HUD Bottom-Left Control Hint */}
      <div className="absolute bottom-3 left-3 bg-[#111827]/85 border border-[#263248] rounded-lg px-2.5 py-1 text-[11px] text-slate-400 pointer-events-none">
        Botão dir.: vácuo (clicar/arrastar) · Botão esq.: mover
      </div>

      {/* HUD Bottom-Right Coordinates */}
      <div className="absolute bottom-3 right-3 bg-[#111827]/90 border border-[#263248] rounded-lg px-3 py-1.5 text-[11px] font-mono text-slate-300 flex items-center gap-4">
        <span>
          Rato: X {cursorMm.x.toFixed(1)} · Y {cursorMm.y.toFixed(1)} mm
        </span>
        <span className="text-cyan-400">
          Cabeça: X {state.x.toFixed(1)} · Y {state.y.toFixed(1)} · Z {state.z.toFixed(1)} · A {state.angleDeg.toFixed(0)}°
        </span>
      </div>
    </div>
  );
};
