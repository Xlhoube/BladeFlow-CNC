import React, { useEffect, useRef, useState } from 'react';
import { ScanLine, Crosshair, X } from 'lucide-react';
import type { CameraConfig, RegistrationMark } from '../types/cnc';

interface CameraPipProps {
  camera: CameraConfig;
  marks: RegistrationMark[];
  headX: number;
  headY: number;
  onDetectMarks: () => void;
  onClose: () => void;
}

export const CameraPip: React.FC<CameraPipProps> = ({
  camera,
  marks,
  headX,
  headY,
  onDetectMarks,
  onClose,
}) => {
  const canvasRef = useRef<HTMLCanvasElement | null>(null);
  const [exposure, setExposure] = useState(camera.exposure);
  const [gain, setGain] = useState(camera.gain);

  useEffect(() => {
    const canvas = canvasRef.current;
    if (!canvas) return;
    const ctx = canvas.getContext('2d');
    if (!ctx) return;

    const w = canvas.width;
    const h = canvas.height;
    ctx.fillStyle = '#090d14';
    ctx.fillRect(0, 0, w, h);

    // Simulated optical sensor vignette & target mark
    const grad = ctx.createRadialGradient(w / 2, h / 2, 10, w / 2, h / 2, w * 0.7);
    const bright = Math.min(0.45, Math.max(0.1, (exposure / 30000) * 0.35 + gain * 0.015));
    grad.addColorStop(0, `rgba(148, 163, 184, ${bright})`);
    grad.addColorStop(1, 'rgba(15, 23, 42, 0.95)');
    ctx.fillStyle = grad;
    ctx.fillRect(0, 0, w, h);

    // Crosshair grid
    ctx.strokeStyle = 'rgba(6, 182, 212, 0.45)';
    ctx.lineWidth = 1;
    ctx.beginPath();
    ctx.moveTo(w / 2, 0);
    ctx.lineTo(w / 2, h);
    ctx.moveTo(0, h / 2);
    ctx.lineTo(w, h / 2);
    ctx.stroke();

    // Calibration ring
    ctx.strokeStyle = 'rgba(245, 158, 11, 0.8)';
    ctx.beginPath();
    ctx.arc(w / 2, h / 2, 24, 0, Math.PI * 2);
    ctx.stroke();

    // Simulated detected registration circle
    const offsetX = Math.sin(headX * 0.05) * 4;
    const offsetY = Math.cos(headY * 0.05) * 4;
    ctx.fillStyle = '#e2e8f0';
    ctx.beginPath();
    ctx.arc(w / 2 + offsetX, h / 2 + offsetY, 9, 0, Math.PI * 2);
    ctx.fill();
    ctx.strokeStyle = '#10b981';
    ctx.lineWidth = 2;
    ctx.beginPath();
    ctx.arc(w / 2 + offsetX, h / 2 + offsetY, 13, 0, Math.PI * 2);
    ctx.stroke();
  }, [exposure, gain, headX, headY]);

  return (
    <div className="absolute bottom-4 left-4 w-72 bg-[#111827]/95 backdrop-blur border border-[#2f3e5c] rounded-xl shadow-2xl overflow-hidden z-20">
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
        <div className="relative rounded-lg overflow-hidden border border-[#263248]">
          <canvas ref={canvasRef} width={268} height={140} className="w-full h-32 block" />
          <div className="absolute top-1.5 left-1.5 text-[10px] bg-black/60 text-emerald-300 px-1.5 py-0.5 rounded">
            {marks.filter((m) => m.detected).length}/{marks.length || 4} marcas
          </div>
          <div className="absolute bottom-1.5 right-1.5 text-[10px] bg-black/60 text-slate-300 px-1.5 py-0.5 rounded">
            {camera.frameRate} FPS
          </div>
        </div>

        <div className="grid grid-cols-2 gap-2 text-[11px] text-slate-300">
          <label>
            Exposição ({Math.round(exposure)})
            <input
              type="range"
              min={2000}
              max={35000}
              step={500}
              value={exposure}
              onChange={(e) => setExposure(Number(e.target.value))}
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
              onChange={(e) => setGain(Number(e.target.value))}
              className="w-full accent-amber-400"
            />
          </label>
        </div>

        <button
          onClick={onDetectMarks}
          className="w-full flex items-center justify-center gap-1.5 bg-amber-600 hover:bg-amber-500 text-white text-xs font-semibold py-1.5 rounded-md transition"
        >
          <Crosshair size={13} />
          <span>Ler Marcas de Registo</span>
        </button>
      </div>
    </div>
  );
};
