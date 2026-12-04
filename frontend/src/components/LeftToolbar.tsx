import React, { useState } from 'react';
import {
  MousePointer2,
  RotateCw,
  FlipHorizontal2,
  FlipVertical2,
  Crosshair,
  Grid2x2,
  Maximize2,
  Route,
  Wind,
  Camera,
} from 'lucide-react';
import type { CutterHeadConfig } from '../types/cnc';

const DEFAULT_TOOL_COLORS = ['#22d3ee', '#f59e0b', '#10b981'];

function getContrastText(hex: string): string {
  const clean = hex.replace('#', '');
  if (clean.length !== 6) return '#f8fafc';
  const r = parseInt(clean.slice(0, 2), 16);
  const g = parseInt(clean.slice(2, 4), 16);
  const b = parseInt(clean.slice(4, 6), 16);
  if (Number.isNaN(r) || Number.isNaN(g) || Number.isNaN(b)) return '#f8fafc';
  const luma = 0.299 * r + 0.587 * g + 0.114 * b;
  return luma > 145 ? '#090d14' : '#f8fafc';
}

interface LeftToolbarProps {
  cutters: CutterHeadConfig[];
  activeToolHead: number;
  showToolpath: boolean;
  showVacuumZones: boolean;
  showCameraPip: boolean;
  onSelectToolHead: (index: number) => void;
  onOpenToolParams: (index: number) => void;
  onToggleToolpath: () => void;
  onToggleVacuumZones: () => void;
  onToggleCameraPip: () => void;
  onTransform: (action: string, params?: Record<string, unknown>) => void;
  onFitView: () => void;
}

export const LeftToolbar: React.FC<LeftToolbarProps> = ({
  cutters,
  activeToolHead,
  showToolpath,
  showVacuumZones,
  showCameraPip,
  onSelectToolHead,
  onOpenToolParams,
  onToggleToolpath,
  onToggleVacuumZones,
  onToggleCameraPip,
  onTransform,
  onFitView,
}) => {
  const [arrayOpen, setArrayOpen] = useState(false);
  const [cols, setCols] = useState(2);
  const [rows, setRows] = useState(2);
  const [gapX, setGapX] = useState(15);
  const [gapY, setGapY] = useState(15);

  const btnBase =
    'w-9 h-9 rounded-lg flex items-center justify-center text-slate-300 hover:text-white hover:bg-[#1f293d] transition relative';

  const toolSlots = [0, 1, 2];

  const getToolLabel = (code: number) => {
    switch (code) {
      case 0: return 'Faca Oscilante';
      case 1: return 'Caneta';
      case 2: return 'Vinco';
      case 3: return 'Marcador / Caneta 2';
      case 4: return 'Meio Corte';
      case 5: return 'Furador (Punch)';
      case 6: return 'Kiss-Cut';
      case 7: return 'Fresa / Router';
      case 8: return 'Cortador de Fita';
      case 9: return 'Faca Pneumática';
      case 10: return 'Faca Rotativa';
      case 13: return 'V-Cut 45°';
      default: return `Ferramenta ${code}`;
    }
  };

  return (
    <aside className="w-12 bg-[#111827] border-r border-[#263248] py-2 flex flex-col items-center gap-1.5 shrink-0 relative z-20">
      {/* 3 Tool Head Badges (Left-click select, Right-click parameters) */}
      {toolSlots.map((index) => {
        const label = `T${index + 1}`;
        const cutter = cutters.find((c) => c.index === index);
        const isSelected = activeToolHead === index;
        const isEnabled = cutter ? cutter.active : index === 0;
        const toolName = cutter ? getToolLabel(cutter.currentTool) : 'N/D';
        const toolColor =
          cutter?.colorHex && /^#[0-9a-fA-F]{6}$/.test(cutter.colorHex)
            ? cutter.colorHex
            : DEFAULT_TOOL_COLORS[index];
        return (
          <button
            key={label}
            type="button"
            onClick={() => onSelectToolHead(index)}
            onContextMenu={(e) => {
              e.preventDefault();
              onOpenToolParams(index);
            }}
            title={`${label}: ${toolName} (${toolColor}) · Clique esq.: seleccionar | Botão direito: abrir parâmetros`}
            style={
              isSelected
                ? {
                    backgroundColor: toolColor,
                    color: getContrastText(toolColor),
                    borderColor: '#f8fafc',
                    boxShadow: '0 0 0 1px rgba(248, 250, 252, 0.45)',
                  }
                : {
                    backgroundColor: '#161f30',
                    borderColor: toolColor,
                  }
            }
            className={`w-9 h-9 rounded-lg flex flex-col items-center justify-center font-bold text-xs tracking-tight transition relative border-2 ${
              !isEnabled ? 'opacity-40' : ''
            }`}
          >
            <span className={isSelected ? '' : 'text-slate-100 leading-none'}>{label}</span>
            {!isSelected && (
              <span
                className="w-5 h-1 rounded-full mt-1 border border-white/20"
                style={{ backgroundColor: toolColor }}
              />
            )}
          </button>
        );
      })}

      <div className="w-7 h-px bg-[#263248] my-0.5" />

      <button className={`${btnBase} bg-cyan-500/15 text-cyan-300 border border-cyan-500/30`} title="Seleccionar / Mover vista">
        <MousePointer2 size={17} />
      </button>

      <div className="w-7 h-px bg-[#263248] my-0.5" />

      <button onClick={() => onTransform('alignOrigin')} className={btnBase} title="Alinhar peça à origem (0, 0)">
        <Crosshair size={17} />
      </button>
      <button onClick={() => onTransform('rotate90')} className={btnBase} title="Rodar 90°">
        <RotateCw size={17} />
      </button>
      <button onClick={() => onTransform('mirrorH')} className={btnBase} title="Espelhar horizontal">
        <FlipHorizontal2 size={17} />
      </button>
      <button onClick={() => onTransform('mirrorV')} className={btnBase} title="Espelhar vertical">
        <FlipVertical2 size={17} />
      </button>

      <div className="relative">
        <button
          onClick={() => setArrayOpen((v) => !v)}
          className={`${btnBase} ${arrayOpen ? 'bg-amber-500/20 text-amber-300' : ''}`}
          title="Duplicar em grelha (Array)"
        >
          <Grid2x2 size={17} />
        </button>

        {arrayOpen && (
          <div className="absolute left-12 top-0 w-52 bg-[#1a2234] border border-[#2f3d58] rounded-lg p-3 shadow-2xl z-30">
            <div className="text-xs font-semibold text-slate-200 mb-2">Duplicar em Grelha</div>
            <div className="grid grid-cols-2 gap-2 text-xs">
              <label className="text-slate-400">
                Colunas
                <input
                  type="number"
                  min={1}
                  max={20}
                  value={cols}
                  onChange={(e) => setCols(Number(e.target.value))}
                  className="mt-0.5 w-full bg-[#0b0f17] border border-[#2d3b55] rounded px-2 py-1 text-slate-100"
                />
              </label>
              <label className="text-slate-400">
                Linhas
                <input
                  type="number"
                  min={1}
                  max={20}
                  value={rows}
                  onChange={(e) => setRows(Number(e.target.value))}
                  className="mt-0.5 w-full bg-[#0b0f17] border border-[#2d3b55] rounded px-2 py-1 text-slate-100"
                />
              </label>
              <label className="text-slate-400">
                Folga X (mm)
                <input
                  type="number"
                  value={gapX}
                  onChange={(e) => setGapX(Number(e.target.value))}
                  className="mt-0.5 w-full bg-[#0b0f17] border border-[#2d3b55] rounded px-2 py-1 text-slate-100"
                />
              </label>
              <label className="text-slate-400">
                Folga Y (mm)
                <input
                  type="number"
                  value={gapY}
                  onChange={(e) => setGapY(Number(e.target.value))}
                  className="mt-0.5 w-full bg-[#0b0f17] border border-[#2d3b55] rounded px-2 py-1 text-slate-100"
                />
              </label>
            </div>
            <button
              onClick={() => {
                onTransform('array', { cols, rows, gapX, gapY });
                setArrayOpen(false);
              }}
              className="mt-3 w-full bg-cyan-600 hover:bg-cyan-500 text-white text-xs font-semibold py-1.5 rounded"
            >
              Aplicar Grelha
            </button>
          </div>
        )}
      </div>

      <div className="w-7 h-px bg-[#263248] my-0.5" />

      <button onClick={onFitView} className={btnBase} title="Ajustar mesa ao ecrã">
        <Maximize2 size={17} />
      </button>
      <button
        onClick={onToggleToolpath}
        className={`${btnBase} ${showToolpath ? 'bg-cyan-500/20 text-cyan-300 border border-cyan-500/30' : ''}`}
        title="Mostrar trajectória e direcção tangencial"
      >
        <Route size={17} />
      </button>
      <button
        onClick={onToggleVacuumZones}
        className={`${btnBase} ${showVacuumZones ? 'bg-emerald-500/20 text-emerald-300 border border-emerald-500/30' : ''}`}
        title="Mostrar zonas de vácuo na mesa"
      >
        <Wind size={17} />
      </button>
      <button
        onClick={onToggleCameraPip}
        className={`${btnBase} ${showCameraPip ? 'bg-amber-500/20 text-amber-300 border border-amber-500/30' : ''}`}
        title="Mostrar câmara CCD"
      >
        <Camera size={17} />
      </button>
    </aside>
  );
};
