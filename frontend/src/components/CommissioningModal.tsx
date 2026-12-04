import React, { useEffect, useState } from 'react';
import {
  CheckCircle2,
  XCircle,
  Clock,
  RefreshCw,
  FileDown,
  RotateCcw,
  X,
  ShieldAlert,
  ClipboardCheck,
} from 'lucide-react';
import type {
  CommissioningSnapshotDto,
  CommissioningStepStatus,
  DiagnosticExportResultDto,
} from '../types/cnc';

interface CommissioningModalProps {
  snapshot: CommissioningSnapshotDto;
  exportResult: DiagnosticExportResultDto | null;
  onSetStep: (stepId: string, status: CommissioningStepStatus, note: string) => void;
  onReset: () => void;
  onRefresh: () => void;
  onExportDiagnostics: () => void;
  onClose: () => void;
}

export const CommissioningModal: React.FC<CommissioningModalProps> = ({
  snapshot,
  exportResult,
  onSetStep,
  onReset,
  onRefresh,
  onExportDiagnostics,
  onClose,
}) => {
  const [notes, setNotes] = useState<Record<string, string>>({});

  useEffect(() => {
    const next: Record<string, string> = {};
    snapshot.steps.forEach((s) => {
      next[s.id] = s.operatorNote || '';
    });
    setNotes(next);
  }, [snapshot]);

  const pct =
    snapshot.totalCount > 0
      ? Math.round((snapshot.completedCount / snapshot.totalCount) * 100)
      : 0;

  return (
    <div className="fixed inset-0 z-50 bg-black/75 backdrop-blur-sm flex items-center justify-center p-4">
      <div className="w-full max-w-4xl max-h-[90vh] bg-[#111827] border border-[#2d3b55] rounded-xl shadow-2xl flex flex-col overflow-hidden">
        {/* Header */}
        <div className="px-5 py-4 bg-[#0e1420] border-b border-[#263248] flex items-center justify-between gap-4">
          <div className="flex items-center gap-3">
            <div className="w-9 h-9 rounded-lg bg-emerald-500/15 border border-emerald-500/40 flex items-center justify-center text-emerald-400">
              <ClipboardCheck size={19} />
            </div>
            <div>
              <div className="flex items-center gap-2">
                <h2 className="text-sm font-bold text-slate-100">
                  Assistente de Validação Física — {snapshot.profileName}
                </h2>
                <span
                  className={`text-[11px] font-semibold px-2 py-0.5 rounded border ${
                    snapshot.readyForProduction
                      ? 'bg-emerald-500/20 text-emerald-300 border-emerald-500/40'
                      : 'bg-amber-500/15 text-amber-300 border-amber-500/40'
                  }`}
                >
                  {snapshot.readyForProduction ? 'Pronto para Produção' : 'Em Validação'}
                </span>
              </div>
              <div className="text-xs text-slate-400 mt-0.5">
                {snapshot.completedCount}/{snapshot.totalCount} passos validados ({pct}%) · Protocole cada etapa por ordem antes do primeiro corte real
              </div>
            </div>
          </div>

          <button
            onClick={onClose}
            className="p-1.5 rounded-md text-slate-400 hover:text-white hover:bg-[#1e293b] transition"
            title="Fechar"
          >
            <X size={18} />
          </button>
        </div>

        {/* Progress + Actions Bar */}
        <div className="px-5 py-3 bg-[#141d2e] border-b border-[#263248] space-y-2.5">
          <div className="w-full h-2 bg-[#0b0f17] rounded-full overflow-hidden border border-[#263248]">
            <div
              className="h-full bg-emerald-500 transition-all duration-200"
              style={{ width: `${pct}%` }}
            />
          </div>

          <div className="flex flex-wrap items-center justify-between gap-2">
            <div className="flex items-center gap-2">
              <button
                onClick={onRefresh}
                className="flex items-center gap-1.5 bg-[#1a2234] hover:bg-[#243049] border border-[#2d3b55] text-slate-200 text-xs font-medium px-3 py-1.5 rounded-md transition"
              >
                <RefreshCw size={13} className="text-cyan-400" />
                <span>Actualizar Estado</span>
              </button>
              <button
                onClick={onExportDiagnostics}
                className="flex items-center gap-1.5 bg-cyan-600 hover:bg-cyan-500 text-white text-xs font-semibold px-3 py-1.5 rounded-md transition"
              >
                <FileDown size={13} />
                <span>Exportar Diagnóstico (.md)</span>
              </button>
            </div>

            <button
              onClick={onReset}
              className="flex items-center gap-1.5 bg-[#1a2234] hover:bg-red-950/60 border border-[#2d3b55] hover:border-red-500/40 text-slate-300 hover:text-red-200 text-xs font-medium px-3 py-1.5 rounded-md transition"
            >
              <RotateCcw size={13} />
              <span>Repor Checklist</span>
            </button>
          </div>

          {exportResult && (
            <div
              className={`text-xs px-3 py-2 rounded border ${
                exportResult.saved
                  ? 'bg-emerald-500/10 border-emerald-500/35 text-emerald-300'
                  : 'bg-slate-800 border-slate-600 text-slate-300'
              }`}
            >
              <div className="font-semibold">{exportResult.summary}</div>
              {exportResult.path && (
                <div className="text-[11px] font-mono text-emerald-200/90 mt-0.5 truncate">
                  {exportResult.path}
                </div>
              )}
            </div>
          )}
        </div>

        {/* Steps List */}
        <div className="flex-1 overflow-y-auto p-5 space-y-3">
          {snapshot.steps.map((step) => {
            const noteVal = notes[step.id] ?? '';
            const statusBadge =
              step.status === 'Passed'
                ? 'bg-emerald-500/20 text-emerald-300 border-emerald-500/40'
                : step.status === 'Failed'
                  ? 'bg-red-500/20 text-red-300 border-red-500/40'
                  : 'bg-slate-800 text-slate-300 border-slate-600';

            return (
              <div
                key={step.id}
                className="bg-[#1a2234] border border-[#263248] rounded-lg p-3.5 space-y-2.5"
              >
                <div className="flex items-start justify-between gap-3">
                  <div className="space-y-1">
                    <div className="flex items-center gap-2 flex-wrap">
                      <span className="text-[11px] font-mono px-1.5 py-0.5 rounded bg-[#0b0f17] text-cyan-400 border border-[#263248]">
                        Passo {step.order}
                      </span>
                      <h3 className="text-xs font-bold text-slate-100">{step.title}</h3>
                      <span
                        className={`text-[10px] font-semibold px-2 py-0.5 rounded border ${
                          step.autoCheckPassed
                            ? 'bg-emerald-500/15 text-emerald-300 border-emerald-500/35'
                            : 'bg-amber-500/15 text-amber-300 border-amber-500/35'
                        }`}
                      >
                        {step.autoCheckPassed ? 'Auto-check OK' : 'A aguardar verificação'}
                      </span>
                    </div>
                    <p className="text-xs text-slate-300">{step.description}</p>
                  </div>

                  <span className={`text-[11px] font-semibold px-2 py-1 rounded border shrink-0 ${statusBadge}`}>
                    {step.status === 'Passed'
                      ? 'Validado OK'
                      : step.status === 'Failed'
                        ? 'Falhou'
                        : 'Pendente'}
                  </span>
                </div>

                <div className="flex items-center gap-2 bg-amber-500/10 border border-amber-500/25 rounded px-2.5 py-1.5 text-[11px] text-amber-200">
                  <ShieldAlert size={13} className="shrink-0 text-amber-400" />
                  <span>{step.safetyNote}</span>
                </div>

                <div className="text-[11px] text-slate-400">
                  Telemetria: <span className="text-slate-200">{step.autoCheckDetail}</span>
                </div>

                <div className="flex flex-wrap items-center gap-2 pt-1">
                  <input
                    type="text"
                    value={noteVal}
                    placeholder="Nota técnica / observação do operador..."
                    onChange={(e) => setNotes({ ...notes, [step.id]: e.target.value })}
                    className="flex-1 min-w-[220px] bg-[#0b0f17] border border-[#2d3b55] rounded px-2.5 py-1.5 text-xs text-slate-100 placeholder-slate-500"
                  />
                  <button
                    onClick={() => onSetStep(step.id, 'Passed', noteVal)}
                    className="flex items-center gap-1 bg-emerald-600 hover:bg-emerald-500 text-white text-xs font-semibold px-2.5 py-1.5 rounded transition"
                  >
                    <CheckCircle2 size={13} />
                    <span>Validar OK</span>
                  </button>
                  <button
                    onClick={() => onSetStep(step.id, 'Failed', noteVal)}
                    className="flex items-center gap-1 bg-red-600/80 hover:bg-red-500 text-white text-xs font-semibold px-2.5 py-1.5 rounded transition"
                  >
                    <XCircle size={13} />
                    <span>Falhou</span>
                  </button>
                  <button
                    onClick={() => onSetStep(step.id, 'Pending', noteVal)}
                    className="flex items-center gap-1 bg-[#0b0f17] hover:bg-[#243049] border border-[#2d3b55] text-slate-300 text-xs px-2.5 py-1.5 rounded transition"
                  >
                    <Clock size={13} />
                    <span>Pendente</span>
                  </button>
                </div>
              </div>
            );
          })}
        </div>
      </div>
    </div>
  );
};
