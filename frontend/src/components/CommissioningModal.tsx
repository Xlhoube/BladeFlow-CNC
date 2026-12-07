import React, { useEffect, useMemo, useRef, useState } from 'react';
import {
  Activity,
  Camera,
  CheckCircle2,
  ClipboardCheck,
  FileDown,
  FolderOpen,
  Lock,
  Play,
  RefreshCw,
  RotateCcw,
  Ruler,
  ShieldAlert,
  ShieldCheck,
  Square,
  Unlock,
  Wind,
  X,
  XCircle,
} from 'lucide-react';
import type {
  AlignmentResultDto,
  CameraFrameDto,
  CommissioningSnapshotDto,
  CommissioningStepDto,
  CommissioningStepRunResultDto,
  CommissioningStepStatus,
  ControllerState,
  DiagnosticExportResultDto,
  MachineProfile,
} from '../types/cnc';
import { bridge } from '../bridge/nativeBridge';
import { resolveProfileVacuumGrid } from '../constants/vacuum';
import { getToolLabel, toolSupportsAki } from '../constants/tools';

interface CommissioningModalProps {
  snapshot: CommissioningSnapshotDto;
  profile: MachineProfile;
  state: ControllerState;
  alignment: AlignmentResultDto | null;
  mvAvailable?: boolean;
  productionReady: boolean;
  mandatoryOnboarding?: boolean;
  exportResult: DiagnosticExportResultDto | null;
  onSetStep: (stepId: string, status: CommissioningStepStatus, note: string) => void | Promise<void>;
  onRunStep: (stepId: string, opts?: Record<string, unknown>) => Promise<CommissioningStepRunResultDto | null>;
  onPickMvDll?: () => Promise<{ cancelled?: boolean; mvAvailable?: boolean; path?: string | null; message?: string; error?: string } | null>;
  onBypassAllForSimulation: () => Promise<void>;
  onUpdateSafetyOptions: (opts: {
    monitorOnly?: boolean;
    speedLimitPercent?: number;
    eStopActiveLow?: boolean;
    collisionActiveLow?: boolean;
    outputsActiveLow?: boolean;
  }) => Promise<void>;
  onSetServo: (enabled: boolean) => Promise<void>;
  onResetAlarm?: () => Promise<void>;
  onJog: (axis: string, deltaMm: number, speedMmPerSec?: number) => Promise<boolean>;
  onStopMotion: () => Promise<void>;
  onHomeAxes: (axes: 'XY' | 'Z' | 'ZA' | 'ALL') => Promise<boolean>;
  onMeasureHeight: (headIndex: number) => Promise<void>;
  onSaveAkiPosition: (akiX: number, akiY: number) => Promise<void>;
  onToggleVacuumMaster: (enabled: boolean) => Promise<void>;
  onToggleVacuumZone: (zoneIndex: number, enabled: boolean) => Promise<void>;
  onToggleBlowback: (enabled: boolean) => Promise<void>;
  onToggleEot: (enabled: boolean) => Promise<void>;
  onToggleLaser: (enabled: boolean) => Promise<void>;
  onSetProductionReady: (ready: boolean) => Promise<void>;
  onReset: () => void | Promise<void>;
  onRefresh: () => void | Promise<void>;
  onExportDiagnostics: () => void | Promise<void>;
  onClose: () => void;
}

const BitStrip: React.FC<{ title: string; mask: number; count?: number; color: 'cyan' | 'emerald' }> = ({
  title,
  mask,
  count = 16,
  color,
}) => (
  <div className="bg-[#0b0f17] border border-[#263248] rounded-md p-2.5 space-y-1.5">
    <div className="flex items-center justify-between text-[11px]">
      <span className="font-semibold text-slate-300">{title}</span>
      <span className="font-mono text-slate-400">0x{mask.toString(16).toUpperCase().padStart(4, '0')}</span>
    </div>
    <div className="grid grid-cols-8 gap-1">
      {Array.from({ length: count }, (_, idx) => {
        const active = (mask & (1 << idx)) !== 0;
        return (
          <div
            key={idx}
            className={`text-center py-0.5 rounded text-[10px] font-mono border ${
              active
                ? color === 'cyan'
                  ? 'bg-cyan-500/25 border-cyan-400 text-cyan-200 font-bold'
                  : 'bg-emerald-500/25 border-emerald-400 text-emerald-200 font-bold'
                : 'bg-[#111827] border-[#1f293d] text-slate-500'
            }`}
          >
            {idx + 1}
          </div>
        );
      })}
    </div>
  </div>
);

export const CommissioningModal: React.FC<CommissioningModalProps> = ({
  snapshot,
  profile,
  state,
  alignment,
  mvAvailable = false,
  productionReady,
  mandatoryOnboarding = false,
  exportResult,
  onSetStep,
  onRunStep,
  onPickMvDll,
  onBypassAllForSimulation,
  onUpdateSafetyOptions,
  onSetServo,
  onResetAlarm,
  onJog,
  onStopMotion,
  onHomeAxes,
  onMeasureHeight,
  onSaveAkiPosition,
  onToggleVacuumMaster,
  onToggleVacuumZone,
  onToggleBlowback,
  onToggleEot,
  onToggleLaser,
  onSetProductionReady,
  onReset,
  onRefresh,
  onExportDiagnostics,
  onClose,
}) => {
  const [notes, setNotes] = useState<Record<string, string>>({});
  const [activeStepIdx, setActiveStepIdx] = useState<number>(() => {
    const firstOpen = snapshot.steps.findIndex((s) => s.status !== 'Passed');
    return firstOpen >= 0 ? firstOpen : 0;
  });
  const [runningStepId, setRunningStepId] = useState<string | null>(null);
  const [pickingMvDll, setPickingMvDll] = useState(false);
  const [mvDllFeedback, setMvDllFeedback] = useState<string | null>(null);
  const [runResults, setRunResults] = useState<Record<string, CommissioningStepRunResultDto>>({});
  const [stepError, setStepError] = useState<string | null>(null);

  // Step 3 live cycle tracking
  const [eStopSeenActive, setEStopSeenActive] = useState(false);
  const [eStopReleased, setEStopReleased] = useState(false);
  const [collisionSeenActive, setCollisionSeenActive] = useState(false);
  const [collisionReleased, setCollisionReleased] = useState(false);
  const [noCollisionBar, setNoCollisionBar] = useState(false);
  const [collisionActiveLowInput, setCollisionActiveLowInput] = useState(true);

  // Step 4 output test tracking
  const [testedOutputs, setTestedOutputs] = useState<string[]>([]);

  // Step 5 jog tracking (every active direction X, Y, Z1..Z3 must pass individually)
  type JogDirKey = 'X-' | 'X+' | 'Y-' | 'Y+' | 'Z-' | 'Z+' | 'Z2-' | 'Z2+' | 'Z3-' | 'Z3+';
  const EMPTY_JOG_DIRS: Record<JogDirKey, boolean> = {
    'X-': false,
    'X+': false,
    'Y-': false,
    'Y+': false,
    'Z-': false,
    'Z+': false,
    'Z2-': false,
    'Z2+': false,
    'Z3-': false,
    'Z3+': false,
  };
  const [jogStepMm, setJogStepMm] = useState<1 | 5 | 10>(5);
  const [testedJogDirs, setTestedJogDirs] = useState<Record<JogDirKey, boolean>>(EMPTY_JOG_DIRS);

  const activeZHeads = useMemo(() => {
    const shortToolName = (headIdx: number) => {
      const c = profile.cutters.find((x) => x.index === headIdx);
      if (!c) return '';
      const raw = getToolLabel(c.currentTool);
      const paren = raw.indexOf('(');
      return (paren > 0 ? raw.slice(0, paren) : raw).trim();
    };
    const hasZ2 =
      profile.cutters.some((c) => c.index === 1) ||
      profile.axes.some((a) => a.index === 4 && a.pulseStep > 0 && a.maxTravel > 0 && a.maxTravel <= 500);
    const hasZ3 =
      profile.cutters.some((c) => c.index === 2) ||
      profile.axes.some((a) => a.index === 6 && a.pulseStep > 0 && a.maxTravel > 0 && a.maxTravel <= 500);

    const heads: Array<{
      headIdx: number;
      jogAxis: 'Z' | 'Z2' | 'Z3';
      keyPrefix: 'Z' | 'Z2' | 'Z3';
      title: string;
      toolShort: string;
    }> = [
      { headIdx: 0, jogAxis: 'Z', keyPrefix: 'Z', title: 'Z1 · T1', toolShort: shortToolName(0) },
    ];
    if (hasZ2) {
      heads.push({ headIdx: 1, jogAxis: 'Z2', keyPrefix: 'Z2', title: 'Z2 · T2', toolShort: shortToolName(1) });
    }
    if (hasZ3) {
      heads.push({ headIdx: 2, jogAxis: 'Z3', keyPrefix: 'Z3', title: 'Z3 · T3', toolShort: shortToolName(2) });
    }
    return heads;
  }, [profile.cutters, profile.axes]);

  // Step 6 AKI position & tested flag
  const akiCompatibleHeads = useMemo(
    () =>
      [0, 1, 2]
        .map((idx) => profile.cutters.find((c) => c.index === idx))
        .filter((c): c is NonNullable<typeof c> => Boolean(c && toolSupportsAki(c.currentTool))),
    [profile.cutters]
  );
  const [akiHeadIdx, setAkiHeadIdx] = useState<number>(() => akiCompatibleHeads[0]?.index ?? -1);
  const [akiTested, setAkiTested] = useState(false);

  useEffect(() => {
    setAkiHeadIdx(akiCompatibleHeads[0]?.index ?? -1);
  }, [profile.id, akiCompatibleHeads]);
  const [akiXInput, setAkiXInput] = useState<string>(() => (profile.autoToolHeightX ?? 0).toFixed(1));
  const [akiYInput, setAkiYInput] = useState<string>(() => (profile.autoToolHeightY ?? 0).toFixed(1));
  const [akiJogStepMm, setAkiJogStepMm] = useState<1 | 10 | 50>(10);
  const [akiSaving, setAkiSaving] = useState(false);
  const [akiSavedMsg, setAkiSavedMsg] = useState<string | null>(null);
  const [busyProdReady, setBusyProdReady] = useState(false);
  const [busyBypassAll, setBusyBypassAll] = useState(false);

  // Step 8 live camera preview test state
  const [camTestBusy, setCamTestBusy] = useState(false);
  const [camTestConnected, setCamTestConnected] = useState(false);
  const [camTestStatus, setCamTestStatus] = useState<string | null>(null);
  const [camPreviewFrame, setCamPreviewFrame] = useState<CameraFrameDto | null>(null);
  const camCanvasRef = useRef<HTMLCanvasElement | null>(null);

  const prevStepStatusRef = useRef<Record<string, CommissioningStepStatus>>({});

  useEffect(() => {
    setTestedJogDirs({ ...EMPTY_JOG_DIRS });
    setAkiTested(false);
    setAkiSavedMsg(null);
    setCamTestConnected(false);
    setCamTestStatus(null);
    setCamPreviewFrame(null);
  }, [snapshot.profileId]);

  useEffect(() => {
    const canvas = camCanvasRef.current;
    if (!canvas || !camPreviewFrame?.grayBase64) return;
    const ctx = canvas.getContext('2d');
    if (!ctx) return;

    const w = canvas.width;
    const h = canvas.height;
    ctx.fillStyle = '#090d14';
    ctx.fillRect(0, 0, w, h);

    const bin = atob(camPreviewFrame.grayBase64);
    const fw = camPreviewFrame.width;
    const fh = camPreviewFrame.height;
    const offscreen = document.createElement('canvas');
    offscreen.width = fw;
    offscreen.height = fh;
    const octx = offscreen.getContext('2d');
    if (octx) {
      const img = octx.createImageData(fw, fh);
      for (let i = 0; i < fw * fh && i < bin.length; i++) {
        const v = bin.charCodeAt(i);
        img.data[i * 4] = v;
        img.data[i * 4 + 1] = v;
        img.data[i * 4 + 2] = v;
        img.data[i * 4 + 3] = 255;
      }
      octx.putImageData(img, 0, 0);
      ctx.drawImage(offscreen, 0, 0, w, h);
    }

    ctx.strokeStyle = 'rgba(6, 182, 212, 0.65)';
    ctx.lineWidth = 1;
    ctx.beginPath();
    ctx.moveTo(w / 2, 0);
    ctx.lineTo(w / 2, h);
    ctx.moveTo(0, h / 2);
    ctx.lineTo(w, h / 2);
    ctx.stroke();
  }, [camPreviewFrame]);

  useEffect(() => {
    setAkiXInput((profile.autoToolHeightX ?? 0).toFixed(1));
    setAkiYInput((profile.autoToolHeightY ?? 0).toFixed(1));
  }, [profile.id, profile.autoToolHeightX, profile.autoToolHeightY]);

  useEffect(() => {
    const next: Record<string, string> = {};
    snapshot.steps.forEach((s) => {
      next[s.id] = s.operatorNote || '';
    });
    setNotes(next);
  }, [snapshot]);

  // Auto-advance to the next step only when the active step transitions to 'Passed'
  useEffect(() => {
    const curStep = snapshot.steps[activeStepIdx];
    const prevMap = prevStepStatusRef.current;
    if (curStep) {
      const prevStatus = prevMap[curStep.id];
      if (prevStatus && prevStatus !== 'Passed' && curStep.status === 'Passed') {
        if (activeStepIdx + 1 < snapshot.steps.length) {
          setActiveStepIdx(activeStepIdx + 1);
          setStepError(null);
        }
      }
    }
    const nextMap: Record<string, CommissioningStepStatus> = {};
    snapshot.steps.forEach((s) => {
      nextMap[s.id] = s.status;
    });
    prevStepStatusRef.current = nextMap;
  }, [snapshot.steps, activeStepIdx]);

  // Track live E-Stop & Collision press -> release transitions when on Step 3
  useEffect(() => {
    if (state.io.eStopActive) {
      setEStopSeenActive(true);
    } else if (eStopSeenActive) {
      setEStopReleased(true);
    }
    if (state.io.collisionTriggered) {
      setCollisionSeenActive(true);
    } else if (collisionSeenActive) {
      setCollisionReleased(true);
    }
  }, [state.io.eStopActive, state.io.collisionTriggered, eStopSeenActive, collisionSeenActive]);

  const vacGrid = useMemo(() => resolveProfileVacuumGrid(profile), [profile]);
  const totalZones = vacGrid.cols * vacGrid.rows;
  const pct =
    snapshot.totalCount > 0
      ? Math.round((snapshot.completedCount / snapshot.totalCount) * 100)
      : 0;

  const isSimulation = state.mode === 'Simulation';
  const canClose = !mandatoryOnboarding || snapshot.readyForProduction;

  const currentStep: CommissioningStepDto | undefined = snapshot.steps[activeStepIdx] ?? snapshot.steps[0];
  const isStepUnlocked = (idx: number) =>
    idx === 0 || snapshot.steps[idx - 1]?.status === 'Passed' || snapshot.steps[idx]?.status === 'Passed';

  const currentUnlocked = currentStep ? isStepUnlocked(activeStepIdx) : false;
  const currentLockedPassed = currentStep?.status === 'Passed';
  const currentRunResult = currentStep ? runResults[currentStep.id] : undefined;

  const execRunStep = async (stepId: string, opts?: Record<string, unknown>) => {
    setRunningStepId(stepId);
    setStepError(null);
    try {
      const res = await onRunStep(stepId, opts);
      if (res) {
        setRunResults((prev) => ({ ...prev, [stepId]: res }));
      }
      return res;
    } catch (err) {
      setStepError(err instanceof Error ? err.message : 'Falha ao executar validação do passo.');
      return null;
    } finally {
      setRunningStepId(null);
    }
  };

  const handlePickMvDll = async () => {
    if (!onPickMvDll) return;
    setPickingMvDll(true);
    setStepError(null);
    setMvDllFeedback(null);
    try {
      const res = await onPickMvDll();
      if (!res || res.cancelled) return;
      if (res.error) {
        setStepError(res.error);
      } else if (res.message) {
        setMvDllFeedback(res.message);
      }
    } catch (err) {
      setStepError(err instanceof Error ? err.message : 'Falha ao localizar MvCameraControl.dll.');
    } finally {
      setPickingMvDll(false);
    }
  };

  const handleTestCameraPreview = async (connectHardwareFirst: boolean) => {
    setCamTestBusy(true);
    setStepError(null);
    try {
      if (connectHardwareFirst || !camTestConnected) {
        const connRes = await bridge.invoke<{
          isHardware?: boolean;
          isConnected?: boolean;
          statusMessage?: string;
        }>('ccd.connect', { hardware: true });
        setCamTestConnected(Boolean(connRes?.isConnected));
        if (connRes?.statusMessage) {
          setCamTestStatus(connRes.statusMessage);
        }
      }

      const frame = await bridge.invoke<CameraFrameDto>('ccd.captureFrame');
      if (frame) {
        setCamPreviewFrame(frame);
        if (frame.statusMessage) setCamTestStatus(frame.statusMessage);
        if (frame.isHardware) setCamTestConnected(true);
      }
    } catch (err) {
      setCamTestConnected(false);
      setStepError(
        err instanceof Error ? err.message : 'Falha ao ligar ou capturar imagem da câmara Hikvision.'
      );
    } finally {
      setCamTestBusy(false);
    }
  };

  const handleMarkStep = async (stepId: string, status: CommissioningStepStatus, noteOverride?: string) => {
    setStepError(null);
    const note = noteOverride ?? notes[stepId] ?? '';
    await onSetStep(stepId, status, note);
  };

  const handleResetAll = async () => {
    setStepError(null);
    setRunResults({});
    setEStopSeenActive(false);
    setEStopReleased(false);
    setCollisionSeenActive(false);
    setCollisionReleased(false);
    setTestedOutputs([]);
    setTestedJogDirs({ ...EMPTY_JOG_DIRS });
    setAkiTested(false);
    setAkiSavedMsg(null);
    setActiveStepIdx(0);
    await onReset();
  };

  const markOutputTested = (tag: string) => {
    setTestedOutputs((prev) => (prev.includes(tag) ? prev : [...prev, tag]));
  };

  return (
    <div
      data-testid="commissioning-wizard"
      className="fixed inset-0 z-50 bg-black/75 backdrop-blur-sm flex items-center justify-center p-4"
    >
      <div className="w-full max-w-5xl h-[90vh] bg-[#111827] border border-[#2d3b55] rounded-xl shadow-2xl flex flex-col overflow-hidden">
        {/* Header */}
        <div className="px-5 py-3.5 bg-[#0e1420] border-b border-[#263248] flex items-center justify-between gap-4">
          <div className="flex items-center gap-3 min-w-0">
            <div className="w-9 h-9 rounded-lg bg-emerald-500/15 border border-emerald-500/40 flex items-center justify-center text-emerald-400 shrink-0">
              <ClipboardCheck size={19} />
            </div>
            <div className="min-w-0">
              <div className="flex items-center gap-2 flex-wrap">
                <h2 className="text-sm font-bold text-slate-100 truncate">
                  Assistente Guiado de Validação Física — {snapshot.profileName}
                </h2>
                <span
                  className={`text-[11px] font-semibold px-2 py-0.5 rounded border ${
                    snapshot.readyForProduction
                      ? 'bg-emerald-500/20 text-emerald-300 border-emerald-500/40'
                      : 'bg-amber-500/15 text-amber-300 border-amber-500/40'
                  }`}
                >
                  {snapshot.readyForProduction ? 'Validação Concluída (8/8)' : 'Em Validação Guiada'}
                </span>
              </div>
              <div className="text-xs text-slate-400 mt-0.5">
                {snapshot.completedCount}/{snapshot.totalCount} passos validados e bloqueados ({pct}%) · Siga cada etapa pela ordem exacta
              </div>
            </div>
          </div>

          <div className="flex items-center gap-2 shrink-0">
            <button
              type="button"
              onClick={() => void onRefresh()}
              className="flex items-center gap-1.5 bg-[#1a2234] hover:bg-[#243049] border border-[#2d3b55] text-slate-200 text-xs font-medium px-2.5 py-1.5 rounded-md transition"
              title="Actualizar leituras da placa e sensores"
            >
              <RefreshCw size={13} className="text-cyan-400" />
              <span className="hidden sm:inline">Actualizar</span>
            </button>
            <button
              type="button"
              onClick={() => void onExportDiagnostics()}
              className="flex items-center gap-1.5 bg-cyan-600 hover:bg-cyan-500 text-white text-xs font-semibold px-2.5 py-1.5 rounded-md transition"
            >
              <FileDown size={13} />
              <span className="hidden sm:inline">Exportar (.md)</span>
            </button>
            <button
              type="button"
              onClick={() => void handleResetAll()}
              className="flex items-center gap-1.5 bg-[#1a2234] hover:bg-red-950/60 border border-[#2d3b55] hover:border-red-500/40 text-slate-300 hover:text-red-200 text-xs font-medium px-2.5 py-1.5 rounded-md transition"
              title="Repor todo o assistente para o Passo 1"
            >
              <RotateCcw size={13} />
              <span className="hidden sm:inline">Repor</span>
            </button>
            {canClose && (
              <button
                type="button"
                data-testid="wizard-close-x"
                onClick={onClose}
                className="p-1.5 rounded-md text-slate-400 hover:text-white hover:bg-[#1e293b] transition"
                title="Fechar"
              >
                <X size={18} />
              </button>
            )}
          </div>
        </div>

        {/* Mandatory Onboarding or Simulation Mode Strip */}
        {((mandatoryOnboarding && !snapshot.readyForProduction) || (isSimulation && !snapshot.readyForProduction)) && (
          <div
            data-testid="wizard-onboarding-banner"
            className={`px-5 py-2.5 border-b flex flex-wrap items-center justify-between gap-2 text-xs ${
              mandatoryOnboarding
                ? 'bg-amber-500/15 border-amber-500/40 text-amber-200'
                : 'bg-cyan-500/10 border-cyan-500/30 text-cyan-200'
            }`}
          >
            <div className="flex items-center gap-2">
              <ShieldAlert size={15} className="shrink-0" />
              <span>
                {mandatoryOnboarding
                  ? 'Novo equipamento adicionado — conclua os 8 passos de validação para desbloquear o estúdio.'
                  : 'Modo Simulação activo — sem placa física GTS ligada, os passos de hardware podem ser ultrapassados.'}
              </span>
            </div>
            {isSimulation && (
              <button
                type="button"
                data-testid="wizard-bypass-all-sim"
                disabled={busyBypassAll}
                onClick={async () => {
                  setBusyBypassAll(true);
                  setStepError(null);
                  try {
                    await onBypassAllForSimulation();
                  } finally {
                    setBusyBypassAll(false);
                  }
                }}
                className="px-3 py-1 rounded-md bg-amber-600 hover:bg-amber-500 text-white font-bold text-[11px] transition shrink-0"
              >
                {busyBypassAll ? 'A ultrapassar...' : 'Ultrapassar Todos os Passos (Modo Simulação)'}
              </button>
            )}
          </div>
        )}

        {/* Overall Progress + Live Telemetry Strip */}
        <div className="px-5 py-2.5 bg-[#141d2e] border-b border-[#263248] space-y-2">
          <div className="w-full h-1.5 bg-[#0b0f17] rounded-full overflow-hidden border border-[#263248]">
            <div
              className="h-full bg-emerald-500 transition-all duration-200"
              style={{ width: `${pct}%` }}
            />
          </div>

          <div className="flex flex-wrap items-center justify-between gap-2 text-[11px] font-mono">
            <div className="flex flex-wrap items-center gap-2">
              <span
                className={`px-2 py-0.5 rounded border ${
                  state.mode === 'GtsHardware'
                    ? 'bg-emerald-500/15 border-emerald-500/40 text-emerald-300'
                    : 'bg-slate-800 border-slate-600 text-slate-300'
                }`}
              >
                Modo: {state.mode === 'GtsHardware' ? 'GTS Real' : 'Simulação'}
              </span>
              <span
                className={`px-2 py-0.5 rounded border ${
                  state.monitorOnly
                    ? 'bg-amber-500/15 border-amber-500/40 text-amber-300'
                    : 'bg-cyan-500/15 border-cyan-500/40 text-cyan-300'
                }`}
              >
                {state.monitorOnly ? 'Só Leitura ON' : `Controlo Activo (${state.speedLimitPercent}%)`}
              </span>
              <span
                className={`px-2 py-0.5 rounded border ${
                  state.servoEnabled
                    ? 'bg-emerald-500/15 border-emerald-500/40 text-emerald-300'
                    : 'bg-slate-800 border-slate-600 text-slate-400'
                }`}
              >
                Servos: {state.servoEnabled ? 'ON' : 'OFF'}
              </span>
              {state.io.eStopActive && (
                <span className="px-2 py-0.5 rounded border bg-red-500/20 border-red-400 text-red-200 font-bold">
                  E-STOP ACTIVO
                </span>
              )}
              {state.io.collisionTriggered && (
                <span className="px-2 py-0.5 rounded border bg-red-500/20 border-red-400 text-red-200 font-bold">
                  ANTICOLISÃO ACTIVA
                </span>
              )}
            </div>
            <div className="text-cyan-300">
              X {state.x.toFixed(1)} · Y {state.y.toFixed(1)} · Z {state.z.toFixed(1)} · A {state.angleDeg.toFixed(0)}°
            </div>
          </div>

          {exportResult && (
            <div
              className={`text-xs px-3 py-1.5 rounded border ${
                exportResult.saved
                  ? 'bg-emerald-500/10 border-emerald-500/35 text-emerald-300'
                  : 'bg-slate-800 border-slate-600 text-slate-300'
              }`}
            >
              <span className="font-semibold">{exportResult.summary}</span>
              {exportResult.path && (
                <span className="ml-2 font-mono text-[11px] text-emerald-200/90">{exportResult.path}</span>
              )}
            </div>
          )}
        </div>

        {/* Main Body: Step Rail + Active Step Panel */}
        <div className="flex-1 flex flex-col md:flex-row min-h-0">
          {/* Left Sequential Rail */}
          <div className="md:w-72 border-b md:border-b-0 md:border-r border-[#263248] bg-[#0e1420] p-3 overflow-y-auto space-y-1.5 shrink-0">
            {snapshot.steps.map((step, idx) => {
              const unlocked = isStepUnlocked(idx);
              const isSelected = idx === activeStepIdx;
              const isPassed = step.status === 'Passed';
              const isFailed = step.status === 'Failed';

              return (
                <button
                  key={step.id}
                  type="button"
                  data-testid={`wizard-nav-${step.id}`}
                  onClick={() => {
                    setActiveStepIdx(idx);
                    setStepError(null);
                  }}
                  className={`w-full text-left px-3 py-2 rounded-lg border transition flex items-center justify-between gap-2 ${
                    isSelected
                      ? 'bg-[#1e2a40] border-cyan-400 text-slate-100 shadow-md'
                      : isPassed
                        ? 'bg-emerald-500/10 border-emerald-500/35 text-emerald-100 hover:brightness-110'
                        : isFailed
                          ? 'bg-red-500/10 border-red-500/40 text-red-100'
                          : unlocked
                            ? 'bg-[#161f30] border-[#2d3b55] text-slate-200 hover:border-cyan-500/50'
                            : 'bg-[#111827]/60 border-[#1f293d] text-slate-500 opacity-75'
                  }`}
                >
                  <div className="min-w-0 flex-1">
                    <div className="flex items-center gap-1.5 text-[11px] font-bold">
                      <span className="font-mono">Passo {step.order}</span>
                      {isPassed && <span className="text-[10px] text-emerald-300">· Bloqueado</span>}
                      {!unlocked && <span className="text-[10px] text-slate-500">· Trancado</span>}
                    </div>
                    <div className="text-xs truncate">{step.title}</div>
                  </div>
                  <span className="shrink-0">
                    {isPassed ? (
                      <Lock size={14} className="text-emerald-400" />
                    ) : isFailed ? (
                      <XCircle size={14} className="text-red-400" />
                    ) : unlocked ? (
                      <Activity size={14} className="text-cyan-400" />
                    ) : (
                      <Lock size={14} className="text-slate-600" />
                    )}
                  </span>
                </button>
              );
            })}
          </div>

          {/* Right Guided Active Step Panel */}
          <div className="flex-1 overflow-y-auto p-5 space-y-4">
            {snapshot.readyForProduction && (
              <div
                data-testid="wizard-complete-banner"
                className="bg-emerald-500/15 border border-emerald-400/60 rounded-xl p-4 flex flex-wrap items-center justify-between gap-3"
              >
                <div className="flex items-center gap-3">
                  <ShieldCheck size={24} className="text-emerald-400 shrink-0" />
                  <div>
                    <div className="text-sm font-bold text-emerald-200">
                      Validação Física Completa (8/8 passos bloqueados)
                    </div>
                    <div className="text-xs text-emerald-100/80">
                      A máquina passou por todas as verificações de segurança e movimento.
                    </div>
                  </div>
                </div>
                <div className="flex flex-wrap items-center gap-2">
                  <button
                    type="button"
                    data-testid="wizard-finish-close"
                    onClick={onClose}
                    className="px-3.5 py-1.5 rounded-md bg-emerald-600 hover:bg-emerald-500 text-white text-xs font-bold transition"
                  >
                    {mandatoryOnboarding
                      ? 'Avançar para Calibração do Equipamento →'
                      : 'Concluir e Entrar no Estúdio'}
                  </button>
                  {!productionReady && !isSimulation && (
                    <button
                      type="button"
                      disabled={busyProdReady}
                      onClick={async () => {
                        setBusyProdReady(true);
                        try {
                          await onSetProductionReady(true);
                        } finally {
                          setBusyProdReady(false);
                        }
                      }}
                      className="px-3 py-1.5 rounded-md bg-cyan-600 hover:bg-cyan-500 text-white text-xs font-bold transition"
                    >
                      {busyProdReady ? 'A guardar...' : 'Marcar Pronta para Produção'}
                    </button>
                  )}
                </div>
              </div>
            )}

            {currentStep && (
              <div
                data-testid={`wizard-step-${currentStep.id}`}
                className="bg-[#1a2234] border border-[#2d3b55] rounded-xl p-5 space-y-4"
              >
                {/* Step Title & Lock Badge */}
                <div className="flex flex-wrap items-start justify-between gap-3">
                  <div className="space-y-1">
                    <div className="flex items-center gap-2 flex-wrap">
                      <span className="text-xs font-mono px-2 py-0.5 rounded bg-[#0b0f17] text-cyan-400 border border-[#2d3b55]">
                        Passo {currentStep.order} de {snapshot.totalCount}
                      </span>
                      <h3 className="text-base font-bold text-slate-100">{currentStep.title}</h3>
                    </div>
                    <p className="text-xs text-slate-300 leading-relaxed">{currentStep.description}</p>
                  </div>

                  <div className="flex items-center gap-2 shrink-0">
                    {currentLockedPassed ? (
                      <span
                        data-testid={`wizard-status-${currentStep.id}`}
                        className="flex items-center gap-1.5 px-2.5 py-1 rounded-md text-xs font-bold bg-emerald-500/20 border border-emerald-400/60 text-emerald-200"
                      >
                        <Lock size={13} />
                        <span>Validado &amp; Bloqueado</span>
                      </span>
                    ) : currentStep.status === 'Failed' ? (
                      <span
                        data-testid={`wizard-status-${currentStep.id}`}
                        className="flex items-center gap-1.5 px-2.5 py-1 rounded-md text-xs font-bold bg-red-500/20 border border-red-400/60 text-red-200"
                      >
                        <XCircle size={13} />
                        <span>Falhou</span>
                      </span>
                    ) : !currentUnlocked ? (
                      <span
                        data-testid={`wizard-status-${currentStep.id}`}
                        className="flex items-center gap-1.5 px-2.5 py-1 rounded-md text-xs font-semibold bg-slate-800 border border-slate-600 text-slate-400"
                      >
                        <Lock size={13} />
                        <span>Trancado (conclua o Passo {currentStep.order - 1})</span>
                      </span>
                    ) : (
                      <span
                        data-testid={`wizard-status-${currentStep.id}`}
                        className="flex items-center gap-1.5 px-2.5 py-1 rounded-md text-xs font-semibold bg-cyan-500/15 border border-cyan-500/40 text-cyan-300"
                      >
                        <Activity size={13} />
                        <span>A aguardar validação</span>
                      </span>
                    )}
                  </div>
                </div>

                {/* Safety Notice */}
                <div className="flex items-center gap-2.5 bg-amber-500/10 border border-amber-500/30 rounded-lg px-3 py-2 text-xs text-amber-200">
                  <ShieldAlert size={15} className="shrink-0 text-amber-400" />
                  <span>{currentStep.safetyNote}</span>
                </div>

                {/* Locked-Step Banner OR Blocked-Step Banner */}
                {!currentUnlocked ? (
                  <div className="bg-[#0e1420] border border-[#263248] rounded-lg p-4 text-xs text-slate-400 flex items-center justify-between gap-3">
                    <span>
                      Para garantir a sequência de segurança, valida primeiro o <strong className="text-slate-200">Passo {currentStep.order - 1}</strong>.
                    </span>
                    <button
                      type="button"
                      onClick={() => setActiveStepIdx(Math.max(0, activeStepIdx - 1))}
                      className="px-3 py-1.5 rounded bg-cyan-600 hover:bg-cyan-500 text-white font-semibold shrink-0"
                    >
                      Ir para o Passo {currentStep.order - 1}
                    </button>
                  </div>
                ) : currentLockedPassed ? (
                  <div className="bg-emerald-500/10 border border-emerald-500/40 rounded-lg p-3.5 space-y-2">
                    <div className="flex items-center justify-between gap-2 flex-wrap">
                      <div className="flex items-center gap-2 text-xs font-bold text-emerald-300">
                        <CheckCircle2 size={15} />
                        <span>Passo validado com sucesso e bloqueado contra alterações acidentais.</span>
                      </div>
                      <button
                        type="button"
                        onClick={() => void handleMarkStep(currentStep.id, 'Pending', notes[currentStep.id] ?? '')}
                        className="flex items-center gap-1 px-2.5 py-1 rounded bg-[#0e1420] hover:bg-[#1f293d] border border-[#2d3b55] text-[11px] text-slate-300"
                      >
                        <Unlock size={12} />
                        <span>Desbloquear para Repetir</span>
                      </button>
                    </div>
                    <div className="text-[11px] text-emerald-100/90 font-mono">
                      Registo: {currentStep.operatorNote || currentStep.autoCheckDetail}
                    </div>
                    {currentStep.id === 'env_dlls' && !mvAvailable && onPickMvDll && (
                      <div className="bg-amber-500/10 border border-amber-500/30 rounded-md p-2.5 flex flex-wrap items-center justify-between gap-2 text-[11px] text-amber-200">
                        <span>
                          <b>Nota CCD (opcional):</b> <code className="text-amber-100">MvCameraControl.dll</code> não foi detectada. A placa GTS está pronta; se esta máquina tiver câmara CCD Hikvision, indica a localização da DLL.
                        </span>
                        <button
                          type="button"
                          data-testid="wizard-pick-mv-dll-passed"
                          disabled={pickingMvDll}
                          onClick={() => void handlePickMvDll()}
                          className="flex items-center gap-1.5 px-2.5 py-1 rounded bg-amber-600/80 hover:bg-amber-500 text-white text-[11px] font-semibold shrink-0"
                        >
                          <FolderOpen size={12} />
                          <span>{pickingMvDll ? 'A abrir...' : 'Localizar MvCameraControl.dll...'}</span>
                        </button>
                      </div>
                    )}
                    {mvDllFeedback && currentStep.id === 'env_dlls' && (
                      <div className="text-[11px] text-cyan-300 font-semibold">{mvDllFeedback}</div>
                    )}
                    {activeStepIdx + 1 < snapshot.steps.length && (
                      <div className="pt-1">
                        <button
                          type="button"
                          onClick={() => setActiveStepIdx(activeStepIdx + 1)}
                          className="px-3 py-1.5 rounded bg-cyan-600 hover:bg-cyan-500 text-white text-xs font-semibold"
                        >
                          Avançar para o Passo {currentStep.order + 1} →
                        </button>
                      </div>
                    )}
                  </div>
                ) : (
                  <div className="space-y-4">
                    {/* Feedback of last active run */}
                    {(stepError || currentRunResult) && (
                      <div
                        data-testid={`wizard-result-${currentStep.id}`}
                        className={`rounded-lg p-3 border text-xs space-y-1.5 ${
                          stepError || currentRunResult?.status === 'Failed'
                            ? 'bg-red-500/10 border-red-500/40 text-red-200'
                            : 'bg-cyan-500/10 border-cyan-500/40 text-cyan-100'
                        }`}
                      >
                        <div className="font-bold">
                          {stepError ?? currentRunResult?.message}
                        </div>
                        {currentRunResult?.checks && currentRunResult.checks.length > 0 && (
                          <ul className="list-disc pl-4 space-y-0.5 text-[11px] font-mono">
                            {currentRunResult.checks.map((chk, ci) => (
                              <li key={ci}>{chk}</li>
                            ))}
                          </ul>
                        )}
                      </div>
                    )}

                    {/* Live GTS Hardware Status Strip for Steps 4-7 */}
                    {(currentStep.id === 'io_outputs' ||
                      currentStep.id === 'servos_jog_10' ||
                      currentStep.id === 'homing_aki' ||
                      currentStep.id === 'dry_run_air') && (
                      <div
                        data-testid="wizard-hw-status-strip"
                        className="bg-[#0b0f17] border border-[#263248] rounded-lg px-3 py-2 flex flex-wrap items-center justify-between gap-2 text-[11px] font-mono"
                      >
                        <div className="flex flex-wrap items-center gap-x-3 gap-y-1">
                          <span>
                            Estado:{' '}
                            <strong
                              className={
                                state.runState === 'Alarm' || state.runState === 'EmergencyStop'
                                  ? 'text-red-400'
                                  : 'text-cyan-300'
                              }
                            >
                              {state.runState}
                            </strong>
                          </span>
                          <span>
                            Só Leitura:{' '}
                            <strong className={state.monitorOnly ? 'text-amber-300' : 'text-emerald-300'}>
                              {state.monitorOnly ? 'SIM' : 'NÃO'}
                            </strong>
                          </span>
                          <span>
                            Servos:{' '}
                            <strong className={state.servoEnabled ? 'text-emerald-300' : 'text-slate-400'}>
                              {state.servoEnabled ? 'ON' : 'OFF'}
                            </strong>
                          </span>
                          <span>
                            E-Stop:{' '}
                            <strong className={state.io.eStopActive ? 'text-red-400' : 'text-emerald-300'}>
                              {state.io.eStopActive ? 'ACTIVO' : 'OK'}
                            </strong>
                          </span>
                          <span>
                            Anticolisão:{' '}
                            <strong className={state.io.collisionTriggered ? 'text-red-400' : 'text-emerald-300'}>
                              {state.io.collisionTriggered ? 'ACTIVA' : 'OK'}
                            </strong>
                          </span>
                          <span>
                            Alarme Eixos:{' '}
                            <strong
                              className={
                                state.io.axisStatusMasks.slice(0, 4).some((s) => (s & 0x02) !== 0)
                                  ? 'text-red-400'
                                  : 'text-emerald-300'
                              }
                            >
                              {state.io.axisStatusMasks.slice(0, 4).some((s) => (s & 0x02) !== 0) ? 'FAULT' : 'OK'}
                            </strong>
                          </span>
                        </div>
                        <div className="flex items-center gap-2">
                          {(state.runState === 'Alarm' || state.runState === 'EmergencyStop') && onResetAlarm && (
                            <button
                              type="button"
                              data-testid="wizard-reset-alarm"
                              onClick={() => void onResetAlarm()}
                              className="px-2.5 py-1 rounded bg-amber-500 hover:bg-amber-400 text-slate-950 font-bold text-[10px] transition"
                            >
                              Limpar Alarme
                            </button>
                          )}
                        </div>
                        <div className="w-full text-[10px] text-slate-400 truncate">
                          Última mensagem: <span className="text-slate-200">{state.statusMessage}</span>
                        </div>
                      </div>
                    )}

                    {/* Step-specific interactive controls */}
                    {currentStep.id === 'env_dlls' && (
                      <div className="bg-[#0e1420] border border-[#263248] rounded-lg p-4 space-y-3">
                        <div className="text-xs text-slate-300">
                          O assistente verifica se o programa corre em 64-bit e confirma <code className="text-cyan-300">gts.dll</code> (obrigatória para a placa GTS). <code className="text-cyan-300">MvCameraControl.dll</code> (Hikvision CCD) é opcional e só é necessária no Passo 8 caso a máquina tenha câmara CCD.
                        </div>
                        <div className="text-[11px] text-slate-400">
                          Estado actual: <span className="text-slate-200">{currentStep.autoCheckDetail}</span>
                        </div>
                        {mvDllFeedback && (
                          <div className="text-[11px] text-emerald-300 font-semibold">{mvDllFeedback}</div>
                        )}
                        <div className="flex flex-wrap items-center gap-2">
                          <button
                            type="button"
                            data-testid="wizard-run-env_dlls"
                            disabled={runningStepId === 'env_dlls'}
                            onClick={() => void execRunStep('env_dlls')}
                            className="flex items-center gap-2 px-4 py-2 rounded-lg bg-emerald-600 hover:bg-emerald-500 text-white text-xs font-bold transition"
                          >
                            <Play size={14} />
                            <span>
                              {runningStepId === 'env_dlls'
                                ? 'A verificar bibliotecas...'
                                : currentStep.status === 'Failed'
                                  ? 'Tentar Novamente — Procurar Bibliotecas'
                                  : 'Validar Passo 1 — Procurar Bibliotecas'}
                            </span>
                          </button>

                          {!mvAvailable && onPickMvDll && (
                            <button
                              type="button"
                              data-testid="wizard-pick-mv-dll"
                              disabled={pickingMvDll || runningStepId === 'env_dlls'}
                              onClick={() => void handlePickMvDll()}
                              className="flex items-center gap-1.5 px-3 py-2 rounded-lg bg-[#161f30] hover:bg-[#243049] border border-amber-500/40 text-amber-200 text-xs font-semibold transition"
                            >
                              <FolderOpen size={13} />
                              <span>{pickingMvDll ? 'A abrir...' : 'Localizar MvCameraControl.dll...'}</span>
                            </button>
                          )}

                          {isSimulation && (
                            <button
                              type="button"
                              data-testid="wizard-sim-bypass-env_dlls"
                              disabled={runningStepId === 'env_dlls'}
                              onClick={() => void execRunStep('env_dlls', { bypassSimulation: true })}
                              className="px-3 py-2 rounded-lg bg-[#161f30] hover:bg-[#243049] border border-cyan-500/40 text-cyan-200 text-xs font-semibold transition"
                            >
                              Ultrapassar em Simulação (Passo 1)
                            </button>
                          )}
                        </div>
                      </div>
                    )}

                    {currentStep.id === 'gts_readonly' && (
                      <div className="bg-[#0e1420] border border-[#263248] rounded-lg p-4 space-y-3">
                        <div className="text-xs text-slate-300">
                          Este passo força <strong className="text-amber-300">Só Leitura ON</strong>, desliga os servos, liga à placa real Googoltech GTS e lê as posições e entradas digitais.
                        </div>
                        <BitStrip title="Entradas Digitais (DI 1..16)" mask={state.io.rawDiMask} color="cyan" />
                        <div className="grid grid-cols-2 sm:grid-cols-4 gap-2 text-[11px] font-mono bg-[#0b0f17] border border-[#263248] rounded p-2 text-slate-300">
                          <span>Lim+: 0x{state.io.limitPosMask.toString(16).toUpperCase().padStart(2, '0')}</span>
                          <span>Lim-: 0x{state.io.limitNegMask.toString(16).toUpperCase().padStart(2, '0')}</span>
                          <span>Home: 0x{state.io.homeMask.toString(16).toUpperCase().padStart(2, '0')}</span>
                          <span>Alarme: 0x{state.io.alarmMask.toString(16).toUpperCase().padStart(2, '0')}</span>
                        </div>
                        <div className="flex flex-wrap items-center gap-2">
                          <button
                            type="button"
                            data-testid="wizard-run-gts_readonly"
                            disabled={runningStepId === 'gts_readonly'}
                            onClick={() => void execRunStep('gts_readonly')}
                            className="flex items-center gap-2 px-4 py-2 rounded-lg bg-emerald-600 hover:bg-emerald-500 text-white text-xs font-bold transition"
                          >
                            <Play size={14} />
                            <span>
                              {runningStepId === 'gts_readonly'
                                ? 'A ligar à placa GTS...'
                                : 'Activar Modo Real (Só Leitura) e Verificar Sinais'}
                            </span>
                          </button>
                          {isSimulation && (
                            <button
                              type="button"
                              data-testid="wizard-sim-bypass-gts_readonly"
                              disabled={runningStepId === 'gts_readonly'}
                              onClick={() => void execRunStep('gts_readonly', { bypassSimulation: true })}
                              className="px-3 py-2 rounded-lg bg-[#161f30] hover:bg-[#243049] border border-cyan-500/40 text-cyan-200 text-xs font-semibold transition"
                            >
                              Ultrapassar em Simulação (Sem Placa GTS)
                            </button>
                          )}
                        </div>
                      </div>
                    )}

                    {currentStep.id === 'safety_inputs' && (
                      <div className="bg-[#0e1420] border border-[#263248] rounded-lg p-4 space-y-3">
                        <div className="grid grid-cols-1 sm:grid-cols-2 gap-3">
                          <div className="bg-[#161f30] border border-[#2d3b55] rounded-lg p-3 space-y-2">
                            <div className="flex items-center justify-between">
                              <span className="text-xs font-bold text-slate-100">1. Botão E-Stop Físico</span>
                              <span
                                className={`text-[10px] font-bold px-2 py-0.5 rounded ${
                                  state.io.eStopActive
                                    ? 'bg-red-500/20 text-red-300'
                                    : eStopReleased
                                      ? 'bg-emerald-500/20 text-emerald-300'
                                      : 'bg-slate-800 text-slate-400'
                                }`}
                              >
                                {state.io.eStopActive
                                  ? 'PREMIDO AGORA'
                                  : eStopReleased
                                    ? 'Ciclo OK ✓'
                                    : 'Por testar'}
                              </span>
                            </div>
                            <div className="text-[11px] text-slate-400 space-y-0.5">
                              <div>• Premir botão físico: {eStopSeenActive ? 'Detectado ✓' : 'A aguardar...'}</div>
                              <div>• Soltar / rearme: {eStopReleased ? 'Detectado ✓' : 'A aguardar...'}</div>
                            </div>
                            <label className="flex items-center gap-2 text-[11px] text-slate-300 pt-1 cursor-pointer">
                              <input
                                type="checkbox"
                                checked={state.eStopActiveLow}
                                onChange={(e) => void onUpdateSafetyOptions({ eStopActiveLow: e.target.checked })}
                                className="accent-cyan-400"
                              />
                              <span>E-Stop Active-Low (NC)</span>
                            </label>
                          </div>

                          <div className="bg-[#161f30] border border-[#2d3b55] rounded-lg p-3 space-y-2">
                            <div className="flex items-center justify-between">
                              <span className="text-xs font-bold text-slate-100">2. Barra Anticolisão</span>
                              <span
                                className={`text-[10px] font-bold px-2 py-0.5 rounded ${
                                  noCollisionBar
                                    ? 'bg-slate-700 text-slate-200'
                                    : state.io.collisionTriggered
                                      ? 'bg-red-500/20 text-red-300'
                                      : collisionReleased
                                        ? 'bg-emerald-500/20 text-emerald-300'
                                        : 'bg-slate-800 text-slate-400'
                                }`}
                              >
                                {noCollisionBar
                                  ? 'Dispensado'
                                  : state.io.collisionTriggered
                                    ? 'ACCIONADA AGORA'
                                    : collisionReleased
                                      ? 'Ciclo OK ✓'
                                      : 'Por testar'}
                              </span>
                            </div>
                            {!noCollisionBar && (
                              <div className="text-[11px] text-slate-400 space-y-0.5">
                                <div>• Accionar barra: {collisionSeenActive ? 'Detectado ✓' : 'A aguardar...'}</div>
                                <div>• Soltar barra: {collisionReleased ? 'Detectado ✓' : 'A aguardar...'}</div>
                              </div>
                            )}
                            <label className="flex items-center gap-2 text-[11px] text-slate-300 cursor-pointer">
                              <input
                                type="checkbox"
                                checked={collisionActiveLowInput}
                                onChange={(e) => {
                                  const next = e.target.checked;
                                  setCollisionActiveLowInput(next);
                                  void onUpdateSafetyOptions({ collisionActiveLow: next });
                                }}
                                className="accent-cyan-400"
                              />
                              <span>Anticolisão Active-Low</span>
                            </label>
                            <label className="flex items-center gap-2 text-[11px] text-slate-400 cursor-pointer">
                              <input
                                type="checkbox"
                                checked={noCollisionBar}
                                onChange={(e) => setNoCollisionBar(e.target.checked)}
                                className="accent-cyan-400"
                              />
                              <span>Máquina sem barra anticolisão física</span>
                            </label>
                          </div>
                        </div>

                        <BitStrip title="Monitor ao Vivo DI 1..16 (carrega no E-Stop para ver o bit mudar)" mask={state.io.rawDiMask} color="cyan" />

                        <div className="flex flex-wrap items-center gap-2">
                          <button
                            type="button"
                            disabled={state.io.eStopActive || state.io.collisionTriggered}
                            onClick={() =>
                              void handleMarkStep(
                                'safety_inputs',
                                'Passed',
                                `E-Stop/Anticolisão validados (EStopNC=${state.eStopActiveLow}, EStopCiclo=${eStopReleased})`
                              )
                            }
                            className="flex items-center gap-1.5 px-4 py-2 rounded-lg bg-emerald-600 hover:bg-emerald-500 disabled:opacity-45 text-white text-xs font-bold transition"
                          >
                            <CheckCircle2 size={14} />
                            <span>Confirmar E-Stop OK e Bloquear Passo 3</span>
                          </button>
                          <button
                            type="button"
                            onClick={() => void handleMarkStep('safety_inputs', 'Failed', notes['safety_inputs'] || 'Falha no teste de E-Stop/Anticolisão')}
                            className="flex items-center gap-1.5 px-3 py-2 rounded-lg bg-red-600/80 hover:bg-red-500 text-white text-xs font-semibold transition"
                          >
                            <XCircle size={14} />
                            <span>Marcar Falha</span>
                          </button>
                        </div>
                      </div>
                    )}

                    {currentStep.id === 'io_outputs' && (
                      <div className="bg-[#0e1420] border border-[#263248] rounded-lg p-4 space-y-3">
                        {state.monitorOnly && (
                          <div className="bg-amber-500/15 border border-amber-500/40 rounded-lg p-3 flex flex-wrap items-center justify-between gap-2 text-xs text-amber-200">
                            <span>
                              O modo <b>Só Leitura</b> do Passo 2 bloqueia as saídas digitais. Desbloqueia as saídas I/O (os servos continuam desligados em segurança).
                            </span>
                            <button
                              type="button"
                              data-testid="wizard-unlock-io_outputs"
                              disabled={runningStepId === 'io_outputs'}
                              onClick={() => void execRunStep('io_outputs')}
                              className="flex items-center gap-1.5 px-3 py-1.5 rounded bg-amber-500 hover:bg-amber-400 text-slate-950 font-bold text-xs shrink-0 transition"
                            >
                              <Unlock size={13} />
                              <span>
                                {runningStepId === 'io_outputs'
                                  ? 'A desbloquear...'
                                  : '1. Desbloquear Saídas I/O (Servos OFF)'}
                              </span>
                            </button>
                          </div>
                        )}

                        <div className="flex flex-wrap items-center justify-between gap-2">
                          <span className="text-xs text-slate-300">
                            Testa manualmente as saídas digitais com os servos desligados:
                          </span>
                          <label className="flex items-center gap-2 text-[11px] text-slate-300 cursor-pointer">
                            <input
                              type="checkbox"
                              checked={state.outputsActiveLow}
                              onChange={(e) => void onUpdateSafetyOptions({ outputsActiveLow: e.target.checked })}
                              className="accent-cyan-400"
                            />
                            <span>Saídas ACC2 Active-Low</span>
                          </label>
                        </div>

                        <div className="flex flex-wrap gap-2">
                          <button
                            type="button"
                            disabled={state.monitorOnly}
                            onClick={async () => {
                              markOutputTested('Vácuo');
                              await onToggleVacuumMaster(!state.io.vacuumMasterOn);
                            }}
                            className={`flex items-center gap-1.5 px-3 py-1.5 rounded border text-xs font-semibold disabled:opacity-45 ${
                              state.io.vacuumMasterOn
                                ? 'bg-emerald-600/30 border-emerald-400 text-emerald-200'
                                : 'bg-[#161f30] border-[#2d3b55] text-slate-200'
                            }`}
                          >
                            <Wind size={13} />
                            <span>
                              Vácuo Principal (DO {profile.ports.vacuumPumpPort}):{' '}
                              {state.io.vacuumMasterOn ? 'ON' : 'OFF'}
                            </span>
                          </button>
                          <button
                            type="button"
                            disabled={state.monitorOnly || (profile.ports.blowbackPort ?? 0) <= 0}
                            onClick={async () => {
                              markOutputTested('Blowback');
                              await onToggleBlowback(!state.io.blowbackOn);
                            }}
                            className={`px-3 py-1.5 rounded border text-xs font-semibold disabled:opacity-45 ${
                              state.io.blowbackOn
                                ? 'bg-cyan-600/30 border-cyan-400 text-cyan-200'
                                : 'bg-[#161f30] border-[#2d3b55] text-slate-200'
                            }`}
                          >
                            Sopro (DO {profile.ports.blowbackPort ?? 0}):{' '}
                            {state.io.blowbackOn ? 'ON' : 'OFF'}
                          </button>
                          <button
                            type="button"
                            data-testid="wizard-test-eot"
                            disabled={state.monitorOnly || (profile.ports.eotPort ?? 0) <= 0}
                            title="Liga/desliga a oscilação da faca eléctrica (EOT) — manter mãos afastadas da cabeça"
                            onClick={async () => {
                              markOutputTested('EOT');
                              await onToggleEot(!state.io.eotOn);
                            }}
                            className={`px-3 py-1.5 rounded border text-xs font-semibold disabled:opacity-45 ${
                              state.io.eotOn
                                ? 'bg-amber-600/35 border-amber-400 text-amber-200'
                                : 'bg-[#161f30] border-[#2d3b55] text-slate-200'
                            }`}
                          >
                            Faca EOT (DO {profile.ports.eotPort ?? 0}):{' '}
                            {state.io.eotOn ? 'ON' : 'OFF'}
                          </button>
                          {(profile.ports.laserPort ?? 0) > 0 && (
                            <button
                              type="button"
                              disabled={state.monitorOnly}
                              onClick={async () => {
                                markOutputTested('Laser');
                                await onToggleLaser(!state.io.laserOn);
                              }}
                              className={`px-3 py-1.5 rounded border text-xs font-semibold disabled:opacity-45 ${
                                state.io.laserOn
                                  ? 'bg-red-600/30 border-red-400 text-red-200'
                                  : 'bg-[#161f30] border-[#2d3b55] text-slate-200'
                              }`}
                            >
                              Laser (DO {profile.ports.laserPort ?? 0}):{' '}
                              {state.io.laserOn ? 'ON' : 'OFF'}
                            </button>
                          )}
                        </div>

                        <div className="space-y-1.5">
                          {(() => {
                            const usesExt = Boolean(profile.ports.vacuumZonesUseExtIo);
                            const extMod = profile.ports.vacuumExtModuleIndex ?? 0;
                            const zonePorts = profile.ports.vacuumZonePorts ?? [];
                            const reservedPairs: Array<{ port: number; label: string }> = [
                              { port: profile.ports.vacuumPumpPort, label: 'Bomba Vácuo' },
                              { port: profile.ports.dualVacuumPumpPort ?? 0, label: 'Bomba Vácuo 2' },
                              { port: profile.ports.spindlePort, label: 'Fresa' },
                              { port: profile.ports.eotPort ?? 0, label: 'Faca EOT' },
                              { port: profile.ports.penPort, label: 'Caneta' },
                              { port: profile.ports.tapeCutPort, label: 'Cortador Fita' },
                              { port: profile.ports.vCutPort ?? 0, label: 'V-Cut' },
                              { port: profile.ports.laserPort ?? 0, label: 'Laser' },
                              { port: profile.ports.blowbackPort ?? 0, label: 'Sopro' },
                              { port: profile.ports.dustCoverPort ?? 0, label: 'Copa Aspirador' },
                              { port: profile.ports.dustVacuumPort ?? 0, label: 'Aspirador' },
                              { port: profile.ports.potPort ?? 0, label: 'POT' },
                            ];
                            const conflicts = !usesExt
                              ? zonePorts
                                  .map((zp, idx) => {
                                    const hit = reservedPairs.find((r) => r.port > 0 && r.port === zp);
                                    return hit ? `Z${idx + 1}→DO ${zp} (${hit.label})` : null;
                                  })
                                  .filter((x): x is string => Boolean(x))
                              : [];

                            const isRedError =
                              (usesExt && state.mode === 'GtsHardware' && !state.io.extMdlOpened) ||
                              conflicts.length > 0;
                            const isAmberWarn =
                              !isRedError &&
                              usesExt &&
                              state.mode !== 'GtsHardware' &&
                              !state.io.extMdlConfigFound;

                            const boxStyle = isRedError
                              ? 'bg-red-500/15 border-red-500/50 text-red-200'
                              : isAmberWarn
                                ? 'bg-amber-500/15 border-amber-500/45 text-amber-200'
                                : 'bg-emerald-500/10 border-emerald-500/35 text-emerald-200';

                            let diagText = '';
                            if (usesExt) {
                              if (state.mode === 'GtsHardware' && !state.io.extMdlOpened) {
                                diagText = `Alerta ExtMdl: zonas configuradas para Placa de Expansão (Módulo ${extMod}), mas tps_extmdl.cfg não está aberto (${state.io.extMdlStatusDetail || 'ausente'}). As zonas ficam bloqueadas por segurança sem tocar na placa principal.`;
                              } else if (state.mode !== 'GtsHardware' && !state.io.extMdlConfigFound) {
                                diagText = `Aviso ExtMdl: zonas configuradas para Placa de Expansão (Módulo ${extMod}), mas tps_extmdl.cfg está ausente na pasta da máquina. Reimporta a pasta TPSParameters completa antes de ligar a placa GTS.`;
                              } else {
                                const polText = (state.io.extMdlActiveLow ?? true) ? 'Active-Low (0xFFFF)' : 'Active-High';
                                diagText = `Destino das zonas de vácuo: ExtMdl Módulo ${extMod} (${state.io.extMdlStatusDetail || 'tps_extmdl.cfg OK'} · ${polText} · ${totalZones} zonas · Sem conflitos com placa principal).`;
                              }
                            } else if (conflicts.length > 0) {
                              diagText = `Conflito detectado na Placa Principal: ${conflicts.join(', ')}. O BladeFlow bloqueia essas zonas automaticamente — activa "Placa de Expansão (ExtMdl)" em Parâmetros de Sistema → I/O se esta máquina tiver módulo de expansão.`;
                            } else {
                              const portList = zonePorts.slice(0, totalZones).map((p) => `DO ${p}`).join(', ') || 'DO padrão';
                              diagText = `Destino das zonas de vácuo: Placa Principal GTS (${portList} · Sem conflitos com bomba, laser, fresa ou copa).`;
                            }

                            return (
                              <div
                                data-testid="wizard-io-vacuum-diag"
                                className={`rounded-md border px-3 py-2 text-[11px] leading-relaxed ${boxStyle}`}
                              >
                                {diagText}
                              </div>
                            );
                          })()}
                          <div className="text-[11px] font-semibold text-slate-300">
                            Zonas de Vácuo ({totalZones} {totalZones === 1 ? 'zona' : 'zonas'} · grelha {vacGrid.cols}×{vacGrid.rows})
                          </div>
                          <div className="flex flex-wrap gap-1.5">
                            {Array.from({ length: totalZones }, (_, zIdx) => {
                              const on = Boolean(state.io.vacuumZonesOn[zIdx]);
                              const rawPort = (profile.ports.vacuumZonePorts ?? [])[zIdx] ?? 0;
                              const usesExt = Boolean(profile.ports.vacuumZonesUseExtIo) || rawPort > 16;
                              const extMod =
                                (profile.ports.vacuumExtModuleIndex ?? 0) +
                                (rawPort > 0 ? Math.floor((rawPort - 1) / 16) : 0);
                              const extBit = rawPort > 0 ? ((rawPort - 1) % 16) + 1 : 0;
                              const portLabel =
                                rawPort > 0
                                  ? usesExt
                                    ? ` (Ext${extMod}·${extBit})`
                                    : ` (DO ${rawPort})`
                                  : '';
                              return (
                                <button
                                  key={zIdx}
                                  type="button"
                                  data-testid={`wizard-vacuum-zone-${zIdx + 1}`}
                                  onClick={async () => {
                                    markOutputTested(`Z${zIdx + 1}`);
                                    await onToggleVacuumZone(zIdx, !on);
                                  }}
                                  className={`px-2 py-1 rounded border text-[11px] font-mono ${
                                    on
                                      ? 'bg-emerald-500/25 border-emerald-400 text-emerald-200'
                                      : 'bg-[#111827] border-[#263248] text-slate-400'
                                  }`}
                                >
                                  Z{zIdx + 1}{portLabel}: {on ? 'ON' : 'OFF'}
                                </button>
                              );
                            })}
                          </div>
                        </div>

                        <BitStrip title="Saídas Digitais (DO 1..16)" mask={state.io.rawDoMask} color="emerald" />

                        <div className="flex flex-wrap items-center gap-2">
                          <button
                            type="button"
                            onClick={async () => {
                              await onToggleVacuumMaster(false);
                              await onToggleBlowback(false);
                              await onToggleLaser(false);
                              await handleMarkStep(
                                'io_outputs',
                                'Passed',
                                `Saídas validadas (ActiveLow=${state.outputsActiveLow}; testado: ${testedOutputs.join(', ') || 'DO'})`
                              );
                            }}
                            className="flex items-center gap-1.5 px-4 py-2 rounded-lg bg-emerald-600 hover:bg-emerald-500 text-white text-xs font-bold transition"
                          >
                            <CheckCircle2 size={14} />
                            <span>Desligar Saídas e Bloquear Passo 4</span>
                          </button>
                          <button
                            type="button"
                            onClick={() => void handleMarkStep('io_outputs', 'Failed', notes['io_outputs'] || 'Falha numa saída I/O')}
                            className="flex items-center gap-1.5 px-3 py-2 rounded-lg bg-red-600/80 hover:bg-red-500 text-white text-xs font-semibold transition"
                          >
                            <XCircle size={14} />
                            <span>Marcar Falha</span>
                          </button>
                        </div>
                      </div>
                    )}

                    {currentStep.id === 'servos_jog_10' && (() => {
                      const servosArmed = state.servoEnabled && !state.monitorOnly;
                      const axisCards: Array<{
                        jogAxis: 'X' | 'Y' | 'Z' | 'Z2' | 'Z3';
                        keyPrefix: 'X' | 'Y' | 'Z' | 'Z2' | 'Z3';
                        title: string;
                        sub: string;
                      }> = [
                        { jogAxis: 'X', keyPrefix: 'X', title: 'Eixo X', sub: `${state.x.toFixed(1)} mm` },
                        { jogAxis: 'Y', keyPrefix: 'Y', title: 'Eixo Y', sub: `${state.y.toFixed(1)} mm` },
                        ...activeZHeads.map((h) => ({
                          jogAxis: h.jogAxis,
                          keyPrefix: h.keyPrefix,
                          title: h.title,
                          sub: `${h.toolShort ? `${h.toolShort} · ` : ''}${(h.headIdx === 0 ? state.z : h.headIdx === 1 ? (state.z2 ?? 0) : (state.z3 ?? 0)).toFixed(1)} mm`,
                        })),
                      ];
                      const requiredJogKeys = axisCards.flatMap(
                        (c) => [`${c.keyPrefix}-`, `${c.keyPrefix}+`] as JogDirKey[]
                      );
                      const allJogDirsTested = requiredJogKeys.every((k) => testedJogDirs[k]);
                      const handleTestJog = async (
                        jogAxis: 'X' | 'Y' | 'Z' | 'Z2' | 'Z3',
                        keyPrefix: 'X' | 'Y' | 'Z' | 'Z2' | 'Z3',
                        sign: -1 | 1
                      ) => {
                        const dirKey = `${keyPrefix}${sign > 0 ? '+' : '-'}` as JogDirKey;
                        setStepError(null);
                        try {
                          const ok = await onJog(jogAxis, sign * jogStepMm, 15);
                          if (ok) {
                            setTestedJogDirs((prev) => ({ ...prev, [dirKey]: true }));
                          } else {
                            setStepError(
                              state.statusMessage ||
                                `A placa GTS não executou o movimento ${dirKey} — verifica alarmes, limites e servos.`
                            );
                          }
                        } catch (err) {
                          setStepError(err instanceof Error ? err.message : `Falha ao mover ${dirKey}.`);
                        }
                      };
                      return (
                        <div className="bg-[#0e1420] border border-[#263248] rounded-lg p-4 space-y-3">
                          <div className="flex flex-wrap items-center justify-between gap-2">
                            <button
                              type="button"
                              data-testid="wizard-run-servos_jog_10"
                              disabled={runningStepId === 'servos_jog_10'}
                              onClick={() => void execRunStep('servos_jog_10')}
                              className={`flex items-center gap-1.5 px-3.5 py-2 rounded-lg text-xs font-bold transition border ${
                                servosArmed
                                  ? 'bg-emerald-600/25 border-emerald-400 text-emerald-200'
                                  : 'bg-cyan-600 hover:bg-cyan-500 border-transparent text-white'
                              }`}
                            >
                              {servosArmed ? <CheckCircle2 size={14} /> : <Play size={14} />}
                              <span>{servosArmed ? '✓ Servos Activos (10%)' : '1. Activar Servos c/ Limite 10%'}</span>
                            </button>

                            <button
                              type="button"
                              onClick={async () => {
                                await onStopMotion();
                                await onSetServo(false);
                              }}
                              className="flex items-center gap-1.5 px-3.5 py-2 rounded-lg bg-red-600 hover:bg-red-500 text-white text-xs font-bold transition"
                            >
                              <Square size={14} />
                              <span>PARAR / DESLIGAR SERVOS</span>
                            </button>
                          </div>

                          <div className="flex items-center gap-2 text-xs">
                            <span className="text-slate-400">Passo de Jog:</span>
                            {([1, 5, 10] as const).map((mm) => (
                              <button
                                key={mm}
                                type="button"
                                onClick={() => setJogStepMm(mm)}
                                className={`px-2.5 py-1 rounded border font-mono ${
                                  jogStepMm === mm
                                    ? 'bg-cyan-600/30 border-cyan-400 text-cyan-200 font-bold'
                                    : 'bg-[#161f30] border-[#2d3b55] text-slate-300'
                                }`}
                              >
                                {mm} mm
                              </button>
                            ))}
                          </div>

                          <div
                            className={`grid gap-2 ${
                              axisCards.length > 3
                                ? 'grid-cols-2 sm:grid-cols-3 lg:grid-cols-5'
                                : 'grid-cols-3 max-w-md'
                            }`}
                          >
                            {axisCards.map((card) => {
                              const negKey = `${card.keyPrefix}-` as JogDirKey;
                              const posKey = `${card.keyPrefix}+` as JogDirKey;
                              const negOk = testedJogDirs[negKey];
                              const posOk = testedJogDirs[posKey];
                              const axisDoneCount = (negOk ? 1 : 0) + (posOk ? 1 : 0);
                              return (
                                <div key={card.keyPrefix} className="bg-[#161f30] border border-[#2d3b55] rounded p-2 space-y-1.5">
                                  <div className="flex items-center justify-between text-[11px] font-bold gap-1">
                                    <span className="text-slate-200 truncate">{card.title}</span>
                                    <span
                                      className={`shrink-0 ${
                                        axisDoneCount === 2
                                          ? 'text-emerald-400'
                                          : axisDoneCount === 1
                                            ? 'text-amber-300'
                                            : 'text-slate-500'
                                      }`}
                                    >
                                      {axisDoneCount === 2 ? 'OK ✓' : `${axisDoneCount}/2`}
                                    </span>
                                  </div>
                                  <div className="text-[10px] font-mono text-slate-400 truncate" title={card.sub}>
                                    {card.sub}
                                  </div>
                                  <div className="grid grid-cols-2 gap-1">
                                    <button
                                      type="button"
                                      data-testid={`wizard-jog-${negKey}`}
                                      disabled={!servosArmed}
                                      onClick={() => void handleTestJog(card.jogAxis, card.keyPrefix, -1)}
                                      className={`py-1 rounded disabled:opacity-40 border text-xs font-mono transition ${
                                        negOk
                                          ? 'bg-emerald-600/25 border-emerald-400 text-emerald-200 font-bold'
                                          : 'bg-[#0b0f17] hover:bg-cyan-500/20 border-[#2d3b55] text-slate-100'
                                      }`}
                                    >
                                      {negOk ? `${negKey} ✓` : negKey}
                                    </button>
                                    <button
                                      type="button"
                                      data-testid={`wizard-jog-${posKey}`}
                                      disabled={!servosArmed}
                                      onClick={() => void handleTestJog(card.jogAxis, card.keyPrefix, 1)}
                                      className={`py-1 rounded disabled:opacity-40 border text-xs font-mono transition ${
                                        posOk
                                          ? 'bg-emerald-600/25 border-emerald-400 text-emerald-200 font-bold'
                                          : 'bg-[#0b0f17] hover:bg-cyan-500/20 border-[#2d3b55] text-slate-100'
                                      }`}
                                    >
                                      {posOk ? `${posKey} ✓` : posKey}
                                    </button>
                                  </div>
                                </div>
                              );
                            })}
                          </div>

                          {!allJogDirsTested && (
                            <div className="text-[11px] text-amber-300">
                              Testa todos os {requiredJogKeys.length} sentidos ({axisCards.map((c) => c.title.replace('Eixo ', '')).join(', ')}) até ficarem verdes para desbloquear o Passo 6.
                            </div>
                          )}

                          <div className="flex flex-wrap items-center gap-2 pt-1">
                            <button
                              type="button"
                              data-testid="wizard-confirm-step5"
                              disabled={!allJogDirsTested}
                              onClick={() =>
                                void handleMarkStep(
                                  'servos_jog_10',
                                  'Passed',
                                  `Servos 10% e ${requiredJogKeys.length} sentidos validados (X=${state.x.toFixed(1)}, Y=${state.y.toFixed(1)}, Z1=${state.z.toFixed(1)}${activeZHeads.length > 1 ? `, Z2=${(state.z2 ?? 0).toFixed(1)}` : ''}${activeZHeads.length > 2 ? `, Z3=${(state.z3 ?? 0).toFixed(1)}` : ''})`
                                )
                              }
                              className="flex items-center gap-1.5 px-4 py-2 rounded-lg bg-emerald-600 hover:bg-emerald-500 disabled:bg-slate-700 disabled:text-slate-400 disabled:cursor-not-allowed text-white text-xs font-bold transition"
                            >
                              <CheckCircle2 size={14} />
                              <span>Confirmar Sentidos e Bloquear Passo 5</span>
                            </button>
                            <button
                              type="button"
                              onClick={() => void handleMarkStep('servos_jog_10', 'Failed', notes['servos_jog_10'] || 'Sentido invertido ou erro nos servos')}
                              className="flex items-center gap-1.5 px-3 py-2 rounded-lg bg-red-600/80 hover:bg-red-500 text-white text-xs font-semibold transition"
                            >
                              <XCircle size={14} />
                              <span>Marcar Falha</span>
                            </button>
                          </div>
                        </div>
                      );
                    })()}

                    {currentStep.id === 'homing_aki' && (
                      <div className="bg-[#0e1420] border border-[#263248] rounded-lg p-4 space-y-3">
                        {(!state.servoEnabled || state.monitorOnly) && (
                          <div className="bg-amber-500/15 border border-amber-500/40 rounded-lg p-2.5 flex flex-wrap items-center justify-between gap-2 text-xs text-amber-200">
                            <span>
                              Os servos precisam de estar activos a 10% para executar o Homing ou movimentar a cabeça.
                            </span>
                            <button
                              type="button"
                              data-testid="wizard-step6-arm-servos"
                              disabled={runningStepId === 'servos_jog_10'}
                              onClick={() => void execRunStep('servos_jog_10')}
                              className="px-3 py-1.5 rounded bg-amber-500 hover:bg-amber-400 text-slate-950 font-bold text-xs shrink-0 transition"
                            >
                              Activar Servos (10%) para Movimentar Cabeça
                            </button>
                          </div>
                        )}

                        <div className="flex flex-wrap gap-2">
                          <button
                            type="button"
                            data-testid="wizard-run-homing"
                            onClick={async () => {
                              setStepError(null);
                              const ok = await onHomeAxes('ALL');
                              if (!ok) {
                                setStepError(
                                  state.statusMessage ||
                                    'Falha ao executar o Homing na placa GTS — verifica servos, fins de curso e estado de alarme.'
                                );
                              }
                            }}
                            className={`flex items-center gap-1.5 px-3.5 py-2 rounded-lg text-xs font-bold transition border ${
                              state.isHomed
                                ? 'bg-emerald-600/25 border-emerald-400 text-emerald-200'
                                : 'bg-cyan-600 hover:bg-cyan-500 border-transparent text-white'
                            }`}
                          >
                            {state.isHomed ? <CheckCircle2 size={14} /> : <Play size={14} />}
                            <span>{state.isHomed ? '✓ Homing Concluído (Z → X/Y → A)' : '1. Executar Homing Completo (Z → X/Y → A)'}</span>
                          </button>
                          {akiCompatibleHeads.length > 1 && (
                            <select
                              value={akiHeadIdx}
                              onChange={(e) => setAkiHeadIdx(Number(e.target.value))}
                              className="bg-[#161f30] border border-[#2d3b55] rounded-lg px-2.5 py-2 text-xs text-slate-100"
                              title="Cabeça compatível com o sensor AKI (EOT, POT ou Drag Knife)"
                            >
                              {akiCompatibleHeads.map((c) => (
                                <option key={c.index} value={c.index}>
                                  T{c.index + 1} · {getToolLabel(c.currentTool)}
                                </option>
                              ))}
                            </select>
                          )}
                          <button
                            type="button"
                            data-testid="wizard-test-aki"
                            disabled={akiHeadIdx < 0}
                            onClick={async () => {
                              setStepError(null);
                              try {
                                await onMeasureHeight(akiHeadIdx);
                                setAkiTested(true);
                              } catch (err) {
                                setStepError(err instanceof Error ? err.message : 'Falha ao testar sensor AKI.');
                              }
                            }}
                            title={
                              akiHeadIdx < 0
                                ? 'Sonda AKI apenas disponível para EOT, POT e Drag Knife'
                                : `Testar sensor AKI com T${akiHeadIdx + 1}`
                            }
                            className={`flex items-center gap-1.5 px-3.5 py-2 rounded-lg border text-xs font-semibold transition disabled:opacity-45 disabled:cursor-not-allowed ${
                              akiTested
                                ? 'bg-emerald-600/25 border-emerald-400 text-emerald-200 font-bold'
                                : 'bg-[#161f30] hover:bg-[#243049] border-[#2d3b55] text-slate-100'
                            }`}
                          >
                            <Ruler size={14} className={akiTested ? 'text-emerald-300' : 'text-amber-400'} />
                            <span>
                              {akiTested
                                ? '✓ Sensor AKI Testado'
                                : akiHeadIdx >= 0
                                  ? `2. Testar Sensor AKI (T${akiHeadIdx + 1})`
                                  : '2. Sensor AKI Indisponível'}
                            </span>
                          </button>
                          <button
                            type="button"
                            onClick={() => void onStopMotion()}
                            className="flex items-center gap-1.5 px-3 py-2 rounded-lg bg-red-600/80 hover:bg-red-500 text-white text-xs font-bold transition"
                          >
                            <Square size={13} />
                            <span>Parar</span>
                          </button>
                        </div>

                        {akiCompatibleHeads.length === 0 && (
                          <div className="bg-amber-950/35 border border-amber-500/40 rounded-md px-3 py-2 text-[11px] text-amber-200">
                            Nenhuma cabeça montada (T1–T3) tem <b>EOT</b>, <b>POT</b> ou <b>Drag Knife</b> — o sensor AKI apenas funciona nessas ferramentas.
                          </div>
                        )}

                        {/* Ajuste inline das coordenadas do Sensor AKI */}
                        <div className="bg-[#111827] border border-[#263248] rounded-lg p-3 space-y-2.5">
                          <div className="flex flex-wrap items-center justify-between gap-2">
                            <span className="text-xs font-semibold text-amber-300">
                              Posição do Sensor AKI na Mesa
                            </span>
                            <span className="text-[11px] font-mono text-slate-400">
                              Posição actual: X {state.x.toFixed(1)} · Y {state.y.toFixed(1)} · Z1 {state.z.toFixed(1)}
                              {activeZHeads.length > 1 ? ` · Z2 ${(state.z2 ?? 0).toFixed(1)}` : ''}
                              {activeZHeads.length > 2 ? ` · Z3 ${(state.z3 ?? 0).toFixed(1)}` : ''} mm
                            </span>
                          </div>
                          <p className="text-[11px] text-slate-400">
                            O sensor AKI nem sempre coincide com as coordenadas de fábrica. Move a cabeça até ficar centrada sobre o apalpador AKI e guarda a posição antes de testar.
                          </p>

                          <div className="flex flex-wrap items-center gap-3">
                            <label className="flex items-center gap-1.5 text-xs text-slate-300">
                              <span>AKI X (mm):</span>
                              <input
                                type="number"
                                step="0.5"
                                data-testid="wizard-aki-x"
                                value={akiXInput}
                                onChange={(e) => {
                                  setAkiXInput(e.target.value);
                                  setAkiSavedMsg(null);
                                }}
                                className="w-24 px-2 py-1 rounded bg-[#0b0f17] border border-[#2d3b55] font-mono text-xs text-slate-100"
                              />
                            </label>
                            <label className="flex items-center gap-1.5 text-xs text-slate-300">
                              <span>AKI Y (mm):</span>
                              <input
                                type="number"
                                step="0.5"
                                data-testid="wizard-aki-y"
                                value={akiYInput}
                                onChange={(e) => {
                                  setAkiYInput(e.target.value);
                                  setAkiSavedMsg(null);
                                }}
                                className="w-24 px-2 py-1 rounded bg-[#0b0f17] border border-[#2d3b55] font-mono text-xs text-slate-100"
                              />
                            </label>

                            <div className="flex items-center gap-1 text-[11px]">
                              <span className="text-slate-400 mr-1">Passo:</span>
                              {([1, 10, 50] as const).map((mm) => (
                                <button
                                  key={mm}
                                  type="button"
                                  onClick={() => setAkiJogStepMm(mm)}
                                  className={`px-2 py-0.5 rounded border font-mono ${
                                    akiJogStepMm === mm
                                      ? 'bg-cyan-600/30 border-cyan-400 text-cyan-200 font-bold'
                                      : 'bg-[#0b0f17] border-[#263248] text-slate-400'
                                  }`}
                                >
                                  {mm}
                                </button>
                              ))}
                              <button
                                type="button"
                                disabled={!state.servoEnabled || state.monitorOnly}
                                onClick={async () => {
                                  setStepError(null);
                                  const ok = await onJog('X', -akiJogStepMm, 25);
                                  if (!ok) setStepError(state.statusMessage || 'Não foi possível mover X-.');
                                }}
                                className="ml-1 px-2 py-0.5 rounded bg-[#0b0f17] hover:bg-cyan-500/20 disabled:opacity-40 border border-[#2d3b55] font-mono text-slate-200"
                              >
                                X-
                              </button>
                              <button
                                type="button"
                                disabled={!state.servoEnabled || state.monitorOnly}
                                onClick={async () => {
                                  setStepError(null);
                                  const ok = await onJog('X', akiJogStepMm, 25);
                                  if (!ok) setStepError(state.statusMessage || 'Não foi possível mover X+.');
                                }}
                                className="px-2 py-0.5 rounded bg-[#0b0f17] hover:bg-cyan-500/20 disabled:opacity-40 border border-[#2d3b55] font-mono text-slate-200"
                              >
                                X+
                              </button>
                              <button
                                type="button"
                                disabled={!state.servoEnabled || state.monitorOnly}
                                onClick={async () => {
                                  setStepError(null);
                                  const ok = await onJog('Y', -akiJogStepMm, 25);
                                  if (!ok) setStepError(state.statusMessage || 'Não foi possível mover Y-.');
                                }}
                                className="px-2 py-0.5 rounded bg-[#0b0f17] hover:bg-cyan-500/20 disabled:opacity-40 border border-[#2d3b55] font-mono text-slate-200"
                              >
                                Y-
                              </button>
                              <button
                                type="button"
                                disabled={!state.servoEnabled || state.monitorOnly}
                                onClick={async () => {
                                  setStepError(null);
                                  const ok = await onJog('Y', akiJogStepMm, 25);
                                  if (!ok) setStepError(state.statusMessage || 'Não foi possível mover Y+.');
                                }}
                                className="px-2 py-0.5 rounded bg-[#0b0f17] hover:bg-cyan-500/20 disabled:opacity-40 border border-[#2d3b55] font-mono text-slate-200"
                              >
                                Y+
                              </button>
                              {(() => {
                                const akiZAxis = akiHeadIdx === 1 ? 'Z2' : akiHeadIdx === 2 ? 'Z3' : 'Z';
                                const akiZLabel = akiHeadIdx === 1 ? 'Z2' : akiHeadIdx === 2 ? 'Z3' : 'Z1';
                                return (
                                  <>
                                    <button
                                      type="button"
                                      disabled={!state.servoEnabled || state.monitorOnly}
                                      onClick={async () => {
                                        setStepError(null);
                                        const ok = await onJog(akiZAxis, -akiJogStepMm, 15);
                                        if (!ok) setStepError(state.statusMessage || `Não foi possível mover ${akiZLabel}-.`);
                                      }}
                                      className="px-2 py-0.5 rounded bg-[#0b0f17] hover:bg-cyan-500/20 disabled:opacity-40 border border-[#2d3b55] font-mono text-slate-200"
                                    >
                                      {akiZLabel}-
                                    </button>
                                    <button
                                      type="button"
                                      disabled={!state.servoEnabled || state.monitorOnly}
                                      onClick={async () => {
                                        setStepError(null);
                                        const ok = await onJog(akiZAxis, akiJogStepMm, 15);
                                        if (!ok) setStepError(state.statusMessage || `Não foi possível mover ${akiZLabel}+.`);
                                      }}
                                      className="px-2 py-0.5 rounded bg-[#0b0f17] hover:bg-cyan-500/20 disabled:opacity-40 border border-[#2d3b55] font-mono text-slate-200"
                                    >
                                      {akiZLabel}+
                                    </button>
                                  </>
                                );
                              })()}
                            </div>
                          </div>

                          {(!state.servoEnabled || state.monitorOnly) && (
                            <div className="text-[11px] text-amber-300">
                              Botões X-/X+/Y-/Y+/Z-/Z+ ficam disponíveis após clicar em &quot;Activar Servos (10%) para Movimentar Cabeça&quot;.
                            </div>
                          )}

                          <div className="flex flex-wrap items-center gap-2">
                            <button
                              type="button"
                              data-testid="wizard-aki-capture"
                              disabled={akiSaving}
                              onClick={async () => {
                                setAkiSaving(true);
                                setAkiSavedMsg(null);
                                try {
                                  const cx = Number(state.x.toFixed(2));
                                  const cy = Number(state.y.toFixed(2));
                                  await onSaveAkiPosition(cx, cy);
                                  setAkiXInput(cx.toFixed(1));
                                  setAkiYInput(cy.toFixed(1));
                                  setAkiSavedMsg(`Posição capturada e guardada (${cx.toFixed(1)}, ${cy.toFixed(1)} mm) ✓`);
                                } catch (err) {
                                  setStepError(err instanceof Error ? err.message : 'Falha ao guardar posição AKI.');
                                } finally {
                                  setAkiSaving(false);
                                }
                              }}
                              className="px-3 py-1.5 rounded bg-amber-600/25 hover:bg-amber-600/40 border border-amber-400/60 text-amber-200 text-xs font-semibold transition"
                            >
                              Capturar Posição Actual (X, Y)
                            </button>
                            <button
                              type="button"
                              data-testid="wizard-aki-save"
                              disabled={akiSaving}
                              onClick={async () => {
                                const nx = parseFloat(akiXInput);
                                const ny = parseFloat(akiYInput);
                                if (Number.isNaN(nx) || Number.isNaN(ny)) {
                                  setStepError('Coordenadas AKI inválidas.');
                                  return;
                                }
                                setAkiSaving(true);
                                setAkiSavedMsg(null);
                                try {
                                  await onSaveAkiPosition(nx, ny);
                                  setAkiSavedMsg(`Coordenadas AKI guardadas (${nx.toFixed(1)}, ${ny.toFixed(1)} mm) ✓`);
                                } catch (err) {
                                  setStepError(err instanceof Error ? err.message : 'Falha ao guardar coordenadas AKI.');
                                } finally {
                                  setAkiSaving(false);
                                }
                              }}
                              className="px-3 py-1.5 rounded bg-[#161f30] hover:bg-[#243049] border border-[#2d3b55] text-slate-200 text-xs font-semibold transition"
                            >
                              Guardar Coordenadas AKI
                            </button>
                            {akiSavedMsg && (
                              <span data-testid="wizard-aki-saved" className="text-[11px] font-semibold text-emerald-400">
                                {akiSavedMsg}
                              </span>
                            )}
                          </div>
                        </div>

                        <div className="text-xs font-mono text-slate-300 bg-[#0b0f17] border border-[#263248] rounded p-2.5">
                          Homing concluído: <strong className={state.isHomed ? 'text-emerald-400' : 'text-amber-300'}>{state.isHomed ? 'SIM ✓' : 'NÃO'}</strong> · Z AKI: {state.calibratedToolZ.toFixed(2)} mm {akiTested ? '· AKI testado ✓' : ''}
                        </div>

                        <div className="flex flex-wrap items-center gap-2">
                          <button
                            type="button"
                            onClick={() =>
                              void handleMarkStep(
                                'homing_aki',
                                'Passed',
                                `Homing Z-primeiro e AKI validados (IsHomed=${state.isHomed}, AKI Z=${state.calibratedToolZ.toFixed(2)} mm)`
                              )
                            }
                            className="flex items-center gap-1.5 px-4 py-2 rounded-lg bg-emerald-600 hover:bg-emerald-500 text-white text-xs font-bold transition"
                          >
                            <CheckCircle2 size={14} />
                            <span>Validar Homing/AKI e Bloquear Passo 6</span>
                          </button>
                          <button
                            type="button"
                            onClick={() => void handleMarkStep('homing_aki', 'Failed', notes['homing_aki'] || 'Falha no Homing ou AKI')}
                            className="flex items-center gap-1.5 px-3 py-2 rounded-lg bg-red-600/80 hover:bg-red-500 text-white text-xs font-semibold transition"
                          >
                            <XCircle size={14} />
                            <span>Marcar Falha</span>
                          </button>
                        </div>
                      </div>
                    )}

                    {currentStep.id === 'dry_run_air' && (
                      <div className="bg-[#0e1420] border border-[#263248] rounded-lg p-4 space-y-3">
                        <div className="bg-cyan-500/10 border border-cyan-500/30 rounded-lg p-3 text-xs text-cyan-100 leading-relaxed">
                          <strong className="text-cyan-300">O que é o Teste em Corte no Ar?</strong>
                          <p className="mt-1 text-slate-300">
                            É um ensaio de segurança sem tocar no material: a cabeça desenha um quadrado de teste de 100×100 mm com o eixo <b>Z levantado a +10 mm</b> e a fresa desligada, para verificar o movimento suave dos eixos X, Y e rotação A antes de cortar material real.
                          </p>
                        </div>

                        <div className="flex flex-wrap items-center gap-2">
                          {(!state.servoEnabled || state.monitorOnly) && (
                            <button
                              type="button"
                              data-testid="wizard-step7-arm-servos"
                              disabled={runningStepId === 'servos_jog_10'}
                              onClick={() => void execRunStep('servos_jog_10')}
                              className="flex items-center gap-1.5 px-3.5 py-2 rounded-lg bg-amber-500 hover:bg-amber-400 text-slate-950 text-xs font-bold transition"
                            >
                              <Play size={14} />
                              <span>1. Activar Servos (10%)</span>
                            </button>
                          )}
                          <button
                            type="button"
                            data-testid="wizard-run-dry_run_air"
                            disabled={runningStepId === 'dry_run_air'}
                            onClick={() => void execRunStep('dry_run_air')}
                            className="flex items-center gap-1.5 px-4 py-2 rounded-lg bg-cyan-600 hover:bg-cyan-500 text-white text-xs font-bold transition"
                          >
                            <Play size={14} />
                            <span>Executar Teste em Corte no Ar (+10 mm)</span>
                          </button>
                          <button
                            type="button"
                            onClick={() => void onStopMotion()}
                            className="flex items-center gap-1.5 px-3 py-2 rounded-lg bg-red-600/80 hover:bg-red-500 text-white text-xs font-bold transition"
                          >
                            <Square size={13} />
                            <span>Parar Teste</span>
                          </button>
                        </div>

                        <div className="text-xs font-mono text-slate-300 bg-[#0b0f17] border border-[#263248] rounded p-2.5">
                          Estado: {state.runState} · Progresso: {Math.round(state.jobProgress * 100)}% ({state.activeSegmentIndex}/{state.totalSegments}) · Corte no Ar: {state.dryRunActive ? 'ACTIVO' : 'Parado'}
                        </div>

                        <div className="flex flex-wrap items-center gap-2">
                          <button
                            type="button"
                            onClick={() =>
                              void handleMarkStep(
                                'dry_run_air',
                                'Passed',
                                `Corte no Ar validado (progresso=${Math.round(state.jobProgress * 100)}%)`
                              )
                            }
                            className="flex items-center gap-1.5 px-4 py-2 rounded-lg bg-emerald-600 hover:bg-emerald-500 text-white text-xs font-bold transition"
                          >
                            <CheckCircle2 size={14} />
                            <span>Validar Corte no Ar e Bloquear Passo 7</span>
                          </button>
                          <button
                            type="button"
                            onClick={() => void handleMarkStep('dry_run_air', 'Failed', notes['dry_run_air'] || 'Falha no percurso em Corte no Ar')}
                            className="flex items-center gap-1.5 px-3 py-2 rounded-lg bg-red-600/80 hover:bg-red-500 text-white text-xs font-semibold transition"
                          >
                            <XCircle size={14} />
                            <span>Marcar Falha</span>
                          </button>
                        </div>
                      </div>
                    )}

                    {currentStep.id === 'ccd_alignment' && (
                      <div className="bg-[#0e1420] border border-[#263248] rounded-lg p-4 space-y-3">
                        <div className="text-xs text-slate-300">
                          Este passo liga a câmara Hikvision MVS e executa a leitura/alinhamento das marcas (erro máximo admissível ≤ 0.50 mm).
                        </div>
                        {!mvAvailable && (
                          <div className="bg-amber-500/10 border border-amber-500/35 rounded-md p-2.5 flex flex-wrap items-center justify-between gap-2 text-[11px] text-amber-200">
                            <span>
                              <code className="text-amber-100">MvCameraControl.dll</code> (x64) ainda não foi encontrada neste PC. Se a máquina tiver câmara CCD Hikvision, indica a localização da DLL ou instala o Hikvision MVS x64; caso contrário, usa <b>Concluir sem Câmara CCD</b>.
                            </span>
                            {onPickMvDll && (
                              <button
                                type="button"
                                data-testid="wizard-pick-mv-dll-step8"
                                disabled={pickingMvDll}
                                onClick={() => void handlePickMvDll()}
                                className="flex items-center gap-1.5 px-2.5 py-1 rounded bg-amber-600/80 hover:bg-amber-500 text-white text-[11px] font-semibold shrink-0"
                              >
                                <FolderOpen size={12} />
                                <span>{pickingMvDll ? 'A abrir...' : 'Localizar MvCameraControl.dll...'}</span>
                              </button>
                            )}
                          </div>
                        )}
                        {mvDllFeedback && (
                          <div className="text-[11px] text-emerald-300 font-semibold">{mvDllFeedback}</div>
                        )}
                        {alignment && (
                          <div className="text-xs font-mono bg-[#0b0f17] border border-[#263248] rounded p-2.5 text-slate-200">
                            Alinhamento: {alignment.success ? 'OK' : 'Falhou'} · Marcas: {alignment.marksUsed} · Erro máx.: {alignment.maxResidualMm.toFixed(3)} mm
                          </div>
                        )}
                        <div className="flex flex-wrap items-center gap-2">
                          <button
                            type="button"
                            data-testid="wizard-test-camera-step8"
                            disabled={camTestBusy || runningStepId === 'ccd_alignment'}
                            onClick={() => void handleTestCameraPreview(true)}
                            className="flex items-center gap-1.5 px-3.5 py-2 rounded-lg bg-cyan-600 hover:bg-cyan-500 text-white text-xs font-bold transition"
                          >
                            <Camera size={14} />
                            <span>
                              {camTestBusy
                                ? 'A ligar câmara...'
                                : '1. Ligar e Testar Câmara (Ver Imagem)'}
                            </span>
                          </button>
                          {camTestConnected && (
                            <button
                              type="button"
                              disabled={camTestBusy}
                              onClick={() => void handleTestCameraPreview(false)}
                              className="flex items-center gap-1.5 px-3 py-2 rounded-lg bg-[#161f30] hover:bg-[#243049] border border-cyan-500/40 text-cyan-200 text-xs font-semibold transition"
                            >
                              <RefreshCw size={13} />
                              <span>Actualizar Imagem</span>
                            </button>
                          )}
                          <button
                            type="button"
                            data-testid="wizard-run-ccd_alignment"
                            disabled={camTestBusy || runningStepId === 'ccd_alignment'}
                            onClick={() => void execRunStep('ccd_alignment')}
                            className="flex items-center gap-1.5 px-4 py-2 rounded-lg bg-emerald-600 hover:bg-emerald-500 text-white text-xs font-bold transition"
                          >
                            <Play size={14} />
                            <span>
                              {runningStepId === 'ccd_alignment'
                                ? 'A ler marcas CCD...'
                                : '2. Executar Alinhamento CCD (4 Marcas)'}
                            </span>
                          </button>
                          <button
                            type="button"
                            onClick={() =>
                              void handleMarkStep(
                                'ccd_alignment',
                                'Passed',
                                'Concluído sem câmara CCD instalada nesta máquina.'
                              )
                            }
                            className="px-3 py-2 rounded-lg bg-[#161f30] hover:bg-[#243049] border border-[#2d3b55] text-slate-200 text-xs font-semibold transition"
                          >
                            Concluir sem Câmara CCD
                          </button>
                          <button
                            type="button"
                            onClick={() => void handleMarkStep('ccd_alignment', 'Failed', notes['ccd_alignment'] || 'Falha no alinhamento CCD')}
                            className="flex items-center gap-1.5 px-3 py-2 rounded-lg bg-red-600/80 hover:bg-red-500 text-white text-xs font-semibold transition"
                          >
                            <XCircle size={14} />
                            <span>Marcar Falha</span>
                          </button>
                        </div>

                        {(camTestStatus || camPreviewFrame) && (
                          <div className="bg-[#0b0f17] border border-[#263248] rounded-lg p-3 flex flex-col sm:flex-row gap-3 items-start">
                            <canvas
                              ref={camCanvasRef}
                              width={320}
                              height={240}
                              data-testid="wizard-camera-preview-canvas"
                              className="w-[240px] h-[180px] rounded border border-[#2d3b55] bg-[#090d14] shrink-0"
                            />
                            <div className="text-[11px] font-mono text-slate-300 space-y-1">
                              <div>
                                Estado Câmara:{' '}
                                <strong className={camTestConnected ? 'text-emerald-400' : 'text-amber-300'}>
                                  {camTestConnected ? 'Ligada (Hardware MVS)' : 'Desligada'}
                                </strong>
                              </div>
                              {camTestStatus && (
                                <div className="text-slate-400">{camTestStatus}</div>
                              )}
                              {camPreviewFrame && (
                                <div>
                                  Resolução prévia: {camPreviewFrame.width}×{camPreviewFrame.height} px · Marca detectada:{' '}
                                  {camPreviewFrame.detectedMark.found ? 'SIM' : 'Não'}
                                </div>
                              )}
                            </div>
                          </div>
                        )}
                      </div>
                    )}

                    {/* Optional Operator Note Input */}
                    <div className="pt-1">
                      <input
                        type="text"
                        value={notes[currentStep.id] ?? ''}
                        placeholder="Nota técnica / observação do operador (opcional)..."
                        onChange={(e) => setNotes({ ...notes, [currentStep.id]: e.target.value })}
                        className="w-full bg-[#0b0f17] border border-[#2d3b55] rounded-lg px-3 py-2 text-xs text-slate-100 placeholder-slate-500"
                      />
                    </div>
                  </div>
                )}
              </div>
            )}
          </div>
        </div>
      </div>
    </div>
  );
};
