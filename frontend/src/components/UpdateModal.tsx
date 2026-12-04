import React from 'react';
import {
  Download,
  RefreshCw,
  ExternalLink,
  X,
  CheckCircle2,
  AlertTriangle,
  WifiOff,
  SkipForward,
} from 'lucide-react';
import type {
  ControllerState,
  UpdateCheckResultDto,
  UpdateProgressDto,
} from '../types/cnc';

interface UpdateModalProps {
  updateInfo: UpdateCheckResultDto | null;
  progress: UpdateProgressDto | null;
  error: string | null;
  checking: boolean;
  installing: boolean;
  runState: ControllerState['runState'] | string;
  onInstall: () => void;
  onSkipVersion: (version: string) => void;
  onCheckAgain: () => void;
  onOpenReleasePage: () => void;
  onClose: () => void;
}

export const UpdateModal: React.FC<UpdateModalProps> = ({
  updateInfo,
  progress,
  error,
  checking,
  installing,
  runState,
  onInstall,
  onSkipVersion,
  onCheckAgain,
  onOpenReleasePage,
  onClose,
}) => {
  const isMachineMoving =
    runState === 'Running' || runState === 'Homing' || runState === 'Paused';

  const hasUpdate = Boolean(updateInfo?.updateAvailable);
  const sizeMb =
    updateInfo && updateInfo.assetSizeBytes > 0
      ? (updateInfo.assetSizeBytes / (1024 * 1024)).toFixed(1)
      : null;

  const publishedDate = updateInfo?.publishedAtUtc
    ? new Date(updateInfo.publishedAtUtc).toLocaleDateString('pt-PT')
    : null;

  return (
    <div className="fixed inset-0 z-50 bg-black/75 backdrop-blur-sm flex items-center justify-center p-4">
      <div className="w-full max-w-lg bg-[#111827] border border-[#2d3b55] rounded-xl shadow-2xl overflow-hidden flex flex-col">
        {/* Header */}
        <div className="px-5 py-4 bg-[#0e1420] border-b border-[#263248] flex items-center justify-between gap-3">
          <div className="flex items-center gap-3">
            <div
              className={`w-9 h-9 rounded-lg flex items-center justify-center border ${
                hasUpdate
                  ? 'bg-cyan-500/15 border-cyan-500/40 text-cyan-400'
                  : 'bg-emerald-500/15 border-emerald-500/40 text-emerald-400'
              }`}
            >
              {hasUpdate ? <Download size={18} /> : <CheckCircle2 size={18} />}
            </div>
            <div>
              <h2 className="text-sm font-bold text-slate-100">
                {hasUpdate ? 'Nova Actualização Disponível' : 'Actualizações do BladeFlow CNC'}
              </h2>
              {updateInfo && (
                <div className="flex items-center gap-2 text-xs text-slate-400 mt-0.5">
                  <span className="font-mono text-slate-300">
                    v{updateInfo.currentVersion} → v{updateInfo.latestVersion || updateInfo.currentVersion}
                  </span>
                  {publishedDate && <span>· {publishedDate}</span>}
                  {sizeMb && <span>· {sizeMb} MB</span>}
                </div>
              )}
            </div>
          </div>

          <button
            onClick={onClose}
            disabled={installing}
            className="p-1.5 rounded-md text-slate-400 hover:text-white hover:bg-[#1e293b] disabled:opacity-40 transition"
            title="Fechar"
          >
            <X size={18} />
          </button>
        </div>

        {/* Body */}
        <div className="p-5 space-y-3.5 text-xs">
          {checking && !updateInfo && (
            <div className="bg-[#1a2234] border border-[#263248] rounded-lg p-4 text-slate-300 text-center">
              A verificar actualizações no GitHub...
            </div>
          )}

          {updateInfo && !hasUpdate && (
            <div className="bg-[#1a2234] border border-[#263248] rounded-lg p-4 flex items-start gap-3">
              {updateInfo.offlineOrError ? (
                <WifiOff size={18} className="text-amber-400 shrink-0 mt-0.5" />
              ) : (
                <CheckCircle2 size={18} className="text-emerald-400 shrink-0 mt-0.5" />
              )}
              <div className="space-y-1">
                <div className="font-semibold text-slate-100">{updateInfo.statusMessage}</div>
                <div className="text-[11px] text-slate-400">
                  Repositório monitorizado: github.com/Xlhoube/BladeFlow-CNC
                </div>
              </div>
            </div>
          )}

          {updateInfo && hasUpdate && (
            <>
              <div className="bg-[#1a2234] border border-[#263248] rounded-lg p-3.5 space-y-2">
                <div className="flex items-center justify-between">
                  <span className="font-bold text-slate-100">
                    {updateInfo.releaseTitle || `BladeFlow CNC v${updateInfo.latestVersion}`}
                  </span>
                  {updateInfo.assetName && (
                    <span className="text-[10px] font-mono text-cyan-300 bg-cyan-500/10 border border-cyan-500/30 px-1.5 py-0.5 rounded">
                      {updateInfo.assetName}
                    </span>
                  )}
                </div>
                <pre className="whitespace-pre-wrap font-sans text-xs text-slate-300 max-h-44 overflow-y-auto leading-relaxed bg-[#0b0f17] border border-[#263248] rounded p-2.5">
                  {updateInfo.releaseNotes || 'Melhorias gerais e correcções de estabilidade.'}
                </pre>
                <div className="text-[11px] text-slate-400">
                  As definições do utilizador e os ficheiros locais `gts.dll` / `MvCameraControl.dll` são preservados.
                </div>
              </div>

              {isMachineMoving && (
                <div className="flex items-center gap-2 bg-red-500/15 border border-red-500/40 text-red-200 rounded-lg px-3 py-2">
                  <AlertTriangle size={15} className="shrink-0 text-red-400" />
                  <span>
                    Não é possível actualizar enquanto a máquina está em movimento ({runState}). Pare o trabalho primeiro.
                  </span>
                </div>
              )}

              {progress && (
                <div className="bg-[#1a2234] border border-[#263248] rounded-lg p-3 space-y-1.5">
                  <div className="flex items-center justify-between text-[11px]">
                    <span className="text-slate-200 font-medium">{progress.message}</span>
                    <span className="font-mono text-cyan-300">{Math.round(progress.percent)}%</span>
                  </div>
                  <div className="w-full h-2 bg-[#0b0f17] rounded-full overflow-hidden border border-[#263248]">
                    <div
                      className="h-full bg-cyan-500 transition-all duration-150"
                      style={{ width: `${Math.min(100, Math.max(0, progress.percent))}%` }}
                    />
                  </div>
                </div>
              )}
            </>
          )}

          {error && (
            <div className="bg-red-500/15 border border-red-500/40 text-red-200 rounded-lg px-3 py-2.5 space-y-2">
              <div>{error}</div>
              <button
                onClick={onOpenReleasePage}
                className="inline-flex items-center gap-1 text-[11px] font-semibold text-cyan-300 hover:underline"
              >
                <ExternalLink size={12} />
                <span>Abrir página de lançamentos no GitHub</span>
              </button>
            </div>
          )}
        </div>

        {/* Footer */}
        <div className="px-5 py-3.5 bg-[#0e1420] border-t border-[#263248] flex flex-wrap items-center justify-between gap-2">
          {hasUpdate ? (
            <>
              <button
                onClick={() => updateInfo && onSkipVersion(updateInfo.latestVersion)}
                disabled={installing}
                className="flex items-center gap-1 text-xs text-slate-400 hover:text-slate-200 disabled:opacity-40 px-2 py-1.5 rounded transition"
              >
                <SkipForward size={13} />
                <span>Ignorar esta versão</span>
              </button>

              <div className="flex items-center gap-2">
                <button
                  onClick={onClose}
                  disabled={installing}
                  className="bg-[#1a2234] hover:bg-[#243049] border border-[#2d3b55] text-slate-200 text-xs font-medium px-3 py-1.5 rounded-md disabled:opacity-40 transition"
                >
                  Mais Tarde
                </button>
                <button
                  onClick={onInstall}
                  disabled={installing || isMachineMoving}
                  className="flex items-center gap-1.5 bg-cyan-600 hover:bg-cyan-500 disabled:opacity-40 text-white text-xs font-semibold px-3.5 py-1.5 rounded-md transition"
                >
                  <Download size={14} />
                  <span>{installing ? 'A instalar...' : 'Actualizar Agora'}</span>
                </button>
              </div>
            </>
          ) : (
            <>
              <button
                onClick={onOpenReleasePage}
                className="flex items-center gap-1 text-xs text-slate-400 hover:text-slate-200 px-2 py-1.5 rounded transition"
              >
                <ExternalLink size={13} />
                <span>Abrir no GitHub</span>
              </button>

              <div className="flex items-center gap-2">
                <button
                  onClick={onCheckAgain}
                  disabled={checking}
                  className="flex items-center gap-1.5 bg-[#1a2234] hover:bg-[#243049] border border-[#2d3b55] text-slate-200 text-xs font-medium px-3 py-1.5 rounded-md disabled:opacity-40 transition"
                >
                  <RefreshCw size={13} className={checking ? 'animate-spin text-cyan-400' : 'text-cyan-400'} />
                  <span>Procurar Novamente</span>
                </button>
                <button
                  onClick={onClose}
                  className="bg-cyan-600 hover:bg-cyan-500 text-white text-xs font-semibold px-3.5 py-1.5 rounded-md transition"
                >
                  Fechar
                </button>
              </div>
            </>
          )}
        </div>
      </div>
    </div>
  );
};
