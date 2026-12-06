import React from 'react';
import {
  FolderOpen,
  FileUp,
  Play,
  Pause,
  Square,
  OctagonAlert,
  RotateCcw,
  ShieldCheck,
  Wind,
  ClipboardCheck,
  Download,
  SlidersHorizontal,
  Wrench,
  Scan,
  Home,
  ArrowUpToLine,
  Crosshair,
  Cpu,
  LocateFixed,
} from 'lucide-react';
import type { ControllerState, MachineProfile } from '../types/cnc';

interface TopBarProps {
  appVersion: string;
  activeProfile: MachineProfile;
  state: ControllerState;
  gtsAvailable: boolean;
  dryRun: boolean;
  technicianMode: boolean;
  commissioningCount: number;
  commissioningTotal: number;
  updateAvailable: boolean;
  latestVersion?: string;
  onOpenMachineLibrary: () => void;
  onToggleTechnicianMode: () => void;
  onImportTpsFolder: () => void;
  onImportFile: () => void;
  onModeChange: (mode: 'Simulation' | 'GtsHardware') => void;
  onToggleDryRun: () => void;
  onLaserPreview: () => void;
  onToggleLaser: (enabled: boolean) => void;
  onSetOriginAtLaser: () => void;
  onGoToOrigin: () => void;
  onHomeAxes: (axes: 'XY' | 'Z' | 'ZA' | 'ALL') => void;
  onOpenCalibration: () => void;
  onOpenSystemParams: () => void;
  onOpenCommissioning: () => void;
  onOpenUpdates: () => void;
  onStartJob: (simulateOnly: boolean) => void;
  onPauseResume: () => void;
  onStop: () => void;
  onEStop: () => void;
  onResetAlarm: () => void;
}

export const TopBar: React.FC<TopBarProps> = ({
  appVersion,
  activeProfile,
  state,
  gtsAvailable,
  dryRun,
  technicianMode,
  commissioningCount,
  commissioningTotal,
  updateAvailable,
  latestVersion,
  onOpenMachineLibrary,
  onToggleTechnicianMode,
  onImportTpsFolder,
  onImportFile,
  onModeChange,
  onToggleDryRun,
  onLaserPreview,
  onToggleLaser,
  onSetOriginAtLaser,
  onGoToOrigin,
  onHomeAxes,
  onOpenCalibration,
  onOpenSystemParams,
  onOpenCommissioning,
  onOpenUpdates,
  onStartJob,
  onPauseResume,
  onStop,
  onEStop,
  onResetAlarm,
}) => {
  const isRunning = state.runState === 'Running';
  const isPaused = state.runState === 'Paused';
  const isHoming = state.runState === 'Homing';
  const isEStop = state.runState === 'EmergencyStop' || state.io.eStopActive;

  const badgeText =
    state.mode === 'Simulation'
      ? 'Simulação'
      : state.monitorOnly
        ? 'GTS Só Leitura'
        : `GTS Activo (${state.speedLimitPercent}%)`;

  const badgeStyle =
    state.mode === 'Simulation'
      ? 'bg-cyan-500/15 text-cyan-300 border-cyan-500/35'
      : state.monitorOnly
        ? 'bg-amber-500/15 text-amber-300 border-amber-500/35'
        : 'bg-emerald-500/15 text-emerald-300 border-emerald-500/35';

  return (
    <header className="h-14 bg-[#111827] border-b border-[#263248] px-3 flex items-center justify-between gap-2 shrink-0">
      {/* Brand + Machine Profile */}
      <div className="flex items-center gap-2">
        <div className="flex items-center gap-2 pr-2 border-r border-[#263248]">
          <img
            src="./bladeflow-icon.png"
            alt="BladeFlow CNC"
            className="w-8 h-8 rounded-lg border border-cyan-500/40 object-cover shadow-sm"
          />
          <div>
            <div className="text-sm font-bold tracking-wide text-slate-100 leading-none">
              BladeFlow <span className="text-cyan-400">CNC</span>
            </div>
            <div className="text-[10px] text-slate-400 mt-0.5">Googoltech GTS · v{appVersion}</div>
          </div>
        </div>

        <div className="flex items-center gap-1.5">
          <button
            onClick={onOpenMachineLibrary}
            title="Seleccionar modelo TPS (X9, S2, CZ) e tamanho de mesa"
            className="flex items-center gap-1.5 bg-[#1a2234] hover:bg-[#243049] border border-[#2d3b55] text-slate-100 text-xs px-2.5 py-1.5 rounded-md transition"
          >
            <SlidersHorizontal size={13} className="text-cyan-400 shrink-0" />
            <span className="font-medium truncate max-w-[205px]">{activeProfile.name}</span>
          </button>
          {technicianMode && (
            <button
              onClick={onImportTpsFolder}
              title="Importar pasta TPSParameters da máquina"
              className="flex items-center gap-1 bg-[#1a2234] hover:bg-[#243049] border border-[#2d3b55] text-slate-200 text-xs px-2 py-1.5 rounded-md transition"
            >
              <FolderOpen size={14} className="text-amber-400" />
              <span>TPS</span>
            </button>
          )}
        </div>

        {/* Mode Selector */}
        <div className="flex items-center bg-[#0b0f17] rounded-md p-0.5 border border-[#263248]">
          <button
            onClick={() => onModeChange('Simulation')}
            className={`px-2 py-1 text-xs rounded transition ${
              state.mode === 'Simulation'
                ? 'bg-cyan-500/20 text-cyan-300 font-semibold border border-cyan-500/40'
                : 'text-slate-400 hover:text-slate-200'
            }`}
          >
            Simulação
          </button>
          <button
            onClick={() => onModeChange('GtsHardware')}
            title={
              gtsAvailable
                ? 'Ligar à placa Googoltech GTS-PCIe'
                : 'gts.dll não detectada neste PC (disponível no PC da máquina CNC)'
            }
            className={`px-2 py-1 text-xs rounded transition flex items-center gap-1 ${
              state.mode === 'GtsHardware'
                ? 'bg-emerald-500/20 text-emerald-300 font-semibold border border-emerald-500/40'
                : 'text-slate-400 hover:text-slate-200'
            }`}
          >
            <ShieldCheck size={12} />
            <span>Máquina Real</span>
          </button>
        </div>

        <span className={`text-[11px] font-semibold px-2 py-1 rounded border ${badgeStyle}`}>
          {badgeText}
        </span>
      </div>

      {/* Job & Safety Controls */}
      <div className="flex items-center gap-1.5">
        <button
          onClick={onImportFile}
          className="flex items-center gap-1.5 bg-[#1a2234] hover:bg-[#243049] border border-[#2d3b55] text-slate-100 text-xs font-medium px-2.5 py-1.5 rounded-md transition"
        >
          <FileUp size={14} className="text-cyan-400" />
          <span>Importar</span>
        </button>

        <button
          onClick={onOpenUpdates}
          title={
            updateAvailable && latestVersion
              ? `Nova versão v${latestVersion} disponível no GitHub`
              : 'Verificar actualizações no GitHub'
          }
          className={`flex items-center gap-1 text-xs font-semibold px-2.5 py-1.5 rounded-md border transition ${
            updateAvailable
              ? 'bg-cyan-500/20 border-cyan-400/70 text-cyan-200 animate-pulse'
              : 'bg-[#1a2234] hover:bg-[#243049] border-[#2d3b55] text-slate-300'
          }`}
        >
          <Download size={13} className="text-cyan-400" />
          <span>{updateAvailable && latestVersion ? `Nova v${latestVersion}` : 'Actualizar'}</span>
        </button>

        {technicianMode && (
          <>
            <button
              onClick={onOpenSystemParams}
              title="Parâmetros de Sistema, Eixos (Pulse Step), AKI e Mapeamento I/O"
              className="flex items-center gap-1 text-xs font-semibold px-2 py-1.5 rounded-md border bg-[#1a2234] hover:bg-[#243049] border-[#2d3b55] text-amber-200 transition"
            >
              <Cpu size={13} className="text-amber-400" />
              <span>Sistema &amp; I/O</span>
            </button>
            <button
              onClick={onOpenCommissioning}
              title="Abrir Assistente de Validação Física Progressiva (8 passos)"
              className={`flex items-center gap-1 text-xs font-semibold px-2.5 py-1.5 rounded-md border transition ${
                commissioningTotal > 0 && commissioningCount === commissioningTotal
                  ? 'bg-emerald-500/20 border-emerald-500/50 text-emerald-300'
                  : 'bg-[#1a2234] hover:bg-[#243049] border-[#2d3b55] text-slate-200'
              }`}
            >
              <ClipboardCheck size={13} className="text-emerald-400" />
              <span>Validação ({commissioningCount}/{commissioningTotal || 8})</span>
            </button>
          </>
        )}

        <button
          onClick={onOpenCalibration}
          title="Abrir Centro de Calibração & Alinhamento (Altura/AKI, Zero Eixo A, Câmara/Cabeças, V-Cut)"
          className="flex items-center gap-1 text-xs font-semibold px-2 py-1.5 rounded-md border bg-[#1a2234] hover:bg-[#243049] border-[#2d3b55] text-cyan-200 transition"
        >
          <Crosshair size={13} className="text-cyan-400" />
          <span>Calibração</span>
        </button>

        <button
          onClick={onToggleTechnicianMode}
          title={
            technicianMode
              ? 'Modo Técnico activo (voltar a Modo Operador)'
              : 'Activar Modo Técnico (afinação, I/O e validação de hardware)'
          }
          className={`flex items-center gap-1 text-xs font-semibold px-2 py-1.5 rounded-md border transition ${
            technicianMode
              ? 'bg-amber-500/20 border-amber-400/60 text-amber-200'
              : 'bg-[#1a2234] hover:bg-[#243049] border-[#2d3b55] text-slate-400 hover:text-slate-200'
          }`}
        >
          <Wrench size={13} />
          <span>{technicianMode ? 'Técnico' : 'Operador'}</span>
        </button>

        <div className="flex items-center bg-[#0b0f17] rounded-md p-0.5 border border-[#263248] gap-0.5">
          <button
            onClick={() => onHomeAxes('XY')}
            disabled={isRunning || isHoming || isEStop}
            title="Reset / Homing dos eixos X e Y (recolhe Z por segurança) · Atalho F7"
            className={`flex items-center gap-1 px-2 py-1 text-xs font-semibold rounded transition disabled:opacity-40 ${
              isHoming
                ? 'bg-cyan-500/20 text-cyan-200 animate-pulse'
                : 'text-cyan-300 hover:bg-[#1a2234]'
            }`}
          >
            <Home size={13} className="text-cyan-400" />
            <span>Reset XY</span>
          </button>
          <button
            onClick={() => onHomeAxes('Z')}
            onContextMenu={(e) => {
              e.preventDefault();
              onHomeAxes('ZA');
            }}
            disabled={isRunning || isHoming || isEStop}
            title="Reset / Homing do eixo Z sem mover X/Y (Botão direito: Reset Z/A)"
            className={`flex items-center gap-1 px-2 py-1 text-xs font-semibold rounded transition disabled:opacity-40 ${
              isHoming
                ? 'bg-amber-500/20 text-amber-200 animate-pulse'
                : 'text-amber-300 hover:bg-[#1a2234]'
            }`}
          >
            <ArrowUpToLine size={13} className="text-amber-400" />
            <span>Reset Z</span>
          </button>
        </div>

        <button
          onClick={onToggleDryRun}
          title="Executar trajectória com Z elevado (+10 mm) e fresa desligada"
          className={`flex items-center gap-1 text-xs font-semibold px-2.5 py-1.5 rounded-md border transition ${
            dryRun
              ? 'bg-amber-500/20 border-amber-400/60 text-amber-300'
              : 'bg-[#1a2234] border-[#2d3b55] text-slate-300 hover:text-white'
          }`}
        >
          <Wind size={13} />
          <span>Corte no Ar</span>
        </button>

        <button
          onClick={onLaserPreview}
          onContextMenu={(e) => {
            e.preventDefault();
            onToggleLaser(!state.io.laserOn);
          }}
          disabled={isRunning || isEStop}
          title="Pré-visualizar área de corte na mesa com o ponteiro laser vermelho (Botão direito: ligar/desligar ponteiro)"
          className={`flex items-center gap-1 text-xs font-semibold px-2.5 py-1.5 rounded-md border transition disabled:opacity-40 ${
            state.laserPreviewActive || state.io.laserOn
              ? 'bg-red-500/25 border-red-400/70 text-red-200 animate-pulse'
              : 'bg-[#1a2234] border-[#2d3b55] text-rose-300 hover:bg-red-500/15 hover:border-red-500/40'
          }`}
        >
          <Scan size={13} />
          <span>{state.laserPreviewActive ? 'Laser Activo...' : 'Preview Laser'}</span>
        </button>

        <button
          onClick={onSetOriginAtLaser}
          onContextMenu={(e) => {
            e.preventDefault();
            onGoToOrigin();
          }}
          disabled={isRunning || isHoming || isEStop}
          title="Definir origem de trabalho no ponto laser (Atalho F10 · Botão direito: ir para origem F8)"
          className="flex items-center gap-1 text-xs font-semibold px-2 py-1.5 rounded-md border bg-[#1a2234] hover:bg-[#243049] border-[#2d3b55] text-cyan-200 transition disabled:opacity-40"
        >
          <LocateFixed size={13} className="text-cyan-400" />
          <span>Origem F10</span>
        </button>

        <button
          onClick={() => onStartJob(true)}
          disabled={isRunning || isEStop}
          className="flex items-center gap-1 bg-cyan-600 hover:bg-cyan-500 disabled:opacity-40 text-white text-xs font-semibold px-2.5 py-1.5 rounded-md transition"
        >
          <Play size={13} />
          <span>Simular</span>
        </button>

        <button
          onClick={() => onStartJob(false)}
          disabled={isRunning || isEStop}
          className="flex items-center gap-1 bg-emerald-600 hover:bg-emerald-500 disabled:opacity-40 text-white text-xs font-semibold px-2.5 py-1.5 rounded-md transition"
        >
          <Play size={13} />
          <span>Cortar</span>
        </button>

        {(isRunning || isPaused) && (
          <>
            <button
              onClick={onPauseResume}
              className="flex items-center gap-1 bg-amber-600 hover:bg-amber-500 text-white text-xs font-semibold px-2 py-1.5 rounded-md transition"
            >
              <Pause size={13} />
              <span>{isPaused ? 'Retomar' : 'Pausar'}</span>
            </button>
            <button
              onClick={onStop}
              className="flex items-center gap-1 bg-slate-700 hover:bg-slate-600 text-white text-xs font-semibold px-2 py-1.5 rounded-md transition"
            >
              <Square size={13} />
              <span>Parar</span>
            </button>
          </>
        )}

        {isEStop ? (
          <button
            onClick={onResetAlarm}
            className="flex items-center gap-1.5 bg-amber-500 hover:bg-amber-400 text-slate-950 text-xs font-bold px-3 py-1.5 rounded-md transition animate-pulse"
          >
            <RotateCcw size={14} />
            <span>Limpar Alarme</span>
          </button>
        ) : (
          <button
            onClick={onEStop}
            className="flex items-center gap-1 bg-red-600 hover:bg-red-500 text-white text-xs font-bold px-3 py-1.5 rounded-md shadow-lg shadow-red-950/50 border border-red-400/50 transition"
          >
            <OctagonAlert size={14} />
            <span>E-STOP</span>
          </button>
        )}
      </div>
    </header>
  );
};
