import React, { useEffect, useState } from 'react';
import { Check, Save, Wrench, X } from 'lucide-react';
import type { CutterHeadConfig } from '../types/cnc';
import {
  buildToolColorMap,
  getDefaultToolColor,
  normalizeHexColor,
  TPS_TOOLS,
} from '../constants/tools';

interface ToolParamsModalProps {
  headIndex: number;
  cutters: CutterHeadConfig[];
  toolColors?: Record<string, string>;
  onSelectHead: (headIndex: number) => void;
  onSave: (headIndex: number, updated: CutterHeadConfig, toolColors: Record<number, string>) => Promise<void>;
  onClose: () => void;
}

const HEAD_OPTIONS = [
  { value: 0, label: '#1Cutter (T1)' },
  { value: 1, label: '#2Cutter (T2)' },
  { value: 2, label: '#3Cutter (T3)' },
];

function buildDefaultCutter(headIndex: number): CutterHeadConfig {
  return {
    index: headIndex,
    currentTool: headIndex === 0 ? 0 : headIndex === 1 ? 6 : 7,
    currentToolIndex: 0,
    colorHex: '#22d3ee',
    rotationEnabled: true,
    angleWithX: 0,
    upCompensation: 0,
    downCompensation: 0,
    cuttingSpeed: 20,
    upSpeed: 8,
    downSpeed: 8,
    upDownFastSpeed: 8,
    cuttingAcc: 0.8,
    toolUpDownAcc: 1.0,
    maximalDepth: 10,
    safeHeight: 10,
    inclinedAngle: 0,
    xyAirSpeed: 30,
    aAxisAirSpeed: 100,
    punchAtCenter: false,
    eccentricX: 0,
    eccentricY: 0,
    waitTimeBeforeUpMs: 0,
    waitTimeAfterUpMs: 0,
    waitTimeBeforeDownMs: 0,
    waitTimeAfterDownMs: 0,
    autoHeightComp: 0,
    offsetToLightX: 0,
    offsetToLightY: 0,
    secondaryOffsetX: 0,
    secondaryOffsetY: 0,
    vCutRoundEnabled: false,
    vCutRoundDepth: 0,
    depthAdd: 0,
    sequence: headIndex + 1,
    active: true,
  };
}

function hydrateForm(
  headIndex: number,
  cutters: CutterHeadConfig[],
  colorMap: Record<number, string>
): CutterHeadConfig {
  const base = buildDefaultCutter(headIndex);
  const found = cutters.find((c) => c.index === headIndex) || base;
  const merged = {
    ...base,
    ...found,
  };
  return {
    ...merged,
    colorHex: colorMap[merged.currentTool] ?? getDefaultToolColor(merged.currentTool),
  };
}

interface ParamFieldRowProps {
  label: string;
  unit?: string;
  value: number;
  step?: number;
  min?: number;
  max?: number;
  disabled?: boolean;
  onChange: (val: number) => void;
}

const ParamFieldRow: React.FC<ParamFieldRowProps> = ({
  label,
  unit,
  value,
  step = 0.01,
  min,
  max,
  disabled,
  onChange,
}) => (
  <div className="grid grid-cols-[1fr_92px_42px] items-center gap-2">
    <span className="text-[11px] text-slate-300 text-right truncate" title={label}>
      {label}
    </span>
    <input
      type="number"
      step={step}
      min={min}
      max={max}
      disabled={disabled}
      value={Number.isFinite(value) ? value : 0}
      onChange={(e) => onChange(Number(e.target.value))}
      className="w-full bg-[#0b0f17] border border-[#2d3b55] disabled:opacity-45 disabled:bg-[#141b29] rounded px-2 py-1 text-xs text-slate-100 font-mono focus:outline-none focus:border-cyan-400"
    />
    <span className="text-[11px] text-slate-400 font-mono">{unit || ''}</span>
  </div>
);

export const ToolParamsModal: React.FC<ToolParamsModalProps> = ({
  headIndex,
  cutters,
  toolColors,
  onSelectHead,
  onSave,
  onClose,
}) => {
  const [draftToolColors, setDraftToolColors] = useState<Record<number, string>>(() =>
    buildToolColorMap(toolColors)
  );
  const [form, setForm] = useState<CutterHeadConfig>(() =>
    hydrateForm(headIndex, cutters, buildToolColorMap(toolColors))
  );
  const [saving, setSaving] = useState(false);
  const [appliedToast, setAppliedToast] = useState(false);

  useEffect(() => {
    const nextMap = buildToolColorMap(toolColors);
    setDraftToolColors(nextMap);
    setForm(hydrateForm(headIndex, cutters, nextMap));
    setAppliedToast(false);
  }, [headIndex, cutters, toolColors]);

  const setNum = (key: keyof CutterHeadConfig, val: number) =>
    setForm((prev) => ({ ...prev, [key]: Number.isFinite(val) ? val : 0 }));

  const activeColor = draftToolColors[form.currentTool] ?? getDefaultToolColor(form.currentTool);

  const handleApplyOnly = async () => {
    setSaving(true);
    setAppliedToast(false);
    try {
      await onSave(headIndex, { ...form, colorHex: activeColor }, draftToolColors);
      setAppliedToast(true);
    } finally {
      setSaving(false);
    }
  };

  const handleSaveAndClose = async (e: React.FormEvent) => {
    e.preventDefault();
    setSaving(true);
    try {
      await onSave(headIndex, { ...form, colorHex: activeColor }, draftToolColors);
      onClose();
    } finally {
      setSaving(false);
    }
  };

  return (
    <div className="fixed inset-0 z-50 bg-black/75 backdrop-blur-sm flex items-center justify-center p-4">
      <form
        onSubmit={handleSaveAndClose}
        className="w-full max-w-3xl max-h-[92vh] bg-[#111827] border border-[#2d3b55] rounded-xl shadow-2xl flex flex-col overflow-hidden"
      >
        {/* Modal Header */}
        <div className="px-5 py-3.5 bg-[#0e1420] border-b border-[#263248] flex items-center justify-between gap-3 shrink-0">
          <div className="flex items-center gap-2.5">
            <div className="w-8 h-8 rounded-lg bg-cyan-500/15 border border-cyan-500/40 flex items-center justify-center text-cyan-400">
              <Wrench size={16} />
            </div>
            <div>
              <h2 className="text-sm font-bold text-slate-100">
                Parâmetros da Ferramenta — Cabeça T{headIndex + 1}
              </h2>
              <p className="text-[11px] text-slate-400 mt-0.5">
                Configuração completa TPS (cinemática, desvios, temporizações, altura e V-Cut)
              </p>
            </div>
          </div>

          <button
            type="button"
            onClick={onClose}
            className="p-1.5 rounded-md text-slate-400 hover:text-white hover:bg-[#1e293b] transition"
            title="Fechar"
          >
            <X size={16} />
          </button>
        </div>

        {/* Scrollable Body */}
        <div className="flex-1 overflow-y-auto p-5 space-y-4">
          {/* Top Bar: Cutter, Tool, Color, Rotate, Active */}
          <div className="bg-[#161f30] border border-[#263248] rounded-lg px-3.5 py-2.5 flex flex-wrap items-center gap-3">
            <label className="flex items-center gap-2 text-xs text-slate-300">
              <span className="font-medium text-slate-400">Cabeça:</span>
              <select
                value={headIndex}
                onChange={(e) => onSelectHead(Number(e.target.value))}
                className="bg-[#0b0f17] border border-[#2d3b55] rounded px-2 py-1 text-xs text-slate-100 font-semibold focus:outline-none focus:border-cyan-400"
              >
                {HEAD_OPTIONS.map((h) => (
                  <option key={h.value} value={h.value}>
                    {h.label}
                  </option>
                ))}
              </select>
            </label>

            <label className="flex items-center gap-2 text-xs text-slate-300 flex-1 min-w-[180px]">
              <span className="font-medium text-slate-400">Ferramenta:</span>
              <select
                value={form.currentTool}
                onChange={(e) => {
                  const nextTool = Number(e.target.value);
                  const nextColor = draftToolColors[nextTool] ?? getDefaultToolColor(nextTool);
                  setForm((prev) => ({
                    ...prev,
                    currentTool: Number.isFinite(nextTool) ? nextTool : 0,
                    colorHex: nextColor,
                  }));
                }}
                className="w-full bg-[#0b0f17] border border-[#2d3b55] rounded px-2 py-1 text-xs text-slate-100 focus:outline-none focus:border-cyan-400"
              >
                {TPS_TOOLS.map((o) => (
                  <option key={o.code} value={o.code}>
                    {o.code} · {o.label}
                  </option>
                ))}
                {!TPS_TOOLS.some((o) => o.code === form.currentTool) && (
                  <option value={form.currentTool}>Código {form.currentTool}</option>
                )}
              </select>
            </label>

            <label
              className="flex items-center gap-1.5 text-xs text-slate-300 cursor-pointer"
              title="Cor da ferramenta seleccionada (guardada na ferramenta, não no slot)"
            >
              <input
                type="color"
                value={activeColor}
                onChange={(e) => {
                  const nextHex = normalizeHexColor(e.target.value, activeColor);
                  setDraftToolColors((prev) => ({ ...prev, [form.currentTool]: nextHex }));
                  setForm((prev) => ({ ...prev, colorHex: nextHex }));
                }}
                className="w-9 h-6 rounded border border-[#2d3b55] bg-[#0b0f17] cursor-pointer p-0.5"
              />
            </label>

            <label className="flex items-center gap-1.5 text-xs font-medium text-slate-200 cursor-pointer">
              <input
                type="checkbox"
                checked={Boolean(form.rotationEnabled ?? true)}
                onChange={(e) => setForm((prev) => ({ ...prev, rotationEnabled: e.target.checked }))}
                className="accent-cyan-500 w-3.5 h-3.5"
              />
              <span>Rotação</span>
            </label>

            <label className="flex items-center gap-1.5 text-xs font-medium text-slate-200 cursor-pointer">
              <input
                type="checkbox"
                checked={Boolean(form.active)}
                onChange={(e) => setForm((prev) => ({ ...prev, active: e.target.checked }))}
                className="accent-emerald-500 w-3.5 h-3.5"
              />
              <span>Activa</span>
            </label>
          </div>

          {/* 2-Column TPS Parameters Grid */}
          <div className="grid grid-cols-1 md:grid-cols-2 gap-x-6 gap-y-2">
            {/* Left Column */}
            <div className="space-y-1.5">
              <ParamFieldRow
                label="Ângulo com X+"
                unit="°"
                step={0.1}
                value={form.angleWithX ?? 0}
                onChange={(v) => setNum('angleWithX', v)}
              />
              <ParamFieldRow
                label="Comp. Subida (Up)"
                unit="mm"
                step={0.05}
                value={form.upCompensation ?? 0}
                onChange={(v) => setNum('upCompensation', v)}
              />
              <ParamFieldRow
                label="Comp. Descida (Down)"
                unit="mm"
                step={0.05}
                value={form.downCompensation ?? 0}
                onChange={(v) => setNum('downCompensation', v)}
              />
              <ParamFieldRow
                label="Vel. de Corte"
                unit="m/min"
                step={0.5}
                min={0}
                max={1500}
                value={form.cuttingSpeed}
                onChange={(v) => setNum('cuttingSpeed', v)}
              />
              <ParamFieldRow
                label="Vel. Subida (Up)"
                unit="m/min"
                step={0.5}
                min={0}
                max={500}
                value={form.upSpeed ?? 0}
                onChange={(v) => setNum('upSpeed', v)}
              />
              <ParamFieldRow
                label="Vel. Descida (Down)"
                unit="m/min"
                step={0.5}
                min={0}
                max={500}
                value={form.downSpeed ?? 0}
                onChange={(v) => setNum('downSpeed', v)}
              />
              <ParamFieldRow
                label="Vel. Rápida Sub./Desc."
                unit="m/min"
                step={0.5}
                min={0}
                max={500}
                value={form.upDownFastSpeed ?? 0}
                onChange={(v) => setNum('upDownFastSpeed', v)}
              />
              <ParamFieldRow
                label="Acel. de Corte"
                unit="m/s²"
                step={0.1}
                min={0}
                max={100}
                value={form.cuttingAcc ?? 0}
                onChange={(v) => setNum('cuttingAcc', v)}
              />
              <ParamFieldRow
                label="Acel. Sub./Desc."
                unit="m/s²"
                step={0.1}
                min={0}
                max={100}
                value={form.toolUpDownAcc ?? 0}
                onChange={(v) => setNum('toolUpDownAcc', v)}
              />
              <ParamFieldRow
                label="Altura Máxima"
                unit="mm"
                step={0.1}
                min={0}
                max={200}
                value={form.maximalDepth}
                onChange={(v) => setNum('maximalDepth', v)}
              />
              <ParamFieldRow
                label="Altura Segura"
                unit="mm"
                step={0.5}
                min={0}
                max={200}
                value={form.safeHeight ?? 0}
                onChange={(v) => setNum('safeHeight', v)}
              />
              <ParamFieldRow
                label="Ângulo Inclinado"
                unit="°"
                step={0.1}
                value={form.inclinedAngle ?? 0}
                onChange={(v) => setNum('inclinedAngle', v)}
              />
              <ParamFieldRow
                label="Movimento XY"
                unit="m/min"
                step={1}
                min={0}
                max={500}
                value={form.xyAirSpeed ?? 0}
                onChange={(v) => setNum('xyAirSpeed', v)}
              />
              <ParamFieldRow
                label="Movimento Eixo A"
                unit="°/min"
                step={1}
                min={0}
                max={5000}
                value={form.aAxisAirSpeed ?? 0}
                onChange={(v) => setNum('aAxisAirSpeed', v)}
              />

              <div className="grid grid-cols-[1fr_92px_42px] items-center gap-2 pt-1">
                <label
                  htmlFor="punch-at-center"
                  className="text-[11px] text-slate-300 text-right cursor-pointer"
                >
                  Furar ao Centro (Punch)
                </label>
                <div className="flex items-center">
                  <input
                    id="punch-at-center"
                    type="checkbox"
                    checked={Boolean(form.punchAtCenter)}
                    onChange={(e) => setForm((prev) => ({ ...prev, punchAtCenter: e.target.checked }))}
                    className="accent-cyan-500 w-4 h-4 cursor-pointer"
                  />
                </div>
                <span />
              </div>
            </div>

            {/* Right Column */}
            <div className="space-y-1.5">
              <ParamFieldRow
                label="Desvio Ferramenta X"
                unit="mm"
                step={0.01}
                value={form.eccentricX ?? 0}
                onChange={(v) => setNum('eccentricX', v)}
              />
              <ParamFieldRow
                label="Desvio Ferramenta Y"
                unit="mm"
                step={0.01}
                value={form.eccentricY ?? 0}
                onChange={(v) => setNum('eccentricY', v)}
              />
              <ParamFieldRow
                label="Espera Antes Subir"
                unit="ms"
                step={10}
                min={0}
                max={10000}
                value={form.waitTimeBeforeUpMs ?? 0}
                onChange={(v) => setNum('waitTimeBeforeUpMs', v)}
              />
              <ParamFieldRow
                label="Espera Após Subir"
                unit="ms"
                step={10}
                min={0}
                max={10000}
                value={form.waitTimeAfterUpMs ?? 0}
                onChange={(v) => setNum('waitTimeAfterUpMs', v)}
              />
              <ParamFieldRow
                label="Espera Antes Descer"
                unit="ms"
                step={10}
                min={0}
                max={10000}
                value={form.waitTimeBeforeDownMs ?? 0}
                onChange={(v) => setNum('waitTimeBeforeDownMs', v)}
              />
              <ParamFieldRow
                label="Espera Após Descer"
                unit="ms"
                step={10}
                min={0}
                max={10000}
                value={form.waitTimeAfterDownMs ?? 0}
                onChange={(v) => setNum('waitTimeAfterDownMs', v)}
              />
              <ParamFieldRow
                label="Altura Automática"
                unit="mm"
                step={0.05}
                value={form.autoHeightComp ?? 0}
                onChange={(v) => setNum('autoHeightComp', v)}
              />
              <ParamFieldRow
                label="Desvio Cabeça X"
                unit="mm"
                step={0.01}
                value={form.offsetToLightX}
                onChange={(v) => setNum('offsetToLightX', v)}
              />
              <ParamFieldRow
                label="Desvio Cabeça Y"
                unit="mm"
                step={0.01}
                value={form.offsetToLightY}
                onChange={(v) => setNum('offsetToLightY', v)}
              />
              <ParamFieldRow
                label="Desvio 2# X"
                unit="mm"
                step={0.01}
                value={form.secondaryOffsetX ?? 0}
                onChange={(v) => setNum('secondaryOffsetX', v)}
              />
              <ParamFieldRow
                label="Desvio 2# Y"
                unit="mm"
                step={0.01}
                value={form.secondaryOffsetY ?? 0}
                onChange={(v) => setNum('secondaryOffsetY', v)}
              />

              {/* VCut round depth row with enable checkbox */}
              <div className="grid grid-cols-[1fr_92px_42px] items-center gap-2 pt-1">
                <label className="flex items-center justify-end gap-1.5 text-[11px] text-slate-300 cursor-pointer">
                  <span className="truncate">Prof. V-Cut Arredond.</span>
                  <input
                    type="checkbox"
                    checked={Boolean(form.vCutRoundEnabled)}
                    onChange={(e) => setForm((prev) => ({ ...prev, vCutRoundEnabled: e.target.checked }))}
                    className="accent-cyan-500 w-3.5 h-3.5 shrink-0"
                  />
                </label>
                <input
                  type="number"
                  step={0.01}
                  min={0}
                  max={100}
                  disabled={!form.vCutRoundEnabled}
                  value={Number.isFinite(form.vCutRoundDepth) ? form.vCutRoundDepth : 0}
                  onChange={(e) => setNum('vCutRoundDepth', Number(e.target.value))}
                  className="w-full bg-[#0b0f17] border border-[#2d3b55] disabled:opacity-45 disabled:bg-[#141b29] rounded px-2 py-1 text-xs text-slate-100 font-mono focus:outline-none focus:border-cyan-400"
                />
                <span className="text-[11px] text-slate-400 font-mono">mm</span>
              </div>
            </div>
          </div>
        </div>

        {/* Footer: Apply | Save | Cancel */}
        <div className="px-5 py-3 bg-[#0e1420] border-t border-[#263248] flex items-center justify-between gap-3 shrink-0">
          <div className="text-xs text-emerald-400 font-medium min-h-[16px]">
            {appliedToast && 'Parâmetros aplicados com sucesso ✓'}
          </div>

          <div className="flex items-center gap-2">
            <button
              type="button"
              disabled={saving}
              onClick={() => void handleApplyOnly()}
              className="flex items-center gap-1.5 bg-[#1a2234] hover:bg-[#243049] border border-cyan-500/40 text-cyan-200 text-xs font-semibold px-4 py-1.5 rounded-md transition disabled:opacity-50"
            >
              <Check size={13} />
              <span>Aplicar</span>
            </button>
            <button
              type="submit"
              disabled={saving}
              className="flex items-center gap-1.5 bg-cyan-600 hover:bg-cyan-500 disabled:opacity-50 text-white text-xs font-semibold px-4 py-1.5 rounded-md transition"
            >
              <Save size={13} />
              <span>{saving ? 'A guardar...' : 'Guardar'}</span>
            </button>
            <button
              type="button"
              onClick={onClose}
              className="bg-[#1a2234] hover:bg-[#243049] border border-[#2d3b55] text-slate-200 text-xs font-medium px-4 py-1.5 rounded-md transition"
            >
              Cancelar
            </button>
          </div>
        </div>
      </form>
    </div>
  );
};
