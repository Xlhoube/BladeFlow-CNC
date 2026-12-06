import React, { useEffect, useRef, useState } from 'react';
import {
  MousePointer2,
  RotateCw,
  FlipHorizontal2,
  FlipVertical2,
  Crosshair,
  Grid2x2,
  LayoutGrid,
  Maximize2,
  Route,
  Wind,
  Camera,
  Wrench,
  Grid,
  SlidersHorizontal,
  Cpu,
  FolderOpen,
  ClipboardCheck,
  Download,
  Lock,
  Unlock,
  Sparkles,
} from 'lucide-react';
import type { CutterHeadConfig } from '../types/cnc';
import { getContrastText, getToolColor, getToolShortLabel } from '../constants/tools';
import type { CalibrationTab } from './CalibrationModal';

interface LeftToolbarProps {
  cutters: CutterHeadConfig[];
  toolColors?: Record<string, string>;
  activeToolHead: number;
  selectedLayerName?: string | null;
  showToolpath: boolean;
  showVacuumZones: boolean;
  showCameraPip: boolean;
  technicianMode: boolean;
  adminUnlocked: boolean;
  commissioningCount: number;
  commissioningTotal: number;
  updateAvailable: boolean;
  latestVersion?: string;
  onSelectToolHead: (index: number) => void;
  onOpenToolParams: (index: number) => void;
  onToggleToolpath: () => void;
  onToggleVacuumZones: () => void;
  onToggleCameraPip: () => void;
  onTransform: (action: string, params?: Record<string, unknown>) => void;
  onFitView: () => void;
  onOpenNesting: () => void;
  hasActiveNest?: boolean;
  onToggleTechnicianMode: () => void;
  onLockAdmin: () => void;
  onOpenMachineLibrary: () => void;
  onOpenCalibration: (tab?: CalibrationTab) => void;
  onOpenCalibrationWizard?: () => void;
  onOpenSystemParams: () => void;
  onImportTpsFolder: () => void;
  onOpenCommissioning: () => void;
  onOpenUpdates: () => void;
}

export const LeftToolbar: React.FC<LeftToolbarProps> = ({
  cutters,
  toolColors,
  activeToolHead,
  selectedLayerName = null,
  showToolpath,
  showVacuumZones,
  showCameraPip,
  technicianMode,
  adminUnlocked,
  commissioningCount,
  commissioningTotal,
  updateAvailable,
  latestVersion,
  onSelectToolHead,
  onOpenToolParams,
  onToggleToolpath,
  onToggleVacuumZones,
  onToggleCameraPip,
  onTransform,
  onFitView,
  onOpenNesting,
  hasActiveNest = false,
  onToggleTechnicianMode,
  onLockAdmin,
  onOpenMachineLibrary,
  onOpenCalibration,
  onOpenCalibrationWizard,
  onOpenSystemParams,
  onImportTpsFolder,
  onOpenCommissioning,
  onOpenUpdates,
}) => {
  const [arrayOpen, setArrayOpen] = useState(false);
  const [cols, setCols] = useState(2);
  const [rows, setRows] = useState(2);
  const [gapX, setGapX] = useState(15);
  const [gapY, setGapY] = useState(15);
  const [techMenuOpen, setTechMenuOpen] = useState(false);
  const techMenuRef = useRef<HTMLDivElement | null>(null);

  useEffect(() => {
    if (!techMenuOpen) return;
    const onPointerDown = (e: MouseEvent) => {
      if (techMenuRef.current && !techMenuRef.current.contains(e.target as Node)) {
        setTechMenuOpen(false);
      }
    };
    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key === 'Escape') {
        setTechMenuOpen(false);
      }
    };
    window.addEventListener('mousedown', onPointerDown);
    window.addEventListener('keydown', onKeyDown);
    return () => {
      window.removeEventListener('mousedown', onPointerDown);
      window.removeEventListener('keydown', onKeyDown);
    };
  }, [techMenuOpen]);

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
                ? `${label}: ${toolName} · Clique esq.: atribuir a ${selectedLayerName} | Botão direito: parâmetros`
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
          onClick={() => {
            setTechMenuOpen(false);
            setArrayOpen((v) => !v);
          }}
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

      <button
        type="button"
        data-testid="nesting-button"
        onClick={() => {
          setArrayOpen(false);
          setTechMenuOpen(false);
          onOpenNesting();
        }}
        className={`${btnBase} ${hasActiveNest ? 'bg-cyan-500/20 text-cyan-300 border border-cyan-500/40' : ''}`}
        title="Nesting Automático — encaixar e optimizar peças na chapa"
      >
        <LayoutGrid size={17} />
      </button>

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

      {/* Bottom-pinned Technician Menu & Flyout */}
      <div ref={techMenuRef} className="mt-auto pt-2 flex flex-col items-center gap-1.5 relative">
        <div className="w-7 h-px bg-[#263248]" />
        <button
          type="button"
          data-testid="tech-menu-button"
          onClick={() => {
            setArrayOpen(false);
            setTechMenuOpen((v) => !v);
          }}
          title="Menu Técnico (Calibração, Mapa da Mesa, Máquinas, Sistema & I/O, Validação, Actualizações)"
          className={`w-9 h-9 rounded-lg flex items-center justify-center transition relative border ${
            technicianMode || techMenuOpen
              ? 'bg-amber-500/20 border-amber-400/70 text-amber-300 shadow-sm'
              : 'bg-[#161f30] border-[#263248] text-slate-300 hover:text-amber-300 hover:border-amber-500/50 hover:bg-[#1f293d]'
          }`}
        >
          <Wrench size={17} />
          {technicianMode && (
            <span
              className="w-2 h-2 rounded-full bg-amber-400 absolute top-1 right-1 border border-[#111827]"
              title="Modo Técnico activo"
            />
          )}
          {!technicianMode && updateAvailable && (
            <span
              className="w-2 h-2 rounded-full bg-cyan-400 absolute top-1 right-1 animate-pulse"
              title="Actualização disponível"
            />
          )}
        </button>

        {techMenuOpen && (
          <div
            data-testid="tech-menu-drawer"
            className="absolute left-12 bottom-0 w-72 bg-[#111827] border border-[#2f3d58] rounded-xl p-3 shadow-2xl z-40 space-y-2.5 text-xs text-slate-200"
          >
            {/* Header & Technician Mode Switch */}
            <div className="flex items-center justify-between gap-2 pb-2 border-b border-[#263248]">
              <div className="flex items-center gap-2">
                <Wrench size={14} className="text-amber-400" />
                <span className="font-bold text-slate-100">Área Técnica</span>
              </div>
              <span
                className={`text-[10px] font-semibold px-2 py-0.5 rounded border flex items-center gap-1 ${
                  technicianMode
                    ? 'bg-amber-500/20 border-amber-400/60 text-amber-300'
                    : adminUnlocked
                      ? 'bg-emerald-500/15 border-emerald-500/40 text-emerald-300'
                      : 'bg-slate-800 border-slate-700 text-slate-400'
                }`}
              >
                {adminUnlocked ? <Unlock size={10} /> : <Lock size={10} />}
                {technicianMode ? 'Modo Técnico' : 'Modo Operador'}
              </span>
            </div>

            <div className="flex items-center gap-1.5">
              <button
                type="button"
                onClick={() => {
                  setTechMenuOpen(false);
                  onToggleTechnicianMode();
                }}
                className={`flex-1 flex items-center justify-center gap-1.5 py-1.5 px-2.5 rounded-md font-semibold border transition ${
                  technicianMode
                    ? 'bg-amber-500/20 hover:bg-amber-500/30 border-amber-400/60 text-amber-200'
                    : 'bg-[#1a2234] hover:bg-[#243049] border-[#2d3b55] text-slate-200'
                }`}
              >
                <Wrench size={13} />
                <span>{technicianMode ? 'Voltar a Modo Operador' : 'Activar Modo Técnico (S3M)'}</span>
              </button>
              {adminUnlocked && (
                <button
                  type="button"
                  onClick={() => {
                    setTechMenuOpen(false);
                    onLockAdmin();
                  }}
                  title="Bloquear acesso técnico"
                  className="py-1.5 px-2.5 rounded-md border border-[#2d3b55] bg-[#0b0f17] hover:bg-red-950/60 hover:border-red-500/50 text-slate-300 hover:text-red-300 transition"
                >
                  <Lock size={13} />
                </button>
              )}
            </div>

            {/* Calibration & Heads */}
            <div className="space-y-1 pt-1 border-t border-[#263248]">
              <div className="text-[10px] font-semibold uppercase tracking-wider text-slate-400 px-1">
                Calibração &amp; Ferramentas
              </div>
              {onOpenCalibrationWizard && (
                <button
                  type="button"
                  data-testid="tech-menu-calib-wizard"
                  onClick={() => {
                    setTechMenuOpen(false);
                    onOpenCalibrationWizard();
                  }}
                  className="w-full flex items-center gap-2 px-2.5 py-1.5 rounded-md bg-cyan-950/40 hover:bg-cyan-900/40 border border-cyan-500/40 text-left transition"
                >
                  <Sparkles size={14} className="text-cyan-300 shrink-0" />
                  <div className="min-w-0">
                    <div className="font-semibold text-cyan-200">Assistente Guiado de Calibração (5 passos)</div>
                    <div className="text-[10px] text-slate-400 truncate">Altura, Eixo A, Câmara, V-Cut e Mesa</div>
                  </div>
                </button>
              )}
              <button
                type="button"
                onClick={() => {
                  setTechMenuOpen(false);
                  onOpenCalibration('height');
                }}
                className="w-full flex items-center gap-2 px-2.5 py-1.5 rounded-md bg-[#161f30] hover:bg-[#1f293d] border border-[#263248] text-left transition"
              >
                <Crosshair size={14} className="text-cyan-400 shrink-0" />
                <div className="min-w-0">
                  <div className="font-semibold text-slate-100">Centro de Calibração</div>
                  <div className="text-[10px] text-slate-400 truncate">Altura/AKI, Eixo A, Câmara e V-Cut</div>
                </div>
              </button>
              <button
                type="button"
                onClick={() => {
                  setTechMenuOpen(false);
                  onOpenCalibration('heightmap');
                }}
                className="w-full flex items-center gap-2 px-2.5 py-1.5 rounded-md bg-[#161f30] hover:bg-[#1f293d] border border-[#263248] text-left transition"
              >
                <Grid size={14} className="text-emerald-400 shrink-0" />
                <div className="min-w-0">
                  <div className="font-semibold text-slate-100">Mapa de Alturas da Mesa</div>
                  <div className="text-[10px] text-slate-400 truncate">Leitura 2D &amp; compensação Z (HeightMap)</div>
                </div>
              </button>
              <div className="flex items-center justify-between gap-2 px-2 py-1 rounded-md bg-[#0e1420] border border-[#263248]">
                <span className="text-[11px] text-slate-400">Parâmetros Cabeças:</span>
                <div className="flex items-center gap-1">
                  {toolSlots.map((idx) => {
                    const c = cutters.find((x) => x.index === idx);
                    const code = c?.currentTool ?? (idx === 0 ? 0 : idx === 1 ? 6 : 7);
                    const col = getToolColor(toolColors, code, c?.colorHex);
                    return (
                      <button
                        key={`tech-t-${idx}`}
                        type="button"
                        onClick={() => {
                          setTechMenuOpen(false);
                          onOpenToolParams(idx);
                        }}
                        style={{ backgroundColor: col, color: getContrastText(col) }}
                        className="px-2 py-0.5 rounded text-[10px] font-bold border border-white/25 hover:brightness-110 transition"
                      >
                        T{idx + 1}
                      </button>
                    );
                  })}
                </div>
              </div>
            </div>

            {/* Machine, System & Validation */}
            <div className="space-y-1 pt-1 border-t border-[#263248]">
              <div className="text-[10px] font-semibold uppercase tracking-wider text-slate-400 px-1">
                Máquina, Sistema &amp; Hardware
              </div>
              <button
                type="button"
                onClick={() => {
                  setTechMenuOpen(false);
                  onOpenMachineLibrary();
                }}
                className="w-full flex items-center gap-2 px-2.5 py-1.5 rounded-md bg-[#161f30] hover:bg-[#1f293d] border border-[#263248] text-left transition"
              >
                <SlidersHorizontal size={14} className="text-cyan-400 shrink-0" />
                <div className="min-w-0">
                  <div className="font-semibold text-slate-100">Biblioteca &amp; Configuração de Máquinas</div>
                  <div className="text-[10px] text-slate-400 truncate">Modelos TPS, origem, vácuo e sensor de altura</div>
                </div>
              </button>
              <button
                type="button"
                onClick={() => {
                  setTechMenuOpen(false);
                  onOpenSystemParams();
                }}
                className="w-full flex items-center gap-2 px-2.5 py-1.5 rounded-md bg-[#161f30] hover:bg-[#1f293d] border border-[#263248] text-left transition"
              >
                <Cpu size={14} className="text-amber-400 shrink-0" />
                <div className="min-w-0">
                  <div className="font-semibold text-slate-100">Parâmetros de Sistema, Eixos &amp; I/O</div>
                  <div className="text-[10px] text-slate-400 truncate">Pulse step, limites, AKI e teste de portas DI/DO</div>
                </div>
              </button>
              <button
                type="button"
                onClick={() => {
                  setTechMenuOpen(false);
                  onImportTpsFolder();
                }}
                className="w-full flex items-center gap-2 px-2.5 py-1.5 rounded-md bg-[#161f30] hover:bg-[#1f293d] border border-[#263248] text-left transition"
              >
                <FolderOpen size={14} className="text-amber-400 shrink-0" />
                <span>Importar Pasta TPSParameters</span>
              </button>
              <button
                type="button"
                onClick={() => {
                  setTechMenuOpen(false);
                  onOpenCommissioning();
                }}
                className="w-full flex items-center justify-between gap-2 px-2.5 py-1.5 rounded-md bg-[#161f30] hover:bg-[#1f293d] border border-[#263248] text-left transition"
              >
                <span className="flex items-center gap-2">
                  <ClipboardCheck size={14} className="text-emerald-400 shrink-0" />
                  <span className="font-semibold text-slate-100">Validação Física Progressiva</span>
                </span>
                <span className="text-[10px] font-mono px-1.5 py-0.5 rounded bg-[#0b0f17] border border-[#2d3b55] text-emerald-300">
                  {commissioningCount}/{commissioningTotal || 8}
                </span>
              </button>
            </div>

            {/* Software Updates */}
            <div className="pt-1 border-t border-[#263248]">
              <button
                type="button"
                onClick={() => {
                  setTechMenuOpen(false);
                  onOpenUpdates();
                }}
                className="w-full flex items-center justify-between gap-2 px-2.5 py-1.5 rounded-md bg-[#161f30] hover:bg-[#1f293d] border border-[#263248] text-left transition"
              >
                <span className="flex items-center gap-2">
                  <Download size={14} className="text-cyan-400 shrink-0" />
                  <span>Verificar Actualizações</span>
                </span>
                {updateAvailable && latestVersion && (
                  <span className="text-[10px] font-semibold px-1.5 py-0.5 rounded bg-cyan-500/20 border border-cyan-400/60 text-cyan-200 animate-pulse">
                    v{latestVersion}
                  </span>
                )}
              </button>
            </div>
          </div>
        )}
      </div>
    </aside>
  );
};
