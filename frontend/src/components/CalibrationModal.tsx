import React, { useEffect, useRef, useState } from 'react';
import {
  X,
  Ruler,
  RotateCw,
  Camera,
  Scissors,
  Crosshair,
  Save,
  Play,
  ArrowUp,
  ArrowDown,
  Home,
  Grid,
  Upload,
  Download,
  Trash2,
  Square,
  CheckCircle2,
  ChevronLeft,
  ChevronRight,
  SkipForward,
} from 'lucide-react';
import type {
  CameraFrameDto,
  ControllerState,
  CutterHeadConfig,
  HeightMapScanProgressDto,
  MachineProfile,
} from '../types/cnc';
import { getToolLabel, getToolShortLabel, toolSupportsAki } from '../constants/tools';
import { heightDeltaToRgba, sampleGridDeltaMm } from '../constants/heightMap';

export type CalibrationTab = 'height' | 'aaxis' | 'offsets' | 'vcut' | 'heightmap';

type CalibrationStepState = 'pending' | 'calibrated' | 'skipped';

const CALIBRATION_WIZARD_STEPS: {
  id: CalibrationTab;
  order: number;
  title: string;
  guidance: string;
}[] = [
  {
    id: 'height',
    order: 1,
    title: 'Altura da Ferramenta & Sensor AKI',
    guidance:
      'Desce a cabeça activa até à superfície do tapete/feltro para definir a profundidade manual e aplica a compensação AKI (Manual − AKI), ou confirma se a altura de fábrica já está certa.',
  },
  {
    id: 'aaxis',
    order: 2,
    title: 'Zero do Eixo A (Ângulo da Lâmina)',
    guidance:
      'Corta uma linha ou círculo de teste, verifica se o bisel da lâmina acompanha o corte sem torção e ajusta o HomeOffset do eixo A.',
  },
  {
    id: 'offsets',
    order: 3,
    title: 'Offsets Câmara CCD & Cabeças (T1–T3 ↔ Laser)',
    guidance:
      'Centra o ponteiro laser sobre uma marca impressa para calibrar o offset da câmara e confirma o alinhamento entre cada cabeça (T1–T3) e a mira.',
  },
  {
    id: 'vcut',
    order: 4,
    title: 'Corte em V (V-Cut 45°) — Opcional',
    guidance:
      'Se a máquina tiver cabeça V-Cut montada, corta as duas linhas opostas de teste e ajusta a excentricidade X/Y e o ângulo inclinado. Caso contrário, podes saltar este passo.',
  },
  {
    id: 'heightmap',
    order: 5,
    title: 'Mapa de Planicidade da Mesa (HeightMap)',
    guidance:
      'Se a máquina possuir sensor de altura de mesa, executa uma leitura em malha para compensar desníveis do tapete/mesa, ou mantém o mapa existente.',
  },
];

interface CalibrationModalProps {
  profile: MachineProfile;
  state: ControllerState;
  initialTab?: CalibrationTab;
  wizardMode?: boolean;
  onCompleteWizard?: (summary?: { calibratedCount: number; skippedCount: number }) => Promise<void> | void;
  documentBounds?: { minX: number; minY: number; width: number; height: number } | null;
  heightMapProgress?: HeightMapScanProgressDto | null;
  onClose: () => void;
  onJog: (axis: string, deltaMm: number, speedMmPerSec?: number) => Promise<void>;
  onHomeAxes: (axes: 'XY' | 'Z' | 'ZA' | 'ALL') => Promise<void>;
  onMeasureHeight: (headIndex: number) => Promise<boolean | void>;
  onToggleLaser: (enabled: boolean) => Promise<void>;
  onCaptureCamera: () => Promise<CameraFrameDto | null>;
  onUpdateCameraParams: (params: { exposure?: number; threshold?: number; mmPerPixel?: number }) => Promise<void>;
  onCutTestCircle: (headIndex: number, diameterMm: number) => Promise<void>;
  onGenerateVCutTest: (headIndex: number, lengthMm: number, spacingMm: number) => Promise<void>;
  onSaveToolHeight: (headIndex: number, maximalDepth: number, autoHeightComp: number) => Promise<void>;
  onSaveAAxisHomeOffset: (axisIndex: number, homeOffset: number) => Promise<void>;
  onSaveCameraOffset: (offsetToLightX: number, offsetToLightY: number, mmPerPixel?: number) => Promise<void>;
  onSaveCutterOffset: (headIndex: number, offsetToLightX: number, offsetToLightY: number) => Promise<void>;
  onSaveVCut: (
    headIndex: number,
    inclinedAngle: number,
    eccentricX: number,
    eccentricY: number,
    vCutSideCompensationMm: number
  ) => Promise<void>;
  onConfigureHeightMap?: (params: {
    hasHeightMapSensor?: boolean;
    isLocal: boolean;
    enabled?: boolean;
    displayOnBed?: boolean;
    useTemporaryLocalMap?: boolean;
    measureMode?: number;
    sensorPort?: number;
    startX?: number;
    startY?: number;
    sizeX?: number;
    sizeY?: number;
    countX?: number;
    countY?: number;
  }) => Promise<void>;
  onScanHeightMap?: (params: {
    isLocal: boolean;
    startX: number;
    startY: number;
    sizeX: number;
    sizeY: number;
    countX: number;
    countY: number;
    measureMode: number;
    sensorPort: number;
    activateVacuum: boolean;
  }) => Promise<void>;
  onCancelHeightMapScan?: () => Promise<void>;
  onClearHeightMap?: (isLocal: boolean) => Promise<void>;
  onImportHeightMap?: (isLocal: boolean) => Promise<void>;
  onExportHeightMap?: (isLocal: boolean) => Promise<void>;
}

export const CalibrationModal: React.FC<CalibrationModalProps> = ({
  profile,
  state,
  initialTab = 'height',
  wizardMode = false,
  onCompleteWizard,
  documentBounds = null,
  heightMapProgress = null,
  onClose,
  onJog,
  onHomeAxes,
  onMeasureHeight,
  onToggleLaser,
  onCaptureCamera,
  onUpdateCameraParams,
  onCutTestCircle,
  onGenerateVCutTest,
  onSaveToolHeight,
  onSaveAAxisHomeOffset,
  onSaveCameraOffset,
  onSaveCutterOffset,
  onSaveVCut,
  onConfigureHeightMap,
  onScanHeightMap,
  onCancelHeightMapScan,
  onClearHeightMap,
  onImportHeightMap,
  onExportHeightMap,
}) => {
  const cutters: CutterHeadConfig[] = [0, 1, 2].map(
    (idx) =>
      profile.cutters.find((c) => c.index === idx) ?? {
        index: idx,
        currentTool: idx === 0 ? 0 : idx === 1 ? 6 : 7,
        cuttingSpeed: 20,
        maximalDepth: 10,
        offsetToLightX: 0,
        offsetToLightY: 0,
        sequence: idx + 1,
        active: true,
      }
  );

  const defaultVCutHead =
    cutters.find((c) => c.currentTool === 13)?.index ?? 2;

  const [tab, setTab] = useState<CalibrationTab>(initialTab);
  const [busy, setBusy] = useState(false);
  const [notice, setNotice] = useState<string | null>(null);
  const [wizardStatus, setWizardStatus] = useState<Record<CalibrationTab, CalibrationStepState>>({
    height: 'pending',
    aaxis: 'pending',
    offsets: 'pending',
    vcut: 'pending',
    heightmap: 'pending',
  });
  const [wizardFinishing, setWizardFinishing] = useState(false);

  useEffect(() => {
    setWizardStatus({
      height: 'pending',
      aaxis: 'pending',
      offsets: 'pending',
      vcut: 'pending',
      heightmap: 'pending',
    });
    if (wizardMode) setTab(initialTab);
  }, [profile.id, wizardMode, initialTab]);

  // Height & AKI state
  const [heightHead, setHeightHead] = useState(0);
  const [zStep, setZStep] = useState(1);
  const [manualMaxDepth, setManualMaxDepth] = useState(cutters[0]?.maximalDepth ?? 10);
  const [autoDepthVal, setAutoDepthVal] = useState(
    Math.abs(state.calibratedToolZ) > 0.01 ? Math.abs(state.calibratedToolZ) : (cutters[0]?.maximalDepth ?? 10)
  );
  const [autoComp, setAutoComp] = useState(cutters[0]?.autoHeightComp ?? 0);

  // A-Axis zero state
  const [aAxisIdx, setAAxisIdx] = useState(3);
  const [aStep, setAStep] = useState(1);
  const aAxisCfg = profile.axes.find((a) => a.index === aAxisIdx) ?? profile.axes.find((a) => a.index === 3);
  const [aHomeOffset, setAHomeOffset] = useState(aAxisCfg?.homeOffset ?? 0);

  // Camera & Head offsets state
  const [camFrame, setCamFrame] = useState<CameraFrameDto | null>(null);
  const camCanvasRef = useRef<HTMLCanvasElement | null>(null);
  const [exposure, setExposure] = useState(profile.camera.exposure || 17800);
  const [threshold, setThreshold] = useState(profile.camera.threshold0 || 80);
  const [laserMarkPt, setLaserMarkPt] = useState<{ x: number; y: number } | null>(null);
  const [camOffX, setCamOffX] = useState(profile.camera.offsetToLightX ?? 0);
  const [camOffY, setCamOffY] = useState(profile.camera.offsetToLightY ?? 0);
  const [knownDiamMm, setKnownDiamMm] = useState(6);
  const [detectedPxRadius, setDetectedPxRadius] = useState(profile.camera.radiusPt0 || 47);
  const [mmPerPixel, setMmPerPixel] = useState(
    Math.abs(profile.camera.scaleB ?? 0) > 1e-4 ? Math.abs(profile.camera.scaleB!) : 0.0525
  );

  const [offsetHead, setOffsetHead] = useState(0);
  const [cutTestPt, setCutTestPt] = useState<{ x: number; y: number }>({ x: state.x, y: state.y });
  const [headOffX, setHeadOffX] = useState(cutters[0]?.offsetToLightX ?? 0);
  const [headOffY, setHeadOffY] = useState(cutters[0]?.offsetToLightY ?? 0);

  // V-Cut assistant state
  const [vcutHead, setVcutHead] = useState(defaultVCutHead);
  const [vcutAngle, setVcutAngle] = useState(cutters[defaultVCutHead]?.inclinedAngle ?? 45);
  const [vcutExcX, setVcutExcX] = useState(cutters[defaultVCutHead]?.eccentricX ?? 0);
  const [vcutExcY, setVcutExcY] = useState(cutters[defaultVCutHead]?.eccentricY ?? 0);
  const [vcutSideComp, setVcutSideComp] = useState(profile.vCutSideCompensationMm ?? 0);

  // Table HeightMap state
  const [hmIsLocal, setHmIsLocal] = useState(Boolean(profile.heightMap?.useTemporaryLocalMap));
  const initialHm = hmIsLocal ? profile.localHeightMap : profile.heightMap;
  const [hmStartX, setHmStartX] = useState(initialHm?.startX ?? 0);
  const [hmStartY, setHmStartY] = useState(initialHm?.startY ?? 0);
  const [hmSizeX, setHmSizeX] = useState(
    initialHm?.sizeX && initialHm.sizeX > 1 ? initialHm.sizeX : (hmIsLocal ? Math.min(500, profile.tableWidthMm) : profile.tableWidthMm)
  );
  const [hmSizeY, setHmSizeY] = useState(
    initialHm?.sizeY && initialHm.sizeY > 1 ? initialHm.sizeY : (hmIsLocal ? Math.min(500, profile.tableHeightMm) : profile.tableHeightMm)
  );
  const [hmCountX, setHmCountX] = useState(
    initialHm?.countX && initialHm.countX >= 2 ? initialHm.countX : (hmIsLocal ? 5 : 10)
  );
  const [hmCountY, setHmCountY] = useState(
    initialHm?.countY && initialHm.countY >= 2 ? initialHm.countY : (hmIsLocal ? 5 : 10)
  );
  const [hmMeasureMode, setHmMeasureMode] = useState(initialHm?.measureMode ?? 1);
  const [hmSensorPort, setHmSensorPort] = useState(initialHm?.sensorPort ?? 15);
  const [hmActivateVacuum, setHmActivateVacuum] = useState(true);
  const [hmHover, setHmHover] = useState<{ x: number; y: number; dz: number } | null>(null);
  const hmCanvasRef = useRef<HTMLCanvasElement | null>(null);

  useEffect(() => {
    const c = cutters[heightHead];
    setManualMaxDepth(c.maximalDepth ?? 10);
    setAutoComp(c.autoHeightComp ?? 0);
  }, [heightHead, profile.id]);

  useEffect(() => {
    const ax = profile.axes.find((a) => a.index === aAxisIdx);
    if (ax) setAHomeOffset(ax.homeOffset ?? 0);
  }, [aAxisIdx, profile]);

  useEffect(() => {
    const c = cutters[offsetHead];
    setHeadOffX(c.offsetToLightX ?? 0);
    setHeadOffY(c.offsetToLightY ?? 0);
  }, [offsetHead, profile.id]);

  useEffect(() => {
    const c = cutters[vcutHead];
    setVcutAngle(c.inclinedAngle ?? 45);
    setVcutExcX(c.eccentricX ?? 0);
    setVcutExcY(c.eccentricY ?? 0);
  }, [vcutHead, profile.id]);

  // Sync HeightMap form inputs when profile or Global/Regional sub-mode switches
  useEffect(() => {
    const g = hmIsLocal ? profile.localHeightMap : profile.heightMap;
    setHmStartX(g?.startX ?? 0);
    setHmStartY(g?.startY ?? 0);
    setHmSizeX(
      g?.sizeX && g.sizeX > 1
        ? g.sizeX
        : hmIsLocal
          ? Math.min(500, profile.tableWidthMm)
          : profile.tableWidthMm
    );
    setHmSizeY(
      g?.sizeY && g.sizeY > 1
        ? g.sizeY
        : hmIsLocal
          ? Math.min(500, profile.tableHeightMm)
          : profile.tableHeightMm
    );
    setHmCountX(g?.countX && g.countX >= 2 ? g.countX : hmIsLocal ? 5 : 10);
    setHmCountY(g?.countY && g.countY >= 2 ? g.countY : hmIsLocal ? 5 : 10);
    setHmMeasureMode(g?.measureMode ?? 1);
    setHmSensorPort(g?.sensorPort ?? 15);
  }, [hmIsLocal, profile.id]);

  // Draw 2D HeightMap heatmap preview
  useEffect(() => {
    if (tab !== 'heightmap' || !hmCanvasRef.current) return;
    const canvas = hmCanvasRef.current;
    const w = 360;
    const h = 230;
    canvas.width = w;
    canvas.height = h;
    const ctx = canvas.getContext('2d');
    if (!ctx) return;

    ctx.fillStyle = '#0b0f17';
    ctx.fillRect(0, 0, w, h);

    const grid = hmIsLocal ? profile.localHeightMap : profile.heightMap;
    if (!grid || !grid.stats?.hasData || !grid.zGrid?.length) {
      ctx.fillStyle = '#64748b';
      ctx.font = '12px Inter, system-ui, sans-serif';
      ctx.textAlign = 'center';
      ctx.fillText('Sem leitura de altura registada neste mapa.', w / 2, h / 2 - 6);
      ctx.font = '11px Inter, system-ui, sans-serif';
      ctx.fillText('Define os pontos e clica em "Iniciar Leitura da Mesa".', w / 2, h / 2 + 14);
      ctx.textAlign = 'left';
      return;
    }

    const cx = Math.min(grid.countX, grid.zGrid.length);
    const cy = Math.min(grid.countY, grid.zGrid[0]?.length ?? 0);
    if (cx <= 0 || cy <= 0) return;

    const pad = 16;
    const drawW = w - pad * 2;
    const drawH = h - pad * 2;
    const cellW = drawW / cx;
    const cellH = drawH / cy;
    const refZ = Math.abs(grid.stats.referenceZ) > 1e-6 ? grid.stats.referenceZ : grid.stats.meanZ;
    const maxAbs = Math.max(0.15, grid.stats.rangeMm * 0.5);

    for (let ix = 0; ix < cx; ix++) {
      for (let iy = 0; iy < cy; iy++) {
        const raw = grid.zGrid[ix]?.[iy] ?? refZ;
        const val = Math.abs(raw) <= 1e-6 && Math.abs(grid.stats.meanZ) > 1 ? refZ : raw;
        const delta = Math.max(-5, Math.min(5, val - refZ));
        const px = pad + ix * cellW;
        const py = pad + (cy - 1 - iy) * cellH;
        ctx.fillStyle = heightDeltaToRgba(delta, maxAbs, 0.82);
        ctx.fillRect(px, py, Math.max(1, cellW + 0.5), Math.max(1, cellH + 0.5));
      }
    }

    ctx.strokeStyle = '#334155';
    ctx.lineWidth = 1;
    ctx.strokeRect(pad, pad, drawW, drawH);

    // Highlight active probe point during live scan
    if (heightMapProgress?.active) {
      const px = pad + (heightMapProgress.ix + 0.5) * cellW;
      const py = pad + (cy - 1 - heightMapProgress.iy + 0.5) * cellH;
      ctx.strokeStyle = '#f8fafc';
      ctx.lineWidth = 2;
      ctx.beginPath();
      ctx.arc(px, py, 5, 0, Math.PI * 2);
      ctx.stroke();
    }
  }, [tab, hmIsLocal, profile.heightMap, profile.localHeightMap, heightMapProgress]);

  // Draw CCD frame whenever captured
  useEffect(() => {
    if (!camFrame || !camCanvasRef.current) return;
    const canvas = camCanvasRef.current;
    canvas.width = camFrame.width;
    canvas.height = camFrame.height;
    const ctx = canvas.getContext('2d');
    if (!ctx) return;

    const raw = atob(camFrame.grayBase64 || '');
    const img = ctx.createImageData(camFrame.width, camFrame.height);
    for (let i = 0; i < raw.length && i < camFrame.width * camFrame.height; i++) {
      const v = raw.charCodeAt(i);
      const p = i * 4;
      img.data[p] = v;
      img.data[p + 1] = v;
      img.data[p + 2] = v;
      img.data[p + 3] = 255;
    }
    ctx.putImageData(img, 0, 0);

    // Center crosshair
    ctx.strokeStyle = 'rgba(239, 68, 68, 0.7)';
    ctx.lineWidth = 1;
    ctx.beginPath();
    ctx.moveTo(camFrame.width / 2, 0);
    ctx.lineTo(camFrame.width / 2, camFrame.height);
    ctx.moveTo(0, camFrame.height / 2);
    ctx.lineTo(camFrame.width, camFrame.height / 2);
    ctx.stroke();

    // Detected blue recognition ring (TPS manual p. 47)
    const m = camFrame.detectedMark;
    if (m?.found) {
      ctx.strokeStyle = '#38bdf8';
      ctx.lineWidth = 2;
      ctx.beginPath();
      ctx.arc(m.centerX, m.centerY, Math.max(4, m.radiusPx), 0, Math.PI * 2);
      ctx.stroke();
    }
  }, [camFrame]);

  const runAction = async (fn: () => Promise<void>, okMsg?: string, markStep?: CalibrationTab) => {
    setBusy(true);
    setNotice(null);
    try {
      await fn();
      if (markStep) {
        setWizardStatus((prev) => ({ ...prev, [markStep]: 'calibrated' }));
      }
      if (okMsg) setNotice(okMsg);
    } catch (err) {
      setNotice(err instanceof Error ? err.message : 'Operação falhou.');
    } finally {
      setBusy(false);
    }
  };

  const captureLiveCcd = async () => {
    const f = await onCaptureCamera();
    if (f) {
      setCamFrame(f);
      if (f.detectedMark?.found && f.detectedMark.radiusPx > 1) {
        setDetectedPxRadius(Number(f.detectedMark.radiusPx.toFixed(2)));
      }
    }
    return f;
  };

  const computedAkiComp = Number((manualMaxDepth - autoDepthVal).toFixed(5));

  const wizardStepIdx = CALIBRATION_WIZARD_STEPS.findIndex((s) => s.id === tab);
  const currentWizardMeta = CALIBRATION_WIZARD_STEPS[wizardStepIdx] ?? CALIBRATION_WIZARD_STEPS[0];
  const wizardDoneCount = CALIBRATION_WIZARD_STEPS.filter((s) => wizardStatus[s.id] !== 'pending').length;
  const wizardCalibratedCount = CALIBRATION_WIZARD_STEPS.filter((s) => wizardStatus[s.id] === 'calibrated').length;
  const wizardSkippedCount = CALIBRATION_WIZARD_STEPS.filter((s) => wizardStatus[s.id] === 'skipped').length;
  const wizardPct = Math.round((wizardDoneCount / CALIBRATION_WIZARD_STEPS.length) * 100);

  const finishWizard = async (markRemainingAsSkipped = false) => {
    setWizardFinishing(true);
    try {
      const nextStatus = { ...wizardStatus };
      if (markRemainingAsSkipped) {
        CALIBRATION_WIZARD_STEPS.forEach((s) => {
          if (nextStatus[s.id] === 'pending') nextStatus[s.id] = 'skipped';
        });
      }
      const calCount = CALIBRATION_WIZARD_STEPS.filter((s) => nextStatus[s.id] === 'calibrated').length;
      const skipCount = CALIBRATION_WIZARD_STEPS.filter((s) => nextStatus[s.id] === 'skipped').length;
      await onCompleteWizard?.({ calibratedCount: calCount, skippedCount: skipCount });
      onClose();
    } finally {
      setWizardFinishing(false);
    }
  };

  return (
    <div
      data-testid={wizardMode ? 'calibration-wizard-modal' : 'calibration-modal'}
      className="fixed inset-0 z-50 bg-black/75 backdrop-blur-sm flex items-center justify-center p-4"
    >
      <div className="bg-[#111827] border border-[#2d3b55] rounded-xl w-full max-w-4xl shadow-2xl overflow-hidden flex flex-col max-h-[92vh]">
        {/* Header */}
        <div className="px-5 py-3.5 border-b border-[#263248] flex items-center justify-between gap-3 bg-[#0e1420]">
          <div className="flex items-center gap-2.5 min-w-0">
            <Crosshair size={18} className="text-cyan-400 shrink-0" />
            <div className="min-w-0">
              <div className="flex items-center gap-2 flex-wrap">
                <h2 className="text-sm font-bold text-slate-100 truncate">
                  {wizardMode
                    ? `Assistente Guiado de Calibração — ${profile.name}`
                    : `Centro de Calibração & Alinhamento — ${profile.name}`}
                </h2>
                {wizardMode && (
                  <span className="text-[10px] font-mono px-2 py-0.5 rounded-full bg-cyan-500/20 border border-cyan-400/50 text-cyan-200 font-semibold">
                    Passo {currentWizardMeta.order} de {CALIBRATION_WIZARD_STEPS.length}
                  </span>
                )}
              </div>
              <p className="text-[11px] text-slate-400 truncate">
                {wizardMode
                  ? `${wizardDoneCount}/${CALIBRATION_WIZARD_STEPS.length} passos concluídos (${wizardCalibratedCount} calibrado${wizardCalibratedCount === 1 ? '' : 's'}, ${wizardSkippedCount} de fábrica)`
                  : 'Altura Manual / AKI, Zero do Eixo A, Offsets Câmara ↔ Cabeças e Excentricidade V-Cut'}
              </p>
            </div>
          </div>
          <div className="flex items-center gap-2 shrink-0">
            {wizardMode && (
              <button
                type="button"
                data-testid="calib-wizard-skip-all"
                disabled={wizardFinishing}
                onClick={() => void finishWizard(true)}
                className="px-2.5 py-1.5 rounded-md bg-[#161f30] hover:bg-[#1f293d] border border-[#2d3b55] text-slate-300 text-[11px] font-medium transition"
              >
                Usar Valores de Fábrica e Fechar
              </button>
            )}
            <button onClick={onClose} className="p-1.5 text-slate-400 hover:text-white rounded-md hover:bg-[#1a2234]">
              <X size={18} />
            </button>
          </div>
        </div>

        {wizardMode && (
          <div className="h-1 w-full bg-[#0b0f17]">
            <div
              className="h-full bg-gradient-to-r from-cyan-500 to-emerald-500 transition-all duration-300"
              style={{ width: `${Math.max(wizardPct, 10)}%` }}
            />
          </div>
        )}

        {/* Navigation Tabs */}
        <div className="grid grid-cols-5 border-b border-[#263248] bg-[#0e1420] text-xs font-semibold">
          {(
            [
              { id: 'height', label: '1. Altura & AKI', icon: <Ruler size={14} /> },
              { id: 'aaxis', label: '2. Zero Eixo A', icon: <RotateCw size={14} /> },
              { id: 'offsets', label: '3. Câmara & Cabeças', icon: <Camera size={14} /> },
              { id: 'vcut', label: '4. Assistente V-Cut', icon: <Scissors size={14} /> },
              { id: 'heightmap', label: '5. Mapa da Mesa', icon: <Grid size={14} /> },
            ] as const
          ).map((t) => {
            const st = wizardStatus[t.id];
            return (
              <button
                key={t.id}
                type="button"
                data-testid={`calib-tab-${t.id}`}
                onClick={() => {
                  setTab(t.id);
                  setNotice(null);
                }}
                className={`py-2.5 px-1.5 flex items-center justify-center gap-1.5 border-b-2 transition ${
                  tab === t.id
                    ? 'border-cyan-400 text-cyan-300 bg-[#141d2e]'
                    : st === 'calibrated'
                      ? 'border-emerald-500/50 text-emerald-300 hover:bg-[#121a2a]'
                      : 'border-transparent text-slate-400 hover:text-slate-200'
                }`}
              >
                {wizardMode && st === 'calibrated' ? (
                  <CheckCircle2 size={13} className="text-emerald-400 shrink-0" />
                ) : (
                  t.icon
                )}
                <span className="truncate">{t.label}</span>
                {wizardMode && st === 'skipped' && (
                  <span className="hidden lg:inline text-[9px] px-1 py-0.2 rounded bg-slate-700/70 text-slate-300">
                    Fábrica
                  </span>
                )}
              </button>
            );
          })}
        </div>

        {/* Body */}
        <div className="p-5 overflow-y-auto space-y-4 text-xs flex-1">
          {wizardMode && (
            <div className="bg-[#0e1420] border border-cyan-500/35 rounded-lg p-3 flex flex-wrap items-start justify-between gap-2">
              <div className="space-y-1 max-w-2xl">
                <div className="flex items-center gap-2">
                  <span className="text-xs font-bold text-cyan-200">
                    Passo {currentWizardMeta.order}/5 — {currentWizardMeta.title}
                  </span>
                  {wizardStatus[currentWizardMeta.id] === 'calibrated' && (
                    <span className="text-[10px] font-bold px-2 py-0.5 rounded bg-emerald-500/20 border border-emerald-500/40 text-emerald-300">
                      Calibrado ✓
                    </span>
                  )}
                  {wizardStatus[currentWizardMeta.id] === 'skipped' && (
                    <span className="text-[10px] font-semibold px-2 py-0.5 rounded bg-slate-700/60 border border-slate-500/40 text-slate-300">
                      Mantido de Fábrica
                    </span>
                  )}
                </div>
                <p className="text-[11px] text-slate-300 leading-relaxed">{currentWizardMeta.guidance}</p>
                {state.mode === 'Simulation' && (
                  <p className="text-[10px] text-amber-300/90">
                    Modo Simulação activo: podes testar as funções virtualmente ou avançar mantendo os parâmetros de fábrica do TPS Studio.
                  </p>
                )}
              </div>
            </div>
          )}

          {notice && (
            <div className="bg-cyan-500/10 border border-cyan-500/35 text-cyan-200 px-3 py-2 rounded-lg">
              {notice}
            </div>
          )}

          {/* TAB 1: HEIGHT & AKI */}
          {tab === 'height' && (
            <div className="grid grid-cols-1 md:grid-cols-2 gap-4">
              <div className="bg-[#1a2234] border border-[#263248] rounded-lg p-3.5 space-y-3">
                <div className="flex items-center justify-between">
                  <span className="font-bold text-slate-100">Calibração Manual (Feltro)</span>
                  <select
                    value={heightHead}
                    onChange={(e) => setHeightHead(Number(e.target.value))}
                    className="bg-[#0b0f17] border border-[#2d3b55] rounded px-2 py-1 text-slate-100"
                  >
                    {cutters.map((c) => (
                      <option key={c.index} value={c.index}>
                        T{c.index + 1} · {getToolShortLabel(c.currentTool)}
                      </option>
                    ))}
                  </select>
                </div>

                <div className="bg-[#0b0f17] rounded-md p-2.5 border border-[#263248] flex items-center justify-between font-mono">
                  <span className="text-slate-400">Eixo Z actual:</span>
                  <span className="text-sm font-bold text-cyan-300">{state.z.toFixed(2)} mm</span>
                </div>

                <div className="space-y-1.5">
                  <div className="text-[11px] text-slate-400">Passo de ajuste fino Z (mm):</div>
                  <div className="grid grid-cols-4 gap-1.5">
                    {[5, 1, 0.5, 0.1].map((s) => (
                      <button
                        key={s}
                        onClick={() => setZStep(s)}
                        className={`py-1.5 rounded font-semibold border ${
                          zStep === s
                            ? 'bg-cyan-600/25 border-cyan-400 text-cyan-200'
                            : 'bg-[#0b0f17] border-[#2d3b55] text-slate-400 hover:text-white'
                        }`}
                      >
                        {s} mm
                      </button>
                    ))}
                  </div>
                </div>

                <div className="grid grid-cols-2 gap-2">
                  <button
                    disabled={busy}
                    onClick={() => void runAction(() => onJog('Z', zStep, 8))}
                    className="flex items-center justify-center gap-1.5 bg-[#0b0f17] hover:bg-[#243049] border border-[#2d3b55] py-2 rounded font-semibold text-amber-300"
                  >
                    <ArrowUp size={14} />
                    <span>Subir Z (+{zStep})</span>
                  </button>
                  <button
                    disabled={busy}
                    onClick={() => void runAction(() => onJog('Z', -zStep, 8))}
                    className="flex items-center justify-center gap-1.5 bg-[#0b0f17] hover:bg-[#243049] border border-[#2d3b55] py-2 rounded font-semibold text-amber-300"
                  >
                    <ArrowDown size={14} />
                    <span>Descer Z (-{zStep})</span>
                  </button>
                </div>

                <div className="flex items-end gap-2">
                  <label className="flex-1 text-slate-400">
                    Profundidade Máx. Manual (mm)
                    <input
                      type="number"
                      step={0.01}
                      value={manualMaxDepth}
                      onChange={(e) => setManualMaxDepth(Number(e.target.value))}
                      className="mt-1 w-full bg-[#0b0f17] border border-[#2d3b55] rounded px-2.5 py-1.5 text-slate-100 font-mono"
                    />
                  </label>
                  <button
                    type="button"
                    onClick={() => {
                      const depth = Number(Math.abs(state.z).toFixed(3));
                      setManualMaxDepth(depth);
                      setNotice(`Profundidade manual definida com Z=${state.z.toFixed(2)} mm.`);
                    }}
                    className="bg-cyan-600 hover:bg-cyan-500 text-white font-semibold px-3 py-1.5 rounded"
                  >
                    Definir (Set)
                  </button>
                </div>
              </div>

              <div className="bg-[#1a2234] border border-[#263248] rounded-lg p-3.5 space-y-3">
                {(() => {
                  const selectedToolCode = cutters[heightHead]?.currentTool ?? 0;
                  const akiAllowed = toolSupportsAki(selectedToolCode);
                  return (
                    <>
                      <div className="flex items-center justify-between gap-2 flex-wrap">
                        <div className="font-bold text-slate-100">Calibração Automática AKI &amp; Compensação</div>
                        {akiAllowed ? (
                          <span className="text-[10px] font-semibold px-2 py-0.5 rounded bg-emerald-500/15 border border-emerald-500/40 text-emerald-300">
                            AKI compatível ✓
                          </span>
                        ) : (
                          <span className="text-[10px] font-semibold px-2 py-0.5 rounded bg-amber-500/15 border border-amber-500/40 text-amber-300">
                            Sem AKI
                          </span>
                        )}
                      </div>

                      {!akiAllowed ? (
                        <div
                          data-testid="calib-aki-unsupported"
                          className="bg-amber-950/35 border border-amber-500/40 rounded-md p-2.5 text-[11px] text-amber-200 leading-relaxed"
                        >
                          Sonda AKI indisponível para <b>T{heightHead + 1}</b> ({getToolLabel(selectedToolCode)}). O sensor AKI apenas pode ser usado em <b>EOT</b>, <b>POT</b> e <b>Drag Knife</b> — utiliza a Calibração Manual (Feltro) à esquerda.
                        </div>
                      ) : (
                        <p className="text-[11px] text-slate-400 leading-relaxed">
                          1) Ajuste manualmente a ponta até tocar no feltro e clique em <b>Definir (Set)</b>. 2) Execute a sonda AKI com compensação a zero. 3) Aplique a fórmula automática <code className="text-cyan-300">Manual − AKI</code>.
                        </p>
                      )}

                      <button
                        type="button"
                        data-testid="calib-run-aki"
                        disabled={busy || !akiAllowed}
                        onClick={() =>
                          void runAction(async () => {
                            await onMeasureHeight(heightHead);
                          }, 'Sonda AKI concluída. Verifique a altura medida abaixo.')
                        }
                        className="w-full flex items-center justify-center gap-1.5 bg-amber-600/20 hover:bg-amber-600/35 disabled:opacity-40 disabled:cursor-not-allowed border border-amber-500/50 text-amber-200 font-semibold py-2 rounded"
                      >
                        <Play size={14} />
                        <span>Executar Sonda Automática (AKI)</span>
                      </button>

                      <div className="grid grid-cols-2 gap-2">
                        <label className="text-slate-400">
                          Altura Medida AKI (mm)
                          <input
                            type="number"
                            step={0.001}
                            disabled={!akiAllowed}
                            value={autoDepthVal}
                            onChange={(e) => setAutoDepthVal(Number(e.target.value))}
                            className="mt-1 w-full bg-[#0b0f17] disabled:opacity-45 border border-[#2d3b55] rounded px-2.5 py-1.5 text-slate-100 font-mono"
                          />
                        </label>
                        <label className="text-slate-400">
                          Compensação AKI Guardada (mm)
                          <input
                            type="number"
                            step={0.0001}
                            disabled={!akiAllowed}
                            value={autoComp}
                            onChange={(e) => setAutoComp(Number(e.target.value))}
                            className="mt-1 w-full bg-[#0b0f17] disabled:opacity-45 border border-[#2d3b55] rounded px-2.5 py-1.5 text-cyan-300 font-mono"
                          />
                        </label>
                      </div>

                      <div className="bg-[#0b0f17] border border-cyan-500/30 rounded-md p-2.5 flex items-center justify-between">
                        <div>
                          <div className="text-[10px] text-slate-400 uppercase">Fórmula TPS: Manual − AKI</div>
                          <div className="font-mono font-bold text-cyan-300">
                            {manualMaxDepth.toFixed(3)} − {autoDepthVal.toFixed(3)} = {computedAkiComp} mm
                          </div>
                        </div>
                        <button
                          type="button"
                          disabled={!akiAllowed}
                          onClick={() => setAutoComp(computedAkiComp)}
                          className="bg-[#1a2234] hover:bg-[#243049] disabled:opacity-40 disabled:cursor-not-allowed border border-cyan-500/40 text-cyan-200 px-2.5 py-1 rounded font-semibold"
                        >
                          Aplicar Fórmula
                        </button>
                      </div>

                      <button
                        type="button"
                        disabled={busy}
                        onClick={() =>
                          void runAction(
                            () => onSaveToolHeight(heightHead, manualMaxDepth, akiAllowed ? autoComp : 0),
                            `Calibração de altura T${heightHead + 1} guardada com sucesso.`,
                            'height'
                          )
                        }
                        className="w-full flex items-center justify-center gap-1.5 bg-emerald-600 hover:bg-emerald-500 text-white font-semibold py-2 rounded"
                      >
                        <Save size={14} />
                        <span>
                          {akiAllowed
                            ? `Guardar Altura & Compensação T${heightHead + 1}`
                            : `Guardar Altura Manual T${heightHead + 1}`}
                        </span>
                      </button>
                    </>
                  );
                })()}
              </div>
            </div>
          )}

          {/* TAB 2: A-AXIS ZERO */}
          {tab === 'aaxis' && (
            <div className="grid grid-cols-1 md:grid-cols-2 gap-4">
              <div className="bg-[#1a2234] border border-[#263248] rounded-lg p-3.5 space-y-3">
                <div className="flex items-center justify-between">
                  <span className="font-bold text-slate-100">Alinhamento do Zero do Eixo A (X+)</span>
                  <select
                    value={aAxisIdx}
                    onChange={(e) => setAAxisIdx(Number(e.target.value))}
                    className="bg-[#0b0f17] border border-[#2d3b55] rounded px-2 py-1 text-slate-100"
                  >
                    {profile.axes
                      .filter((a) => a.index === 3 || a.index === 6 || a.name.toUpperCase().startsWith('A'))
                      .map((a) => (
                        <option key={a.index} value={a.index}>
                          {a.name} (Eixo #{a.index + 1})
                        </option>
                      ))}
                  </select>
                </div>

                <div className="flex items-center justify-center py-2">
                  <svg viewBox="0 0 180 120" className="w-48 h-32 bg-[#0b0f17] rounded-lg border border-[#263248]">
                    <line x1="90" y1="105" x2="90" y2="20" stroke="#475569" strokeWidth="1" strokeDasharray="3 3" />
                    <line x1="25" y1="65" x2="155" y2="65" stroke="#22d3ee" strokeWidth="1.5" />
                    <text x="158" y="69" fill="#22d3ee" fontSize="10" fontWeight="bold">X+</text>
                    <text x="86" y="14" fill="#94a3b8" fontSize="9">Y+</text>
                    <circle cx="90" cy="65" r="24" fill="none" stroke="#64748b" strokeWidth="1.5" />
                    <g transform={`translate(90, 65) rotate(${state.angleDeg})`}>
                      <line x1="-22" y1="0" x2="26" y2="0" stroke="#f59e0b" strokeWidth="3" strokeLinecap="round" />
                      <polygon points="28,0 20,-4 20,4" fill="#f59e0b" />
                    </g>
                  </svg>
                </div>

                <div className="bg-[#0b0f17] rounded-md p-2.5 border border-[#263248] flex items-center justify-between font-mono">
                  <span className="text-slate-400">Ângulo actual A:</span>
                  <span className="text-sm font-bold text-amber-300">{state.angleDeg.toFixed(2)}°</span>
                </div>
              </div>

              <div className="bg-[#1a2234] border border-[#263248] rounded-lg p-3.5 space-y-3">
                <div className="font-bold text-slate-100">Rotação Fina &amp; HomeOffset</div>
                <button
                  disabled={busy}
                  onClick={() => void runAction(() => onHomeAxes('ZA'), 'Homing Z/A concluído.')}
                  className="w-full flex items-center justify-center gap-1.5 bg-amber-600/20 hover:bg-amber-600/35 border border-amber-500/40 text-amber-200 font-semibold py-2 rounded"
                >
                  <Home size={14} />
                  <span>Executar Homing Z/A (za)</span>
                </button>

                <div className="grid grid-cols-4 gap-1.5">
                  {[5, 1, 0.5, 0.1].map((deg) => (
                    <button
                      key={deg}
                      onClick={() => setAStep(deg)}
                      className={`py-1.5 rounded font-semibold border ${
                        aStep === deg
                          ? 'bg-cyan-600/25 border-cyan-400 text-cyan-200'
                          : 'bg-[#0b0f17] border-[#2d3b55] text-slate-400 hover:text-white'
                      }`}
                    >
                      {deg}°
                    </button>
                  ))}
                </div>

                <div className="grid grid-cols-2 gap-2">
                  <button
                    disabled={busy}
                    onClick={() =>
                      void runAction(async () => {
                        await onJog('A', -aStep, 30);
                        setAHomeOffset((v) => Number((v - aStep).toFixed(3)));
                      })
                    }
                    className="bg-[#0b0f17] hover:bg-[#243049] border border-[#2d3b55] py-2 rounded font-semibold text-slate-200"
                  >
                    &lt;&lt; Rodar −{aStep}°
                  </button>
                  <button
                    disabled={busy}
                    onClick={() =>
                      void runAction(async () => {
                        await onJog('A', aStep, 30);
                        setAHomeOffset((v) => Number((v + aStep).toFixed(3)));
                      })
                    }
                    className="bg-[#0b0f17] hover:bg-[#243049] border border-[#2d3b55] py-2 rounded font-semibold text-slate-200"
                  >
                    Rodar +{aStep}° &gt;&gt;
                  </button>
                </div>

                <label className="block text-slate-400">
                  HomeOffset do Eixo A (°)
                  <input
                    type="number"
                    step={0.01}
                    value={aHomeOffset}
                    onChange={(e) => setAHomeOffset(Number(e.target.value))}
                    className="mt-1 w-full bg-[#0b0f17] border border-[#2d3b55] rounded px-2.5 py-1.5 text-slate-100 font-mono"
                  />
                </label>

                <button
                  disabled={busy}
                  onClick={() =>
                    void runAction(
                      () => onSaveAAxisHomeOffset(aAxisIdx, aHomeOffset),
                      `HomeOffset do eixo A (${aHomeOffset.toFixed(3)}°) guardado.`,
                      'aaxis'
                    )
                  }
                  className="w-full flex items-center justify-center gap-1.5 bg-emerald-600 hover:bg-emerald-500 text-white font-semibold py-2 rounded"
                >
                  <Save size={14} />
                  <span>Guardar Zero do Eixo A</span>
                </button>
              </div>
            </div>
          )}

          {/* TAB 3: CAMERA & HEAD OFFSETS */}
          {tab === 'offsets' && (
            <div className="grid grid-cols-1 md:grid-cols-2 gap-4">
              {/* Left: Live CCD + CameraCutter */}
              <div className="bg-[#1a2234] border border-[#263248] rounded-lg p-3.5 space-y-3">
                <div className="flex items-center justify-between">
                  <span className="font-bold text-slate-100">1. Câmara ↔ Laser (CameraCutter)</span>
                  <div className="flex gap-1.5">
                    <button
                      onClick={() => void runAction(() => onToggleLaser(!state.io.laserOn))}
                      className={`px-2 py-1 rounded text-[11px] font-semibold border ${
                        state.io.laserOn
                          ? 'bg-red-600/25 border-red-400 text-red-200'
                          : 'bg-[#0b0f17] border-[#2d3b55] text-slate-300'
                      }`}
                    >
                      {state.io.laserOn ? 'Laser ON' : 'Laser OFF'}
                    </button>
                    <button
                      disabled={busy}
                      onClick={() => void runAction(async () => { await captureLiveCcd(); })}
                      className="px-2 py-1 rounded text-[11px] font-semibold bg-cyan-600 hover:bg-cyan-500 text-white"
                    >
                      Capturar CCD
                    </button>
                  </div>
                </div>

                <div className="relative bg-[#090d14] border border-[#263248] rounded-lg overflow-hidden h-40 flex items-center justify-center">
                  {camFrame ? (
                    <canvas ref={camCanvasRef} className="max-h-full max-w-full object-contain" />
                  ) : (
                    <span className="text-slate-500 text-[11px]">Clique em &quot;Capturar CCD&quot; para inspeccionar o furo</span>
                  )}
                  {camFrame?.detectedMark?.found && (
                    <span className="absolute bottom-1.5 left-1.5 bg-cyan-950/90 border border-cyan-500/50 text-cyan-200 px-2 py-0.5 rounded text-[10px] font-mono">
                      Anel azul · r={camFrame.detectedMark.radiusPx.toFixed(1)}px · dx={camFrame.detectedMark.offsetXMm.toFixed(2)} dy={camFrame.detectedMark.offsetYMm.toFixed(2)}mm
                    </span>
                  )}
                </div>

                <div className="grid grid-cols-2 gap-2">
                  <label className="text-slate-400">
                    Exposição ({exposure})
                    <input
                      type="range"
                      min={1000}
                      max={40000}
                      step={500}
                      value={exposure}
                      onChange={(e) => {
                        const v = Number(e.target.value);
                        setExposure(v);
                        void onUpdateCameraParams({ exposure: v, threshold, mmPerPixel });
                      }}
                      className="w-full accent-cyan-400"
                    />
                  </label>
                  <label className="text-slate-400">
                    Limiar ({threshold})
                    <input
                      type="range"
                      min={10}
                      max={220}
                      step={5}
                      value={threshold}
                      onChange={(e) => {
                        const v = Number(e.target.value);
                        setThreshold(v);
                        void onUpdateCameraParams({ exposure, threshold: v, mmPerPixel });
                      }}
                      className="w-full accent-cyan-400"
                    />
                  </label>
                </div>

                <div className="grid grid-cols-2 gap-2">
                  <button
                    disabled={busy}
                    onClick={() =>
                      void runAction(
                        () => onCutTestCircle(0, 6),
                        'Círculo Ø 6 mm enviado. Retire o disco sem mover a folha.'
                      )
                    }
                    className="bg-[#0b0f17] hover:bg-[#243049] border border-[#2d3b55] py-1.5 rounded font-semibold text-slate-200"
                  >
                    Cortar Círculo Ø 6 mm
                  </button>
                  <button
                    type="button"
                    onClick={() => {
                      setLaserMarkPt({ x: state.x, y: state.y });
                      setNotice(`Ponto laser registado em X=${state.x.toFixed(2)}, Y=${state.y.toFixed(2)}.`);
                    }}
                    className="bg-[#0b0f17] hover:bg-[#243049] border border-red-500/40 py-1.5 rounded font-semibold text-rose-300"
                  >
                    Marcar Posição Laser
                  </button>
                </div>

                <button
                  disabled={busy}
                  onClick={() =>
                    void runAction(async () => {
                      const f = await captureLiveCcd();
                      const laser = laserMarkPt ?? { x: state.x, y: state.y };
                      const resX = f?.detectedMark?.found ? f.detectedMark.offsetXMm : 0;
                      const resY = f?.detectedMark?.found ? f.detectedMark.offsetYMm : 0;
                      const ox = Number((state.x - laser.x + resX).toFixed(4));
                      const oy = Number((state.y - laser.y + resY).toFixed(4));
                      setCamOffX(ox);
                      setCamOffY(oy);
                      setNotice(`Offset Câmara calculado: X=${ox} mm, Y=${oy} mm.`);
                    })
                  }
                  className="w-full bg-cyan-600/20 hover:bg-cyan-600/35 border border-cyan-500/45 text-cyan-200 font-semibold py-1.5 rounded"
                >
                  Reached: Calcular Offset Câmara pela CCD
                </button>

                <div className="grid grid-cols-2 gap-2">
                  <label className="text-slate-400">
                    Camera Offset X (mm)
                    <input
                      type="number"
                      step={0.01}
                      value={camOffX}
                      onChange={(e) => setCamOffX(Number(e.target.value))}
                      className="mt-1 w-full bg-[#0b0f17] border border-[#2d3b55] rounded px-2 py-1 text-slate-100 font-mono"
                    />
                  </label>
                  <label className="text-slate-400">
                    Camera Offset Y (mm)
                    <input
                      type="number"
                      step={0.01}
                      value={camOffY}
                      onChange={(e) => setCamOffY(Number(e.target.value))}
                      className="mt-1 w-full bg-[#0b0f17] border border-[#2d3b55] rounded px-2 py-1 text-slate-100 font-mono"
                    />
                  </label>
                </div>

                {/* Pixel Ratio Calibration */}
                <div className="bg-[#0b0f17] border border-[#263248] rounded p-2 space-y-1.5">
                  <div className="text-[11px] font-semibold text-slate-300">Calibrar Pixel Ratio (mm/px)</div>
                  <div className="grid grid-cols-3 gap-1.5">
                    <label className="text-[10px] text-slate-400">
                      Ø Real (mm)
                      <input
                        type="number"
                        step={0.5}
                        value={knownDiamMm}
                        onChange={(e) => setKnownDiamMm(Number(e.target.value))}
                        className="mt-0.5 w-full bg-[#111827] border border-[#2d3b55] rounded px-1.5 py-1 text-slate-100 font-mono"
                      />
                    </label>
                    <label className="text-[10px] text-slate-400">
                      Raio (px)
                      <input
                        type="number"
                        step={0.5}
                        value={detectedPxRadius}
                        onChange={(e) => setDetectedPxRadius(Number(e.target.value))}
                        className="mt-0.5 w-full bg-[#111827] border border-[#2d3b55] rounded px-1.5 py-1 text-slate-100 font-mono"
                      />
                    </label>
                    <button
                      type="button"
                      onClick={() => {
                        if (knownDiamMm > 0.01 && detectedPxRadius > 0.01) {
                          const ratio = Number(((knownDiamMm * 0.5) / detectedPxRadius).toFixed(6));
                          setMmPerPixel(ratio);
                          void onUpdateCameraParams({ exposure, threshold, mmPerPixel: ratio });
                          setNotice(`Pixel ratio actualizado para ${ratio} mm/px.`);
                        }
                      }}
                      className="self-end bg-[#1a2234] hover:bg-[#243049] border border-cyan-500/40 text-cyan-200 py-1 px-2 rounded text-[11px] font-semibold"
                    >
                      Calcular ({mmPerPixel})
                    </button>
                  </div>
                </div>

                <button
                  disabled={busy}
                  onClick={() =>
                    void runAction(
                      () => onSaveCameraOffset(camOffX, camOffY, mmPerPixel),
                      'Offset da câmara e pixel ratio guardados.',
                      'offsets'
                    )
                  }
                  className="w-full flex items-center justify-center gap-1.5 bg-emerald-600 hover:bg-emerald-500 text-white font-semibold py-2 rounded"
                >
                  <Save size={14} />
                  <span>Guardar Offset Câmara</span>
                </button>
              </div>

              {/* Right: Cutting Head #1/#2/#3 */}
              <div className="bg-[#1a2234] border border-[#263248] rounded-lg p-3.5 space-y-3">
                <div className="flex items-center justify-between">
                  <span className="font-bold text-slate-100">2. Offsets das Cabeças (T1–T3)</span>
                  <select
                    value={offsetHead}
                    onChange={(e) => setOffsetHead(Number(e.target.value))}
                    className="bg-[#0b0f17] border border-[#2d3b55] rounded px-2 py-1 text-slate-100"
                  >
                    {cutters.map((c) => (
                      <option key={c.index} value={c.index}>
                        T{c.index + 1} (#{c.index + 1}Cutter · {getToolShortLabel(c.currentTool)})
                      </option>
                    ))}
                  </select>
                </div>

                <p className="text-[11px] text-slate-400 leading-relaxed">
                  Coloque papel sob a cabeça seleccionada, execute o círculo de teste, retire o disco sem mover a folha, posicione a câmara sobre o furo e clique em <b>Calcular pela CCD</b>.
                </p>

                <button
                  disabled={busy}
                  onClick={() =>
                    void runAction(async () => {
                      setCutTestPt({ x: state.x, y: state.y });
                      await onCutTestCircle(offsetHead, 6);
                    }, `Círculo de teste T${offsetHead + 1} executado. Posicione a câmara no furo.`)
                  }
                  className="w-full bg-[#0b0f17] hover:bg-[#243049] border border-[#2d3b55] py-2 rounded font-semibold text-slate-200"
                >
                  Cortar Círculo com Cabeça T{offsetHead + 1}
                </button>

                <button
                  disabled={busy}
                  onClick={() =>
                    void runAction(async () => {
                      const f = await captureLiveCcd();
                      const resX = f?.detectedMark?.found ? f.detectedMark.offsetXMm : 0;
                      const resY = f?.detectedMark?.found ? f.detectedMark.offsetYMm : 0;
                      const ox = Number((state.x + resX - camOffX - cutTestPt.x).toFixed(4));
                      const oy = Number((state.y + resY - camOffY - cutTestPt.y).toFixed(4));
                      setHeadOffX(ox);
                      setHeadOffY(oy);
                      setNotice(`Offset T${offsetHead + 1} calculado: X=${ox} mm, Y=${oy} mm.`);
                    })
                  }
                  className="w-full bg-cyan-600/20 hover:bg-cyan-600/35 border border-cyan-500/45 text-cyan-200 font-semibold py-2 rounded"
                >
                  Reached: Calcular Offset T{offsetHead + 1} pela CCD
                </button>

                <div className="grid grid-cols-2 gap-2">
                  <label className="text-slate-400">
                    Cutter Offset X (mm)
                    <input
                      type="number"
                      step={0.01}
                      value={headOffX}
                      onChange={(e) => setHeadOffX(Number(e.target.value))}
                      className="mt-1 w-full bg-[#0b0f17] border border-[#2d3b55] rounded px-2.5 py-1.5 text-slate-100 font-mono"
                    />
                  </label>
                  <label className="text-slate-400">
                    Cutter Offset Y (mm)
                    <input
                      type="number"
                      step={0.01}
                      value={headOffY}
                      onChange={(e) => setHeadOffY(Number(e.target.value))}
                      className="mt-1 w-full bg-[#0b0f17] border border-[#2d3b55] rounded px-2.5 py-1.5 text-slate-100 font-mono"
                    />
                  </label>
                </div>

                <button
                  disabled={busy}
                  onClick={() =>
                    void runAction(
                      () => onSaveCutterOffset(offsetHead, headOffX, headOffY),
                      `Offset da cabeça T${offsetHead + 1} guardado.`,
                      'offsets'
                    )
                  }
                  className="w-full flex items-center justify-center gap-1.5 bg-emerald-600 hover:bg-emerald-500 text-white font-semibold py-2 rounded"
                >
                  <Save size={14} />
                  <span>Guardar Offset T{offsetHead + 1}</span>
                </button>
              </div>
            </div>
          )}

          {/* TAB 4: V-CUT ASSISTANT */}
          {tab === 'vcut' && (
            <div className="space-y-4">
              <div className="bg-[#1a2234] border border-[#263248] rounded-lg p-3.5 flex flex-wrap items-center justify-between gap-3">
                <div className="flex items-center gap-2">
                  <span className="font-bold text-slate-100">Cabeça V-Cut:</span>
                  <select
                    value={vcutHead}
                    onChange={(e) => setVcutHead(Number(e.target.value))}
                    className="bg-[#0b0f17] border border-[#2d3b55] rounded px-2 py-1 text-slate-100"
                  >
                    {cutters.map((c) => (
                      <option key={c.index} value={c.index}>
                        T{c.index + 1} · {getToolShortLabel(c.currentTool)}
                      </option>
                    ))}
                  </select>
                </div>

                <div className="flex items-center gap-1.5">
                  <span className="text-slate-400">Ângulo da lâmina:</span>
                  {[15, 22.5, 30, 45].map((ang) => (
                    <button
                      key={ang}
                      onClick={() => setVcutAngle(ang)}
                      className={`px-2 py-1 rounded font-semibold border ${
                        Math.abs(vcutAngle - ang) < 0.1
                          ? 'bg-violet-600/30 border-violet-400 text-violet-200'
                          : 'bg-[#0b0f17] border-[#2d3b55] text-slate-400 hover:text-white'
                      }`}
                    >
                      {ang}°
                    </button>
                  ))}
                </div>

                <button
                  disabled={busy}
                  onClick={() =>
                    void runAction(
                      () => onGenerateVCutTest(vcutHead, 80, 6),
                      'Padrão bidireccional V-Cut carregado na mesa.'
                    )
                  }
                  className="bg-cyan-600 hover:bg-cyan-500 text-white font-semibold px-3 py-1.5 rounded"
                >
                  Gerar Padrão Teste V-Cut
                </button>
              </div>

              <div className="grid grid-cols-1 md:grid-cols-2 gap-4">
                {/* Y Eccentricity */}
                <div className="bg-[#1a2234] border border-[#263248] rounded-lg p-3.5 space-y-3">
                  <div className="font-bold text-slate-100">Excentricidade Y (Tool offset_Y — Vista Lateral)</div>
                  <div className="grid grid-cols-3 gap-2 text-center text-[10px]">
                    <div className="bg-[#0b0f17] p-2 rounded border border-rose-500/30">
                      <svg viewBox="0 0 80 42" className="w-full h-10">
                        <rect x="6" y="4" width="68" height="34" fill="none" stroke="#475569" />
                        <line x1="22" y1="4" x2="54" y2="38" stroke="#f43f5e" strokeWidth="2" />
                        <line x1="58" y1="4" x2="26" y2="38" stroke="#f43f5e" strokeWidth="2" />
                      </svg>
                      <span className="text-rose-300">Cruza → Aumentar Y</span>
                    </div>
                    <div className="bg-[#0b0f17] p-2 rounded border border-amber-500/30">
                      <svg viewBox="0 0 80 42" className="w-full h-10">
                        <rect x="6" y="4" width="68" height="34" fill="none" stroke="#475569" />
                        <line x1="18" y1="4" x2="34" y2="38" stroke="#f59e0b" strokeWidth="2" />
                        <line x1="62" y1="4" x2="46" y2="38" stroke="#f59e0b" strokeWidth="2" />
                      </svg>
                      <span className="text-amber-300">Separa → Reduzir Y</span>
                    </div>
                    <div className="bg-[#0b0f17] p-2 rounded border border-emerald-500/30">
                      <svg viewBox="0 0 80 42" className="w-full h-10">
                        <rect x="6" y="4" width="68" height="34" fill="none" stroke="#475569" />
                        <polyline points="20,4 40,38 60,4" fill="none" stroke="#34d399" strokeWidth="2" />
                      </svg>
                      <span className="text-emerald-300">Vértice exacto: OK</span>
                    </div>
                  </div>
                  <div className="flex items-end gap-2">
                    <label className="flex-1 text-slate-400">
                      Tool offset_Y (mm)
                      <input
                        type="number"
                        step={0.05}
                        value={vcutExcY}
                        onChange={(e) => setVcutExcY(Number(e.target.value))}
                        className="mt-1 w-full bg-[#0b0f17] border border-[#2d3b55] rounded px-2 py-1.5 text-slate-100 font-mono"
                      />
                    </label>
                    {[-0.5, -0.2, 0.2, 0.5].map((d) => (
                      <button
                        key={d}
                        onClick={() => setVcutExcY((v) => Number((v + d).toFixed(3)))}
                        className="bg-[#0b0f17] hover:bg-[#243049] border border-[#2d3b55] px-2 py-1.5 rounded font-mono text-slate-200"
                      >
                        {d > 0 ? `+${d}` : d}
                      </button>
                    ))}
                  </div>
                </div>

                {/* X Eccentricity */}
                <div className="bg-[#1a2234] border border-[#263248] rounded-lg p-3.5 space-y-3">
                  <div className="font-bold text-slate-100">Excentricidade X (Tool offset_X — Vista pelo Verso)</div>
                  <div className="grid grid-cols-2 gap-2 text-center text-[10px]">
                    <div className="bg-[#0b0f17] p-2 rounded border border-amber-500/30">
                      <svg viewBox="0 0 80 42" className="w-full h-10">
                        <line x1="25" y1="6" x2="25" y2="30" stroke="#f59e0b" strokeWidth="2" />
                        <line x1="35" y1="12" x2="35" y2="36" stroke="#f59e0b" strokeWidth="2" />
                      </svg>
                      <span className="text-amber-300">Desfasado → Ajustar X</span>
                    </div>
                    <div className="bg-[#0b0f17] p-2 rounded border border-emerald-500/30">
                      <svg viewBox="0 0 80 42" className="w-full h-10">
                        <line x1="32" y1="8" x2="32" y2="34" stroke="#34d399" strokeWidth="2" />
                        <line x1="48" y1="8" x2="48" y2="34" stroke="#34d399" strokeWidth="2" />
                      </svg>
                      <span className="text-emerald-300">Alinhado nos topos: OK</span>
                    </div>
                  </div>
                  <div className="flex items-end gap-2">
                    <label className="flex-1 text-slate-400">
                      Tool offset_X (mm)
                      <input
                        type="number"
                        step={0.05}
                        value={vcutExcX}
                        onChange={(e) => setVcutExcX(Number(e.target.value))}
                        className="mt-1 w-full bg-[#0b0f17] border border-[#2d3b55] rounded px-2 py-1.5 text-slate-100 font-mono"
                      />
                    </label>
                    {[-0.5, -0.2, 0.2, 0.5].map((d) => (
                      <button
                        key={d}
                        onClick={() => setVcutExcX((v) => Number((v + d).toFixed(3)))}
                        className="bg-[#0b0f17] hover:bg-[#243049] border border-[#2d3b55] px-2 py-1.5 rounded font-mono text-slate-200"
                      >
                        {d > 0 ? `+${d}` : d}
                      </button>
                    ))}
                  </div>
                </div>
              </div>

              <div className="bg-[#1a2234] border border-[#263248] rounded-lg p-3.5 flex flex-wrap items-center justify-between gap-3">
                <label className="flex items-center gap-2 text-slate-300">
                  <span>Compensação lateral V-Cut (mm):</span>
                  <input
                    type="number"
                    step={0.1}
                    value={vcutSideComp}
                    onChange={(e) => setVcutSideComp(Number(e.target.value))}
                    className="w-24 bg-[#0b0f17] border border-[#2d3b55] rounded px-2 py-1 text-slate-100 font-mono"
                  />
                </label>
                <button
                  disabled={busy}
                  onClick={() =>
                    void runAction(
                      () => onSaveVCut(vcutHead, vcutAngle, vcutExcX, vcutExcY, vcutSideComp),
                      `Parâmetros V-Cut da cabeça T${vcutHead + 1} guardados.`,
                      'vcut'
                    )
                  }
                  className="flex items-center gap-1.5 bg-emerald-600 hover:bg-emerald-500 text-white font-semibold px-4 py-2 rounded"
                >
                  <Save size={14} />
                  <span>Guardar Parâmetros V-Cut</span>
                </button>
              </div>
            </div>
          )}

          {/* TAB 5: TABLE HEIGHT MAP */}
          {tab === 'heightmap' && (() => {
            const activeGrid = hmIsLocal ? profile.localHeightMap : profile.heightMap;
            const hasSensor = Boolean(profile.features.hasHeightMapSensor);
            const isScanning = Boolean(heightMapProgress?.active);
            const stepX = hmCountX > 1 ? hmSizeX / (hmCountX - 1) : hmSizeX;
            const stepY = hmCountY > 1 ? hmSizeY / (hmCountY - 1) : hmSizeY;

            return (
              <div className="space-y-4">
                {/* Sensor capability toggle */}
                <div className="bg-[#1a2234] border border-[#263248] rounded-lg p-3 flex flex-wrap items-center justify-between gap-3">
                  <div>
                    <div className="font-bold text-slate-100 flex items-center gap-2">
                      <span>Capacidade de Leitura de Altura da Mesa</span>
                      <span
                        className={`text-[10px] px-2 py-0.5 rounded border ${
                          hasSensor
                            ? 'bg-cyan-500/15 border-cyan-500/40 text-cyan-300'
                            : 'bg-amber-500/15 border-amber-500/40 text-amber-300'
                        }`}
                      >
                        {hasSensor ? 'Modelo com Sensor Activo' : 'Modelo sem Sensor de Mesa'}
                      </span>
                    </div>
                    <p className="text-[11px] text-slate-400 mt-0.5">
                      Compensa automaticamente diferenças de nivelamento da mesa durante o corte através de uma matriz 2D (HeightMap).
                    </p>
                  </div>
                  {onConfigureHeightMap && (
                    <label className="flex items-center gap-2 text-slate-200 cursor-pointer bg-[#0b0f17] px-3 py-1.5 rounded border border-[#2d3b55]">
                      <input
                        type="checkbox"
                        checked={hasSensor}
                        disabled={busy || isScanning}
                        onChange={(e) =>
                          void runAction(
                            () =>
                              onConfigureHeightMap({
                                hasHeightMapSensor: e.target.checked,
                                isLocal: hmIsLocal,
                              }),
                            e.target.checked
                              ? 'Sensor de altura da mesa activado neste perfil.'
                              : 'Sensor de altura da mesa desactivado neste perfil.'
                          )
                        }
                        className="accent-cyan-400"
                      />
                      <span>Activar neste modelo</span>
                    </label>
                  )}
                </div>

                {/* Global vs Regional selector + Enable/Display flags */}
                <div className="flex flex-wrap items-center justify-between gap-3 bg-[#1a2234] border border-[#263248] rounded-lg p-3">
                  <div className="flex items-center gap-2">
                    <button
                      type="button"
                      disabled={isScanning}
                      onClick={() => setHmIsLocal(false)}
                      className={`px-3 py-1.5 rounded font-semibold border transition ${
                        !hmIsLocal
                          ? 'bg-cyan-600/25 border-cyan-400 text-cyan-200'
                          : 'bg-[#0b0f17] border-[#2d3b55] text-slate-400 hover:text-white'
                      }`}
                    >
                      Mesa Completa (HeightMap.ini)
                    </button>
                    <button
                      type="button"
                      disabled={isScanning}
                      onClick={() => setHmIsLocal(true)}
                      className={`px-3 py-1.5 rounded font-semibold border transition ${
                        hmIsLocal
                          ? 'bg-amber-600/25 border-amber-400 text-amber-200'
                          : 'bg-[#0b0f17] border-[#2d3b55] text-slate-400 hover:text-white'
                      }`}
                    >
                      Área Regional (LocalHeightMap.ini)
                    </button>
                  </div>

                  {onConfigureHeightMap && (
                    <div className="flex flex-wrap items-center gap-4">
                      <label className="flex items-center gap-1.5 text-slate-200 cursor-pointer">
                        <input
                          type="checkbox"
                          disabled={!hasSensor || busy}
                          checked={Boolean(activeGrid?.enabled)}
                          onChange={(e) =>
                            void runAction(() =>
                              onConfigureHeightMap({
                                isLocal: hmIsLocal,
                                enabled: e.target.checked,
                                useTemporaryLocalMap: hmIsLocal ? e.target.checked : false,
                              })
                            )
                          }
                          className="accent-emerald-400"
                        />
                        <span>Compensar Z no corte</span>
                      </label>
                      <label className="flex items-center gap-1.5 text-slate-200 cursor-pointer">
                        <input
                          type="checkbox"
                          disabled={!hasSensor || busy}
                          checked={Boolean(activeGrid?.displayOnBed)}
                          onChange={(e) =>
                            void runAction(() =>
                              onConfigureHeightMap({
                                isLocal: hmIsLocal,
                                displayOnBed: e.target.checked,
                              })
                            )
                          }
                          className="accent-cyan-400"
                        />
                        <span>Mostrar na mesa</span>
                      </label>
                    </div>
                  )}
                </div>

                {/* Grid configuration + Live 2D heatmap */}
                <div className="grid grid-cols-1 md:grid-cols-2 gap-4">
                  {/* Left: Config & Actions */}
                  <div className="bg-[#1a2234] border border-[#263248] rounded-lg p-3.5 space-y-3">
                    <div className="flex items-center justify-between">
                      <span className="font-bold text-slate-100">
                        Parâmetros da Grelha ({hmCountX}×{hmCountY} = {hmCountX * hmCountY} pts)
                      </span>
                      <span className="text-[11px] font-mono text-slate-400">
                        Passo ≈ {stepX.toFixed(0)} × {stepY.toFixed(0)} mm
                      </span>
                    </div>

                    {hmIsLocal && (
                      <div className="flex flex-wrap gap-2">
                        <button
                          type="button"
                          onClick={() => {
                            setHmStartX(Number(Math.max(0, state.x).toFixed(1)));
                            setHmStartY(Number(Math.max(0, state.y).toFixed(1)));
                          }}
                          className="flex-1 bg-[#0b0f17] hover:bg-[#243049] border border-[#2d3b55] py-1.5 px-2 rounded text-[11px] font-semibold text-amber-300"
                        >
                          Usar Posição Actual ({state.x.toFixed(0)}, {state.y.toFixed(0)})
                        </button>
                        {documentBounds && documentBounds.width > 1 && (
                          <button
                            type="button"
                            onClick={() => {
                              setHmStartX(Number(Math.max(0, documentBounds.minX).toFixed(1)));
                              setHmStartY(Number(Math.max(0, documentBounds.minY).toFixed(1)));
                              setHmSizeX(Number(Math.max(20, documentBounds.width).toFixed(1)));
                              setHmSizeY(Number(Math.max(20, documentBounds.height).toFixed(1)));
                            }}
                            className="flex-1 bg-[#0b0f17] hover:bg-[#243049] border border-[#2d3b55] py-1.5 px-2 rounded text-[11px] font-semibold text-cyan-300"
                          >
                            Usar Área do Trabalho
                          </button>
                        )}
                      </div>
                    )}

                    <div className="grid grid-cols-2 gap-2">
                      <label className="text-slate-400">
                        Pontos em X (2–50)
                        <input
                          type="number"
                          min={2}
                          max={50}
                          value={hmCountX}
                          onChange={(e) => setHmCountX(Math.max(2, Math.min(50, Number(e.target.value) || 2)))}
                          className="mt-1 w-full bg-[#0b0f17] border border-[#2d3b55] rounded px-2 py-1.5 text-slate-100 font-mono"
                        />
                      </label>
                      <label className="text-slate-400">
                        Pontos em Y (2–50)
                        <input
                          type="number"
                          min={2}
                          max={50}
                          value={hmCountY}
                          onChange={(e) => setHmCountY(Math.max(2, Math.min(50, Number(e.target.value) || 2)))}
                          className="mt-1 w-full bg-[#0b0f17] border border-[#2d3b55] rounded px-2 py-1.5 text-slate-100 font-mono"
                        />
                      </label>
                      <label className="text-slate-400">
                        Início X (mm)
                        <input
                          type="number"
                          step={5}
                          value={hmStartX}
                          onChange={(e) => setHmStartX(Number(e.target.value) || 0)}
                          className="mt-1 w-full bg-[#0b0f17] border border-[#2d3b55] rounded px-2 py-1.5 text-slate-100 font-mono"
                        />
                      </label>
                      <label className="text-slate-400">
                        Início Y (mm)
                        <input
                          type="number"
                          step={5}
                          value={hmStartY}
                          onChange={(e) => setHmStartY(Number(e.target.value) || 0)}
                          className="mt-1 w-full bg-[#0b0f17] border border-[#2d3b55] rounded px-2 py-1.5 text-slate-100 font-mono"
                        />
                      </label>
                      <label className="text-slate-400">
                        Largura Área X (mm)
                        <input
                          type="number"
                          step={10}
                          value={hmSizeX}
                          onChange={(e) => setHmSizeX(Math.max(10, Number(e.target.value) || 10))}
                          className="mt-1 w-full bg-[#0b0f17] border border-[#2d3b55] rounded px-2 py-1.5 text-slate-100 font-mono"
                        />
                      </label>
                      <label className="text-slate-400">
                        Altura Área Y (mm)
                        <input
                          type="number"
                          step={10}
                          value={hmSizeY}
                          onChange={(e) => setHmSizeY(Math.max(10, Number(e.target.value) || 10))}
                          className="mt-1 w-full bg-[#0b0f17] border border-[#2d3b55] rounded px-2 py-1.5 text-slate-100 font-mono"
                        />
                      </label>
                    </div>

                    <div className="grid grid-cols-2 gap-2">
                      <label className="text-slate-400">
                        Modo de Sensor
                        <select
                          value={hmMeasureMode}
                          onChange={(e) => setHmMeasureMode(Number(e.target.value))}
                          className="mt-1 w-full bg-[#0b0f17] border border-[#2d3b55] rounded px-2 py-1.5 text-slate-100"
                        >
                          <option value={1}>Sensor Laser (COM)</option>
                          <option value={0}>Sonda Contacto Z (DI)</option>
                        </select>
                      </label>
                      <label className="text-slate-400">
                        {hmMeasureMode === 1 ? 'Porta COM Laser' : 'Porta DI Sonda'}
                        <input
                          type="number"
                          min={1}
                          max={32}
                          value={hmSensorPort}
                          onChange={(e) => setHmSensorPort(Math.max(1, Math.min(32, Number(e.target.value) || 1)))}
                          className="mt-1 w-full bg-[#0b0f17] border border-[#2d3b55] rounded px-2 py-1.5 text-slate-100 font-mono"
                        />
                      </label>
                    </div>

                    <label className="flex items-center gap-2 text-slate-300 cursor-pointer">
                      <input
                        type="checkbox"
                        checked={hmActivateVacuum}
                        onChange={(e) => setHmActivateVacuum(e.target.checked)}
                        className="accent-emerald-400"
                      />
                      <span>Ligar vácuo da mesa automaticamente durante a leitura</span>
                    </label>

                    {heightMapProgress && (heightMapProgress.active || heightMapProgress.currentPoint > 0) && (
                      <div className="bg-[#0b0f17] border border-[#263248] rounded p-2.5 space-y-1.5">
                        <div className="flex justify-between text-[11px] font-mono text-cyan-300">
                          <span>{heightMapProgress.statusMessage}</span>
                          <span>
                            {heightMapProgress.currentPoint}/{heightMapProgress.totalPoints}
                          </span>
                        </div>
                        <div className="w-full h-1.5 bg-slate-800 rounded overflow-hidden">
                          <div
                            className="h-full bg-cyan-400 transition-all"
                            style={{
                              width: `${Math.min(
                                100,
                                (heightMapProgress.currentPoint / Math.max(1, heightMapProgress.totalPoints)) * 100
                              )}%`,
                            }}
                          />
                        </div>
                      </div>
                    )}

                    <div className="flex flex-wrap gap-2">
                      {isScanning && onCancelHeightMapScan ? (
                        <button
                          type="button"
                          onClick={() => void onCancelHeightMapScan()}
                          className="flex-1 flex items-center justify-center gap-1.5 bg-red-600 hover:bg-red-500 text-white font-semibold py-2 px-3 rounded"
                        >
                          <Square size={13} />
                          <span>Cancelar Leitura</span>
                        </button>
                      ) : (
                        onScanHeightMap && (
                          <button
                            type="button"
                            disabled={!hasSensor || busy}
                            onClick={() =>
                              void runAction(
                                () =>
                                  onScanHeightMap({
                                    isLocal: hmIsLocal,
                                    startX: hmStartX,
                                    startY: hmStartY,
                                    sizeX: hmSizeX,
                                    sizeY: hmSizeY,
                                    countX: hmCountX,
                                    countY: hmCountY,
                                    measureMode: hmMeasureMode,
                                    sensorPort: hmSensorPort,
                                    activateVacuum: hmActivateVacuum,
                                  }),
                                'Leitura da altura da mesa concluída e guardada.',
                                'heightmap'
                              )
                            }
                            className="flex-1 flex items-center justify-center gap-1.5 bg-cyan-600 hover:bg-cyan-500 disabled:opacity-50 text-white font-semibold py-2 px-3 rounded"
                          >
                            <Play size={14} />
                            <span>Iniciar Leitura da Mesa</span>
                          </button>
                        )
                      )}

                      {onConfigureHeightMap && (
                        <button
                          type="button"
                          disabled={busy || isScanning}
                          onClick={() =>
                            void runAction(
                              () =>
                                onConfigureHeightMap({
                                  isLocal: hmIsLocal,
                                  startX: hmStartX,
                                  startY: hmStartY,
                                  sizeX: hmSizeX,
                                  sizeY: hmSizeY,
                                  countX: hmCountX,
                                  countY: hmCountY,
                                  measureMode: hmMeasureMode,
                                  sensorPort: hmSensorPort,
                                }),
                              'Parâmetros do mapa de alturas guardados.'
                            )
                          }
                          className="flex items-center justify-center gap-1.5 bg-emerald-600 hover:bg-emerald-500 disabled:opacity-50 text-white font-semibold py-2 px-3 rounded"
                        >
                          <Save size={14} />
                          <span>Guardar</span>
                        </button>
                      )}
                    </div>

                    <div className="grid grid-cols-3 gap-2">
                      {onImportHeightMap && (
                        <button
                          type="button"
                          disabled={busy || isScanning}
                          onClick={() =>
                            void runAction(
                              () => onImportHeightMap(hmIsLocal),
                              'Mapa .ini importado com sucesso.',
                              'heightmap'
                            )
                          }
                          className="flex items-center justify-center gap-1 bg-[#0b0f17] hover:bg-[#243049] border border-[#2d3b55] py-1.5 rounded text-slate-200"
                        >
                          <Upload size={13} />
                          <span>Importar .ini</span>
                        </button>
                      )}
                      {onExportHeightMap && (
                        <button
                          type="button"
                          disabled={busy || isScanning}
                          onClick={() =>
                            void runAction(
                              () => onExportHeightMap(hmIsLocal),
                              'Mapa .ini exportado.'
                            )
                          }
                          className="flex items-center justify-center gap-1 bg-[#0b0f17] hover:bg-[#243049] border border-[#2d3b55] py-1.5 rounded text-slate-200"
                        >
                          <Download size={13} />
                          <span>Exportar .ini</span>
                        </button>
                      )}
                      {onClearHeightMap && (
                        <button
                          type="button"
                          disabled={busy || isScanning}
                          onClick={() =>
                            void runAction(
                              () => onClearHeightMap(hmIsLocal),
                              'Mapa de alturas limpo.'
                            )
                          }
                          className="flex items-center justify-center gap-1 bg-[#0b0f17] hover:bg-red-950/60 border border-[#2d3b55] hover:border-red-500/50 py-1.5 rounded text-red-300"
                        >
                          <Trash2 size={13} />
                          <span>Limpar</span>
                        </button>
                      )}
                    </div>
                  </div>

                  {/* Right: Interactive 2D Heatmap & Stats */}
                  <div className="bg-[#1a2234] border border-[#263248] rounded-lg p-3.5 space-y-3">
                    <div className="flex items-center justify-between">
                      <span className="font-bold text-slate-100">Mapa 2D de Nivelamento</span>
                      {hmHover && (
                        <span className="text-[11px] font-mono text-cyan-300">
                          ({hmHover.x.toFixed(0)}, {hmHover.y.toFixed(0)}) → ΔZ {hmHover.dz >= 0 ? '+' : ''}
                          {hmHover.dz.toFixed(3)} mm
                        </span>
                      )}
                    </div>

                    <div className="flex justify-center">
                      <canvas
                        ref={hmCanvasRef}
                        onMouseMove={(e) => {
                          if (!activeGrid?.stats?.hasData) {
                            setHmHover(null);
                            return;
                          }
                          const rect = e.currentTarget.getBoundingClientRect();
                          const pad = 16;
                          const nx = Math.max(0, Math.min(1, (e.clientX - rect.left - pad) / Math.max(1, rect.width - pad * 2)));
                          const ny = Math.max(0, Math.min(1, 1 - (e.clientY - rect.top - pad) / Math.max(1, rect.height - pad * 2)));
                          const mx = activeGrid.startX + nx * activeGrid.sizeX;
                          const my = activeGrid.startY + ny * activeGrid.sizeY;
                          const dz = sampleGridDeltaMm(activeGrid, mx, my, true);
                          if (dz !== null) setHmHover({ x: mx, y: my, dz });
                        }}
                        onMouseLeave={() => setHmHover(null)}
                        className="rounded border border-[#2d3b55] w-full max-w-[360px] h-[230px]"
                      />
                    </div>

                    <div className="flex items-center justify-between text-[10px] font-mono text-slate-400 px-1">
                      <span className="text-blue-400">■ Mais Baixo (−ΔZ)</span>
                      <span className="text-emerald-400">■ Plano Ref. (0.00)</span>
                      <span className="text-red-400">■ Mais Alto (+ΔZ)</span>
                    </div>

                    <div className="grid grid-cols-4 gap-2 text-center font-mono text-[11px]">
                      <div className="bg-[#0b0f17] border border-[#263248] rounded p-2">
                        <div className="text-[10px] text-slate-400">Mín Z</div>
                        <div className="font-bold text-blue-300">
                          {activeGrid?.stats?.hasData ? `${activeGrid.stats.minZ.toFixed(2)}` : '—'}
                        </div>
                      </div>
                      <div className="bg-[#0b0f17] border border-[#263248] rounded p-2">
                        <div className="text-[10px] text-slate-400">Máx Z</div>
                        <div className="font-bold text-red-300">
                          {activeGrid?.stats?.hasData ? `${activeGrid.stats.maxZ.toFixed(2)}` : '—'}
                        </div>
                      </div>
                      <div className="bg-[#0b0f17] border border-[#263248] rounded p-2">
                        <div className="text-[10px] text-slate-400">Desnível</div>
                        <div className="font-bold text-amber-300">
                          {activeGrid?.stats?.hasData ? `${activeGrid.stats.rangeMm.toFixed(2)} mm` : '—'}
                        </div>
                      </div>
                      <div className="bg-[#0b0f17] border border-[#263248] rounded p-2">
                        <div className="text-[10px] text-slate-400">Pontos</div>
                        <div className="font-bold text-emerald-300">
                          {activeGrid?.stats?.hasData ? activeGrid.stats.measuredCount : 0}
                        </div>
                      </div>
                    </div>
                  </div>
                </div>
              </div>
            );
          })()}
        </div>

        {wizardMode && (
          <div
            data-testid="calib-wizard-footer"
            className="px-5 py-3 border-t border-[#263248] bg-[#0e1420] flex flex-wrap items-center justify-between gap-2 text-xs"
          >
            <button
              type="button"
              data-testid="calib-wizard-prev"
              disabled={wizardStepIdx <= 0}
              onClick={() => {
                if (wizardStepIdx > 0) {
                  setTab(CALIBRATION_WIZARD_STEPS[wizardStepIdx - 1].id);
                  setNotice(null);
                }
              }}
              className="flex items-center gap-1 px-3 py-1.5 rounded-md bg-[#161f30] hover:bg-[#1f293d] disabled:opacity-40 border border-[#2d3b55] text-slate-200 font-semibold transition"
            >
              <ChevronLeft size={14} />
              <span>Passo Anterior</span>
            </button>

            <div className="flex flex-wrap items-center gap-2">
              <button
                type="button"
                data-testid="calib-wizard-skip-step"
                onClick={() => {
                  setWizardStatus((prev) => ({ ...prev, [currentWizardMeta.id]: 'skipped' }));
                  if (wizardStepIdx + 1 < CALIBRATION_WIZARD_STEPS.length) {
                    setTab(CALIBRATION_WIZARD_STEPS[wizardStepIdx + 1].id);
                    setNotice(null);
                  }
                }}
                className="flex items-center gap-1 px-3 py-1.5 rounded-md bg-[#161f30] hover:bg-[#1f293d] border border-[#2d3b55] text-slate-300 font-medium transition"
              >
                <SkipForward size={13} />
                <span>Saltar (Manter Fábrica)</span>
              </button>

              <button
                type="button"
                data-testid="calib-wizard-mark-step"
                onClick={() => {
                  setWizardStatus((prev) => ({ ...prev, [currentWizardMeta.id]: 'calibrated' }));
                  if (wizardStepIdx + 1 < CALIBRATION_WIZARD_STEPS.length) {
                    setTab(CALIBRATION_WIZARD_STEPS[wizardStepIdx + 1].id);
                    setNotice(null);
                  }
                }}
                className="flex items-center gap-1 px-3 py-1.5 rounded-md bg-emerald-600/25 hover:bg-emerald-600/40 border border-emerald-500/50 text-emerald-200 font-semibold transition"
              >
                <CheckCircle2 size={14} />
                <span>Confirmar Passo ✓</span>
              </button>
            </div>

            {wizardStepIdx + 1 < CALIBRATION_WIZARD_STEPS.length ? (
              <button
                type="button"
                data-testid="calib-wizard-next"
                onClick={() => {
                  setTab(CALIBRATION_WIZARD_STEPS[wizardStepIdx + 1].id);
                  setNotice(null);
                }}
                className="flex items-center gap-1 px-3.5 py-1.5 rounded-md bg-cyan-600 hover:bg-cyan-500 text-white font-bold transition"
              >
                <span>Próximo Passo</span>
                <ChevronRight size={14} />
              </button>
            ) : (
              <button
                type="button"
                data-testid="calib-wizard-finish"
                disabled={wizardFinishing}
                onClick={() => void finishWizard(true)}
                className="flex items-center gap-1.5 px-4 py-1.5 rounded-md bg-emerald-600 hover:bg-emerald-500 disabled:opacity-50 text-white font-bold transition"
              >
                <CheckCircle2 size={14} />
                <span>{wizardFinishing ? 'A concluir...' : 'Concluir Calibração e Entrar no Estúdio'}</span>
              </button>
            )}
          </div>
        )}
      </div>
    </div>
  );
};
