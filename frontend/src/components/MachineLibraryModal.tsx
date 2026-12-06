import React, { useEffect, useState } from 'react';
import {
  AlertTriangle,
  Archive,
  Check,
  ChevronDown,
  ChevronUp,
  Compass,
  Cpu,
  Download,
  FolderOpen,
  Lock,
  RefreshCw,
  Ruler,
  Search,
  ShieldCheck,
  Sparkles,
  Trash2,
  Wind,
  X,
} from 'lucide-react';
import type {
  CatalogFamilyDto,
  MachineProfile,
  TpsScanCandidateDto,
  TpsScanResultDto,
} from '../types/cnc';
import {
  computeDefaultVacuumGrid,
  MAX_VACUUM_ZONES_X,
  MAX_VACUUM_ZONES_Y,
  MIN_VACUUM_ZONES_X,
  MIN_VACUUM_ZONES_Y,
  resolveProfileVacuumGrid,
} from '../constants/vacuum';

const VACUUM_QUICK_PRESETS: { cols: number; rows: number }[] = [
  { cols: 1, rows: 1 },
  { cols: 2, rows: 1 },
  { cols: 2, rows: 2 },
  { cols: 3, rows: 2 },
  { cols: 4, rows: 2 },
  { cols: 3, rows: 3 },
  { cols: 4, rows: 3 },
];

const ORIGIN_CORNERS = [
  {
    id: 'LeftTop',
    label: 'Sup. Esquerdo',
    code: '2',
    axes: 'X+ Dir · Y+ Baixo',
  },
  {
    id: 'RightTop',
    label: 'Sup. Direito',
    code: '3',
    axes: 'X+ Esq · Y+ Baixo',
  },
  {
    id: 'LeftBottom',
    label: 'Inf. Esquerdo',
    code: '0',
    axes: 'X+ Dir · Y+ Cima',
  },
  {
    id: 'RightBottom',
    label: 'Inf. Direito',
    code: '1',
    axes: 'X+ Esq · Y+ Cima',
  },
] as const;

function formatOriginCornerLabel(originPosition?: string): string {
  const found = ORIGIN_CORNERS.find((c) => c.id === originPosition);
  return found ? found.label : originPosition || 'Inf. Direito';
}

interface MachineLibraryModalProps {
  catalog: CatalogFamilyDto[];
  profiles: MachineProfile[];
  activeProfile: MachineProfile;
  technicianMode: boolean;
  productionReady: boolean;
  onSelectProfile: (id: string) => void;
  onConfigureCustom: (familyCode: string, widthMm: number, heightMm: number, name: string) => Promise<void>;
  onSetOriginPosition: (originPosition: string | null, useFactory?: boolean) => Promise<void>;
  onSetVacuumZones: (cols: number, rows: number, useAuto?: boolean) => Promise<void>;
  onToggleHeightMapSensor?: (enabled: boolean) => Promise<void>;
  onDeleteProfile: (id: string) => Promise<void>;
  onImportTpsFolder: () => void;
  onScanTpsFolder: () => Promise<TpsScanResultDto | null>;
  onScanTpsZip: () => Promise<TpsScanResultDto | null>;
  onImportScanned: (
    candidate: TpsScanCandidateDto,
    customName?: string,
    replaceProfileId?: string,
    replaceAllPrevious?: boolean
  ) => Promise<void>;
  onExportBackupZip: (profileId: string) => Promise<{ path?: string; fileCount?: number; cancelled?: boolean } | null>;
  onClearAllProfiles?: () => Promise<void>;
  onLoadDemo?: (familyCode: 'X9' | 'S2' | 'CZ') => Promise<void>;
  onSetProductionReady: (ready: boolean) => Promise<void>;
  onLockAdmin: () => void;
  onClose: () => void;
}

export const MachineLibraryModal: React.FC<MachineLibraryModalProps> = ({
  catalog,
  profiles,
  activeProfile,
  technicianMode,
  productionReady,
  onSelectProfile,
  onConfigureCustom,
  onSetOriginPosition,
  onSetVacuumZones,
  onToggleHeightMapSensor,
  onDeleteProfile,
  onImportTpsFolder,
  onScanTpsFolder,
  onScanTpsZip,
  onImportScanned,
  onExportBackupZip,
  onClearAllProfiles,
  onLoadDemo,
  onSetProductionReady,
  onLockAdmin,
  onClose,
}) => {
  const initialFamily =
    activeProfile.modelFamily ||
    (activeProfile.modelType === 'S2' ? 'S2' : activeProfile.modelType === 'CZ' ? 'CZ' : 'X9');

  const [selectedFamily, setSelectedFamily] = useState<string>(initialFamily);
  const [customW, setCustomW] = useState<string>(String(Math.round(activeProfile.tableWidthMm)));
  const [customH, setCustomH] = useState<string>(String(Math.round(activeProfile.tableHeightMm)));
  const [customName, setCustomName] = useState<string>('');
  const [busyCustom, setBusyCustom] = useState(false);
  const [busyOrigin, setBusyOrigin] = useState(false);
  const [manualOriginEdit, setManualOriginEdit] = useState<boolean>(
    Boolean(activeProfile.originIsManualOverride)
  );
  const [busyVacuum, setBusyVacuum] = useState(false);
  const [manualVacuumEdit, setManualVacuumEdit] = useState<boolean>(
    Boolean(activeProfile.vacuumZonesIsManualOverride)
  );
  const resolvedVac = resolveProfileVacuumGrid(activeProfile);
  const autoVac = computeDefaultVacuumGrid(activeProfile.tableWidthMm, activeProfile.tableHeightMm);
  const [vacColsInput, setVacColsInput] = useState<number>(resolvedVac.cols);
  const [vacRowsInput, setVacRowsInput] = useState<number>(resolvedVac.rows);
  const [busyReady, setBusyReady] = useState(false);
  const [confirmDeleteId, setConfirmDeleteId] = useState<string | null>(null);
  const [busyDeleteId, setBusyDeleteId] = useState<string | null>(null);
  const [scanBusy, setScanBusy] = useState(false);
  const [scanResult, setScanResult] = useState<TpsScanResultDto | null>(null);
  const [scanNames, setScanNames] = useState<Record<number, string>>({});
  const [importingIdx, setImportingIdx] = useState<number | null>(null);
  const [scanFeedback, setScanFeedback] = useState<string | null>(null);
  const [exportingId, setExportingId] = useState<string | null>(null);
  const [showAdvancedManual, setShowAdvancedManual] = useState(false);
  const [demoBusy, setDemoBusy] = useState<string | null>(null);
  const [confirmClearAll, setConfirmClearAll] = useState(false);
  const [busyClearAll, setBusyClearAll] = useState(false);
  const [replaceAllOnImport, setReplaceAllOnImport] = useState(false);

  useEffect(() => {
    setCustomW(String(Math.round(activeProfile.tableWidthMm)));
    setCustomH(String(Math.round(activeProfile.tableHeightMm)));
  }, [activeProfile.id, activeProfile.tableWidthMm, activeProfile.tableHeightMm]);

  useEffect(() => {
    setManualOriginEdit(Boolean(activeProfile.originIsManualOverride));
  }, [activeProfile.id, activeProfile.originIsManualOverride]);

  useEffect(() => {
    const cur = resolveProfileVacuumGrid(activeProfile);
    setVacColsInput(cur.cols);
    setVacRowsInput(cur.rows);
    setManualVacuumEdit(Boolean(activeProfile.vacuumZonesIsManualOverride));
  }, [
    activeProfile.id,
    activeProfile.tableWidthMm,
    activeProfile.tableHeightMm,
    activeProfile.vacuumZonesX,
    activeProfile.vacuumZonesY,
    activeProfile.vacuumZonesIsManualOverride,
  ]);

  const factoryOrigin =
    activeProfile.factoryOriginPosition || activeProfile.originPosition || 'RightBottom';

  const installedProfiles = profiles.filter((p) => p.id !== '__unconfigured__');

  const handleApplyCustom = async (e: React.FormEvent) => {
    e.preventDefault();
    const w = parseFloat(customW);
    const h = parseFloat(customH);
    if (!Number.isFinite(w) || !Number.isFinite(h) || w <= 0 || h <= 0) return;

    setBusyCustom(true);
    try {
      await onConfigureCustom(selectedFamily, w, h, customName);
    } finally {
      setBusyCustom(false);
    }
  };

  const handleToggleReady = async () => {
    setBusyReady(true);
    try {
      await onSetProductionReady(!productionReady);
    } finally {
      setBusyReady(false);
    }
  };

  return (
    <div className="fixed inset-0 z-50 bg-black/75 backdrop-blur-sm flex items-center justify-center p-4">
      <div className="w-full max-w-4xl max-h-[90vh] bg-[#111827] border border-[#2d3b55] rounded-xl shadow-2xl flex flex-col overflow-hidden">
        {/* Header */}
        <div className="px-5 py-4 bg-[#0e1420] border-b border-[#263248] flex items-center justify-between gap-4">
          <div className="flex items-center gap-3">
            <div className="w-9 h-9 rounded-lg bg-cyan-500/15 border border-cyan-500/40 flex items-center justify-center text-cyan-400">
              <Cpu size={19} />
            </div>
            <div>
              <h2 className="text-sm font-bold text-slate-100">
                Biblioteca de Máquinas TPS — Modelo &amp; Tamanho de Mesa
              </h2>
              <p className="text-xs text-slate-400 mt-0.5">
                Máquina activa: <span className="text-cyan-300 font-semibold">{activeProfile.name}</span> ({activeProfile.tableWidthMm} × {activeProfile.tableHeightMm} mm · Zero: <span className="text-emerald-300 font-medium">{formatOriginCornerLabel(activeProfile.originPosition)}</span>)
              </p>
            </div>
          </div>

          <div className="flex items-center gap-2">
            <button
              type="button"
              onClick={onLockAdmin}
              title="Bloquear acesso técnico com palavra-passe"
              className="flex items-center gap-1 bg-[#1a2234] hover:bg-amber-500/15 border border-[#2d3b55] hover:border-amber-400/50 text-slate-300 hover:text-amber-200 text-xs font-medium px-2.5 py-1.5 rounded-md transition"
            >
              <Lock size={13} />
              <span>Bloquear</span>
            </button>
            <button
              onClick={onClose}
              className="p-1.5 rounded-md text-slate-400 hover:text-white hover:bg-[#1e293b] transition"
              title="Fechar"
            >
              <X size={18} />
            </button>
          </div>
        </div>

        {/* Body */}
        <div className="flex-1 overflow-y-auto p-5 space-y-5">
          {/* 1. Installed Equipment & Auto-Scanner */}
          <div className="bg-[#161f30] border border-[#263248] rounded-lg p-4 space-y-3">
            <div className="flex flex-wrap items-start justify-between gap-2">
              <div>
                <div className="text-xs font-bold text-slate-200">
                  1. Equipamentos Configurados neste PC &amp; Pesquisa TPS Studio
                </div>
                <div className="text-[11px] text-slate-400 mt-0.5">
                  Selecciona a pasta raiz do TPS Studio (ou um ficheiro .zip): o BladeFlow configura modelo (X9 / S2 / CZ), mesa, eixos, ferramentas e mapa automaticamente.
                </div>
              </div>
              <div className="flex flex-wrap items-center gap-1.5 shrink-0">
                <button
                  type="button"
                  data-testid="btn-scan-tps-folder"
                  disabled={scanBusy}
                  onClick={async () => {
                    setScanBusy(true);
                    setScanFeedback(null);
                    try {
                      const res = await onScanTpsFolder();
                      if (res && !res.cancelled) {
                        setScanResult(res);
                        const initialNames: Record<number, string> = {};
                        res.candidates.forEach((c, i) => {
                          initialNames[i] = c.suggestedName;
                        });
                        setScanNames(initialNames);
                      }
                    } catch (err) {
                      setScanFeedback(err instanceof Error ? err.message : 'Erro ao pesquisar pasta TPS.');
                    } finally {
                      setScanBusy(false);
                    }
                  }}
                  className="flex items-center gap-1.5 bg-cyan-600/20 hover:bg-cyan-500/30 border border-cyan-500/50 text-cyan-200 text-xs font-semibold px-3 py-1.5 rounded-md transition"
                >
                  <Search size={14} className="text-cyan-300" />
                  <span>{scanBusy ? 'A procurar...' : 'Procurar na Pasta TPS...'}</span>
                </button>
                <button
                  type="button"
                  data-testid="btn-scan-tps-zip"
                  disabled={scanBusy}
                  onClick={async () => {
                    setScanBusy(true);
                    setScanFeedback(null);
                    try {
                      const res = await onScanTpsZip();
                      if (res && !res.cancelled) {
                        setScanResult(res);
                        const initialNames: Record<number, string> = {};
                        res.candidates.forEach((c, i) => {
                          initialNames[i] = c.suggestedName;
                        });
                        setScanNames(initialNames);
                      }
                    } catch (err) {
                      setScanFeedback(err instanceof Error ? err.message : 'Erro ao analisar ZIP TPS.');
                    } finally {
                      setScanBusy(false);
                    }
                  }}
                  className="flex items-center gap-1.5 bg-[#1a2234] hover:bg-[#243049] border border-[#2d3b55] text-slate-100 text-xs font-medium px-2.5 py-1.5 rounded-md transition"
                >
                  <Archive size={14} className="text-amber-400" />
                  <span>Importar .ZIP...</span>
                </button>
                <button
                  type="button"
                  data-testid="btn-export-tps-zip"
                  disabled={exportingId === activeProfile.id || !activeProfile.sourceFolderPath}
                  onClick={async () => {
                    setExportingId(activeProfile.id);
                    setScanFeedback(null);
                    try {
                      const res = await onExportBackupZip(activeProfile.id);
                      if (res && !res.cancelled && res.path) {
                        setScanFeedback(`Backup ZIP guardado (${res.fileCount ?? 0} ficheiros): ${res.path}`);
                      }
                    } catch (err) {
                      setScanFeedback(err instanceof Error ? err.message : 'Erro ao exportar backup ZIP.');
                    } finally {
                      setExportingId(null);
                    }
                  }}
                  title="Exportar apenas os ficheiros essenciais da máquina activa para backup (.zip)"
                  className="flex items-center gap-1.5 bg-[#1a2234] hover:bg-[#243049] disabled:opacity-45 border border-[#2d3b55] text-slate-100 text-xs font-medium px-2.5 py-1.5 rounded-md transition"
                >
                  <Download size={14} className="text-emerald-400" />
                  <span>{exportingId === activeProfile.id ? 'A exportar...' : 'Exportar Backup'}</span>
                </button>
                <button
                  type="button"
                  onClick={onImportTpsFolder}
                  title="Abrir directamente um ficheiro EightAxis.ini"
                  className="flex items-center gap-1 bg-[#111827] hover:bg-[#1f293d] border border-[#2d3b55] text-slate-300 text-[11px] px-2 py-1.5 rounded-md transition"
                >
                  <FolderOpen size={13} className="text-slate-400" />
                  <span>EightAxis.ini</span>
                </button>
                {onClearAllProfiles && installedProfiles.length > 0 && (
                  confirmClearAll ? (
                    <div className="flex items-center gap-1">
                      <button
                        type="button"
                        data-testid="btn-confirm-clear-library"
                        disabled={busyClearAll}
                        onClick={async () => {
                          setBusyClearAll(true);
                          try {
                            await onClearAllProfiles();
                          } finally {
                            setBusyClearAll(false);
                            setConfirmClearAll(false);
                          }
                        }}
                        className="px-2.5 py-1.5 rounded-md bg-red-600 hover:bg-red-500 text-white text-[11px] font-bold transition"
                      >
                        {busyClearAll ? 'A limpar...' : 'Confirmar Limpeza'}
                      </button>
                      <button
                        type="button"
                        onClick={() => setConfirmClearAll(false)}
                        className="px-2 py-1.5 rounded-md bg-[#111827] border border-[#2d3b55] text-slate-300 text-[11px]"
                      >
                        Cancelar
                      </button>
                    </div>
                  ) : (
                    <button
                      type="button"
                      data-testid="btn-clear-library"
                      onClick={() => setConfirmClearAll(true)}
                      title="Remover todos os equipamentos configurados e regressar ao ecrã inicial"
                      className="flex items-center gap-1 bg-red-950/40 hover:bg-red-900/50 border border-red-500/40 text-red-200 text-[11px] font-medium px-2.5 py-1.5 rounded-md transition"
                    >
                      <Trash2 size={13} />
                      <span>Limpar Biblioteca</span>
                    </button>
                  )
                )}
              </div>
            </div>

            {scanFeedback && (
              <div className="bg-[#0e1420] border border-cyan-500/40 rounded-md px-3 py-2 text-[11px] text-cyan-200 flex items-center justify-between gap-2">
                <span className="truncate">{scanFeedback}</span>
                <button
                  type="button"
                  onClick={() => setScanFeedback(null)}
                  className="text-slate-400 hover:text-white shrink-0"
                >
                  <X size={13} />
                </button>
              </div>
            )}

            {scanResult && (
              <div
                data-testid="tps-scan-results"
                className="bg-[#0e1420] border border-cyan-500/40 rounded-lg p-3 space-y-2.5"
              >
                <div className="flex items-center justify-between gap-2 border-b border-[#263248] pb-2">
                  <div className="text-xs font-semibold text-cyan-200 truncate">
                    Resultado da pesquisa: {scanResult.candidates.length}{' '}
                    {scanResult.candidates.length === 1 ? 'máquina encontrada' : 'máquinas encontradas'} em{' '}
                    <span className="font-mono text-slate-300">{scanResult.sourceLabel}</span>
                  </div>
                  <button
                    type="button"
                    onClick={() => setScanResult(null)}
                    className="p-1 rounded text-slate-400 hover:text-white hover:bg-[#1a2234]"
                    title="Fechar resultados"
                  >
                    <X size={14} />
                  </button>
                </div>

                {scanResult.candidates.length === 0 ? (
                  <div className="text-xs text-amber-300 py-2">
                    Nenhum ficheiro <span className="font-mono">EightAxis.ini</span> encontrado nesta pasta/ficheiro.
                  </div>
                ) : (
                  <div className="space-y-2.5">
                    {scanResult.candidates.map((cand, idx) => {
                      const matchedIsEditable =
                        cand.matchedProfileId &&
                        installedProfiles.some((p) => p.id === cand.matchedProfileId);
                      const statusBadge =
                        cand.matchStatus === 'Identical'
                          ? {
                              cls: 'bg-emerald-500/15 border-emerald-500/40 text-emerald-300',
                              label: `Já existe na biblioteca (Idêntico: ${cand.matchedProfileName || ''})`,
                            }
                          : cand.matchStatus === 'SameModelDifferentConfig'
                            ? {
                                cls: 'bg-amber-500/15 border-amber-500/40 text-amber-300',
                                label: `Mesmo modelo com diferenças (${cand.matchedProfileName || ''})`,
                              }
                            : {
                                cls: 'bg-cyan-500/15 border-cyan-500/40 text-cyan-300',
                                label: 'Nova máquina / Nova medida',
                              };

                      return (
                        <div
                          key={`${cand.sourcePath}-${idx}`}
                          className="bg-[#161f30] border border-[#2d3b55] rounded-md p-3 space-y-2"
                        >
                          <div className="flex flex-wrap items-center justify-between gap-2">
                            <div className="flex flex-wrap items-center gap-1.5 min-w-0">
                              <span className="px-2 py-0.5 rounded bg-cyan-500/20 border border-cyan-500/40 text-cyan-200 text-[11px] font-bold">
                                TPS {cand.modelFamily}
                              </span>
                              <span className="text-xs font-bold text-slate-100">
                                {cand.tableWidthMm} × {cand.tableHeightMm} mm
                              </span>
                              <span className="text-[11px] font-mono text-slate-400">
                                #{cand.fingerprint}
                              </span>
                            </div>
                            <span
                              className={`text-[10px] font-semibold px-2 py-0.5 rounded border ${statusBadge.cls}`}
                            >
                              {statusBadge.label}
                            </span>
                          </div>

                          <div className="text-[11px] text-slate-400 truncate">
                            Origem: <span className="text-slate-200">{cand.originPosition}</span> ·{' '}
                            {cand.cutterMode} · Caminho:{' '}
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

                          {cand.differences.length > 0 && (
                            <div className="bg-amber-950/30 border border-amber-500/30 rounded px-2.5 py-1.5 text-[11px] text-amber-200 space-y-0.5">
                              <div className="flex items-center gap-1 font-semibold text-amber-300">
                                <AlertTriangle size={12} />
                                <span>Diferenças face à biblioteca:</span>
                              </div>
                              <ul className="list-disc pl-4 space-y-0.5">
                                {cand.differences.map((d, di) => (
                                  <li key={di}>{d}</li>
                                ))}
                              </ul>
                            </div>
                          )}

                          {installedProfiles.length > 0 && (
                            <label className="flex items-center gap-2 text-[11px] text-slate-300 cursor-pointer pt-0.5">
                              <input
                                type="checkbox"
                                data-testid="chk-replace-all-previous"
                                checked={replaceAllOnImport}
                                onChange={(e) => setReplaceAllOnImport(e.target.checked)}
                                className="accent-cyan-400"
                              />
                              <span>Substituir equipamentos anteriores ao guardar</span>
                            </label>
                          )}

                          <div className="flex flex-wrap items-center gap-2 pt-1">
                            <input
                              type="text"
                              value={scanNames[idx] ?? cand.suggestedName}
                              onChange={(e) =>
                                setScanNames((prev) => ({ ...prev, [idx]: e.target.value }))
                              }
                              placeholder="Nome para guardar na biblioteca"
                              className="flex-1 min-w-[200px] bg-[#0b0f17] border border-[#2d3b55] rounded px-2.5 py-1 text-xs text-slate-100"
                            />
                            <button
                              type="button"
                              disabled={importingIdx === idx}
                              onClick={async () => {
                                setImportingIdx(idx);
                                setScanFeedback(null);
                                try {
                                  await onImportScanned(
                                    cand,
                                    scanNames[idx] ?? cand.suggestedName,
                                    undefined,
                                    replaceAllOnImport
                                  );
                                  setScanFeedback(
                                    `Guardada na Biblioteca Gerida: ${scanNames[idx] ?? cand.suggestedName} (#${cand.fingerprint})`
                                  );
                                } catch (err) {
                                  setScanFeedback(err instanceof Error ? err.message : 'Falha ao importar.');
                                } finally {
                                  setImportingIdx(null);
                                }
                              }}
                              className="px-3 py-1 rounded text-xs font-semibold bg-emerald-600 hover:bg-emerald-500 text-white transition shrink-0"
                            >
                              {importingIdx === idx
                                ? 'A guardar...'
                                : cand.matchStatus === 'Identical'
                                  ? 'Guardar Cópia Local'
                                  : 'Guardar na Biblioteca'}
                            </button>
                            {matchedIsEditable && cand.matchStatus === 'SameModelDifferentConfig' && (
                              <button
                                type="button"
                                disabled={importingIdx === idx}
                                onClick={async () => {
                                  setImportingIdx(idx);
                                  setScanFeedback(null);
                                  try {
                                    await onImportScanned(
                                      cand,
                                      scanNames[idx] ?? cand.suggestedName,
                                      cand.matchedProfileId ?? undefined
                                    );
                                    setScanFeedback(
                                      `Perfil '${cand.matchedProfileName}' actualizado com os novos ficheiros.`
                                    );
                                  } catch (err) {
                                    setScanFeedback(err instanceof Error ? err.message : 'Falha ao actualizar.');
                                  } finally {
                                    setImportingIdx(null);
                                  }
                                }}
                                className="flex items-center gap-1 px-2.5 py-1 rounded text-xs font-semibold bg-amber-600 hover:bg-amber-500 text-white transition shrink-0"
                              >
                                <RefreshCw size={12} />
                                <span>Substituir Existente</span>
                              </button>
                            )}
                          </div>
                        </div>
                      );
                    })}
                  </div>
                )}
              </div>
            )}

            {installedProfiles.length === 0 ? (
              <div className="text-xs text-slate-400 bg-[#0e1420] border border-[#263248] rounded-md px-3 py-2">
                Nenhuma máquina configurada neste PC. Clica em &ldquo;Procurar na Pasta TPS...&rdquo; para carregar a máquina.
              </div>
            ) : (
              <div className="grid grid-cols-1 sm:grid-cols-2 gap-2">
                {installedProfiles.map((p) => {
                  const isCurrent = p.id === activeProfile.id;
                  const isConfirming = confirmDeleteId === p.id;
                  const isDeleting = busyDeleteId === p.id;
                  const isDemo = p.id.startsWith('demo-');
                  return (
                    <div
                      key={p.id}
                      data-testid={`installed-profile-${p.id}`}
                      className={`flex items-center justify-between gap-2 rounded-md px-3 py-2 border transition ${
                        isCurrent
                          ? 'bg-emerald-500/15 border-emerald-400/70 text-emerald-100'
                          : 'bg-[#0e1420] border-[#263248] hover:border-cyan-500/50 text-slate-200'
                      }`}
                    >
                      <button
                        type="button"
                        onClick={() => onSelectProfile(p.id)}
                        className="flex-1 min-w-0 text-left flex items-center gap-2"
                      >
                        <div className="min-w-0 flex-1">
                          <div className="text-xs font-semibold truncate">{p.name}</div>
                          <div className="text-[11px] text-slate-400 truncate">
                            {p.tableWidthMm} × {p.tableHeightMm} mm
                            {isDemo
                              ? ' · Modo Demo'
                              : p.isManagedLibraryProfile
                                ? ' · Biblioteca Gerida'
                                : p.isAutoDetected
                                  ? ' · Auto-detectada'
                                  : p.sourceFolderPath
                                    ? ' · Importada'
                                    : ' · Medida Manual'}
                            {p.configFingerprint ? ` · #${p.configFingerprint}` : ''}
                          </div>
                        </div>
                        {isCurrent && <Check size={14} className="text-emerald-400 shrink-0" />}
                      </button>

                      {p.sourceFolderPath && !isConfirming && (
                        <button
                          type="button"
                          disabled={exportingId === p.id}
                          onClick={async () => {
                            setExportingId(p.id);
                            try {
                              const res = await onExportBackupZip(p.id);
                              if (res && !res.cancelled && res.path) {
                                setScanFeedback(`Backup ZIP guardado: ${res.path}`);
                              }
                            } finally {
                              setExportingId(null);
                            }
                          }}
                          title="Exportar backup ZIP desta máquina"
                          className="p-1.5 rounded text-slate-400 hover:text-emerald-300 hover:bg-emerald-500/10 transition shrink-0"
                        >
                          <Download size={14} />
                        </button>
                      )}

                      {isConfirming ? (
                        <div className="flex items-center gap-1 shrink-0">
                          <button
                            type="button"
                            disabled={isDeleting}
                            onClick={async () => {
                              setBusyDeleteId(p.id);
                              try {
                                await onDeleteProfile(p.id);
                                setConfirmDeleteId(null);
                              } finally {
                                setBusyDeleteId(null);
                              }
                            }}
                            className="px-2 py-1 rounded text-[11px] font-semibold bg-red-600 hover:bg-red-500 text-white transition"
                          >
                            {isDeleting ? '...' : 'Sim'}
                          </button>
                          <button
                            type="button"
                            disabled={isDeleting}
                            onClick={() => setConfirmDeleteId(null)}
                            className="px-2 py-1 rounded text-[11px] bg-[#1a2234] hover:bg-[#243049] text-slate-300 transition"
                          >
                            Não
                          </button>
                        </div>
                      ) : (
                        <button
                          type="button"
                          onClick={() => setConfirmDeleteId(p.id)}
                          title={`Eliminar ${p.name}`}
                          className="p-1.5 rounded text-slate-400 hover:text-red-400 hover:bg-red-500/10 transition shrink-0"
                        >
                          <Trash2 size={14} />
                        </button>
                      )}
                    </div>
                  );
                })}
              </div>
            )}
          </div>

          {/* 2. Ponto Zero da Mesa (0, 0) */}
          <div className="bg-[#161f30] border border-[#263248] rounded-lg p-4 space-y-3">
            <div className="flex flex-wrap items-center justify-between gap-2">
              <div className="flex items-center gap-2 text-xs font-bold text-slate-200">
                <Compass size={14} className="text-cyan-400" />
                <span>2. Ponto Zero da Mesa (0, 0) — {activeProfile.name}</span>
              </div>
              <div className="flex items-center gap-2">
                {activeProfile.originIsManualOverride ? (
                  <>
                    <span className="text-[10px] font-semibold px-2 py-0.5 rounded bg-amber-500/20 text-amber-300 border border-amber-500/40">
                      Ajuste Manual
                    </span>
                    <button
                      type="button"
                      disabled={busyOrigin}
                      onClick={async () => {
                        setBusyOrigin(true);
                        try {
                          await onSetOriginPosition(null, true);
                          setManualOriginEdit(false);
                        } finally {
                          setBusyOrigin(false);
                        }
                      }}
                      className="text-[11px] font-semibold px-2 py-0.5 rounded bg-[#1a2234] hover:bg-emerald-500/20 border border-[#2d3b55] hover:border-emerald-400/60 text-emerald-300 transition disabled:opacity-50"
                    >
                      Usar de Fábrica
                    </button>
                  </>
                ) : (
                  <span className="text-[10px] font-semibold px-2 py-0.5 rounded bg-emerald-500/15 text-emerald-300 border border-emerald-500/40">
                    De Fábrica ({formatOriginCornerLabel(factoryOrigin)})
                  </span>
                )}
              </div>
            </div>

            <label className="flex items-center justify-between gap-3 bg-[#0e1420] border border-[#263248] rounded-md px-3 py-2 cursor-pointer">
              <div>
                <div className="text-xs font-semibold text-slate-200">
                  Seguir automaticamente os parâmetros de fábrica (EightAxis.ini)
                </div>
                <div className="text-[11px] text-slate-400">
                  Padrão desta máquina: <span className="text-cyan-300 font-medium">{formatOriginCornerLabel(factoryOrigin)}</span>. Desactiva apenas se esta mesa tiver sensores montados noutro canto.
                </div>
              </div>
              <input
                type="checkbox"
                checked={!manualOriginEdit}
                disabled={busyOrigin}
                onChange={async (e) => {
                  const followFactory = e.target.checked;
                  if (followFactory) {
                    setBusyOrigin(true);
                    try {
                      await onSetOriginPosition(null, true);
                      setManualOriginEdit(false);
                    } finally {
                      setBusyOrigin(false);
                    }
                  } else {
                    setManualOriginEdit(true);
                  }
                }}
                className="accent-emerald-500 w-4 h-4 shrink-0 cursor-pointer"
              />
            </label>

            <div className="relative bg-[#0b0f17] border border-[#2d3b55] rounded-lg p-3">
              <div className="grid grid-cols-2 gap-2.5">
                {ORIGIN_CORNERS.map((corner) => {
                  const isActiveOrigin = activeProfile.originPosition === corner.id;
                  const isFactoryCorner = factoryOrigin === corner.id;
                  return (
                    <button
                      key={corner.id}
                      type="button"
                      disabled={busyOrigin || !manualOriginEdit}
                      onClick={async () => {
                        setBusyOrigin(true);
                        try {
                          await onSetOriginPosition(corner.id, false);
                        } finally {
                          setBusyOrigin(false);
                        }
                      }}
                      className={`text-left rounded-md px-3 py-2 border transition flex items-center justify-between gap-2 ${
                        !manualOriginEdit ? 'cursor-default opacity-85' : 'hover:border-cyan-500/60'
                      } ${
                        isActiveOrigin
                          ? 'bg-cyan-500/15 border-cyan-400/80 text-cyan-100 shadow-sm shadow-cyan-950/50'
                          : 'bg-[#121a28] border-[#263248] text-slate-300'
                      }`}
                    >
                      <div>
                        <div className="text-xs font-bold flex items-center gap-1.5 flex-wrap">
                          <span>{corner.label}</span>
                          <span className="text-[10px] font-mono text-slate-400">(#{corner.code})</span>
                          {isFactoryCorner && (
                            <span className="text-[9px] font-semibold px-1.5 py-0.5 rounded bg-slate-700/70 text-slate-200 border border-slate-600/70">
                              Fábrica
                            </span>
                          )}
                        </div>
                        <div className="text-[10px] font-mono text-slate-400 mt-0.5">{corner.axes}</div>
                      </div>
                      {isActiveOrigin && (
                        <span className="px-1.5 py-0.5 rounded bg-emerald-500/20 border border-emerald-400/50 text-emerald-300 text-[10px] font-mono font-bold shrink-0">
                          0, 0
                        </span>
                      )}
                    </button>
                  );
                })}
              </div>
            </div>
          </div>

          {/* 5. Vacuum Zones Grid Selector */}
          <div className="bg-[#161f30] border border-[#263248] rounded-lg p-4 space-y-3">
            <div className="flex flex-wrap items-center justify-between gap-2">
              <div className="flex items-center gap-2 text-xs font-bold text-slate-200">
                <Wind size={14} className="text-emerald-400" />
                <span>
                  5. Zonas de Vácuo da Mesa — {resolvedVac.cols} × {resolvedVac.rows} ({resolvedVac.count} zonas)
                </span>
              </div>
              <div className="flex items-center gap-2">
                {activeProfile.vacuumZonesIsManualOverride ? (
                  <>
                    <span className="text-[10px] font-semibold px-2 py-0.5 rounded bg-amber-500/20 text-amber-300 border border-amber-500/40">
                      Ajuste Manual
                    </span>
                    <button
                      type="button"
                      disabled={busyVacuum}
                      onClick={async () => {
                        setBusyVacuum(true);
                        try {
                          await onSetVacuumZones(autoVac.cols, autoVac.rows, true);
                          setManualVacuumEdit(false);
                        } finally {
                          setBusyVacuum(false);
                        }
                      }}
                      className="text-[11px] font-semibold px-2 py-0.5 rounded bg-[#1a2234] hover:bg-emerald-500/20 border border-[#2d3b55] hover:border-emerald-400/60 text-emerald-300 transition disabled:opacity-50"
                    >
                      Usar Automático
                    </button>
                  </>
                ) : (
                  <span className="text-[10px] font-semibold px-2 py-0.5 rounded bg-emerald-500/15 text-emerald-300 border border-emerald-500/40">
                    Automático ({autoVac.cols}×{autoVac.rows})
                  </span>
                )}
              </div>
            </div>

            <label className="flex items-center justify-between gap-3 bg-[#0e1420] border border-[#263248] rounded-md px-3 py-2 cursor-pointer">
              <div>
                <div className="text-xs font-semibold text-slate-200">
                  Ajustar automaticamente conforme o tamanho da mesa
                </div>
                <div className="text-[11px] text-slate-400">
                  Sugestão para {activeProfile.tableWidthMm} × {activeProfile.tableHeightMm} mm:{' '}
                  <span className="text-emerald-300 font-medium">
                    {autoVac.cols * autoVac.rows} zonas ({autoVac.cols} colunas × {autoVac.rows} linhas)
                  </span>
                </div>
              </div>
              <input
                type="checkbox"
                checked={!manualVacuumEdit}
                disabled={busyVacuum}
                onChange={async (e) => {
                  const followAuto = e.target.checked;
                  if (followAuto) {
                    setBusyVacuum(true);
                    try {
                      await onSetVacuumZones(autoVac.cols, autoVac.rows, true);
                      setManualVacuumEdit(false);
                    } finally {
                      setBusyVacuum(false);
                    }
                  } else {
                    setManualVacuumEdit(true);
                  }
                }}
                className="accent-emerald-500 w-4 h-4 shrink-0 cursor-pointer"
              />
            </label>

            <div className="grid grid-cols-1 md:grid-cols-[1fr_200px] gap-3 items-start">
              <div className={`space-y-2.5 ${!manualVacuumEdit ? 'opacity-70' : ''}`}>
                <div className="grid grid-cols-3 gap-2 items-end">
                  <div>
                    <label className="block text-[11px] text-slate-400 mb-1">
                      Colunas X ({MIN_VACUUM_ZONES_X}–{MAX_VACUUM_ZONES_X})
                    </label>
                    <input
                      type="number"
                      min={MIN_VACUUM_ZONES_X}
                      max={MAX_VACUUM_ZONES_X}
                      disabled={!manualVacuumEdit || busyVacuum}
                      value={vacColsInput}
                      onChange={(e) => setVacColsInput(Number(e.target.value))}
                      className="w-full bg-[#0b0f17] border border-[#2d3b55] disabled:opacity-50 rounded-md px-2.5 py-1.5 text-xs text-slate-100 font-mono"
                    />
                  </div>
                  <div>
                    <label className="block text-[11px] text-slate-400 mb-1">
                      Linhas Y ({MIN_VACUUM_ZONES_Y}–{MAX_VACUUM_ZONES_Y})
                    </label>
                    <input
                      type="number"
                      min={MIN_VACUUM_ZONES_Y}
                      max={MAX_VACUUM_ZONES_Y}
                      disabled={!manualVacuumEdit || busyVacuum}
                      value={vacRowsInput}
                      onChange={(e) => setVacRowsInput(Number(e.target.value))}
                      className="w-full bg-[#0b0f17] border border-[#2d3b55] disabled:opacity-50 rounded-md px-2.5 py-1.5 text-xs text-slate-100 font-mono"
                    />
                  </div>
                  <button
                    type="button"
                    disabled={!manualVacuumEdit || busyVacuum}
                    onClick={async () => {
                      setBusyVacuum(true);
                      try {
                        await onSetVacuumZones(vacColsInput, vacRowsInput, false);
                      } finally {
                        setBusyVacuum(false);
                      }
                    }}
                    className="bg-emerald-600 hover:bg-emerald-500 disabled:opacity-50 text-white text-xs font-semibold px-3 py-1.5 rounded-md transition"
                  >
                    Aplicar Grelha
                  </button>
                </div>

                <div className="flex flex-wrap items-center gap-1.5">
                  <span className="text-[11px] text-slate-400 mr-1">Rápidos:</span>
                  {VACUUM_QUICK_PRESETS.map((preset) => {
                    const active = resolvedVac.cols === preset.cols && resolvedVac.rows === preset.rows;
                    return (
                      <button
                        key={`${preset.cols}x${preset.rows}`}
                        type="button"
                        disabled={!manualVacuumEdit || busyVacuum}
                        onClick={async () => {
                          setVacColsInput(preset.cols);
                          setVacRowsInput(preset.rows);
                          setBusyVacuum(true);
                          try {
                            await onSetVacuumZones(preset.cols, preset.rows, false);
                          } finally {
                            setBusyVacuum(false);
                          }
                        }}
                        className={`px-2 py-0.5 rounded text-[11px] font-mono border transition disabled:opacity-50 ${
                          active
                            ? 'bg-emerald-500/20 border-emerald-400/70 text-emerald-200 font-semibold'
                            : 'bg-[#0b0f17] border-[#2d3b55] text-slate-300 hover:border-emerald-500/50'
                        }`}
                      >
                        {preset.cols}×{preset.rows} ({preset.cols * preset.rows})
                      </button>
                    );
                  })}
                </div>
              </div>

              {/* Mini-bed visual preview */}
              <div className="bg-[#0b0f17] border border-[#2d3b55] rounded-md p-2">
                <div className="text-[10px] text-slate-400 mb-1.5 flex justify-between font-mono">
                  <span>Pré-visualização</span>
                  <span>{vacColsInput}×{vacRowsInput}</span>
                </div>
                <div
                  className="grid gap-1"
                  style={{
                    gridTemplateColumns: `repeat(${Math.max(1, Math.min(8, vacColsInput))}, minmax(0, 1fr))`,
                  }}
                >
                  {Array.from({ length: Math.max(1, Math.min(4, vacRowsInput)) }, (_, rOff) => {
                    const r = Math.max(1, Math.min(4, vacRowsInput)) - 1 - rOff;
                    const cols = Math.max(1, Math.min(8, vacColsInput));
                    return Array.from({ length: cols }, (_, c) => {
                      const zNum = r * cols + c + 1;
                      return (
                        <div
                          key={zNum}
                          className="h-5 rounded bg-emerald-500/15 border border-emerald-500/40 flex items-center justify-center text-[9px] font-mono text-emerald-300"
                        >
                          Z{zNum}
                        </div>
                      );
                    });
                  })}
                </div>
              </div>
            </div>

            {onToggleHeightMapSensor && (
              <label className="flex items-center justify-between gap-3 bg-[#0e1420] border border-[#263248] rounded-md px-3 py-2.5 cursor-pointer mt-2">
                <div>
                  <div className="text-xs font-semibold text-slate-200 flex items-center gap-2">
                    <span>Sensor de Leitura de Altura da Mesa (HeightMap)</span>
                    <span
                      className={`text-[10px] px-1.5 py-0.5 rounded border ${
                        activeProfile.features.hasHeightMapSensor
                          ? 'bg-cyan-500/15 border-cyan-500/40 text-cyan-300'
                          : 'bg-slate-800 border-slate-700 text-slate-400'
                      }`}
                    >
                      {activeProfile.features.hasHeightMapSensor ? 'Suportado' : 'Não instalado'}
                    </span>
                  </div>
                  <div className="text-[11px] text-slate-400 mt-0.5">
                    Permite mapear automaticamente as diferenças de altura da mesa para compensar o eixo Z durante o corte (habitual em modelos de grande formato como X9/CZ).
                  </div>
                </div>
                <input
                  type="checkbox"
                  checked={Boolean(activeProfile.features.hasHeightMapSensor)}
                  onChange={(e) => void onToggleHeightMapSensor(e.target.checked)}
                  className="accent-cyan-500 w-4 h-4 shrink-0 cursor-pointer"
                />
              </label>
            )}
          </div>

          {/* 3. Avançado — Modo Demonstração / Medida Manual (recolhido por defeito) */}
          <div className="bg-[#161f30] border border-[#263248] rounded-lg overflow-hidden">
            <button
              type="button"
              data-testid="btn-toggle-advanced-machines"
              onClick={() => setShowAdvancedManual((v) => !v)}
              className="w-full px-4 py-3 flex items-center justify-between text-xs font-semibold text-slate-300 hover:text-white hover:bg-[#1a2438] transition"
            >
              <span className="flex items-center gap-2">
                <Ruler size={14} className="text-slate-400" />
                <span>3. Avançado — Modo Demonstração ou Medida Manual</span>
              </span>
              {showAdvancedManual ? <ChevronUp size={15} /> : <ChevronDown size={15} />}
            </button>

            {showAdvancedManual && (
              <div className="p-4 pt-2 border-t border-[#263248] space-y-4">
                {onLoadDemo && (
                  <div className="flex flex-wrap items-center justify-between gap-2 bg-[#0e1420] border border-[#263248] rounded-md px-3 py-2.5">
                    <div className="flex items-center gap-2 text-xs text-slate-300">
                      <Sparkles size={14} className="text-cyan-400" />
                      <span>Carregar máquina de demonstração (Simulação):</span>
                    </div>
                    <div className="flex items-center gap-1.5">
                      {(['X9', 'S2', 'CZ'] as const).map((fam) => (
                        <button
                          key={fam}
                          type="button"
                          disabled={demoBusy !== null}
                          onClick={async () => {
                            setDemoBusy(fam);
                            try {
                              await onLoadDemo(fam);
                            } finally {
                              setDemoBusy(null);
                            }
                          }}
                          className="px-2.5 py-1 rounded bg-[#1a2234] hover:bg-[#243049] border border-[#2d3b55] text-xs font-semibold text-slate-200 transition"
                        >
                          {demoBusy === fam ? '...' : `Demo ${fam}`}
                        </button>
                      ))}
                    </div>
                  </div>
                )}

                <form onSubmit={handleApplyCustom} className="space-y-3">
                  <div className="flex flex-wrap items-center justify-between gap-2">
                    <span className="text-xs font-bold text-slate-200">
                      Criar Medida Manual
                    </span>
                    <div className="flex items-center gap-1.5">
                      {(['X9', 'S2', 'CZ'] as const).map((fam) => (
                        <button
                          key={fam}
                          type="button"
                          onClick={() => setSelectedFamily(fam)}
                          className={`px-2 py-0.5 rounded text-[11px] font-semibold border transition ${
                            selectedFamily === fam
                              ? 'bg-cyan-500/20 border-cyan-400 text-cyan-200'
                              : 'bg-[#0b0f17] border-[#2d3b55] text-slate-400'
                          }`}
                        >
                          TPS {fam}
                        </button>
                      ))}
                    </div>
                  </div>
                  <div className="grid grid-cols-1 sm:grid-cols-4 gap-2.5 items-end">
                    <div>
                      <label className="block text-[11px] text-slate-400 mb-1">Largura X (mm)</label>
                      <input
                        type="number"
                        min={200}
                        max={6000}
                        step={10}
                        value={customW}
                        onChange={(e) => setCustomW(e.target.value)}
                        className="w-full bg-[#0b0f17] border border-[#2d3b55] rounded-md px-2.5 py-1.5 text-xs text-slate-100 font-mono focus:outline-none focus:border-cyan-400"
                      />
                    </div>
                    <div>
                      <label className="block text-[11px] text-slate-400 mb-1">Comprimento Y (mm)</label>
                      <input
                        type="number"
                        min={200}
                        max={6000}
                        step={10}
                        value={customH}
                        onChange={(e) => setCustomH(e.target.value)}
                        className="w-full bg-[#0b0f17] border border-[#2d3b55] rounded-md px-2.5 py-1.5 text-xs text-slate-100 font-mono focus:outline-none focus:border-cyan-400"
                      />
                    </div>
                    <div>
                      <label className="block text-[11px] text-slate-400 mb-1">Nome (opcional)</label>
                      <input
                        type="text"
                        placeholder={`Ex: ${selectedFamily} Cliente`}
                        value={customName}
                        onChange={(e) => setCustomName(e.target.value)}
                        className="w-full bg-[#0b0f17] border border-[#2d3b55] rounded-md px-2.5 py-1.5 text-xs text-slate-100 focus:outline-none focus:border-cyan-400"
                      />
                    </div>
                    <button
                      type="submit"
                      disabled={busyCustom}
                      className="bg-cyan-600 hover:bg-cyan-500 disabled:opacity-50 text-white text-xs font-semibold px-3 py-2 rounded-md transition"
                    >
                      {busyCustom ? 'A aplicar...' : 'Aplicar Medida'}
                    </button>
                  </div>
                </form>
              </div>
            )}
          </div>

          {/* 4. Production Readiness Toggle */}
          <div className="bg-[#161f30] border border-[#263248] rounded-lg p-4 flex items-center justify-between gap-4">
            <div className="flex items-start gap-2.5">
              <ShieldCheck
                size={18}
                className={`mt-0.5 shrink-0 ${productionReady ? 'text-emerald-400' : 'text-amber-400'}`}
              />
              <div>
                <div className="text-xs font-bold text-slate-100">
                  Máquina Pronta para Produção (Arranque Directo sem Só Leitura)
                </div>
                <div className="text-[11px] text-slate-400 mt-0.5">
                  {productionReady
                    ? 'Activa: ao abrir o BladeFlow neste perfil, a máquina arranca pronta a cortar directamente (tal como o TPS Studio).'
                    : technicianMode
                      ? 'Desactivada: arranca em modo Só Leitura até concluires a validação inicial ou activares esta opção.'
                      : 'Desactivada: para protecção inicial arranca em Só Leitura. Um técnico pode activar após confirmar o sentido dos eixos e E-Stop.'}
                </div>
              </div>
            </div>

            <button
              type="button"
              disabled={busyReady}
              onClick={handleToggleReady}
              className={`px-3 py-1.5 rounded-md text-xs font-semibold border transition shrink-0 ${
                productionReady
                  ? 'bg-emerald-500/20 border-emerald-400/60 text-emerald-200 hover:bg-emerald-500/30'
                  : 'bg-[#1a2234] border-[#2d3b55] text-slate-300 hover:text-white'
              }`}
            >
              {busyReady ? 'A guardar...' : productionReady ? 'Em Produção ✓' : 'Marcar Pronta'}
            </button>
          </div>
        </div>

        {/* Footer */}
        <div className="px-5 py-3 bg-[#0e1420] border-t border-[#263248] flex items-center justify-end">
          <button
            type="button"
            onClick={onClose}
            className="bg-[#1a2234] hover:bg-[#243049] border border-[#2d3b55] text-slate-100 text-xs font-semibold px-4 py-1.5 rounded-md transition"
          >
            Concluir
          </button>
        </div>
      </div>
    </div>
  );
};
