import React, { useState } from 'react';
import { X, SlidersHorizontal, Cpu, PlugZap, Save, Crosshair } from 'lucide-react';
import type { AxisConfig, ControllerState, MachineProfile } from '../types/cnc';

interface SystemParamsModalProps {
  profile: MachineProfile;
  state: ControllerState;
  onClose: () => void;
  onSetOutputBit: (bit: number, enabled: boolean) => Promise<void>;
  onSaveSystemParams: (payload: {
    axes: AxisConfig[];
    autoToolHeightX: number;
    autoToolHeightY: number;
    largeAngleDeg: number;
    publicAcc: number;
    creasingHeightStepMm: number;
    corrugationDirection: 'X' | 'Y';
    vCutSideCompensationMm: number;
    ports: MachineProfile['ports'];
  }) => Promise<void>;
}

export const SystemParamsModal: React.FC<SystemParamsModalProps> = ({
  profile,
  state,
  onClose,
  onSetOutputBit,
  onSaveSystemParams,
}) => {
  const [tab, setTab] = useState<'axes' | 'general' | 'io'>('axes');
  const [axes, setAxes] = useState<AxisConfig[]>(() =>
    profile.axes.map((a) => ({
      ...a,
      homeOffset: a.homeOffset ?? 0,
      backlash: a.backlash ?? 0,
      dirFlag: a.dirFlag ?? 1,
      homeDir: a.homeDir ?? 1,
    }))
  );
  const [selectedAxisIdx, setSelectedAxisIdx] = useState(profile.axes[0]?.index ?? 0);
  const [cmdDist, setCmdDist] = useState(1000);
  const [measDist, setMeasDist] = useState(1000);

  const [akiX, setAkiX] = useState(profile.autoToolHeightX);
  const [akiY, setAkiY] = useState(profile.autoToolHeightY);
  const [largeAngle, setLargeAngle] = useState(profile.largeAngleDeg || 15);
  const [publicAcc, setPublicAcc] = useState(profile.publicAcc ?? 2.0);
  const [creasingStep, setCreasingStep] = useState(profile.creasingHeightStepMm ?? 0);
  const [corrugDir, setCorrugDir] = useState<'X' | 'Y'>(
    String(profile.corrugationDirection || 'Y').toUpperCase() === 'X' ? 'X' : 'Y'
  );
  const [vcutSideComp, setVcutSideComp] = useState(profile.vCutSideCompensationMm ?? 0);

  const [ports, setPorts] = useState<MachineProfile['ports']>({
    ...profile.ports,
    blowbackPort: profile.ports.blowbackPort ?? 0,
    eotPort: profile.ports.eotPort ?? 0,
    potPort: profile.ports.potPort ?? 0,
    laserPort: profile.ports.laserPort ?? 0,
    dustCoverPort: profile.ports.dustCoverPort ?? 0,
    vacuumZonesUseExtIo: profile.ports.vacuumZonesUseExtIo ?? false,
    vacuumExtModuleIndex: profile.ports.vacuumExtModuleIndex ?? 0,
    vacuumZonePorts: [...(profile.ports.vacuumZonePorts ?? [])],
  });

  const [saving, setSaving] = useState(false);
  const [notice, setNotice] = useState<string | null>(null);

  const activeAxis = axes.find((a) => a.index === selectedAxisIdx) ?? axes[0];

  const updateActiveAxis = (patch: Partial<AxisConfig>) => {
    if (!activeAxis) return;
    setAxes((prev) => prev.map((a) => (a.index === activeAxis.index ? { ...a, ...patch } : a)));
  };

  const isDoActive = (oneBasedPort: number) => {
    if (oneBasedPort < 1 || oneBasedPort > 16) return false;
    const bitHigh = (state.io.rawDoMask & (1 << (oneBasedPort - 1))) !== 0;
    return state.mode === 'GtsHardware' && state.outputsActiveLow ? !bitHigh : bitHigh;
  };

  const isDiActive = (oneBasedPort: number) => {
    if (oneBasedPort < 1 || oneBasedPort > 32) return false;
    return (state.io.rawDiMask & (1 << (oneBasedPort - 1))) !== 0;
  };

  const handleSave = async () => {
    setSaving(true);
    setNotice(null);
    try {
      await onSaveSystemParams({
        axes,
        autoToolHeightX: akiX,
        autoToolHeightY: akiY,
        largeAngleDeg: largeAngle,
        publicAcc,
        creasingHeightStepMm: creasingStep,
        corrugationDirection: corrugDir,
        vCutSideCompensationMm: vcutSideComp,
        ports,
      });
      setNotice('Parâmetros de sistema e mapeamento I/O guardados com sucesso.');
    } catch (err) {
      setNotice(err instanceof Error ? err.message : 'Erro ao guardar parâmetros de sistema.');
    } finally {
      setSaving(false);
    }
  };

  return (
    <div className="fixed inset-0 z-50 bg-black/75 backdrop-blur-sm flex items-center justify-center p-4">
      <div className="bg-[#111827] border border-[#2d3b55] rounded-xl w-full max-w-4xl shadow-2xl overflow-hidden flex flex-col max-h-[92vh]">
        {/* Header */}
        <div className="px-5 py-3.5 border-b border-[#263248] flex items-center justify-between bg-[#0e1420]">
          <div className="flex items-center gap-2.5">
            <SlidersHorizontal size={18} className="text-amber-400" />
            <div>
              <h2 className="text-sm font-bold text-slate-100">
                Parâmetros de Sistema &amp; I/O — {profile.name}
              </h2>
              <p className="text-[11px] text-slate-400">
                Configuração de eixos, teste de passo, posição AKI, vinco por canelado e portas DI/DO
              </p>
            </div>
          </div>
          <button onClick={onClose} className="p-1.5 text-slate-400 hover:text-white rounded-md hover:bg-[#1a2234]">
            <X size={18} />
          </button>
        </div>

        {/* Tabs */}
        <div className="grid grid-cols-3 border-b border-[#263248] bg-[#0e1420] text-xs font-semibold">
          {(
            [
              { id: 'axes', label: 'Eixos & Teste de Passo', icon: <Cpu size={14} /> },
              { id: 'general', label: 'AKI, Vinco & Geral', icon: <SlidersHorizontal size={14} /> },
              { id: 'io', label: 'Mapeamento & Teste I/O', icon: <PlugZap size={14} /> },
            ] as const
          ).map((t) => (
            <button
              key={t.id}
              onClick={() => setTab(t.id)}
              className={`py-2.5 flex items-center justify-center gap-1.5 border-b-2 transition ${
                tab === t.id
                  ? 'border-amber-400 text-amber-300 bg-[#141d2e]'
                  : 'border-transparent text-slate-400 hover:text-slate-200'
              }`}
            >
              {t.icon}
              <span>{t.label}</span>
            </button>
          ))}
        </div>

        <div className="p-5 overflow-y-auto space-y-4 text-xs flex-1">
          {notice && (
            <div className="bg-emerald-500/10 border border-emerald-500/35 text-emerald-200 px-3 py-2 rounded-lg">
              {notice}
            </div>
          )}

          {/* TAB 1: AXES & PULSE STEP TEST */}
          {tab === 'axes' && activeAxis && (
            <div className="grid grid-cols-1 md:grid-cols-3 gap-4">
              <div className="md:col-span-2 bg-[#1a2234] border border-[#263248] rounded-lg p-3.5 space-y-3">
                <div className="flex items-center justify-between">
                  <span className="font-bold text-slate-100">Parâmetros do Eixo</span>
                  <select
                    value={activeAxis.index}
                    onChange={(e) => setSelectedAxisIdx(Number(e.target.value))}
                    className="bg-[#0b0f17] border border-[#2d3b55] rounded px-2.5 py-1 text-slate-100 font-semibold"
                  >
                    {axes.map((ax) => (
                      <option key={ax.index} value={ax.index}>
                        {ax.name} (Eixo {ax.index + 1})
                      </option>
                    ))}
                  </select>
                </div>

                <div className="grid grid-cols-2 sm:grid-cols-3 gap-2.5">
                  <label className="text-slate-400">
                    Pulse Step (pulsos/mm)
                    <input
                      type="number"
                      step={0.001}
                      value={activeAxis.pulseStep}
                      onChange={(e) => updateActiveAxis({ pulseStep: Math.max(0.01, Number(e.target.value)) })}
                      className="mt-1 w-full bg-[#0b0f17] border border-[#2d3b55] rounded px-2 py-1.5 text-cyan-300 font-mono"
                    />
                  </label>
                  <label className="text-slate-400">
                    Home Offset (mm / °)
                    <input
                      type="number"
                      step={0.01}
                      value={activeAxis.homeOffset ?? 0}
                      onChange={(e) => updateActiveAxis({ homeOffset: Number(e.target.value) })}
                      className="mt-1 w-full bg-[#0b0f17] border border-[#2d3b55] rounded px-2 py-1.5 text-slate-100 font-mono"
                    />
                  </label>
                  <label className="text-slate-400">
                    Folga / Backlash (mm)
                    <input
                      type="number"
                      step={0.01}
                      value={activeAxis.backlash ?? 0}
                      onChange={(e) => updateActiveAxis({ backlash: Number(e.target.value) })}
                      className="mt-1 w-full bg-[#0b0f17] border border-[#2d3b55] rounded px-2 py-1.5 text-slate-100 font-mono"
                    />
                  </label>
                  <label className="text-slate-400">
                    Curso Mínimo (mm)
                    <input
                      type="number"
                      step={1}
                      value={activeAxis.minTravel}
                      onChange={(e) => updateActiveAxis({ minTravel: Number(e.target.value) })}
                      className="mt-1 w-full bg-[#0b0f17] border border-[#2d3b55] rounded px-2 py-1.5 text-slate-100 font-mono"
                    />
                  </label>
                  <label className="text-slate-400">
                    Curso Máximo (mm)
                    <input
                      type="number"
                      step={1}
                      value={activeAxis.maxTravel}
                      onChange={(e) => updateActiveAxis({ maxTravel: Number(e.target.value) })}
                      className="mt-1 w-full bg-[#0b0f17] border border-[#2d3b55] rounded px-2 py-1.5 text-slate-100 font-mono"
                    />
                  </label>
                  <label className="text-slate-400">
                    Vel. Homing (mm/s)
                    <input
                      type="number"
                      step={0.5}
                      value={activeAxis.homingSpeed}
                      onChange={(e) => updateActiveAxis({ homingSpeed: Number(e.target.value) })}
                      className="mt-1 w-full bg-[#0b0f17] border border-[#2d3b55] rounded px-2 py-1.5 text-slate-100 font-mono"
                    />
                  </label>
                  <label className="text-slate-400">
                    Vel. Manual (mm/s)
                    <input
                      type="number"
                      step={1}
                      value={activeAxis.machiningSpeed}
                      onChange={(e) => updateActiveAxis({ machiningSpeed: Number(e.target.value) })}
                      className="mt-1 w-full bg-[#0b0f17] border border-[#2d3b55] rounded px-2 py-1.5 text-slate-100 font-mono"
                    />
                  </label>
                  <label className="text-slate-400">
                    Acel. Manual (m/s²)
                    <input
                      type="number"
                      step={0.1}
                      value={activeAxis.manualAcc}
                      onChange={(e) => updateActiveAxis({ manualAcc: Number(e.target.value) })}
                      className="mt-1 w-full bg-[#0b0f17] border border-[#2d3b55] rounded px-2 py-1.5 text-slate-100 font-mono"
                    />
                  </label>
                  <label className="text-slate-400">
                    Desacel. Manual (m/s²)
                    <input
                      type="number"
                      step={0.1}
                      value={activeAxis.manualDec}
                      onChange={(e) => updateActiveAxis({ manualDec: Number(e.target.value) })}
                      className="mt-1 w-full bg-[#0b0f17] border border-[#2d3b55] rounded px-2 py-1.5 text-slate-100 font-mono"
                    />
                  </label>
                </div>

                <div className="flex flex-wrap gap-4 pt-1">
                  <label className="flex items-center gap-2 text-slate-300 cursor-pointer">
                    <input
                      type="checkbox"
                      checked={(activeAxis.dirFlag ?? 1) < 0}
                      onChange={(e) => updateActiveAxis({ dirFlag: e.target.checked ? -1 : 1 })}
                      className="accent-amber-400"
                    />
                    <span>Inverter direcção de movimento (DirFlag)</span>
                  </label>
                  <label className="flex items-center gap-2 text-slate-300 cursor-pointer">
                    <input
                      type="checkbox"
                      checked={(activeAxis.homeDir ?? 1) < 0}
                      onChange={(e) => updateActiveAxis({ homeDir: e.target.checked ? -1 : 1 })}
                      className="accent-amber-400"
                    />
                    <span>Inverter direcção de homing (HomeDir)</span>
                  </label>
                </div>
              </div>

              {/* Pulse step calculator */}
              <div className="bg-[#1a2234] border border-[#263248] rounded-lg p-3.5 space-y-3">
                <div className="font-bold text-slate-100">Teste de Passo (Pulse Step)</div>
                <p className="text-[11px] text-slate-400 leading-relaxed">
                  Se mandar cortar {cmdDist} mm no eixo <b>{activeAxis.name}</b> e medir outro valor real na régua, calcule o novo Pulse Step exacto.
                </p>
                <label className="block text-slate-400">
                  Distância Comandada (mm)
                  <input
                    type="number"
                    step={1}
                    value={cmdDist}
                    onChange={(e) => setCmdDist(Number(e.target.value))}
                    className="mt-1 w-full bg-[#0b0f17] border border-[#2d3b55] rounded px-2 py-1.5 text-slate-100 font-mono"
                  />
                </label>
                <label className="block text-slate-400">
                  Medida Real na Peça (mm)
                  <input
                    type="number"
                    step={0.1}
                    value={measDist}
                    onChange={(e) => setMeasDist(Number(e.target.value))}
                    className="mt-1 w-full bg-[#0b0f17] border border-[#2d3b55] rounded px-2 py-1.5 text-slate-100 font-mono"
                  />
                </label>
                <div className="bg-[#0b0f17] rounded p-2 border border-[#263248] font-mono text-[11px]">
                  <span className="text-slate-400">Novo Pulse Step: </span>
                  <span className="text-cyan-300 font-bold">
                    {measDist > 0.01 && cmdDist > 0
                      ? (activeAxis.pulseStep * (cmdDist / measDist)).toFixed(5)
                      : '—'}
                  </span>
                </div>
                <button
                  type="button"
                  onClick={() => {
                    if (measDist > 0.01 && cmdDist > 0 && activeAxis.pulseStep > 0) {
                      const nextStep = Number((activeAxis.pulseStep * (cmdDist / measDist)).toFixed(5));
                      updateActiveAxis({ pulseStep: nextStep });
                      setNotice(`Pulse Step de ${activeAxis.name} actualizado para ${nextStep}.`);
                    }
                  }}
                  className="w-full bg-cyan-600 hover:bg-cyan-500 text-white font-semibold py-2 rounded"
                >
                  Aplicar ao Eixo {activeAxis.name}
                </button>
              </div>
            </div>
          )}

          {/* TAB 2: AKI, CREASING & GENERAL */}
          {tab === 'general' && (
            <div className="grid grid-cols-1 md:grid-cols-2 gap-4">
              <div className="bg-[#1a2234] border border-[#263248] rounded-lg p-3.5 space-y-3">
                <div className="font-bold text-slate-100">Posição do Sensor Automático AKI &amp; Cinemática</div>
                <div className="grid grid-cols-2 gap-2.5">
                  <label className="text-slate-400">
                    Posição AKI X (mm)
                    <input
                      type="number"
                      step={0.01}
                      value={akiX}
                      onChange={(e) => setAkiX(Number(e.target.value))}
                      className="mt-1 w-full bg-[#0b0f17] border border-[#2d3b55] rounded px-2 py-1.5 text-slate-100 font-mono"
                    />
                  </label>
                  <label className="text-slate-400">
                    Posição AKI Y (mm)
                    <input
                      type="number"
                      step={0.01}
                      value={akiY}
                      onChange={(e) => setAkiY(Number(e.target.value))}
                      className="mt-1 w-full bg-[#0b0f17] border border-[#2d3b55] rounded px-2 py-1.5 text-slate-100 font-mono"
                    />
                  </label>
                </div>
                <button
                  type="button"
                  onClick={() => {
                    setAkiX(Number(state.x.toFixed(3)));
                    setAkiY(Number(state.y.toFixed(3)));
                    setNotice(`Posição AKI capturada: X=${state.x.toFixed(2)} mm, Y=${state.y.toFixed(2)} mm.`);
                  }}
                  className="w-full flex items-center justify-center gap-1.5 bg-[#0b0f17] hover:bg-[#243049] border border-cyan-500/40 text-cyan-200 py-1.5 rounded font-semibold"
                >
                  <Crosshair size={13} />
                  <span>Capturar Posição Actual ({state.x.toFixed(1)}, {state.y.toFixed(1)})</span>
                </button>

                <div className="grid grid-cols-2 gap-2.5 pt-1">
                  <label className="text-slate-400">
                    Aceleração Geral (m/s²)
                    <input
                      type="number"
                      step={0.1}
                      value={publicAcc}
                      onChange={(e) => setPublicAcc(Number(e.target.value))}
                      className="mt-1 w-full bg-[#0b0f17] border border-[#2d3b55] rounded px-2 py-1.5 text-slate-100 font-mono"
                    />
                  </label>
                  <label className="text-slate-400">
                    Ângulo Levant. Lâmina (°)
                    <input
                      type="number"
                      step={1}
                      value={largeAngle}
                      onChange={(e) => setLargeAngle(Number(e.target.value))}
                      className="mt-1 w-full bg-[#0b0f17] border border-[#2d3b55] rounded px-2 py-1.5 text-slate-100 font-mono"
                    />
                  </label>
                  <label className="col-span-2 text-slate-400">
                    Compensação Lateral V-Cut (mm)
                    <input
                      type="number"
                      step={0.05}
                      value={vcutSideComp}
                      onChange={(e) => setVcutSideComp(Number(e.target.value))}
                      className="mt-1 w-full bg-[#0b0f17] border border-[#2d3b55] rounded px-2 py-1.5 text-slate-100 font-mono"
                    />
                  </label>
                </div>
              </div>

              <div className="bg-[#1a2234] border border-[#263248] rounded-lg p-3.5 space-y-3">
                <div className="font-bold text-slate-100">Correcção de Vinco por Direcção do Canelado</div>
                <p className="text-[11px] text-slate-400 leading-relaxed">
                  Em cartão canelado, o vinco perpendicular às ondas precisa frequentemente de maior profundidade. Indique o sentido principal do canelado e a diferença adicional (<code className="text-cyan-300">Height step for creasing</code>).
                </p>

                <div className="space-y-1.5">
                  <div className="text-slate-400">Direcção do canelado na mesa</div>
                  <div className="grid grid-cols-2 gap-2">
                    <button
                      type="button"
                      onClick={() => setCorrugDir('X')}
                      className={`py-2 rounded font-semibold border ${
                        corrugDir === 'X'
                          ? 'bg-cyan-600/25 border-cyan-400 text-cyan-200'
                          : 'bg-[#0b0f17] border-[#2d3b55] text-slate-400 hover:text-white'
                      }`}
                    >
                      Canelado em X (compensa Y)
                    </button>
                    <button
                      type="button"
                      onClick={() => setCorrugDir('Y')}
                      className={`py-2 rounded font-semibold border ${
                        corrugDir === 'Y'
                          ? 'bg-cyan-600/25 border-cyan-400 text-cyan-200'
                          : 'bg-[#0b0f17] border-[#2d3b55] text-slate-400 hover:text-white'
                      }`}
                    >
                      Canelado em Y (compensa X)
                    </button>
                  </div>
                </div>

                <label className="block text-slate-400">
                  Diferença de Profundidade no Vinco Perpendicular (mm)
                  <input
                    type="number"
                    step={0.1}
                    value={creasingStep}
                    onChange={(e) => setCreasingStep(Number(e.target.value))}
                    className="mt-1 w-full bg-[#0b0f17] border border-[#2d3b55] rounded px-2.5 py-1.5 text-amber-300 font-mono"
                  />
                </label>
              </div>
            </div>
          )}

          {/* TAB 3: IO MAPPING & TEST */}
          {tab === 'io' && (
            <div className="grid grid-cols-1 md:grid-cols-2 gap-4">
              <div className="bg-[#1a2234] border border-[#263248] rounded-lg p-3.5 space-y-2.5">
                <div className="font-bold text-slate-100">Saídas Digitais (DO 1–16) &amp; Teste Directo</div>
                {(
                  [
                    { key: 'vacuumPumpPort', label: 'Bomba de Vácuo (Fan)' },
                    { key: 'blowbackPort', label: 'Sopro Inverso (Blowback)' },
                    { key: 'eotPort', label: 'Faca Oscilante Eléctrica (EOT)' },
                    { key: 'spindlePort', label: 'Fresa / Spindle' },
                    { key: 'potPort', label: 'Faca Pneumática (POT)' },
                    { key: 'penPort', label: 'Caneta / Marcador (Pen)' },
                    { key: 'vCutPort', label: 'V-Cut' },
                    { key: 'tapeCutPort', label: 'Cortador de Fita' },
                    { key: 'dustCoverPort', label: 'Copa do Aspirador (Dust Cover)' },
                    { key: 'laserPort', label: 'Ponteiro Laser (Opcional · 0 = fixo)' },
                  ] as const
                ).map((item) => {
                  const val = Number(ports[item.key] ?? 0);
                  const active = isDoActive(val);
                  return (
                    <div key={item.key} className="flex items-center gap-2 bg-[#0b0f17] px-2.5 py-1.5 rounded border border-[#263248]">
                      <span className="flex-1 text-slate-200">{item.label}</span>
                      <input
                        type="number"
                        min={0}
                        max={16}
                        value={val}
                        onChange={(e) => setPorts({ ...ports, [item.key]: Math.max(0, Math.min(16, Number(e.target.value))) })}
                        className="w-16 bg-[#111827] border border-[#2d3b55] rounded px-2 py-1 text-slate-100 font-mono text-center"
                      />
                      <button
                        type="button"
                        disabled={val < 1}
                        onClick={() => void onSetOutputBit(val, !active)}
                        className={`px-2.5 py-1 rounded text-[11px] font-semibold disabled:opacity-35 ${
                          active
                            ? 'bg-emerald-600 text-white'
                            : 'bg-[#1a2234] border border-[#2d3b55] text-slate-300 hover:text-white'
                        }`}
                      >
                        {active ? 'ON' : 'Testar'}
                      </button>
                    </div>
                  );
                })}

                <div className="mt-3 pt-3 border-t border-[#263248] space-y-2">
                  <div className="flex items-center justify-between gap-2">
                    <span className="font-bold text-slate-100">Zonas de Vácuo da Mesa</span>
                    <button
                      type="button"
                      data-testid="sys-vac-extmdl-toggle"
                      onClick={() => setPorts({ ...ports, vacuumZonesUseExtIo: !ports.vacuumZonesUseExtIo })}
                      className={`px-2.5 py-1 rounded border text-[11px] font-semibold ${
                        ports.vacuumZonesUseExtIo
                          ? 'bg-cyan-600/25 border-cyan-400 text-cyan-200'
                          : 'bg-[#0b0f17] border-[#2d3b55] text-slate-300'
                      }`}
                    >
                      {ports.vacuumZonesUseExtIo
                        ? 'Placa de Expansão (ExtMdl)'
                        : 'Placa Principal (DO 1–16)'}
                    </button>
                  </div>

                  {ports.vacuumZonesUseExtIo && (
                    <div className="flex items-center justify-between gap-2 bg-[#0b0f17] px-2.5 py-1.5 rounded border border-[#263248] text-[11px]">
                      <span className="text-slate-300">Módulo base ExtMdl (`tps_extmdl.cfg`):</span>
                      <select
                        value={ports.vacuumExtModuleIndex ?? 0}
                        onChange={(e) => setPorts({ ...ports, vacuumExtModuleIndex: Number(e.target.value) })}
                        className="bg-[#111827] border border-[#2d3b55] rounded px-2 py-1 text-slate-100 font-mono"
                      >
                        {[0, 1, 2, 3].map((m) => (
                          <option key={m} value={m}>
                            Módulo {m}
                          </option>
                        ))}
                      </select>
                    </div>
                  )}

                  {ports.vacuumZonePorts.length > 0 && (
                    <div className="grid grid-cols-4 gap-1.5">
                      {ports.vacuumZonePorts.map((zp, idx) => (
                        <label
                          key={idx}
                          className="flex items-center justify-between gap-1 bg-[#0b0f17] px-2 py-1 rounded border border-[#263248] text-[11px]"
                        >
                          <span className="font-mono text-slate-400">Z{idx + 1}</span>
                          <input
                            type="number"
                            min={0}
                            max={32}
                            value={zp}
                            onChange={(e) => {
                              const next = [...ports.vacuumZonePorts];
                              next[idx] = Math.max(0, Math.min(32, Number(e.target.value)));
                              setPorts({ ...ports, vacuumZonePorts: next });
                            }}
                            className="w-12 bg-[#111827] border border-[#2d3b55] rounded px-1 py-0.5 text-slate-100 font-mono text-center"
                          />
                        </label>
                      ))}
                    </div>
                  )}
                </div>
              </div>

              <div className="bg-[#1a2234] border border-[#263248] rounded-lg p-3.5 space-y-2.5">
                <div className="font-bold text-slate-100">Entradas Digitais (DI 1–16)</div>
                {(
                  [
                    { key: 'stopPort', label: 'Paragem de Emergência (E-Stop)' },
                    { key: 'collisionAvoidancePort', label: 'Sensor Anti-Colisão' },
                    { key: 'autoHeightPort', label: 'Sensor de Altura (AKI)' },
                  ] as const
                ).map((item) => {
                  const val = Number(ports[item.key] ?? 0);
                  const active = isDiActive(val);
                  return (
                    <div key={item.key} className="flex items-center gap-2 bg-[#0b0f17] px-2.5 py-1.5 rounded border border-[#263248]">
                      <span className={`w-2.5 h-2.5 rounded-full ${active ? 'bg-amber-400' : 'bg-slate-600'}`} />
                      <span className="flex-1 text-slate-200">{item.label}</span>
                      <input
                        type="number"
                        min={-1}
                        max={16}
                        value={val}
                        onChange={(e) => setPorts({ ...ports, [item.key]: Math.max(-1, Math.min(16, Number(e.target.value))) })}
                        className="w-16 bg-[#111827] border border-[#2d3b55] rounded px-2 py-1 text-slate-100 font-mono text-center"
                      />
                    </div>
                  );
                })}

                <div className="pt-2">
                  <div className="text-[11px] text-slate-400 mb-1.5">Monitor de Entradas DI em Tempo Real (1–16)</div>
                  <div className="grid grid-cols-8 gap-1 font-mono text-[10px] text-center">
                    {Array.from({ length: 16 }, (_, idx) => {
                      const on = isDiActive(idx + 1);
                      return (
                        <div
                          key={idx}
                          className={`py-1 rounded border ${
                            on
                              ? 'bg-emerald-500/20 border-emerald-500/50 text-emerald-300 font-bold'
                              : 'bg-[#0b0f17] border-[#263248] text-slate-500'
                          }`}
                        >
                          {idx + 1}
                        </div>
                      );
                    })}
                  </div>
                </div>
              </div>
            </div>
          )}
        </div>

        {/* Footer */}
        <div className="px-5 py-3 border-t border-[#263248] bg-[#0e1420] flex items-center justify-end gap-2">
          <button
            onClick={onClose}
            className="px-4 py-1.5 rounded bg-[#1a2234] hover:bg-[#243049] border border-[#2d3b55] text-slate-300 text-xs font-semibold"
          >
            Fechar
          </button>
          <button
            disabled={saving}
            onClick={() => void handleSave()}
            className="flex items-center gap-1.5 px-4 py-1.5 rounded bg-emerald-600 hover:bg-emerald-500 disabled:opacity-50 text-white text-xs font-semibold"
          >
            <Save size={14} />
            <span>{saving ? 'A guardar...' : 'Guardar Parâmetros de Sistema'}</span>
          </button>
        </div>
      </div>
    </div>
  );
};
