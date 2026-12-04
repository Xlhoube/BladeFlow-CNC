import React, { useEffect, useRef, useState } from 'react';
import { ScanLine, Crosshair, X, RotateCcw, Grid } from 'lucide-react';
import type {
  AlignmentResultDto,
  CameraConfig,
  CameraFrameDto,
  RegistrationMark,
} from '../types/cnc';
import { bridge } from '../bridge/nativeBridge';

interface CameraPipProps {
  camera: CameraConfig;
  marks: RegistrationMark[];
  mvAvailable: boolean;
  alignment: AlignmentResultDto | null;
  onGenerateMarks: () => void;
  onScanAndAlign: () => Promise<void>;
  onResetAlignment: () => void;
  onClose: () => void;
}

export const CameraPip: React.FC<CameraPipProps> = ({
  camera,
  marks,
  mvAvailable,
  alignment,
  onGenerateMarks,
  onScanAndAlign,
  onResetAlignment,
  onClose,
}) => {
  const canvasRef = useRef<HTMLCanvasElement | null>(null);
  const [exposure, setExposure] = useState(camera.exposure);
  const [gain, setGain] = useState(camera.gain);
  const [threshold, setThreshold] = useState(camera.threshold0);
  const [hardwareMode, setHardwareMode] = useState(false);
  const [frameData, setFrameData] = useState<CameraFrameDto | null>(null);
  const [busy, setBusy] = useState(false);

  useEffect(() => {
    let active = true;
    const poll = async () => {
      try {
        const res = await bridge.invoke<CameraFrameDto>('ccd.captureFrame');
        if (active && res) setFrameData(res);
      } catch {
        // Ignore transient poll failure
      }
    };
    poll();
    const timer = window.setInterval(poll, 220);
    return () => {
      active = false;
      window.clearInterval(timer);
    };
  }, [hardwareMode]);

  useEffect(() => {
    const canvas = canvasRef.current;
    if (!canvas) return;
    const ctx = canvas.getContext('2d');
    if (!ctx) return;

    const w = canvas.width;
    const h = canvas.height;
    ctx.fillStyle = '#090d14';
    ctx.fillRect(0, 0, w, h);

    if (frameData && frameData.grayBase64) {
      const bin = atob(frameData.grayBase64);
      const fw = frameData.width;
      const fh = frameData.height;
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
    }

    // Optical center crosshair
    ctx.strokeStyle = 'rgba(6, 182, 212, 0.5)';
    ctx.lineWidth = 1;
    ctx.beginPath();
    ctx.moveTo(w / 2, 0);
    ctx.lineTo(w / 2, h);
    ctx.moveTo(0, h / 2);
    ctx.lineTo(w, h / 2);
    ctx.stroke();

    // Detected mark overlay
    if (frameData?.detectedMark?.found) {
      const sx = w / Math.max(1, frameData.width);
      const sy = h / Math.max(1, frameData.height);
      const cx = frameData.detectedMark.centerX * sx;
      const cy = frameData.detectedMark.centerY * sy;
      const rad = Math.max(8, frameData.detectedMark.radiusPx * sx);

      ctx.strokeStyle = '#10b981';
      ctx.lineWidth = 2;
      ctx.beginPath();
      ctx.arc(cx, cy, rad, 0, Math.PI * 2);
      ctx.stroke();

      ctx.strokeStyle = '#f59e0b';
      ctx.beginPath();
      ctx.moveTo(cx - 8, cy);
      ctx.lineTo(cx + 8, cy);
      ctx.moveTo(cx, cy - 8);
      ctx.lineTo(cx, cy + 8);
      ctx.stroke();
    }
  }, [frameData]);

  const handleParamChange = (next: { exposure?: number; gain?: number; threshold?: number }) => {
    const e = next.exposure ?? exposure;
    const g = next.gain ?? gain;
    const t = next.threshold ?? threshold;
    setExposure(e);
    setGain(g);
    setThreshold(t);
    bridge.invoke('ccd.setParams', { exposure: e, gain: g, threshold: t });
  };

  const handleToggleHardware = async (wantHw: boolean) => {
    try {
      await bridge.invoke('ccd.connect', { hardware: wantHw });
      setHardwareMode(wantHw);
    } catch (err) {
      alert(err instanceof Error ? err.message : 'Câmara Hikvision indisponível.');
    }
  };

  const handleScan = async () => {
    setBusy(true);
    try {
      await onScanAndAlign();
    } finally {
      setBusy(false);
    }
  };

  return (
    <div className="absolute bottom-4 left-4 w-80 bg-[#111827]/95 backdrop-blur border border-[#2f3e5c] rounded-xl shadow-2xl overflow-hidden z-20">
      <div className="px-3 py-2 bg-[#1a2234] border-b border-[#263248] flex items-center justify-between">
        <div className="flex items-center gap-1.5 text-xs font-semibold text-slate-100">
          <ScanLine size={14} className="text-amber-400" />
          <span>Câmara CCD (Hikvision MVS)</span>
        </div>
        <button onClick={onClose} className="text-slate-400 hover:text-white">
          <X size={14} />
        </button>
      </div>

      <div className="p-2.5 space-y-2">
        <div className="flex items-center justify-between gap-2 text-[11px]">
          <div className="flex bg-[#0b0f17] rounded p-0.5 border border-[#263248]">
            <button
              onClick={() => handleToggleHardware(false)}
              className={`px-2 py-0.5 rounded ${
                !hardwareMode ? 'bg-cyan-600/30 text-cyan-300 font-semibold' : 'text-slate-400'
              }`}
            >
              Simulador
            </button>
            <button
              onClick={() => handleToggleHardware(true)}
              title={mvAvailable ? 'Ligar à câmara Hikvision real' : 'MvCameraControl.dll ausente neste PC'}
              className={`px-2 py-0.5 rounded ${
                hardwareMode ? 'bg-emerald-600/30 text-emerald-300 font-semibold' : 'text-slate-400'
              }`}
            >
              Hikvision MVS
            </button>
          </div>
          <span className="text-slate-400 font-mono">
            {marks.filter((m) => m.detected).length}/{marks.length} marcas
          </span>
        </div>

        <div className="relative rounded-lg overflow-hidden border border-[#263248]">
          <canvas ref={canvasRef} width={296} height={155} className="w-full h-36 block" />
          {frameData?.detectedMark?.found && (
            <div className="absolute bottom-1.5 left-1.5 text-[10px] font-mono bg-black/70 text-emerald-300 px-1.5 py-0.5 rounded">
              ΔX {frameData.detectedMark.offsetXMm.toFixed(2)} · ΔY {frameData.detectedMark.offsetYMm.toFixed(2)} mm
            </div>
          )}
        </div>

        <div className="grid grid-cols-3 gap-2 text-[10px] text-slate-300">
          <label>
            Exp. ({Math.round(exposure)})
            <input
              type="range"
              min={2000}
              max={35000}
              step={500}
              value={exposure}
              onChange={(e) => handleParamChange({ exposure: Number(e.target.value) })}
              className="w-full accent-cyan-400"
            />
          </label>
          <label>
            Ganho ({gain.toFixed(1)})
            <input
              type="range"
              min={0}
              max={20}
              step={0.5}
              value={gain}
              onChange={(e) => handleParamChange({ gain: Number(e.target.value) })}
              className="w-full accent-amber-400"
            />
          </label>
          <label>
            Limiar ({threshold})
            <input
              type="range"
              min={20}
              max={180}
              step={5}
              value={threshold}
              onChange={(e) => handleParamChange({ threshold: Number(e.target.value) })}
              className="w-full accent-emerald-400"
            />
          </label>
        </div>

        {alignment && alignment.success && (
          <div className="bg-emerald-500/10 border border-emerald-500/30 rounded px-2 py-1 text-[10px] font-mono text-emerald-300">
            Rot: {alignment.rotationDeg.toFixed(2)}° · Esc: {alignment.scaleX.toFixed(3)}/{alignment.scaleY.toFixed(3)} · Erro: {alignment.maxResidualMm.toFixed(3)} mm
          </div>
        )}

        <div className="grid grid-cols-3 gap-1.5">
          <button
            onClick={onGenerateMarks}
            className="flex items-center justify-center gap-1 bg-[#1a2234] hover:bg-[#243049] border border-[#2d3b55] text-slate-200 text-[11px] font-semibold py-1.5 rounded-md transition"
          >
            <Grid size={12} className="text-cyan-400" />
            <span>4 Marcas</span>
          </button>
          <button
            onClick={handleScan}
            disabled={busy}
            className="flex items-center justify-center gap-1 bg-amber-600 hover:bg-amber-500 disabled:opacity-50 text-white text-[11px] font-semibold py-1.5 rounded-md transition"
          >
            <Crosshair size={12} />
            <span>{busy ? 'A ler...' : 'Alinhar'}</span>
          </button>
          <button
            onClick={onResetAlignment}
            className="flex items-center justify-center gap-1 bg-[#1a2234] hover:bg-[#243049] border border-[#2d3b55] text-slate-200 text-[11px] font-semibold py-1.5 rounded-md transition"
          >
            <RotateCcw size={12} />
            <span>Repor</span>
          </button>
        </div>
      </div>
    </div>
  );
};
