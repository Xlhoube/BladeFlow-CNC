import React, { useEffect, useRef, useState } from 'react';
import {
  Layers,
  Gamepad2,
  Sliders,
  Eye,
  EyeOff,
  ArrowUp,
  ArrowDown,
  Home,
  ArrowUpToLine,
  Crosshair,
  Ruler,
  Wind,
  Disc,
  ChevronsLeftRight,
  FolderOpen,
  Shield,
  Power,
} from 'lucide-react';
import type {
  ControllerState,
  CutPlan,
  CutOffsetMode,
  CutterHeadConfig,
  JobExecutionOptions,
  MachineProfile,
  SpindleConfig,
  VectorDocument,
  VectorLayer,
} from '../types/cnc';
import {
  getContrastText,
  getToolColor,
  getToolShortLabel,
  IGNORE_COLOR_HEX,
  IGNORE_TOOL_CODE,
  resolveLayerTool,
  toolCodeToOperation,
  toolSupportsAki,
  TPS_TOOLS,
} from '../constants/tools';
import { resolveProfileVacuumGrid } from '../constants/vacuum';
import { resolveActiveHeightMap } from '../constants/heightMap';

interface RightPanelProps {
  profile: MachineProfile;
  document: VectorDocument;
  plan: CutPlan;
  state: ControllerState;
  jobOptions: JobExecutionOptions;
  spindleConfig: SpindleConfig;
  technicianMode: boolean;
  activeToolHead?: number;
  selectedLayerIds?: string[];
  onSelectLayers?: (layerIds: string[]) => void;
  onUpdateLayer: (layer: VectorLayer) => void;
  onReorderLayer: (layerId: string, dir: -1 | 1) => void;
  onOpenToolParams?: (headIndex: number) => void;
  onSetToolColor?: (toolCode: number, colorHex: string) => void;
  onApplyMaterial: (materialName: string) => void;
  onUpdateJobOptions: (opts: Partial<JobExecutionOptions>) => void;
  onConfigureSpindle: (cfg: SpindleConfig) => void;
  onHomeAll: () => void;
  onHomeAxes: (axes: 'XY' | 'Z' | 'ZA' | 'ALL') => void;
  onJog: (axis: string, deltaMm: number) => void;
  onSetOrigin: () => void;
  onGoToOrigin?: () => void;
  onMeasureHeight: (headIndex: number) => void;
  onOpenCalibration?: (tab?: 'height' | 'aaxis' | 'offsets' | 'vcut' | 'heightmap') => void;
  onQuickCreasingUpdate?: (corrugationDirection: 'X' | 'Y', creasingHeightStepMm: number) => void;
  onToggleVacuumMaster: (enabled: boolean) => void;
  onToggleBlowback?: (enabled: boolean) => void;
  onToggleVacuumZone: (zoneIndex: number, enabled: boolean) => void;
  onToggleSpindle: (enabled: boolean, rpm: number) => void;
  onFeedConveyor: (distanceMm: number) => void;
  onImportTpsFolder: () => void;
  onSetServo: (enabled: boolean) => void;
  onUpdateSafetyOptions: (opts: {
    monitorOnly?: boolean;
    speedLimitPercent?: number;
    eStopActiveLow?: boolean;
    outputsActiveLow?: boolean;
  }) => void;
  onSetOutputBit: (bit: number, enabled: boolean) => void;
}

export const RightPanel: React.FC<RightPanelProps> = ({
  profile,
  document,
  plan,
  state,
  jobOptions,
  spindleConfig,
  technicianMode,
  activeToolHead = 0,
  selectedLayerIds = [],
  onSelectLayers,
  onUpdateLayer,
  onReorderLayer,
  onOpenToolParams,
  onSetToolColor,
  onApplyMaterial,
  onUpdateJobOptions,
  onConfigureSpindle,
  onHomeAll,
  onHomeAxes,
  onJog,
  onSetOrigin,
  onGoToOrigin,
  onMeasureHeight,
  onOpenCalibration,
  onQuickCreasingUpdate,
  onToggleVacuumMaster,
  onToggleBlowback,
  onToggleVacuumZone,
  onToggleSpindle,
  onFeedConveyor,
  onImportTpsFolder,
  onSetServo,
  onUpdateSafetyOptions,
  onSetOutputBit,
}) => {
  const [tab, setTab] = useState<'job' | 'manual' | 'tuning'>('job');
  const [jogStep, setJogStep] = useState(10);
  const [manualZHead, setManualZHead] = useState<number>(activeToolHead);
  const [conveyorStep, setConveyorStep] = useState(200);
  const [spindleRpm, setSpindleRpm] = useState(24000);
  const [selectedMaterial, setSelectedMaterial] = useState(profile.materials[0]?.name || '');
  const [localSpindle, setLocalSpindle] = useState<SpindleConfig>(spindleConfig);
  const layerCardRefs = useRef<Record<string, HTMLDivElement | null>>({});

  useEffect(() => {
    setManualZHead(activeToolHead);
  }, [activeToolHead, profile.id]);

  useEffect(() => {
    if (!technicianMode && tab === 'tuning') {
      setTab('job');
    }
  }, [technicianMode, tab]);

  useEffect(() => {
    if (selectedLayerIds.length === 0) return;
    const el = layerCardRefs.current[selectedLayerIds[0]];
    if (el) {
      el.scrollIntoView({ behavior: 'smooth', block: 'nearest' });
    }
  }, [selectedLayerIds]);

  const sortedLayers = [...document.layers].sort((a, b) => a.order - b.order);
  const mountedSlots = [0, 1, 2]
    .map((idx) => profile.cutters.find((c) => c.index === idx))
    .filter((c): c is CutterHeadConfig => Boolean(c));
  const mountedToolCodes = new Set(mountedSlots.map((c) => c.currentTool));
  const { cols: vacCols, rows: vacRows, count: vacCount } = resolveProfileVacuumGrid(profile);
  const hasCreasingLayer = document.layers.some((l) => l.visible && l.operation === 'CreasingWheel');
  const corrugDir: 'X' | 'Y' = String(profile.corrugationDirection || 'Y').toUpperCase() === 'X' ? 'X' : 'Y';
  const creasingStep = profile.creasingHeightStepMm ?? 0;
  const isBusy =
    state.runState === 'Running' ||
    state.runState === 'Homing' ||
    state.runState === 'EmergencyStop' ||
    state.io.eStopActive;

  const isOutputActive = (bitIndex0: number) => {
    const bitHigh = (state.io.rawDoMask & (1 << bitIndex0)) !== 0;
    return state.mode === 'GtsHardware' && state.outputsActiveLow ? !bitHigh : bitHigh;
  };

  return (
    <aside className="w-[390px] bg-[#111827] border-l border-[#263248] flex flex-col shrink-0">
      {/* Clear Single-Click Tabs */}
      <div className={`grid ${technicianMode ? 'grid-cols-3' : 'grid-cols-2'} border-b border-[#263248] bg-[#0e1420]`}>
        <button
          onClick={() => setTab('job')}
          className={`py-2.5 text-xs font-semibold flex items-center justify-center gap-1.5 border-b-2 transition ${
            tab === 'job'
              ? 'border-cyan-400 text-cyan-300 bg-[#141d2e]'
              : 'border-transparent text-slate-400 hover:text-slate-200'
          }`}
        >
          <Layers size={14} />
          <span>Trabalho & Camadas</span>
        </button>
        <button
          onClick={() => setTab('manual')}
          className={`py-2.5 text-xs font-semibold flex items-center justify-center gap-1.5 border-b-2 transition ${
            tab === 'manual'
              ? 'border-amber-400 text-amber-300 bg-[#141d2e]'
              : 'border-transparent text-slate-400 hover:text-slate-200'
          }`}
        >
          <Gamepad2 size={14} />
          <span>Controlo Manual</span>
        </button>
        {technicianMode && (
          <button
            onClick={() => setTab('tuning')}
            className={`py-2.5 text-xs font-semibold flex items-center justify-center gap-1.5 border-b-2 transition ${
              tab === 'tuning'
                ? 'border-emerald-400 text-emerald-300 bg-[#141d2e]'
                : 'border-transparent text-slate-400 hover:text-slate-200'
            }`}
          >
            <Sliders size={14} />
            <span>Afinação & I/O</span>
          </button>
        )}
      </div>

      {/* Tab Contents */}
      <div className="flex-1 overflow-y-auto p-3 space-y-3">
        {tab === 'job' && (
          <>
            {/* Material Preset */}
            <div className="bg-[#1a2234] border border-[#263248] rounded-lg p-2.5 space-y-2">
              <div className="flex items-center justify-between">
                <span className="text-[11px] font-semibold uppercase tracking-wider text-slate-400">
                  Material Rápido
                </span>
                <span className="text-[11px] text-cyan-400 font-mono">{document.fileName}</span>
              </div>
              <div className="flex gap-2">
                <select
                  aria-label="Material rápido"
                  value={selectedMaterial}
                  onChange={(e) => setSelectedMaterial(e.target.value)}
                  className="flex-1 bg-[#0b0f17] border border-[#2d3b55] rounded px-2 py-1.5 text-xs text-slate-100"
                >
                  {profile.materials.map((m) => (
                    <option key={m.name} value={m.name}>
                      {m.name} ({m.thicknessMm} mm · {m.cuttingSpeedMmPerSec} mm/s)
                    </option>
                  ))}
                </select>
                <button
                  onClick={() => selectedMaterial && onApplyMaterial(selectedMaterial)}
                  className="bg-cyan-600 hover:bg-cyan-500 text-white text-xs font-semibold px-3 py-1.5 rounded transition"
                >
                  Aplicar
                </button>
              </div>
            </div>

            {/* Execution Options (Phase 3) */}
            <div className="bg-[#1a2234] border border-[#263248] rounded-lg p-2.5 space-y-2 text-[11px]">
              <div className="font-semibold uppercase tracking-wider text-slate-400">
                Opções de Execução
              </div>
              <div className="space-y-1.5">
                <label className="flex items-center gap-1.5 text-slate-200 cursor-pointer">
                  <input
                    type="checkbox"
                    checked={jobOptions.dryRun}
                    onChange={(e) => onUpdateJobOptions({ dryRun: e.target.checked })}
                    className="accent-amber-400"
                  />
                  <span>Corte no Ar (Z Seguro)</span>
                </label>
                {(() => {
                  const hasSensor = Boolean(profile.features.hasHeightMapSensor);
                  const activeHm = resolveActiveHeightMap(profile);
                  const hasData = Boolean(activeHm?.stats?.hasData);
                  const isRegional = Boolean(activeHm?.useTemporaryLocalMap);
                  return (
                    <div className="flex items-center justify-between gap-2 bg-[#0b0f17]/70 border border-[#263248] rounded px-2 py-1">
                      <label
                        className={`flex items-center gap-1.5 min-w-0 ${
                          hasSensor ? 'text-slate-200 cursor-pointer' : 'text-slate-500 cursor-not-allowed'
                        }`}
                        title={
                          hasSensor
                            ? 'Compensa automaticamente desníveis da mesa durante o corte'
                            : 'Este modelo não possui sensor de leitura de altura da mesa'
                        }
                      >
                        <input
                          type="checkbox"
                          disabled={!hasSensor}
                          checked={hasSensor && jobOptions.applyHeightMap}
                          onChange={(e) => onUpdateJobOptions({ applyHeightMap: e.target.checked })}
                          className="accent-cyan-400 shrink-0"
                        />
                        <span className="truncate">
                          {hasSensor ? 'Compensar Altura Mesa (Z)' : 'Altura Mesa (Sem sensor)'}
                        </span>
                      </label>
                      <div className="flex items-center gap-1 shrink-0">
                        {hasSensor && (
                          <span
                            className={`text-[10px] font-mono px-1.5 py-0.5 rounded border ${
                              hasData
                                ? 'bg-emerald-500/15 border-emerald-500/40 text-emerald-300'
                                : 'bg-slate-800 border-slate-700 text-slate-400'
                            }`}
                          >
                            {hasData
                              ? `${isRegional ? 'Reg · ' : ''}Δ ${activeHm!.stats.rangeMm.toFixed(2)}`
                              : 'Sem leitura'}
                          </span>
                        )}
                        {onOpenCalibration && (
                          <button
                            type="button"
                            onClick={() => onOpenCalibration('heightmap')}
                            className="px-1.5 py-0.5 rounded text-[10px] font-semibold bg-[#111827] hover:bg-cyan-500/20 border border-[#2d3b55] hover:border-cyan-400/60 text-cyan-300 transition"
                          >
                            Mapa
                          </button>
                        )}
                      </div>
                    </div>
                  );
                })()}
              </div>
              <div className="grid grid-cols-2 gap-2">
                <label className="text-slate-400">
                  Repetições
                  <input
                    type="number"
                    min={1}
                    max={999}
                    value={jobOptions.repeatCount}
                    onChange={(e) => onUpdateJobOptions({ repeatCount: Math.max(1, Number(e.target.value)) })}
                    className="mt-0.5 w-full bg-[#0b0f17] border border-[#2d3b55] rounded px-2 py-1 text-slate-100"
                  />
                </label>
                <label className="text-slate-400">
                  Avanço Tapete (mm)
                  <input
                    type="number"
                    min={0}
                    step={10}
                    value={jobOptions.conveyorAdvanceMm}
                    onChange={(e) => onUpdateJobOptions({ conveyorAdvanceMm: Math.max(0, Number(e.target.value)) })}
                    className="mt-0.5 w-full bg-[#0b0f17] border border-[#2d3b55] rounded px-2 py-1 text-slate-100"
                  />
                </label>
              </div>
            </div>

            {/* Creasing Flute Compensation when creasing layer exists */}
            {hasCreasingLayer && onQuickCreasingUpdate && (
              <div className="bg-[#1a2234] border border-amber-500/30 rounded-lg p-2.5 space-y-1.5 text-[11px]">
                <div className="flex items-center justify-between">
                  <span className="font-semibold uppercase tracking-wider text-amber-300">
                    Vinco por Direcção do Canelado
                  </span>
                  <span className="text-[10px] text-slate-400">Canelado {corrugDir}</span>
                </div>
                <div className="flex items-center gap-2">
                  <div className="grid grid-cols-2 gap-1 flex-1">
                    {(['X', 'Y'] as const).map((dir) => (
                      <button
                        key={dir}
                        type="button"
                        onClick={() => onQuickCreasingUpdate(dir, creasingStep)}
                        className={`py-1 rounded font-semibold border transition ${
                          corrugDir === dir
                            ? 'bg-amber-600/25 border-amber-400 text-amber-200'
                            : 'bg-[#0b0f17] border-[#2d3b55] text-slate-400 hover:text-white'
                        }`}
                      >
                        Canelado {dir}
                      </button>
                    ))}
                  </div>
                  <label className="flex items-center gap-1 text-slate-400 shrink-0" title="Profundidade extra no vinco perpendicular ao canelado">
                    <span>Δ (mm)</span>
                    <input
                      type="number"
                      step={0.1}
                      min={-5}
                      max={10}
                      value={creasingStep}
                      onChange={(e) => onQuickCreasingUpdate(corrugDir, Number(e.target.value) || 0)}
                      className="w-14 bg-[#0b0f17] border border-[#2d3b55] rounded px-1.5 py-1 text-slate-100 font-mono"
                    />
                  </label>
                </div>
              </div>
            )}

            {/* Inline Layers List */}
            <div className="space-y-2">
              <div className="text-[11px] font-semibold uppercase tracking-wider text-slate-400 px-1">
                Camadas & Ferramentas ({sortedLayers.length})
              </div>
              {sortedLayers.map((layer, idx) => {
                const resolved = resolveLayerTool(layer, profile);
                const selectValue =
                  resolved.operation === 'Ignore'
                    ? 'ignore'
                    : resolved.mountedHeadIndex >= 0
                      ? `slot:${resolved.mountedHeadIndex}:${resolved.toolCode}`
                      : `tool:${resolved.toolCode}`;
                const hasUnknownTool =
                  resolved.operation !== 'Ignore' &&
                  resolved.mountedHeadIndex < 0 &&
                  !TPS_TOOLS.some((t) => t.code === resolved.toolCode);
                const matThickness =
                  (layer.materialThicknessMm ?? 0) > 0 ? layer.materialThicknessMm! : layer.depthMm;
                const cutThrough = layer.cutThrough ?? true;
                const cutDepthValue = cutThrough ? matThickness : layer.depthMm;
                const additionalDepth = layer.additionalDepthMm ?? 0;
                const safetyHeight = layer.safetyHeightMm ?? 5;
                const stepDepth = layer.stepDepthMm ?? 0;
                const lastPassEnabled = layer.lastPassEnabled ?? false;
                const lastPassDepth = layer.lastPassDepthMm ?? 0.4;
                const reverseDirection = layer.reverseDirection ?? false;
                const offsetMode: CutOffsetMode = layer.offsetMode ?? 'Middle';
                const toolDiameter = layer.toolDiameterMm ?? 0;
                const isSelectedCard = selectedLayerIds.includes(layer.id);

                return (
                <div
                  key={layer.id}
                  ref={(el) => {
                    layerCardRefs.current[layer.id] = el;
                  }}
                  className={`border rounded-lg p-2.5 space-y-2 transition ${
                    isSelectedCard
                      ? 'bg-[#1e2a40] border-cyan-400 ring-1 ring-cyan-400/50'
                      : layer.visible
                        ? 'bg-[#1a2234] border-[#2d3b55]'
                        : 'bg-[#1a2234] border-[#1e2638] opacity-60'
                  }`}
                >
                  <div className="flex items-center justify-between gap-2">
                    <div className="flex items-center gap-2 min-w-0">
                      {resolved.toolCode >= 0 && onSetToolColor ? (
                        <label
                          className="relative flex items-center cursor-pointer shrink-0"
                          title={`Cor de ${resolved.shortLabel} (${resolved.colorHex}) · Clique para alterar a cor desta ferramenta`}
                        >
                          <input
                            type="color"
                            aria-label={`Cor da ferramenta ${resolved.shortLabel}`}
                            value={resolved.colorHex}
                            onChange={(e) => onSetToolColor(resolved.toolCode, e.target.value)}
                            className="sr-only"
                          />
                          <span
                            className="w-3.5 h-3.5 rounded-full border border-white/30 block hover:scale-110 transition"
                            style={{ backgroundColor: resolved.colorHex }}
                          />
                        </label>
                      ) : (
                        <span
                          className="w-3.5 h-3.5 rounded-full shrink-0 border border-white/20"
                          style={{ backgroundColor: resolved.colorHex }}
                        />
                      )}
                      {resolved.mountedHeadIndex >= 0 ? (
                        <button
                          type="button"
                          onClick={() => onOpenToolParams?.(resolved.mountedHeadIndex)}
                          title={`Cabeça T${resolved.mountedHeadIndex + 1} (${resolved.shortLabel}) · Clique para abrir parâmetros`}
                          style={{
                            backgroundColor: resolved.colorHex,
                            color: getContrastText(resolved.colorHex),
                          }}
                          className="px-1.5 py-0.5 rounded text-[10px] font-bold leading-none shrink-0 border border-white/25 hover:brightness-110 transition"
                        >
                          T{resolved.mountedHeadIndex + 1}
                        </button>
                      ) : resolved.operation !== 'Ignore' ? (
                        <span
                          title="Ferramenta não montada nas cabeças T1–T3"
                          className="px-1.5 py-0.5 rounded text-[10px] font-semibold leading-none shrink-0 bg-[#0b0f17] text-slate-400 border border-[#2d3b55]"
                        >
                          Sem T
                        </span>
                      ) : null}
                      <button
                        type="button"
                        onClick={(e) => {
                          if (!onSelectLayers) return;
                          if (e.shiftKey) {
                            onSelectLayers(
                              isSelectedCard
                                ? selectedLayerIds.filter((id) => id !== layer.id)
                                : [...selectedLayerIds, layer.id]
                            );
                          } else {
                            onSelectLayers(
                              isSelectedCard && selectedLayerIds.length === 1 ? [] : [layer.id]
                            );
                          }
                        }}
                        title="Seleccionar camada na mesa (Shift+clique para selecção múltipla)"
                        className="text-xs font-semibold text-slate-100 hover:text-cyan-300 truncate text-left transition"
                      >
                        {layer.name}
                      </button>
                      <span
                        className="text-[10px] text-slate-400 shrink-0"
                        title={`${layer.paths.length} ${layer.paths.length === 1 ? 'linha vectorial' : 'linhas vectoriais'} nesta camada`}
                      >
                        · {layer.paths.length} {layer.paths.length === 1 ? 'linha' : 'linhas'}
                      </span>
                    </div>
                    <div className="flex items-center gap-1">
                      <button
                        onClick={() => onReorderLayer(layer.id, -1)}
                        disabled={idx === 0}
                        className="p-1 text-slate-400 hover:text-white disabled:opacity-25"
                        title="Subir ordem"
                      >
                        <ArrowUp size={13} />
                      </button>
                      <button
                        onClick={() => onReorderLayer(layer.id, 1)}
                        disabled={idx === sortedLayers.length - 1}
                        className="p-1 text-slate-400 hover:text-white disabled:opacity-25"
                        title="Descer ordem"
                      >
                        <ArrowDown size={13} />
                      </button>
                      <button
                        onClick={() => onUpdateLayer({ ...layer, visible: !layer.visible })}
                        className="p-1 text-slate-400 hover:text-white"
                        title="Mostrar / Ocultar"
                      >
                        {layer.visible ? <Eye size={13} /> : <EyeOff size={13} />}
                      </button>
                    </div>
                  </div>

                  {/* Inline Operation & Parameters */}
                  <div className="grid grid-cols-2 gap-1.5 text-[11px]">
                    <select
                      aria-label={`Ferramenta ${layer.name}`}
                      value={selectValue}
                      onChange={(e) => {
                        const val = e.target.value;
                        if (val === 'ignore') {
                          onUpdateLayer({
                            ...layer,
                            toolCode: IGNORE_TOOL_CODE,
                            headIndex: -1,
                            operation: 'Ignore',
                            colorHex: IGNORE_COLOR_HEX,
                          });
                          return;
                        }
                        if (val.startsWith('slot:')) {
                          const [, headStr, codeStr] = val.split(':');
                          const nextHead = Number(headStr);
                          const nextCode = Number(codeStr);
                          const slotColor = getToolColor(
                            profile.toolColors,
                            nextCode,
                            mountedSlots.find((c) => c.index === nextHead)?.colorHex
                          );
                          onUpdateLayer({
                            ...layer,
                            toolCode: nextCode,
                            headIndex: nextHead,
                            operation: toolCodeToOperation(nextCode),
                            colorHex: slotColor,
                          });
                          return;
                        }
                        if (val.startsWith('tool:')) {
                          const nextCode = Number(val.slice(5));
                          onUpdateLayer({
                            ...layer,
                            toolCode: nextCode,
                            headIndex: -1,
                            operation: toolCodeToOperation(nextCode),
                            colorHex: getToolColor(profile.toolColors, nextCode),
                          });
                        }
                      }}
                      className="col-span-2 bg-[#0b0f17] border border-[#2d3b55] rounded px-2 py-1 text-xs text-slate-100"
                    >
                      {mountedSlots.length > 0 && (
                        <optgroup label="Cabeças Montadas (T1–T3)">
                          {mountedSlots.map((slot) => (
                            <option
                              key={`slot:${slot.index}:${slot.currentTool}`}
                              value={`slot:${slot.index}:${slot.currentTool}`}
                            >
                              T{slot.index + 1} · {getToolShortLabel(slot.currentTool)}
                              {!slot.active ? ' (Inactiva)' : ''}
                            </option>
                          ))}
                        </optgroup>
                      )}
                      <optgroup label="Outras Ferramentas TPS">
                        {TPS_TOOLS.filter((t) => !mountedToolCodes.has(t.code)).map((t) => (
                          <option key={`tool:${t.code}`} value={`tool:${t.code}`}>
                            {t.shortLabel}
                          </option>
                        ))}
                        {hasUnknownTool && (
                          <option value={`tool:${resolved.toolCode}`}>
                            Ferramenta {resolved.toolCode}
                          </option>
                        )}
                      </optgroup>
                      <optgroup label="Estado">
                        <option value="ignore">Ignorar</option>
                      </optgroup>
                    </select>

                    <label className="text-slate-400">
                      Velocidade (mm/s)
                      <input
                        type="number"
                        min={1}
                        max={500}
                        value={layer.speedMmPerSec}
                        onChange={(e) =>
                          onUpdateLayer({ ...layer, speedMmPerSec: Number(e.target.value) })
                        }
                        className="mt-0.5 w-full bg-[#0b0f17] border border-[#2d3b55] rounded px-2 py-1 text-slate-100"
                      />
                    </label>
                    <label className="text-slate-400">
                      Espessura Material (mm)
                      <input
                        type="number"
                        step={0.1}
                        min={0.1}
                        max={80}
                        value={matThickness}
                        onChange={(e) => {
                          const nextThickness = Math.max(0.1, Number(e.target.value) || 0.1);
                          onUpdateLayer({
                            ...layer,
                            materialThicknessMm: nextThickness,
                            depthMm: cutThrough
                              ? nextThickness
                              : Math.min(Math.max(0.05, layer.depthMm), nextThickness),
                          });
                        }}
                        className="mt-0.5 w-full bg-[#0b0f17] border border-[#2d3b55] rounded px-2 py-1 text-slate-100"
                      />
                    </label>

                    <div className="text-slate-400">
                      <div className="flex items-center justify-between gap-1">
                        <span>Prof. Corte (mm)</span>
                        <label
                          className="flex items-center gap-1 text-[10px] text-cyan-300 cursor-pointer"
                          title="Cortar a espessura total do material (Through)"
                        >
                          <input
                            type="checkbox"
                            checked={cutThrough}
                            onChange={(e) => {
                              const checked = e.target.checked;
                              onUpdateLayer({
                                ...layer,
                                cutThrough: checked,
                                materialThicknessMm: matThickness,
                                depthMm: checked
                                  ? matThickness
                                  : Math.min(Math.max(0.05, layer.depthMm), matThickness),
                              });
                            }}
                            className="accent-cyan-400"
                          />
                          <span>Total</span>
                        </label>
                      </div>
                      <input
                        type="number"
                        step={0.1}
                        min={0.05}
                        max={Math.max(0.1, matThickness)}
                        disabled={cutThrough}
                        value={cutDepthValue}
                        onChange={(e) =>
                          onUpdateLayer({
                            ...layer,
                            materialThicknessMm: matThickness,
                            depthMm: Math.min(
                              matThickness,
                              Math.max(0.05, Number(e.target.value) || 0.05)
                            ),
                          })
                        }
                        className="mt-0.5 w-full bg-[#0b0f17] border border-[#2d3b55] rounded px-2 py-1 text-slate-100 disabled:opacity-55"
                      />
                    </div>
                    <label
                      className="text-slate-400"
                      title="Compensação adicional no fundo (+ desce mais no feltro / - sobe)"
                    >
                      Prof. Adicional (mm)
                      <input
                        type="number"
                        step={0.1}
                        min={-10}
                        max={10}
                        value={additionalDepth}
                        onChange={(e) =>
                          onUpdateLayer({ ...layer, additionalDepthMm: Number(e.target.value) })
                        }
                        className="mt-0.5 w-full bg-[#0b0f17] border border-[#2d3b55] rounded px-2 py-1 text-slate-100"
                      />
                    </label>

                    <label
                      className="text-slate-400"
                      title="Altura que a ponta da lâmina levanta acima do topo do material"
                    >
                      Altura Segurança (mm)
                      <input
                        type="number"
                        step={0.5}
                        min={0.5}
                        max={80}
                        value={safetyHeight}
                        onChange={(e) =>
                          onUpdateLayer({
                            ...layer,
                            safetyHeightMm: Math.max(0.5, Number(e.target.value) || 0.5),
                          })
                        }
                        className="mt-0.5 w-full bg-[#0b0f17] border border-[#2d3b55] rounded px-2 py-1 text-slate-100"
                      />
                    </label>
                    <label className="text-slate-400">
                      Overcut (mm)
                      <input
                        type="number"
                        step={0.1}
                        min={0}
                        max={10}
                        value={layer.overcutMm}
                        onChange={(e) =>
                          onUpdateLayer({ ...layer, overcutMm: Number(e.target.value) })
                        }
                        className="mt-0.5 w-full bg-[#0b0f17] border border-[#2d3b55] rounded px-2 py-1 text-slate-100"
                      />
                    </label>

                    <label className="text-slate-400">
                      Passagens
                      <input
                        type="number"
                        min={1}
                        max={20}
                        value={layer.passes}
                        onChange={(e) =>
                          onUpdateLayer({ ...layer, passes: Math.max(1, Number(e.target.value)) })
                        }
                        className="mt-0.5 w-full bg-[#0b0f17] border border-[#2d3b55] rounded px-2 py-1 text-slate-100"
                      />
                    </label>
                    <label
                      className="text-slate-400"
                      title="Profundidade máxima por passagem (0 = dividir igualmente por Passagens)"
                    >
                      Passo / Pass. (mm)
                      <input
                        type="number"
                        step={0.5}
                        min={0}
                        max={50}
                        value={stepDepth}
                        onChange={(e) =>
                          onUpdateLayer({
                            ...layer,
                            stepDepthMm: Math.max(0, Number(e.target.value) || 0),
                          })
                        }
                        className="mt-0.5 w-full bg-[#0b0f17] border border-[#2d3b55] rounded px-2 py-1 text-slate-100"
                      />
                    </label>

                    {/* Última passagem & Sentido contrário */}
                    <div className="col-span-2 bg-[#0b0f17]/75 border border-[#263248] rounded p-2 space-y-1.5">
                      <div className="flex items-center justify-between gap-2">
                        <label className="flex items-center gap-1.5 text-slate-300 cursor-pointer">
                          <input
                            type="checkbox"
                            checked={lastPassEnabled}
                            onChange={(e) =>
                              onUpdateLayer({
                                ...layer,
                                lastPassEnabled: e.target.checked,
                                lastPassDepthMm:
                                  e.target.checked && (layer.lastPassDepthMm ?? 0) <= 0
                                    ? 0.4
                                    : layer.lastPassDepthMm ?? 0.4,
                              })
                            }
                            className="accent-cyan-400"
                          />
                          <span>Última passagem (mm)</span>
                        </label>
                        <input
                          type="number"
                          step={0.1}
                          min={0.05}
                          max={20}
                          disabled={!lastPassEnabled}
                          value={lastPassDepth}
                          onChange={(e) =>
                            onUpdateLayer({
                              ...layer,
                              lastPassDepthMm: Math.max(0.05, Number(e.target.value) || 0.05),
                            })
                          }
                          className="w-20 bg-[#111827] border border-[#2d3b55] rounded px-2 py-0.5 text-slate-100 disabled:opacity-45"
                        />
                      </div>
                      <label className="flex items-center gap-1.5 text-slate-300 cursor-pointer">
                        <input
                          type="checkbox"
                          checked={reverseDirection}
                          onChange={(e) =>
                            onUpdateLayer({ ...layer, reverseDirection: e.target.checked })
                          }
                          className="accent-amber-400"
                        />
                        <span>Cortar no sentido contrário</span>
                      </label>
                    </div>

                    {/* Posição na linha (Centro / Exterior / Interior / Auto) */}
                    <div className="col-span-2 bg-[#0b0f17]/75 border border-[#263248] rounded p-2 space-y-1.5">
                      <div className="flex items-center justify-between gap-2">
                        <span className="text-slate-300">Posição na linha</span>
                        <label
                          className="flex items-center gap-1 text-[10px] text-slate-400"
                          title="Diâmetro da ferramenta usado para compensar exterior/interior"
                        >
                          <span>Ø (mm)</span>
                          <input
                            type="number"
                            step={0.1}
                            min={0}
                            max={50}
                            value={toolDiameter}
                            onChange={(e) =>
                              onUpdateLayer({
                                ...layer,
                                toolDiameterMm: Math.max(0, Number(e.target.value) || 0),
                              })
                            }
                            className="w-16 bg-[#111827] border border-[#2d3b55] rounded px-1.5 py-0.5 text-slate-100"
                          />
                        </label>
                      </div>
                      <div className="grid grid-cols-4 gap-1">
                        {(
                          [
                            { id: 'Middle', label: 'Centro' },
                            { id: 'Outer', label: 'Exterior' },
                            { id: 'Inner', label: 'Interior' },
                            { id: 'Automatic', label: 'Auto' },
                          ] as const
                        ).map((opt) => (
                          <button
                            key={opt.id}
                            type="button"
                            onClick={() => {
                              const nextDiam =
                                opt.id !== 'Middle' && toolDiameter <= 0
                                  ? resolved.operation === 'Router'
                                    ? 3.0
                                    : 1.0
                                  : toolDiameter;
                              onUpdateLayer({
                                ...layer,
                                offsetMode: opt.id,
                                toolDiameterMm: nextDiam,
                              });
                            }}
                            className={`py-1 rounded text-[11px] font-semibold border transition ${
                              offsetMode === opt.id
                                ? 'bg-cyan-600/25 border-cyan-400 text-cyan-200'
                                : 'bg-[#111827] border-[#263248] text-slate-400 hover:text-slate-200'
                            }`}
                          >
                            {opt.label}
                          </button>
                        ))}
                      </div>
                    </div>

                    {/* Pass depth live summary */}
                    {(() => {
                      const baseCut = cutThrough ? matThickness : Math.min(matThickness, Math.max(0.05, layer.depthMm));
                      const finalD = Math.max(0.05, baseCut + additionalDepth);
                      const useLast = lastPassEnabled && lastPassDepth > 1e-4 && lastPassDepth < finalD - 1e-4;
                      const mainD = useLast ? finalD - lastPassDepth : finalD;
                      const depths: number[] = [];
                      if (stepDepth > 1e-4) {
                        const cnt = Math.max(1, Math.ceil(mainD / stepDepth - 1e-9));
                        for (let i = 1; i <= cnt; i++) depths.push(i === cnt ? mainD : Math.min(mainD, i * stepDepth));
                      } else {
                        const cnt = Math.max(1, layer.passes);
                        for (let i = 1; i <= cnt; i++) depths.push(i === cnt ? mainD : (mainD * i) / cnt);
                      }
                      if (useLast) depths.push(finalD);
                      if (depths.length > 1 || !cutThrough || Math.abs(additionalDepth) > 1e-4 || useLast) {
                        return (
                          <div className="col-span-2 text-[10px] font-mono text-cyan-300/90 bg-[#0b0f17] border border-cyan-500/20 rounded px-2 py-1">
                            {depths.length} {depths.length === 1 ? 'pass.' : 'passagens'}: {depths.map((d) => d.toFixed(1)).join(' → ')} mm · Z seg.: +{safetyHeight.toFixed(1)} mm
                          </div>
                        );
                      }
                      return null;
                    })()}
                  </div>
                </div>
                );
              })}
            </div>

            {/* Job Summary & Progress */}
            <div className="bg-[#1a2234] border border-[#263248] rounded-lg p-3 space-y-2">
              <div className="text-[11px] font-semibold uppercase tracking-wider text-slate-400">
                Resumo do Trabalho
              </div>
              <div className="grid grid-cols-3 gap-2 text-center">
                <div className="bg-[#0b0f17] rounded p-1.5">
                  <div className="text-[10px] text-slate-400">Corte</div>
                  <div className="text-xs font-bold text-cyan-400">{plan.totalCutLengthMm.toFixed(0)} mm</div>
                </div>
                <div className="bg-[#0b0f17] rounded p-1.5">
                  <div className="text-[10px] text-slate-400">Rápido</div>
                  <div className="text-xs font-bold text-amber-400">{plan.totalRapidLengthMm.toFixed(0)} mm</div>
                </div>
                <div className="bg-[#0b0f17] rounded p-1.5">
                  <div className="text-[10px] text-slate-400">Tempo est.</div>
                  <div className="text-xs font-bold text-emerald-400">{plan.estimatedDurationSec.toFixed(1)} s</div>
                </div>
              </div>
              <div className="w-full h-2 bg-[#0b0f17] rounded-full overflow-hidden">
                <div
                  className="h-full bg-cyan-500 transition-all duration-100"
                  style={{ width: `${Math.round(state.jobProgress * 100)}%` }}
                />
              </div>
              <div className="text-[11px] text-slate-300 flex justify-between">
                <span className="truncate">{state.statusMessage}</span>
                <span>{Math.round(state.jobProgress * 100)}%</span>
              </div>
            </div>
          </>
        )}

        {tab === 'manual' && (
          <>
            {/* Safety & Servos Bar */}
            <div className="bg-[#1a2234] border border-[#263248] rounded-lg p-2.5 space-y-2">
              <div className="flex items-center justify-between">
                <span className="text-xs font-semibold text-slate-200 flex items-center gap-1.5">
                  <Shield size={14} className="text-amber-400" />
                  <span>Segurança & Servos</span>
                </span>
                <button
                  onClick={() => onSetServo(!state.servoEnabled)}
                  disabled={state.monitorOnly}
                  className={`flex items-center gap-1 px-2.5 py-1 rounded text-xs font-semibold transition disabled:opacity-40 ${
                    state.servoEnabled
                      ? 'bg-emerald-600 text-white'
                      : 'bg-[#0b0f17] text-slate-300 border border-[#2d3b55]'
                  }`}
                >
                  <Power size={12} />
                  <span>{state.servoEnabled ? 'Servos ON' : 'Servos OFF'}</span>
                </button>
              </div>
              <div className="flex items-center justify-between gap-2 text-[11px]">
                <label className="flex items-center gap-1.5 text-slate-300 cursor-pointer">
                  <input
                    type="checkbox"
                    checked={state.monitorOnly}
                    onChange={(e) => onUpdateSafetyOptions({ monitorOnly: e.target.checked })}
                    className="accent-amber-400"
                  />
                  <span>Só Leitura</span>
                </label>
                <div className="flex items-center gap-1">
                  <span className="text-slate-400 mr-1">Vel.:</span>
                  {[10, 25, 50, 100].map((pct) => (
                    <button
                      key={pct}
                      onClick={() => onUpdateSafetyOptions({ speedLimitPercent: pct })}
                      className={`px-1.5 py-0.5 rounded text-[11px] ${
                        state.speedLimitPercent === pct
                          ? 'bg-amber-600 text-white font-semibold'
                          : 'bg-[#0b0f17] text-slate-400 hover:text-white'
                      }`}
                    >
                      {pct}%
                    </button>
                  ))}
                </div>
              </div>
            </div>

            {/* Live DRO */}
            <div className="bg-[#1a2234] border border-[#263248] rounded-lg p-3 grid grid-cols-4 gap-2 font-mono text-center">
              {[
                { label: 'X', val: state.x.toFixed(1) },
                { label: 'Y', val: state.y.toFixed(1) },
                { label: 'Z', val: state.z.toFixed(1) },
                { label: 'A°', val: state.angleDeg.toFixed(0) },
              ].map((ax) => (
                <div key={ax.label} className="bg-[#0b0f17] rounded p-2 border border-[#263248]">
                  <div className="text-[10px] text-slate-400">{ax.label}</div>
                  <div className="text-sm font-bold text-cyan-300">{ax.val}</div>
                </div>
              ))}
            </div>

            {/* Jog Pad */}
            <div className="bg-[#1a2234] border border-[#263248] rounded-lg p-3 space-y-2.5">
              <div className="flex items-center justify-between">
                <span className="text-xs font-semibold text-slate-200">Movimento Manual (Jog)</span>
                <div className="flex gap-1">
                  {[0.1, 1, 10, 50].map((s) => (
                    <button
                      key={s}
                      onClick={() => setJogStep(s)}
                      className={`px-2 py-0.5 text-[11px] rounded ${
                        jogStep === s
                          ? 'bg-cyan-600 text-white font-semibold'
                          : 'bg-[#0b0f17] text-slate-400 hover:text-white'
                      }`}
                    >
                      {s}
                    </button>
                  ))}
                </div>
              </div>

              {mountedSlots.length > 1 && (
                <div className="flex items-center justify-between gap-2 text-[11px]">
                  <span className="text-slate-400">Cabeça Z:</span>
                  <div className="flex gap-1">
                    {mountedSlots.map((c) => {
                      const zName = c.index === 1 ? 'Z2' : c.index === 2 ? 'Z3' : 'Z1';
                      const sel = manualZHead === c.index;
                      return (
                        <button
                          key={c.index}
                          type="button"
                          onClick={() => setManualZHead(c.index)}
                          className={`px-2 py-0.5 rounded border font-mono ${
                            sel
                              ? 'bg-amber-500/20 border-amber-400 text-amber-200 font-bold'
                              : 'bg-[#0b0f17] border-[#2d3b55] text-slate-400 hover:text-white'
                          }`}
                        >
                          T{c.index + 1} · {zName}
                        </button>
                      );
                    })}
                  </div>
                </div>
              )}

              {(() => {
                const zAxisCmd = manualZHead === 1 ? 'Z2' : manualZHead === 2 ? 'Z3' : 'Z';
                const zAxisLbl = mountedSlots.length > 1
                  ? (manualZHead === 1 ? 'Z2' : manualZHead === 2 ? 'Z3' : 'Z1')
                  : 'Z';
                return (
                  <div className="grid grid-cols-4 gap-2 text-xs font-semibold">
                    <div />
                    <button onClick={() => onJog('Y', jogStep)} className="bg-[#0b0f17] hover:bg-[#243049] border border-[#2d3b55] py-2 rounded">
                      Y +
                    </button>
                    <div />
                    <button onClick={() => onJog(zAxisCmd, jogStep)} className="bg-[#0b0f17] hover:bg-[#243049] border border-[#2d3b55] py-2 rounded text-amber-300">
                      {zAxisLbl} +
                    </button>

                    <button onClick={() => onJog('X', -jogStep)} className="bg-[#0b0f17] hover:bg-[#243049] border border-[#2d3b55] py-2 rounded">
                      X -
                    </button>
                    <button onClick={onHomeAll} className="bg-cyan-600/20 hover:bg-cyan-600/35 border border-cyan-500/40 text-cyan-300 py-2 rounded flex items-center justify-center" title="Reset total de todos os eixos (Z → X → Y → A)">
                      <Home size={14} />
                    </button>
                    <button onClick={() => onJog('X', jogStep)} className="bg-[#0b0f17] hover:bg-[#243049] border border-[#2d3b55] py-2 rounded">
                      X +
                    </button>
                    <button onClick={() => onJog(zAxisCmd, -jogStep)} className="bg-[#0b0f17] hover:bg-[#243049] border border-[#2d3b55] py-2 rounded text-amber-300">
                      {zAxisLbl} -
                    </button>

                    <div />
                    <button onClick={() => onJog('Y', -jogStep)} className="bg-[#0b0f17] hover:bg-[#243049] border border-[#2d3b55] py-2 rounded">
                      Y -
                    </button>
                    <div />
                    <div />
                  </div>
                );
              })()}

              <div className="grid grid-cols-3 gap-1.5 pt-1">
                <button
                  onClick={() => onHomeAxes('XY')}
                  disabled={isBusy}
                  title="Reset / Homing dos eixos X e Y (recolhe Z por segurança) · Atalho F7"
                  className="flex items-center justify-center gap-1 bg-cyan-600/15 hover:bg-cyan-600/30 border border-cyan-500/40 text-cyan-300 text-[11px] font-semibold py-1.5 rounded disabled:opacity-40 transition"
                >
                  <Home size={12} />
                  <span>Reset XY</span>
                </button>
                <button
                  onClick={() => onHomeAxes('Z')}
                  disabled={isBusy}
                  title="Reset / Homing apenas do eixo Z sem mover X/Y"
                  className="flex items-center justify-center gap-1 bg-amber-600/15 hover:bg-amber-600/30 border border-amber-500/40 text-amber-300 text-[11px] font-semibold py-1.5 rounded disabled:opacity-40 transition"
                >
                  <ArrowUpToLine size={12} />
                  <span>Reset Z</span>
                </button>
                <button
                  onClick={() => onHomeAxes('ZA')}
                  disabled={isBusy}
                  title="Reset / Homing dos eixos Z e rotação A sem mover X/Y"
                  className="flex items-center justify-center gap-1 bg-[#0b0f17] hover:bg-[#243049] border border-amber-500/35 text-amber-200 text-[11px] font-semibold py-1.5 rounded disabled:opacity-40 transition"
                >
                  <ArrowUpToLine size={12} />
                  <span>Reset Z/A</span>
                </button>
              </div>

              <div className="text-[10px] text-slate-400 bg-[#0b0f17] border border-[#263248] rounded px-2 py-1">
                Teclado: Setas (XY) · PgUp/PgDn (Z) · Shift: rápido · Ctrl: lento
              </div>

              <div className="grid grid-cols-2 gap-2 pt-1">
                <button
                  onClick={onSetOrigin}
                  title="Definir origem de trabalho no ponto laser (Atalho F10)"
                  className="flex items-center justify-center gap-1.5 bg-[#0b0f17] hover:bg-[#243049] border border-[#2d3b55] text-xs py-2 rounded"
                >
                  <Crosshair size={13} className="text-cyan-400" />
                  <span>Origem Laser (F10)</span>
                </button>
                <button
                  onClick={() => onGoToOrigin?.()}
                  disabled={isBusy}
                  title="Deslocar cabeça para a origem de trabalho (Atalho F8)"
                  className="flex items-center justify-center gap-1.5 bg-[#0b0f17] hover:bg-[#243049] border border-[#2d3b55] text-xs py-2 rounded disabled:opacity-40"
                >
                  <Home size={13} className="text-emerald-400" />
                  <span>Ir Origem (F8)</span>
                </button>
                {(() => {
                  const activeCutter =
                    profile.cutters.find((c) => c.index === activeToolHead) ?? profile.cutters[0];
                  const akiAllowed = activeCutter ? toolSupportsAki(activeCutter.currentTool) : false;
                  return (
                    <button
                      type="button"
                      data-testid="manual-aki-btn"
                      disabled={!akiAllowed}
                      onClick={() => onMeasureHeight(activeToolHead)}
                      title={
                        akiAllowed
                          ? `Medir altura com sonda AKI em T${activeToolHead + 1}`
                          : `T${activeToolHead + 1} incompatível — Sonda AKI apenas disponível para EOT, POT e Drag Knife`
                      }
                      className="flex items-center justify-center gap-1.5 bg-[#0b0f17] hover:bg-[#243049] disabled:opacity-40 disabled:cursor-not-allowed border border-[#2d3b55] text-xs py-2 rounded"
                    >
                      <Ruler size={13} className="text-amber-400" />
                      <span>Sonda AKI (T{activeToolHead + 1})</span>
                    </button>
                  );
                })()}
                <button
                  onClick={() => onOpenCalibration?.('height')}
                  className="flex items-center justify-center gap-1.5 bg-cyan-600/15 hover:bg-cyan-600/30 border border-cyan-500/40 text-cyan-200 text-xs py-2 rounded font-semibold"
                >
                  <Crosshair size={13} className="text-cyan-300" />
                  <span>Calibração...</span>
                </button>
              </div>
            </div>

            {/* Conveyor / Tapete */}
            <div className="bg-[#1a2234] border border-[#263248] rounded-lg p-3 space-y-2">
              <div className="flex items-center justify-between text-xs">
                <span className="font-semibold text-slate-200 flex items-center gap-1.5">
                  <ChevronsLeftRight size={14} className="text-cyan-400" />
                  <span>Tapete / Conveyor</span>
                </span>
                <span className="font-mono text-[11px] text-slate-400">{state.conveyorPosMm.toFixed(0)} mm</span>
              </div>
              <div className="flex items-center gap-2">
                <input
                  type="number"
                  value={conveyorStep}
                  onChange={(e) => setConveyorStep(Number(e.target.value))}
                  className="w-24 bg-[#0b0f17] border border-[#2d3b55] rounded px-2 py-1.5 text-xs text-slate-100"
                />
                <button
                  onClick={() => onFeedConveyor(-Math.abs(conveyorStep))}
                  className="flex-1 bg-[#0b0f17] hover:bg-[#243049] border border-[#2d3b55] text-xs py-1.5 rounded"
                >
                  Recuar
                </button>
                <button
                  onClick={() => onFeedConveyor(Math.abs(conveyorStep))}
                  className="flex-1 bg-cyan-600 hover:bg-cyan-500 text-white text-xs font-semibold py-1.5 rounded"
                >
                  Avançar
                </button>
              </div>
            </div>

            {/* Vacuum & Spindle */}
            <div className="bg-[#1a2234] border border-[#263248] rounded-lg p-3 space-y-2.5">
              <div className="flex items-center justify-between gap-2">
                <span className="text-xs font-semibold text-slate-200 flex items-center gap-1.5">
                  <Wind size={14} className="text-emerald-400" />
                  <span>Vácuo &amp; Zonas</span>
                  <span className="text-[10px] font-mono text-slate-400 bg-[#0b0f17] border border-[#263248] px-1.5 py-0.5 rounded">
                    {vacCount} ({vacCols}×{vacRows})
                  </span>
                </span>
                <div className="flex items-center gap-1.5">
                  <button
                    onClick={() => onToggleBlowback?.(!state.io.blowbackOn)}
                    title="Sopro inverso no tapete/alumínio para soltar peças facilmente (Blowback)"
                    className={`px-2.5 py-1 rounded text-xs font-semibold shrink-0 transition ${
                      state.io.blowbackOn
                        ? 'bg-cyan-600 text-white'
                        : 'bg-[#0b0f17] text-cyan-300 border border-cyan-500/35 hover:bg-cyan-500/15'
                    }`}
                  >
                    {state.io.blowbackOn ? 'Sopro ON' : 'Sopro'}
                  </button>
                  <button
                    onClick={() => onToggleVacuumMaster(!state.io.vacuumMasterOn)}
                    className={`px-3 py-1 rounded text-xs font-semibold shrink-0 ${
                      state.io.vacuumMasterOn ? 'bg-emerald-600 text-white' : 'bg-[#0b0f17] text-slate-300 border border-[#2d3b55]'
                    }`}
                  >
                    {state.io.vacuumMasterOn ? 'Bomba ON' : 'Bomba OFF'}
                  </button>
                </div>
              </div>
              <div
                className="grid gap-1.5"
                style={{ gridTemplateColumns: `repeat(${Math.min(vacCols, 6)}, minmax(0, 1fr))` }}
              >
                {Array.from({ length: vacRows }, (_, rOff) => {
                  const row = vacRows - 1 - rOff;
                  return Array.from({ length: vacCols }, (_, col) => {
                    const idx = row * vacCols + col;
                    const on = Boolean(state.io.vacuumZonesOn[idx]);
                    const compactBtn = vacCols > 4;
                    return (
                      <button
                        key={idx}
                        onClick={() => onToggleVacuumZone(idx, !on)}
                        title={`Zona ${idx + 1} (${on ? 'ON' : 'OFF'})`}
                        className={`py-1.5 rounded text-[11px] font-semibold border transition ${
                          on
                            ? 'bg-emerald-500/20 border-emerald-500/50 text-emerald-300'
                            : 'bg-[#0b0f17] border-[#263248] text-slate-400 hover:text-slate-200'
                        }`}
                      >
                        {compactBtn ? `Z${idx + 1}` : `Zona ${idx + 1}`}
                      </button>
                    );
                  });
                })}
              </div>

              {profile.features.router && (
                <div className="pt-2 border-t border-[#263248] space-y-2">
                  <div className="flex items-center justify-between">
                    <span className="text-xs font-semibold text-slate-200 flex items-center gap-1.5">
                      <Disc size={14} className="text-amber-400" />
                      <span>Fresa / Router ({spindleRpm} RPM)</span>
                    </span>
                    <button
                      onClick={() => onToggleSpindle(!state.io.spindleOn, spindleRpm)}
                      className={`px-3 py-1 rounded text-xs font-semibold ${
                        state.io.spindleOn ? 'bg-amber-600 text-white' : 'bg-[#0b0f17] text-slate-300 border border-[#2d3b55]'
                      }`}
                    >
                      {state.io.spindleOn ? 'Fresa ON' : 'Fresa OFF'}
                    </button>
                  </div>
                  <input
                    type="range"
                    min={6000}
                    max={60000}
                    step={1000}
                    value={spindleRpm}
                    onChange={(e) => setSpindleRpm(Number(e.target.value))}
                    className="w-full accent-amber-400"
                  />
                </div>
              )}
            </div>
          </>
        )}

        {tab === 'tuning' && (
          <>
            <div className="bg-[#1a2234] border border-[#263248] rounded-lg p-3 space-y-2 text-xs">
              <div className="flex items-center justify-between">
                <span className="font-semibold text-slate-200">Perfil Hardware TPS & Polaridade</span>
                <button
                  onClick={onImportTpsFolder}
                  className="flex items-center gap-1 bg-[#0b0f17] hover:bg-[#243049] border border-[#2d3b55] px-2 py-1 rounded text-[11px]"
                >
                  <FolderOpen size={12} className="text-amber-400" />
                  <span>Importar Pasta</span>
                </button>
              </div>
              <div className="grid grid-cols-2 gap-1.5 text-[11px] text-slate-300">
                <div>Mesa: <span className="text-white font-mono">{profile.tableWidthMm}×{profile.tableHeightMm} mm</span></div>
                <div>Modo: <span className="text-white font-mono">{profile.cutterMode}</span></div>
                <div>Sensor AKI: <span className="text-white font-mono">{profile.autoToolHeightX}, {profile.autoToolHeightY}</span></div>
                <div>Altura AKI (Z): <span className="text-cyan-300 font-mono">{state.calibratedToolZ.toFixed(2)} mm</span></div>
              </div>
              <div className="pt-1.5 border-t border-[#263248] flex items-center justify-between text-[11px] text-slate-300">
                <label className="flex items-center gap-1.5 cursor-pointer">
                  <input
                    type="checkbox"
                    checked={state.eStopActiveLow}
                    onChange={(e) => onUpdateSafetyOptions({ eStopActiveLow: e.target.checked })}
                    className="accent-cyan-400"
                  />
                  <span>E-Stop Active-Low (NC)</span>
                </label>
                <label className="flex items-center gap-1.5 cursor-pointer">
                  <input
                    type="checkbox"
                    checked={state.outputsActiveLow}
                    onChange={(e) => onUpdateSafetyOptions({ outputsActiveLow: e.target.checked })}
                    className="accent-cyan-400"
                  />
                  <span>Saídas ACC2 Active-Low</span>
                </label>
              </div>
            </div>

            {/* Modbus Spindle Config (Phase 3) */}
            <div className="bg-[#1a2234] border border-[#263248] rounded-lg p-3 space-y-2 text-[11px]">
              <div className="flex items-center justify-between">
                <span className="text-xs font-semibold text-slate-200">Fresa Modbus (RS-485)</span>
                <label className="flex items-center gap-1.5 text-slate-300 cursor-pointer">
                  <input
                    type="checkbox"
                    checked={localSpindle.enabled}
                    onChange={(e) => setLocalSpindle({ ...localSpindle, enabled: e.target.checked })}
                    className="accent-amber-400"
                  />
                  <span>Activar Modbus</span>
                </label>
              </div>
              <div className="grid grid-cols-3 gap-1.5">
                <label className="text-slate-400">
                  Porta COM
                  <input
                    type="text"
                    value={localSpindle.comPort}
                    onChange={(e) => setLocalSpindle({ ...localSpindle, comPort: e.target.value })}
                    className="mt-0.5 w-full bg-[#0b0f17] border border-[#2d3b55] rounded px-2 py-1 text-slate-100"
                  />
                </label>
                <label className="text-slate-400">
                  Baud
                  <input
                    type="number"
                    value={localSpindle.baudRate}
                    onChange={(e) => setLocalSpindle({ ...localSpindle, baudRate: Number(e.target.value) })}
                    className="mt-0.5 w-full bg-[#0b0f17] border border-[#2d3b55] rounded px-2 py-1 text-slate-100"
                  />
                </label>
                <label className="text-slate-400">
                  Endereço
                  <input
                    type="number"
                    min={1}
                    max={247}
                    value={localSpindle.slaveAddress}
                    onChange={(e) => setLocalSpindle({ ...localSpindle, slaveAddress: Number(e.target.value) })}
                    className="mt-0.5 w-full bg-[#0b0f17] border border-[#2d3b55] rounded px-2 py-1 text-slate-100"
                  />
                </label>
              </div>
              <button
                onClick={() => onConfigureSpindle(localSpindle)}
                className="w-full bg-amber-600 hover:bg-amber-500 text-white text-xs font-semibold py-1.5 rounded transition"
              >
                Aplicar Config. Modbus
              </button>
            </div>

            {/* Named Safety & Peripheral LEDs */}
            <div className="bg-[#1a2234] border border-[#263248] rounded-lg p-3 space-y-2">
              <div className="text-xs font-semibold text-slate-200">Estado I/O & Fins de Curso</div>
              <div className="grid grid-cols-2 gap-1.5 text-[11px]">
                {[
                  { label: `E-Stop (DI ${profile.ports.stopPort})`, active: state.io.eStopActive, danger: true },
                  { label: `Anticolisão (DI ${profile.ports.collisionAvoidancePort})`, active: state.io.collisionTriggered, danger: true },
                  { label: `Bomba Vácuo (DO ${profile.ports.vacuumPumpPort})`, active: state.io.vacuumMasterOn },
                  { label: `Fresa (DO ${profile.ports.spindlePort})`, active: state.io.spindleOn },
                  { label: `+Lim / -Lim`, active: (state.io.limitPosMask | state.io.limitNegMask) !== 0, danger: true },
                  { label: `Home / Alarme`, active: state.io.alarmMask !== 0, danger: true },
                ].map((led) => (
                  <div key={led.label} className="flex items-center gap-2 bg-[#0b0f17] px-2 py-1.5 rounded border border-[#263248]">
                    <span
                      className={`w-2.5 h-2.5 rounded-full shrink-0 ${
                        led.active
                          ? led.danger
                            ? 'bg-red-500 shadow-[0_0_8px_#ef4444]'
                            : 'bg-emerald-400 shadow-[0_0_8px_#10b981]'
                          : 'bg-slate-600'
                      }`}
                    />
                    <span className="text-slate-300 truncate">{led.label}</span>
                  </div>
                ))}
              </div>
            </div>

            {/* 16-bit DI & DO Matrix */}
            <div className="bg-[#1a2234] border border-[#263248] rounded-lg p-3 space-y-2.5">
              <div>
                <div className="text-[11px] font-semibold text-slate-300 mb-1">Entradas Digitais (DI 1..16)</div>
                <div className="grid grid-cols-8 gap-1 font-mono text-[10px]">
                  {Array.from({ length: 16 }, (_, i) => {
                    const high = (state.io.rawDiMask & (1 << i)) !== 0;
                    return (
                      <div
                        key={i}
                        className={`py-1 rounded text-center border ${
                          high
                            ? 'bg-cyan-500/20 border-cyan-500/50 text-cyan-300 font-bold'
                            : 'bg-[#0b0f17] border-[#263248] text-slate-500'
                        }`}
                      >
                        {i + 1}
                      </div>
                    );
                  })}
                </div>
              </div>

              <div>
                <div className="text-[11px] font-semibold text-slate-300 mb-1">Saídas Digitais (DO 1..16)</div>
                <div className="grid grid-cols-8 gap-1 font-mono text-[10px]">
                  {Array.from({ length: 16 }, (_, i) => {
                    const on = isOutputActive(i);
                    return (
                      <button
                        key={i}
                        onClick={() => onSetOutputBit(i + 1, !on)}
                        title={`Alternar DO ${i + 1}`}
                        className={`py-1 rounded text-center border transition ${
                          on
                            ? 'bg-emerald-500/25 border-emerald-500/60 text-emerald-300 font-bold'
                            : 'bg-[#0b0f17] border-[#263248] text-slate-400 hover:text-white'
                        }`}
                      >
                        {i + 1}
                      </button>
                    );
                  })}
                </div>
              </div>
            </div>

            {/* Axes Table */}
            <div className="bg-[#1a2234] border border-[#263248] rounded-lg p-3 space-y-2">
              <div className="text-xs font-semibold text-slate-200">Eixos (EightAxis.ini)</div>
              <table className="w-full text-[11px] font-mono text-left">
                <thead className="text-slate-400 border-b border-[#263248]">
                  <tr>
                    <th className="py-1">Eixo</th>
                    <th>Pulsos/mm</th>
                    <th>Max</th>
                    <th>Home</th>
                  </tr>
                </thead>
                <tbody className="divide-y divide-[#263248]/60 text-slate-200">
                  {profile.axes.slice(0, 6).map((ax) => (
                    <tr key={ax.index}>
                      <td className="py-1">{ax.name}</td>
                      <td>{ax.pulseStep.toFixed(2)}</td>
                      <td>{ax.maxTravel.toFixed(0)}</td>
                      <td>{ax.homingSpeed.toFixed(1)}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          </>
        )}
      </div>
    </aside>
  );
};
