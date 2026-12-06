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
import { getContrastText, getToolColor, getToolShortLabel } from '../constants/tools';

interface LeftToolbarProps {
  cutters: CutterHeadConfig[];
  toolColors?: Record<string, string>;
  activeToolHead: number;
  selectedLayerName?: string | null;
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
  toolColors,
  activeToolHead,
  selectedLayerName = null,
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

  return (
    <aside className="w-12 bg-[#111827] border-r border-[#263248] py-2 flex flex-col items-center gap-1.5 shrink-0 relative z-20">
      {/* 3 Tool Head Badges (Left-click select, Right-click parameters) */}
      {toolSlots.map((index) => {
        const label = `T${index + 1}`;
        const cutter = cutters.find((c) => c.index === index);
        const isSelected = activeToolHead === index;
        const isEnabled = cutter ? cutter.active : index === 0;
        const toolCode = cutter?.currentTool ?? (index === 0 ? 0 : index === 1 ? 6 : 7);
        const toolName = getToolShortLabel(toolCode);
        const toolColor = getToolColor(toolColors, toolCode, cutter?.colorHex);
        return (
          <button
            key={label}
            type="button"
            onClick={() => onSelectToolHead(index)}
            onContextMenu={(e) => {
              e.preventDefault();
              onOpenToolParams(index);
            }}
            title={
              selectedLayerName
                ? `${label}: ${toolName} · Clique esq.: atribuir à camada '${selectedLayerName}' | Botão direito: parâmetros`
                : `${label}: ${toolName} (${toolColor}) · Clique esq.: seleccionar | Botão direito: abrir parâmetros`
            }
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
            {selectedLayerName && (
              <span
                className="w-1.5 h-1.5 rounded-full bg-cyan-400 absolute top-0.5 right-0.5"
                title={`Atribuir a '${selectedLayerName}'`}
              />
            )}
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
