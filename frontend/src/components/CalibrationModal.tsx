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
} from 'lucide-react';
import type {
  CameraFrameDto,
  ControllerState,
  CutterHeadConfig,
  MachineProfile,
} from '../types/cnc';
import { getToolShortLabel } from '../constants/tools';

export type CalibrationTab = 'height' | 'aaxis' | 'offsets' | 'vcut';

interface CalibrationModalProps {
  profile: MachineProfile;
  state: ControllerState;
  initialTab?: CalibrationTab;
  onClose: () => void;
  onJog: (axis: string, deltaMm: number, speedMmPerSec?: number) => Promise<void>;
  onHomeAxes: (axes: 'XY' | 'Z' | 'ZA' | 'ALL') => Promise<void>;
  onMeasureHeight: () => Promise<boolean | void>;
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
}

export const CalibrationModal: React.FC<CalibrationModalProps> = ({
  profile,
  state,
  initialTab = 'height',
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

  const runAction = async (fn: () => Promise<void>, okMsg?: string) => {
    setBusy(true);
    setNotice(null);
    try {
      await fn();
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

  return (
    <div className="fixed inset-0 z-50 bg-black/75 backdrop-blur-sm flex items-center justify-center p-4">
      <div className="bg-[#111827] border border-[#2d3b55] rounded-xl w-full max-w-4xl shadow-2xl overflow-hidden flex flex-col max-h-[92vh]">
        {/* Header */}
        <div className="px-5 py-3.5 border-b border-[#263248] flex items-center justify-between bg-[#0e1420]">
          <div className="flex items-center gap-2.5">
            <Crosshair size={18} className="text-cyan-400" />
            <div>
              <h2 className="text-sm font-bold text-slate-100">
                Centro de Calibração &amp; Alinhamento — {profile.name}
              </h2>
              <p className="text-[11px] text-slate-400">
                Altura Manual / AKI, Zero do Eixo A, Offsets Câmara ↔ Cabeças e Excentricidade V-Cut
              </p>
            </div>
          </div>
          <button onClick={onClose} className="p-1.5 text-slate-400 hover:text-white rounded-md hover:bg-[#1a2234]">
            <X size={18} />
          </button>
        </div>

        {/* Navigation Tabs */}
        <div className="grid grid-cols-4 border-b border-[#263248] bg-[#0e1420] text-xs font-semibold">
          {(
            [
              { id: 'height', label: '1. Altura & AKI', icon: <Ruler size={14} /> },
              { id: 'aaxis', label: '2. Zero Eixo A', icon: <RotateCw size={14} /> },
              { id: 'offsets', label: '3. Câmara & Cabeças', icon: <Camera size={14} /> },
              { id: 'vcut', label: '4. Assistente V-Cut', icon: <Scissors size={14} /> },
            ] as const
          ).map((t) => (
            <button
              key={t.id}
              onClick={() => {
                setTab(t.id);
                setNotice(null);
              }}
              className={`py-2.5 flex items-center justify-center gap-1.5 border-b-2 transition ${
                tab === t.id
                  ? 'border-cyan-400 text-cyan-300 bg-[#141d2e]'
                  : 'border-transparent text-slate-400 hover:text-slate-200'
              }`}
            >
              {t.icon}
              <span>{t.label}</span>
            </button>
          ))}
        </div>

        {/* Body */}
        <div className="p-5 overflow-y-auto space-y-4 text-xs flex-1">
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
                <div className="font-bold text-slate-100">Calibração Automática AKI &amp; Compensação</div>
                <p className="text-[11px] text-slate-400 leading-relaxed">
                  1) Ajuste manualmente a ponta até tocar no feltro e clique em <b>Definir (Set)</b>. 2) Execute a sonda AKI com compensação a zero. 3) Aplique a fórmula automática <code className="text-cyan-300">Manual − AKI</code>.
                </p>

                <button
                  disabled={busy}
                  onClick={() =>
                    void runAction(async () => {
                      await onMeasureHeight();
                    }, 'Sonda AKI concluída. Verifique a altura medida abaixo.')
                  }
                  className="w-full flex items-center justify-center gap-1.5 bg-amber-600/20 hover:bg-amber-600/35 border border-amber-500/50 text-amber-200 font-semibold py-2 rounded"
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
                      value={autoDepthVal}
                      onChange={(e) => setAutoDepthVal(Number(e.target.value))}
                      className="mt-1 w-full bg-[#0b0f17] border border-[#2d3b55] rounded px-2.5 py-1.5 text-slate-100 font-mono"
                    />
                  </label>
                  <label className="text-slate-400">
                    Compensação AKI Guardada (mm)
                    <input
                      type="number"
                      step={0.0001}
                      value={autoComp}
                      onChange={(e) => setAutoComp(Number(e.target.value))}
                      className="mt-1 w-full bg-[#0b0f17] border border-[#2d3b55] rounded px-2.5 py-1.5 text-cyan-300 font-mono"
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
                    onClick={() => setAutoComp(computedAkiComp)}
                    className="bg-[#1a2234] hover:bg-[#243049] border border-cyan-500/40 text-cyan-200 px-2.5 py-1 rounded font-semibold"
                  >
                    Aplicar Fórmula
                  </button>
                </div>

                <button
                  disabled={busy}
                  onClick={() =>
                    void runAction(
                      () => onSaveToolHeight(heightHead, manualMaxDepth, autoComp),
                      `Calibração de altura T${heightHead + 1} guardada com sucesso.`
                    )
                  }
                  className="w-full flex items-center justify-center gap-1.5 bg-emerald-600 hover:bg-emerald-500 text-white font-semibold py-2 rounded"
                >
                  <Save size={14} />
                  <span>Guardar Altura &amp; Compensação T{heightHead + 1}</span>
                </button>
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
                      `HomeOffset do eixo A (${aHomeOffset.toFixed(3)}°) guardado.`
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
                      'Offset da câmara e pixel ratio guardados.'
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
                      `Offset da cabeça T${offsetHead + 1} guardado.`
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
                      `Parâmetros V-Cut da cabeça T${vcutHead + 1} guardados.`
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
        </div>
      </div>
    </div>
  );
};
