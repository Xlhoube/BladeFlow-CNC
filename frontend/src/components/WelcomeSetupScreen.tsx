import React, { useState } from 'react';
import {
  Archive,
  CheckCircle2,
  Cpu,
  FolderOpen,
  Play,
  Search,
  Sparkles,
  X,
} from 'lucide-react';
import type { TpsScanCandidateDto, TpsScanResultDto } from '../types/cnc';

interface WelcomeSetupScreenProps {
  appVersion: string;
  onScanTpsFolder: () => Promise<TpsScanResultDto | null>;
  onScanTpsZip: () => Promise<TpsScanResultDto | null>;
  onImportScanned: (candidate: TpsScanCandidateDto, customName?: string) => Promise<void>;
  onLoadDemo: (familyCode: 'X9' | 'S2' | 'CZ') => Promise<void>;
}

export const WelcomeSetupScreen: React.FC<WelcomeSetupScreenProps> = ({
  appVersion,
  onScanTpsFolder,
  onScanTpsZip,
  onImportScanned,
  onLoadDemo,
}) => {
  const [scanBusy, setScanBusy] = useState(false);
  const [scanResult, setScanResult] = useState<TpsScanResultDto | null>(null);
  const [scanNames, setScanNames] = useState<Record<number, string>>({});
  const [importingIdx, setImportingIdx] = useState<number | null>(null);
  const [demoBusy, setDemoBusy] = useState<'X9' | 'S2' | 'CZ' | null>(null);
  const [errorMsg, setErrorMsg] = useState<string | null>(null);

  const handleScanFolder = async () => {
    setScanBusy(true);
    setErrorMsg(null);
    try {
      const res = await onScanTpsFolder();
      if (res && !res.cancelled) {
        setScanResult(res);
        const names: Record<number, string> = {};
        res.candidates.forEach((c, idx) => {
          names[idx] = c.suggestedName;
        });
        setScanNames(names);
      }
    } catch (err) {
      setErrorMsg(err instanceof Error ? err.message : 'Falha ao procurar pasta do TPS Studio.');
    } finally {
      setScanBusy(false);
    }
  };

  const handleScanZip = async () => {
    setScanBusy(true);
    setErrorMsg(null);
    try {
      const res = await onScanTpsZip();
      if (res && !res.cancelled) {
        setScanResult(res);
        const names: Record<number, string> = {};
        res.candidates.forEach((c, idx) => {
          names[idx] = c.suggestedName;
        });
        setScanNames(names);
      }
    } catch (err) {
      setErrorMsg(err instanceof Error ? err.message : 'Falha ao analisar ficheiro ZIP.');
    } finally {
      setScanBusy(false);
    }
  };

  const handleDemo = async (family: 'X9' | 'S2' | 'CZ') => {
    setDemoBusy(family);
    setErrorMsg(null);
    try {
      await onLoadDemo(family);
    } catch (err) {
      setErrorMsg(err instanceof Error ? err.message : 'Não foi possível iniciar o Modo Demonstração.');
    } finally {
      setDemoBusy(null);
    }
  };

  return (
    <div
      data-testid="welcome-setup-screen"
      className="h-screen w-screen bg-[#0b0f17] text-slate-100 flex items-center justify-center p-6 overflow-y-auto"
    >
      <div className="w-full max-w-3xl bg-[#111827] border border-[#2d3b55] rounded-2xl shadow-2xl overflow-hidden flex flex-col">
        {/* Header */}
        <div className="px-6 py-5 bg-[#0e1420] border-b border-[#263248] flex items-center justify-between gap-4">
          <div className="flex items-center gap-3.5">
            <img
              src="./bladeflow-icon.png"
              alt="BladeFlow CNC"
              className="w-11 h-11 rounded-xl border border-cyan-500/40 bg-[#0b0f17] object-contain p-1"
            />
            <div>
              <div className="flex items-center gap-2">
                <h1 className="text-lg font-bold tracking-tight text-white">
                  BladeFlow CNC — Configuração Inicial da Máquina
                </h1>
                <span className="text-[11px] font-mono px-2 py-0.5 rounded bg-cyan-500/15 border border-cyan-500/40 text-cyan-300">
                  v{appVersion}
                </span>
              </div>
              <p className="text-xs text-slate-400 mt-0.5">
                Ainda não existe nenhum equipamento configurado neste PC. Selecciona a pasta do TPS Studio da máquina para configurar tudo automaticamente.
              </p>
            </div>
          </div>
        </div>

        {/* Body */}
        <div className="p-6 space-y-5">
          {errorMsg && (
            <div className="bg-red-500/15 border border-red-500/40 text-red-200 text-xs px-3.5 py-2.5 rounded-lg flex items-center justify-between gap-2">
              <span>{errorMsg}</span>
              <button type="button" onClick={() => setErrorMsg(null)} className="text-red-200 hover:text-white">
                <X size={14} />
              </button>
            </div>
          )}

          <div className="bg-[#161f30] border border-[#263248] rounded-xl p-5 space-y-4">
            <div className="flex items-start gap-3">
              <div className="w-10 h-10 rounded-lg bg-cyan-500/15 border border-cyan-500/40 flex items-center justify-center text-cyan-300 shrink-0">
                <Cpu size={20} />
              </div>
              <div className="space-y-1">
                <h2 className="text-sm font-bold text-slate-100">
                  Importar Parâmetros de Fábrica da Máquina (TPS Studio)
                </h2>
                <p className="text-xs text-slate-400 leading-relaxed">
                  O BladeFlow lê automaticamente o modelo (<strong className="text-slate-200">X9 / S2 / CZ</strong>), dimensões da mesa, ponto zero, eixos, cabeças <strong className="text-slate-200">T1–T3</strong>, portas I/O, zonas de vácuo, mapa de alturas e configurações de nesting.
                </p>
              </div>
            </div>

            <div className="flex flex-wrap items-center gap-3 pt-1">
              <button
                type="button"
                data-testid="welcome-scan-folder"
                disabled={scanBusy}
                onClick={() => void handleScanFolder()}
                className="flex items-center gap-2 bg-cyan-600 hover:bg-cyan-500 disabled:opacity-50 text-white text-sm font-bold px-5 py-3 rounded-xl shadow-lg shadow-cyan-950/50 transition"
              >
                <FolderOpen size={18} />
                <span>{scanBusy ? 'A pesquisar pasta...' : 'Seleccionar Pasta do TPS Studio...'}</span>
              </button>

              <button
                type="button"
                data-testid="welcome-scan-zip"
                disabled={scanBusy}
                onClick={() => void handleScanZip()}
                className="flex items-center gap-2 bg-[#1a2234] hover:bg-[#243049] border border-[#2d3b55] disabled:opacity-50 text-slate-100 text-sm font-semibold px-4 py-3 rounded-xl transition"
              >
                <Archive size={17} className="text-amber-400" />
                <span>Importar Backup (.zip)...</span>
              </button>
            </div>
          </div>

          {/* Scan Results */}
          {scanResult && (
            <div
              data-testid="welcome-scan-results"
              className="bg-[#0e1420] border border-cyan-500/40 rounded-xl p-4 space-y-3"
            >
              <div className="flex items-center justify-between gap-2 border-b border-[#263248] pb-2">
                <div className="flex items-center gap-2 text-xs font-semibold text-cyan-200 truncate">
                  <Search size={14} className="text-cyan-400 shrink-0" />
                  <span>
                    {scanResult.candidates.length}{' '}
                    {scanResult.candidates.length === 1 ? 'máquina encontrada' : 'máquinas encontradas'} em{' '}
                    <span className="font-mono text-slate-300">{scanResult.sourceLabel}</span>
                  </span>
                </div>
                <button
                  type="button"
                  onClick={() => setScanResult(null)}
                  className="p-1 rounded text-slate-400 hover:text-white"
                >
                  <X size={14} />
                </button>
              </div>

              {scanResult.candidates.length === 0 ? (
                <div className="text-xs text-amber-300 py-2">
                  Nenhum ficheiro <span className="font-mono">EightAxis.ini</span> encontrado nesta pasta (subpastas <span className="font-mono">Backup</span> e <span className="font-mono">Old</span> são ignoradas).
                </div>
              ) : (
                <div className="space-y-3">
                  {scanResult.candidates.map((cand, idx) => (
                    <div
                      key={`${cand.sourcePath}-${idx}`}
                      className="bg-[#161f30] border border-[#2d3b55] rounded-lg p-3.5 space-y-2.5"
                    >
                      <div className="flex flex-wrap items-center justify-between gap-2">
                        <div className="flex flex-wrap items-center gap-2">
                          <span className="px-2 py-0.5 rounded bg-cyan-500/20 border border-cyan-500/40 text-cyan-200 text-xs font-bold">
                            TPS {cand.modelFamily}
                          </span>
                          <span className="text-sm font-bold text-white">
                            {cand.tableWidthMm} × {cand.tableHeightMm} mm
                          </span>
                          <span className="text-xs font-mono text-slate-400">#{cand.fingerprint}</span>
                        </div>
                        <span className="text-[11px] text-emerald-300 flex items-center gap-1 font-semibold">
                          <CheckCircle2 size={13} />
                          <span>Pronta a importar ({cand.filesFound.length} ficheiros)</span>
                        </span>
                      </div>

                      <div className="text-[11px] text-slate-400 truncate">
                        Origem: <span className="text-slate-200">{cand.originPosition}</span> · {cand.cutterMode} ·{' '}
                        <span className="font-mono text-slate-300">{cand.sourcePath}</span>
                      </div>

                      <div className="flex flex-wrap gap-1">
                        {cand.filesFound.map((f) => (
                          <span
                            key={f}
                            className="text-[10px] font-mono px-1.5 py-0.5 rounded bg-[#0b0f17] border border-[#263248] text-slate-300"
                          >
                            {f}
                          </span>
                        ))}
                      </div>

                      <div className="flex flex-wrap items-center gap-2 pt-1">
                        <input
                          type="text"
                          value={scanNames[idx] ?? cand.suggestedName}
                          onChange={(e) => setScanNames((prev) => ({ ...prev, [idx]: e.target.value }))}
                          placeholder="Nome do equipamento (ex: S2 Cliente X)"
                          className="flex-1 min-w-[220px] bg-[#0b0f17] border border-[#2d3b55] rounded-md px-3 py-1.5 text-xs text-slate-100"
                        />
                        <button
                          type="button"
                          data-testid={`welcome-import-btn-${idx}`}
                          disabled={importingIdx === idx}
                          onClick={async () => {
                            setImportingIdx(idx);
                            setErrorMsg(null);
                            try {
                              await onImportScanned(cand, scanNames[idx] ?? cand.suggestedName);
                            } catch (err) {
                              setErrorMsg(err instanceof Error ? err.message : 'Falha ao configurar máquina.');
                            } finally {
                              setImportingIdx(null);
                            }
                          }}
                          className="flex items-center gap-1.5 px-4 py-1.5 rounded-md bg-emerald-600 hover:bg-emerald-500 text-white text-xs font-bold transition shrink-0"
                        >
                          <Play size={13} />
                          <span>
                            {importingIdx === idx ? 'A configurar...' : 'Configurar Máquina e Validar'}
                          </span>
                        </button>
                      </div>
                    </div>
                  ))}
                </div>
              )}
            </div>
          )}

          {/* Discreet Demo Mode Footer */}
          <div className="pt-2 border-t border-[#263248] flex flex-wrap items-center justify-between gap-3">
            <div className="flex items-center gap-2 text-xs text-slate-400">
              <Sparkles size={14} className="text-slate-500" />
              <span>Sem máquina física neste computador? Abrir apenas para demonstração ou testes:</span>
            </div>
            <div className="flex items-center gap-1.5">
              {(['X9', 'S2', 'CZ'] as const).map((fam) => (
                <button
                  key={fam}
                  type="button"
                  data-testid={`welcome-load-demo-${fam}`}
                  disabled={demoBusy !== null}
                  onClick={() => void handleDemo(fam)}
                  className="px-3 py-1.5 rounded-md bg-[#161f30] hover:bg-[#1f293d] border border-[#2d3b55] text-slate-300 hover:text-white text-xs font-semibold transition"
                >
                  {demoBusy === fam ? 'A abrir...' : `Demo ${fam}`}
                </button>
              ))}
            </div>
          </div>
        </div>
      </div>
    </div>
  );
};
