import React, { useState } from 'react';
import { LayoutGrid, Play, RotateCcw, X } from 'lucide-react';
import type {
  MachineProfile,
  NestingGroupMode,
  NestingOptionsDto,
  NestingRotationMode,
  NestingSummaryDto,
} from '../types/cnc';

interface NestingModalProps {
  profile: MachineProfile;
  lastSummary: NestingSummaryDto | null;
  canUndo: boolean;
  onRunNesting: (opts: NestingOptionsDto) => Promise<void>;
  onUndoNesting: () => Promise<void>;
  onClose: () => void;
}

const SHEET_PRESETS: { label: string; w: number; h: number }[] = [
  { label: '2440×1220', w: 2440, h: 1220 },
  { label: '2000×1000', w: 2000, h: 1000 },
  { label: '1200×800', w: 1200, h: 800 },
  { label: '1000×700', w: 1000, h: 700 },
];

export const NestingModal: React.FC<NestingModalProps> = ({
  profile,
  lastSummary,
  canUndo,
  onRunNesting,
  onUndoNesting,
  onClose,
}) => {
  const [sheetW, setSheetW] = useState(Math.round(profile.tableWidthMm || 2500));
  const [sheetH, setSheetH] = useState(Math.round(profile.tableHeightMm || 1600));
  const [spacing, setSpacing] = useState(profile.nestingDefaults?.partSpacingMm ?? 5);
  const [margin, setMargin] = useState(profile.nestingDefaults?.sheetMarginMm ?? 10);
  const [autoFill, setAutoFill] = useState(true);
  const [copies, setCopies] = useState(8);
  const [rotationMode, setRotationMode] = useState<NestingRotationMode>('Orthogonal90');
  const [groupMode, setGroupMode] = useState<NestingGroupMode>('AutoParts');
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const handleRun = async () => {
    setBusy(true);
    setError(null);
    try {
      await onRunNesting({
        sheetWidthMm: Math.max(50, sheetW),
        sheetHeightMm: Math.max(50, sheetH),
        partSpacingMm: Math.max(0, spacing),
        sheetMarginMm: Math.max(0, margin),
        copies: Math.max(1, copies),
        autoFill,
        rotationMode,
        groupMode,
      });
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Falha ao executar o nesting.');
    } finally {
      setBusy(false);
    }
  };

  const handleUndo = async () => {
    setBusy(true);
    setError(null);
    try {
      await onUndoNesting();
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Não foi possível desfazer o nesting.');
    } finally {
      setBusy(false);
    }
  };

  return (
    <div className="fixed inset-0 z-50 bg-black/75 backdrop-blur-sm flex items-center justify-center p-4">
      <div className="bg-[#111827] border border-[#2d3b55] rounded-xl w-full max-w-2xl shadow-2xl overflow-hidden flex flex-col max-h-[92vh]">
        {/* Header */}
        <div className="px-5 py-3.5 border-b border-[#263248] flex items-center justify-between bg-[#0e1420]">
          <div className="flex items-center gap-2.5">
            <LayoutGrid size={18} className="text-cyan-400" />
            <div>
              <h2 className="text-sm font-bold text-slate-100">
                Nesting Automático (Aproveitamento de Chapa)
              </h2>
              <p className="text-[11px] text-slate-400">
                Encaixa peças automaticamente na chapa preservando vincos e cortes interiores
              </p>
            </div>
          </div>
          <button onClick={onClose} className="p-1.5 text-slate-400 hover:text-white rounded-md hover:bg-[#1a2234]">
            <X size={18} />
          </button>
        </div>

        {/* Body */}
        <div className="p-5 overflow-y-auto space-y-4 text-xs">
          {error && (
            <div className="bg-red-500/15 border border-red-500/40 text-red-200 px-3 py-2 rounded-lg">
              {error}
            </div>
          )}

          {/* Sheet dimensions */}
          <div className="bg-[#1a2234] border border-[#263248] rounded-lg p-3.5 space-y-2.5">
            <div className="flex flex-wrap items-center justify-between gap-2">
              <span className="font-bold text-slate-100">Dimensões da Chapa / Material</span>
              <div className="flex flex-wrap gap-1.5">
                <button
                  type="button"
                  onClick={() => {
                    setSheetW(Math.round(profile.tableWidthMm));
                    setSheetH(Math.round(profile.tableHeightMm));
                  }}
                  className="px-2 py-0.5 rounded bg-[#0b0f17] hover:bg-cyan-500/20 border border-[#2d3b55] text-[10px] font-semibold text-cyan-300"
                >
                  Mesa Toda ({Math.round(profile.tableWidthMm)}×{Math.round(profile.tableHeightMm)})
                </button>
                {SHEET_PRESETS.map((p) => (
                  <button
                    key={p.label}
                    type="button"
                    onClick={() => {
                      setSheetW(p.w);
                      setSheetH(p.h);
                    }}
                    className="px-2 py-0.5 rounded bg-[#0b0f17] hover:bg-[#243049] border border-[#2d3b55] text-[10px] font-mono text-slate-300"
                  >
                    {p.label}
                  </button>
                ))}
              </div>
            </div>

            <div className="grid grid-cols-2 sm:grid-cols-4 gap-2.5">
              <label className="text-slate-400">
                Largura Chapa X (mm)
                <input
                  type="number"
                  min={50}
                  max={10000}
                  value={sheetW}
                  onChange={(e) => setSheetW(Number(e.target.value) || 50)}
                  className="mt-1 w-full bg-[#0b0f17] border border-[#2d3b55] rounded px-2 py-1.5 text-slate-100 font-mono"
                />
              </label>
              <label className="text-slate-400">
                Altura Chapa Y (mm)
                <input
                  type="number"
                  min={50}
                  max={10000}
                  value={sheetH}
                  onChange={(e) => setSheetH(Number(e.target.value) || 50)}
                  className="mt-1 w-full bg-[#0b0f17] border border-[#2d3b55] rounded px-2 py-1.5 text-slate-100 font-mono"
                />
              </label>
              <label className="text-slate-400">
                <span className="flex items-center justify-between gap-1">
                  <span>Espaçamento Peças (mm)</span>
                  {profile.nestingDefaults?.loadedFromFile && (
                    <span
                      data-testid="nestpar-badge"
                      className="text-[9px] px-1 py-0.5 rounded bg-cyan-500/15 border border-cyan-500/40 text-cyan-300 font-mono"
                    >
                      TPS_NESTPAR.ini
                    </span>
                  )}
                </span>
                <input
                  type="number"
                  min={0}
                  max={200}
                  step={1}
                  value={spacing}
                  onChange={(e) => setSpacing(Math.max(0, Number(e.target.value) || 0))}
                  className="mt-1 w-full bg-[#0b0f17] border border-[#2d3b55] rounded px-2 py-1.5 text-slate-100 font-mono"
                />
              </label>
              <label className="text-slate-400">
                Margem Chapa (mm)
                <input
                  type="number"
                  min={0}
                  max={200}
                  step={1}
                  value={margin}
                  onChange={(e) => setMargin(Math.max(0, Number(e.target.value) || 0))}
                  className="mt-1 w-full bg-[#0b0f17] border border-[#2d3b55] rounded px-2 py-1.5 text-slate-100 font-mono"
                />
              </label>
            </div>
          </div>

          {/* Strategy, Quantities & Orientation */}
          <div className="grid grid-cols-1 sm:grid-cols-2 gap-3">
            <div className="bg-[#1a2234] border border-[#263248] rounded-lg p-3.5 space-y-2.5">
              <div className="font-bold text-slate-100">Quantidade de Peças</div>
              <div className="grid grid-cols-2 gap-1.5">
                <button
                  type="button"
                  onClick={() => setAutoFill(true)}
                  className={`py-1.5 px-2 rounded font-semibold border transition ${
                    autoFill
                      ? 'bg-cyan-600/25 border-cyan-400 text-cyan-200'
                      : 'bg-[#0b0f17] border-[#2d3b55] text-slate-400 hover:text-white'
                  }`}
                >
                  Preencher Chapa
                </button>
                <button
                  type="button"
                  onClick={() => setAutoFill(false)}
                  className={`py-1.5 px-2 rounded font-semibold border transition ${
                    !autoFill
                      ? 'bg-cyan-600/25 border-cyan-400 text-cyan-200'
                      : 'bg-[#0b0f17] border-[#2d3b55] text-slate-400 hover:text-white'
                  }`}
                >
                  Nº de Cópias
                </button>
              </div>
              {!autoFill && (
                <label className="block text-slate-400">
                  Cópias por peça distinta
                  <input
                    type="number"
                    min={1}
                    max={500}
                    value={copies}
                    onChange={(e) => setCopies(Math.max(1, Number(e.target.value) || 1))}
                    className="mt-1 w-full bg-[#0b0f17] border border-[#2d3b55] rounded px-2 py-1.5 text-slate-100 font-mono"
                  />
                </label>
              )}
              {autoFill && (
                <p className="text-[11px] text-slate-400">
                  Calcula automaticamente o máximo de peças que cabem na chapa com as folgas definidas.
                </p>
              )}
            </div>

            <div className="bg-[#1a2234] border border-[#263248] rounded-lg p-3.5 space-y-2.5">
              <div className="font-bold text-slate-100">Rotação &amp; Agrupamento</div>
              <label className="block text-slate-400">
                Rotações Permitidas
                <select
                  value={rotationMode}
                  onChange={(e) => setRotationMode(e.target.value as NestingRotationMode)}
                  className="mt-1 w-full bg-[#0b0f17] border border-[#2d3b55] rounded px-2 py-1.5 text-slate-100"
                >
                  <option value="Orthogonal90">0° / 90° / 180° / 270° (Melhor aproveitamento)</option>
                  <option value="Flip180">0° / 180° (Respeitar sentido do fio / canelado)</option>
                  <option value="None">0° (Sem rotação)</option>
                </select>
              </label>
              <label className="block text-slate-400">
                Detecção de Peças
                <select
                  value={groupMode}
                  onChange={(e) => setGroupMode(e.target.value as NestingGroupMode)}
                  className="mt-1 w-full bg-[#0b0f17] border border-[#2d3b55] rounded px-2 py-1.5 text-slate-100"
                >
                  <option value="AutoParts">Detectar peças automaticamente (com vincos/furos)</option>
                  <option value="WholeDocument">Tratar desenho completo como 1 peça única</option>
                </select>
              </label>
            </div>
          </div>

          {/* Summary results */}
          {lastSummary && (
            <div className="bg-[#0e1420] border border-emerald-500/40 rounded-lg p-3.5 space-y-2">
              <div className="flex items-center justify-between">
                <span className="font-bold text-emerald-300">Resultado do Nesting</span>
                <span className="text-[11px] font-mono text-slate-400">
                  {lastSummary.distinctPartsDetected}{' '}
                  {lastSummary.distinctPartsDetected === 1 ? 'peça distinta' : 'peças distintas'}
                </span>
              </div>
              <div className="grid grid-cols-2 sm:grid-cols-4 gap-2 text-center font-mono">
                <div className="bg-[#161f30] border border-[#263248] rounded p-2">
                  <div className="text-[10px] text-slate-400">Peças Encaixadas</div>
                  <div className="text-sm font-bold text-emerald-300">{lastSummary.placedCount}</div>
                </div>
                <div className="bg-[#161f30] border border-[#263248] rounded p-2">
                  <div className="text-[10px] text-slate-400">Aproveit. Chapa</div>
                  <div className="text-sm font-bold text-cyan-300">
                    {lastSummary.utilizationPercent.toFixed(1)}%
                  </div>
                </div>
                <div className="bg-[#161f30] border border-[#263248] rounded p-2">
                  <div className="text-[10px] text-slate-400">Aproveit. Área Usada</div>
                  <div className="text-sm font-bold text-slate-100">
                    {lastSummary.usedAreaUtilizationPercent.toFixed(1)}%
                  </div>
                </div>
                <div className="bg-[#161f30] border border-[#263248] rounded p-2">
                  <div className="text-[10px] text-slate-400">Área Ocupada</div>
                  <div className="text-[11px] font-bold text-slate-200 mt-0.5">
                    {lastSummary.usedWidthMm.toFixed(0)} × {lastSummary.usedHeightMm.toFixed(0)} mm
                  </div>
                </div>
              </div>
              {lastSummary.unplacedCount > 0 && (
                <div className="text-[11px] text-amber-300 bg-amber-500/10 border border-amber-500/35 rounded px-2.5 py-1.5">
                  Aviso: {lastSummary.unplacedCount}{' '}
                  {lastSummary.unplacedCount === 1 ? 'cópia não coube' : 'cópias não couberam'} na chapa definida.
                </div>
              )}
            </div>
          )}
        </div>

        {/* Footer */}
        <div className="px-5 py-3 border-t border-[#263248] bg-[#0e1420] flex flex-wrap items-center justify-between gap-2 text-xs">
          <button
            type="button"
            data-testid="nesting-undo-button"
            disabled={busy || !canUndo}
            onClick={() => void handleUndo()}
            className="flex items-center gap-1.5 px-3 py-2 rounded-md border border-[#2d3b55] bg-[#1a2234] hover:bg-[#243049] disabled:opacity-40 text-amber-300 font-semibold transition"
          >
            <RotateCcw size={14} />
            <span>Desfazer Nesting</span>
          </button>

          <div className="flex items-center gap-2">
            <button
              type="button"
              onClick={onClose}
              className="px-3 py-2 rounded-md border border-[#2d3b55] bg-[#1a2234] hover:bg-[#243049] text-slate-300 font-semibold transition"
            >
              Fechar
            </button>
            <button
              type="button"
              data-testid="nesting-run-button"
              disabled={busy}
              onClick={() => void handleRun()}
              className="flex items-center gap-1.5 px-4 py-2 rounded-md bg-cyan-600 hover:bg-cyan-500 disabled:opacity-50 text-white font-semibold transition"
            >
              <Play size={14} />
              <span>{busy ? 'A calcular...' : 'Executar Nesting'}</span>
            </button>
          </div>
        </div>
      </div>
    </div>
  );
};
