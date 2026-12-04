import React, { useEffect, useState } from 'react';
import { Save, Wrench, X } from 'lucide-react';
import type { CutterHeadConfig } from '../types/cnc';

interface ToolParamsModalProps {
  headIndex: number;
  cutter: CutterHeadConfig;
  onSave: (headIndex: number, updated: CutterHeadConfig) => Promise<void>;
  onClose: () => void;
}

const TOOL_TYPE_OPTIONS: { value: number; label: string }[] = [
  { value: 0, label: '0 · Faca Oscilante (EOT)' },
  { value: 2, label: '2 · Roda de Vinco' },
  { value: 6, label: '6 · Kiss-Cut / Arrasto' },
  { value: 7, label: '7 · Fresa / Router' },
  { value: 13, label: '13 · V-Cut 45°' },
  { value: 1, label: '1 · Caneta / Traço' },
];

export const ToolParamsModal: React.FC<ToolParamsModalProps> = ({
  headIndex,
  cutter,
  onSave,
  onClose,
}) => {
  const [form, setForm] = useState<CutterHeadConfig>({
    ...cutter,
    depthAdd: cutter.depthAdd ?? 0,
    eccentricX: cutter.eccentricX ?? 0,
    eccentricY: cutter.eccentricY ?? 0,
    inclinedAngle: cutter.inclinedAngle ?? 0,
  });
  const [saving, setSaving] = useState(false);

  useEffect(() => {
    setForm({
      ...cutter,
      depthAdd: cutter.depthAdd ?? 0,
      eccentricX: cutter.eccentricX ?? 0,
      eccentricY: cutter.eccentricY ?? 0,
      inclinedAngle: cutter.inclinedAngle ?? 0,
    });
  }, [headIndex, cutter]);

  const handleSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    setSaving(true);
    try {
      await onSave(headIndex, form);
      onClose();
    } finally {
      setSaving(false);
    }
  };

  return (
    <div className="fixed inset-0 z-50 bg-black/75 backdrop-blur-sm flex items-center justify-center p-4">
      <form
        onSubmit={handleSubmit}
        className="w-full max-w-lg bg-[#111827] border border-[#2d3b55] rounded-xl shadow-2xl overflow-hidden"
      >
        <div className="px-5 py-4 bg-[#0e1420] border-b border-[#263248] flex items-center justify-between gap-3">
          <div className="flex items-center gap-2.5">
            <div className="w-8 h-8 rounded-lg bg-cyan-500/15 border border-cyan-500/40 flex items-center justify-center text-cyan-400">
              <Wrench size={16} />
            </div>
            <div>
              <h2 className="text-sm font-bold text-slate-100">
                Parâmetros da Ferramenta T{headIndex + 1}
              </h2>
              <p className="text-[11px] text-slate-400 mt-0.5">
                Calibração da cabeça de corte, velocidade e desvios ao laser/CCD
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

        <div className="p-5 space-y-4">
          {/* Active & Tool Type */}
          <div className="grid grid-cols-1 sm:grid-cols-3 gap-3 items-end">
            <div className="sm:col-span-2">
              <label className="block text-[11px] font-medium text-slate-400 mb-1">
                Tipo de Ferramenta
              </label>
              <select
                value={form.currentTool}
                onChange={(e) => setForm({ ...form, currentTool: Number(e.target.value) })}
                className="w-full bg-[#0b0f17] border border-[#2d3b55] rounded-md px-2.5 py-2 text-xs text-slate-100 focus:outline-none focus:border-cyan-400"
              >
                {TOOL_TYPE_OPTIONS.map((o) => (
                  <option key={o.value} value={o.value}>
                    {o.label}
                  </option>
                ))}
                {!TOOL_TYPE_OPTIONS.some((o) => o.value === form.currentTool) && (
                  <option value={form.currentTool}>Código {form.currentTool}</option>
                )}
              </select>
            </div>

            <label className="flex items-center justify-between bg-[#161f30] border border-[#263248] rounded-md px-3 py-2 cursor-pointer">
              <span className="text-xs font-semibold text-slate-200">Activa</span>
              <input
                type="checkbox"
                checked={form.active}
                onChange={(e) => setForm({ ...form, active: e.target.checked })}
                className="accent-cyan-500 w-4 h-4"
              />
            </label>
          </div>

          {/* Speed & Depth */}
          <div className="grid grid-cols-3 gap-3">
            <div>
              <label className="block text-[11px] text-slate-400 mb-1">Velocidade (mm/s)</label>
              <input
                type="number"
                step="0.5"
                min={1}
                max={1500}
                value={form.cuttingSpeed}
                onChange={(e) => setForm({ ...form, cuttingSpeed: Number(e.target.value) })}
                className="w-full bg-[#0b0f17] border border-[#2d3b55] rounded-md px-2.5 py-1.5 text-xs text-slate-100 font-mono focus:outline-none focus:border-cyan-400"
              />
            </div>
            <div>
              <label className="block text-[11px] text-slate-400 mb-1">Prof. Máxima (mm)</label>
              <input
                type="number"
                step="0.1"
                min={0.1}
                max={100}
                value={form.maximalDepth}
                onChange={(e) => setForm({ ...form, maximalDepth: Number(e.target.value) })}
                className="w-full bg-[#0b0f17] border border-[#2d3b55] rounded-md px-2.5 py-1.5 text-xs text-slate-100 font-mono focus:outline-none focus:border-cyan-400"
              />
            </div>
            <div>
              <label className="block text-[11px] text-slate-400 mb-1">Comp. Prof. (mm)</label>
              <input
                type="number"
                step="0.05"
                min={-20}
                max={20}
                value={form.depthAdd ?? 0}
                onChange={(e) => setForm({ ...form, depthAdd: Number(e.target.value) })}
                className="w-full bg-[#0b0f17] border border-[#2d3b55] rounded-md px-2.5 py-1.5 text-xs text-slate-100 font-mono focus:outline-none focus:border-cyan-400"
              />
            </div>
          </div>

          {/* Offset to Light / Laser */}
          <div className="grid grid-cols-2 gap-3">
            <div>
              <label className="block text-[11px] text-slate-400 mb-1">Desvio ao Laser X (mm)</label>
              <input
                type="number"
                step="0.01"
                value={form.offsetToLightX}
                onChange={(e) => setForm({ ...form, offsetToLightX: Number(e.target.value) })}
                className="w-full bg-[#0b0f17] border border-[#2d3b55] rounded-md px-2.5 py-1.5 text-xs text-slate-100 font-mono focus:outline-none focus:border-cyan-400"
              />
            </div>
            <div>
              <label className="block text-[11px] text-slate-400 mb-1">Desvio ao Laser Y (mm)</label>
              <input
                type="number"
                step="0.01"
                value={form.offsetToLightY}
                onChange={(e) => setForm({ ...form, offsetToLightY: Number(e.target.value) })}
                className="w-full bg-[#0b0f17] border border-[#2d3b55] rounded-md px-2.5 py-1.5 text-xs text-slate-100 font-mono focus:outline-none focus:border-cyan-400"
              />
            </div>
          </div>

          {/* Eccentric & Angle & Sequence */}
          <div className="grid grid-cols-4 gap-2.5">
            <div>
              <label className="block text-[11px] text-slate-400 mb-1">Excentr. X</label>
              <input
                type="number"
                step="0.01"
                value={form.eccentricX ?? 0}
                onChange={(e) => setForm({ ...form, eccentricX: Number(e.target.value) })}
                className="w-full bg-[#0b0f17] border border-[#2d3b55] rounded-md px-2 py-1.5 text-xs text-slate-100 font-mono focus:outline-none focus:border-cyan-400"
              />
            </div>
            <div>
              <label className="block text-[11px] text-slate-400 mb-1">Excentr. Y</label>
              <input
                type="number"
                step="0.01"
                value={form.eccentricY ?? 0}
                onChange={(e) => setForm({ ...form, eccentricY: Number(e.target.value) })}
                className="w-full bg-[#0b0f17] border border-[#2d3b55] rounded-md px-2 py-1.5 text-xs text-slate-100 font-mono focus:outline-none focus:border-cyan-400"
              />
            </div>
            <div>
              <label className="block text-[11px] text-slate-400 mb-1">Ângulo (°)</label>
              <input
                type="number"
                step="0.1"
                value={form.inclinedAngle ?? 0}
                onChange={(e) => setForm({ ...form, inclinedAngle: Number(e.target.value) })}
                className="w-full bg-[#0b0f17] border border-[#2d3b55] rounded-md px-2 py-1.5 text-xs text-slate-100 font-mono focus:outline-none focus:border-cyan-400"
              />
            </div>
            <div>
              <label className="block text-[11px] text-slate-400 mb-1">Sequência</label>
              <input
                type="number"
                min={1}
                max={10}
                value={form.sequence}
                onChange={(e) => setForm({ ...form, sequence: Number(e.target.value) })}
                className="w-full bg-[#0b0f17] border border-[#2d3b55] rounded-md px-2 py-1.5 text-xs text-slate-100 font-mono focus:outline-none focus:border-cyan-400"
              />
            </div>
          </div>
        </div>

        <div className="px-5 py-3 bg-[#0e1420] border-t border-[#263248] flex items-center justify-end gap-2">
          <button
            type="button"
            onClick={onClose}
            className="bg-[#1a2234] hover:bg-[#243049] border border-[#2d3b55] text-slate-200 text-xs font-medium px-3.5 py-1.5 rounded-md transition"
          >
            Cancelar
          </button>
          <button
            type="submit"
            disabled={saving}
            className="flex items-center gap-1.5 bg-cyan-600 hover:bg-cyan-500 disabled:opacity-50 text-white text-xs font-semibold px-4 py-1.5 rounded-md transition"
          >
            <Save size={13} />
            <span>{saving ? 'A guardar...' : 'Guardar Parâmetros'}</span>
          </button>
        </div>
      </form>
    </div>
  );
};
