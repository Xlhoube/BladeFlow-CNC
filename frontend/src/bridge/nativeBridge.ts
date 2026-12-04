import type {
  ControllerState,
  CutOperationType,
  CutPlan,
  JobExecutionOptions,
  MachineProfile,
  SpindleConfig,
  VectorDocument,
  VectorLayer,
} from '../types/cnc';

declare global {
  interface Window {
    chrome?: {
      webview?: {
        postMessage: (message: unknown) => void;
        addEventListener: (type: 'message', listener: (ev: { data: unknown }) => void) => void;
        removeEventListener: (type: 'message', listener: (ev: { data: unknown }) => void) => void;
      };
    };
  }
}

interface RpcResponse {
  id: string;
  ok: boolean;
  data?: unknown;
  error?: string;
}

interface RpcEvent {
  event: string;
  data: unknown;
}

type TelemetryListener = (state: ControllerState) => void;

const SAMPLE_PROFILES: MachineProfile[] = [
  {
    id: 'x9-2516',
    name: 'TPS X9 2516 (2500×1600)',
    modelType: 'X9_2516',
    tableWidthMm: 2500,
    tableHeightMm: 1600,
    originPosition: 'RightBottom',
    cutterMode: 'TripleHead',
    autoToolHeightX: 10,
    autoToolHeightY: -40,
    largeAngleDeg: 15,
    features: {
      airDivision: true,
      router: true,
      tapeFunction: true,
      gcodeFunction: true,
      cameraEnabled: true,
    },
    axes: [
      { index: 0, name: 'X1', pulseStep: 119.873, maxTravel: 2560, minTravel: 0, homingSpeed: 7, machiningSpeed: 15, manualAcc: 1, manualDec: 0.8 },
      { index: 1, name: 'Y', pulseStep: 200, maxTravel: 1620, minTravel: 0, homingSpeed: 4, machiningSpeed: 15, manualAcc: 1, manualDec: 0.8 },
      { index: 2, name: 'Z', pulseStep: 200, maxTravel: 120, minTravel: 0, homingSpeed: 1, machiningSpeed: 2, manualAcc: 1, manualDec: 0.8 },
      { index: 3, name: 'A (Rot)', pulseStep: 10, maxTravel: 36000, minTravel: -36000, homingSpeed: 5, machiningSpeed: 10, manualAcc: 0.5, manualDec: 0.5 },
      { index: 7, name: 'Conveyor', pulseStep: 10, maxTravel: 100000, minTravel: -100000, homingSpeed: 2, machiningSpeed: 40, manualAcc: 0.5, manualDec: 0.5 },
    ],
    cutters: [
      { index: 0, currentTool: 0, offsetToLightX: -65.6, offsetToLightY: 186.2, cuttingSpeed: 30, maximalDepth: 6.8, sequence: 4, active: true },
      { index: 1, currentTool: 6, offsetToLightX: -65.57, offsetToLightY: 111.01, cuttingSpeed: 20, maximalDepth: 12, sequence: 3, active: true },
      { index: 2, currentTool: 13, offsetToLightX: -65.06, offsetToLightY: 28.94, cuttingSpeed: 15, maximalDepth: 19.97, sequence: 2, active: true },
    ],
    ports: {
      stopPort: 3,
      collisionAvoidancePort: 1,
      vacuumPumpPort: 1,
      spindlePort: 0,
      penPort: 16,
      tapeCutPort: 16,
      vacuumZonePorts: [6, 7],
    },
    materials: [
      { name: 'Cartao_0.5000', thicknessMm: 0.5, cuttingSpeedMmPerSec: 30, toolIndex: 0, depthAddMm: 0 },
      { name: 'Canelado_3.0000', thicknessMm: 3.0, cuttingSpeedMmPerSec: 25, toolIndex: 1, depthAddMm: 0.2 },
      { name: 'Vinil_KissCut_0.2', thicknessMm: 0.2, cuttingSpeedMmPerSec: 45, toolIndex: 0, depthAddMm: 0 },
      { name: 'PVC_Expandido_5mm', thicknessMm: 5.0, cuttingSpeedMmPerSec: 15, toolIndex: 2, depthAddMm: 0.3 },
    ],
    camera: { radiusPt0: 47, threshold0: 80, exposure: 17800, gain: 5, frameRate: 60 },
    heightMapSummary: { enabled: true, countX: 50, countY: 50, sizeX: 740, sizeY: 1100 },
  },
  {
    id: 's2-9062',
    name: 'TPS S2 (900×620)',
    modelType: 'S2',
    tableWidthMm: 900,
    tableHeightMm: 620,
    originPosition: 'RightBottom',
    cutterMode: 'DualHead',
    autoToolHeightX: 10,
    autoToolHeightY: -42,
    largeAngleDeg: 15,
    features: {
      airDivision: true,
      router: false,
      tapeFunction: true,
      gcodeFunction: true,
      cameraEnabled: true,
    },
    axes: [
      { index: 0, name: 'X1', pulseStep: 200, maxTravel: 975, minTravel: -115, homingSpeed: 4, machiningSpeed: 15, manualAcc: 1, manualDec: 0.8 },
      { index: 1, name: 'Y', pulseStep: 200, maxTravel: 630, minTravel: -180, homingSpeed: 4, machiningSpeed: 15, manualAcc: 1, manualDec: 0.8 },
      { index: 2, name: 'Z', pulseStep: 200, maxTravel: 120, minTravel: 0, homingSpeed: 1, machiningSpeed: 2, manualAcc: 1, manualDec: 0.8 },
      { index: 3, name: 'A (Rot)', pulseStep: 10, maxTravel: 36000, minTravel: -36000, homingSpeed: 5, machiningSpeed: 10, manualAcc: 0.5, manualDec: 0.5 },
    ],
    cutters: [
      { index: 0, currentTool: 0, offsetToLightX: -65.6, offsetToLightY: 186.2, cuttingSpeed: 30, maximalDepth: 6.8, sequence: 1, active: true },
      { index: 1, currentTool: 6, offsetToLightX: -65.57, offsetToLightY: 111.01, cuttingSpeed: 20, maximalDepth: 12, sequence: 2, active: true },
    ],
    ports: {
      stopPort: 3,
      collisionAvoidancePort: 1,
      vacuumPumpPort: 1,
      spindlePort: 0,
      penPort: 16,
      tapeCutPort: 16,
      vacuumZonePorts: [6, 7],
    },
    materials: [
      { name: 'Cartao_0.5000', thicknessMm: 0.5, cuttingSpeedMmPerSec: 30, toolIndex: 0, depthAddMm: 0 },
      { name: 'Vinil_KissCut_0.2', thicknessMm: 0.2, cuttingSpeedMmPerSec: 40, toolIndex: 0, depthAddMm: 0 },
    ],
    camera: { radiusPt0: 47, threshold0: 80, exposure: 17800, gain: 5, frameRate: 60 },
    heightMapSummary: { enabled: false, countX: 50, countY: 50, sizeX: 740, sizeY: 1100 },
  },
];

export const SAMPLE_PACKAGING_DOC: VectorDocument = {
  fileName: 'demo_packaging.dxf',
  format: 'DXF',
  registrationMarks: [
    { id: 'M1', x: 35, y: 35, radiusMm: 3, detected: true },
    { id: 'M2', x: 465, y: 35, radiusMm: 3, detected: true },
    { id: 'M3', x: 465, y: 335, radiusMm: 3, detected: true },
    { id: 'M4', x: 35, y: 335, radiusMm: 3, detected: true },
  ],
  layers: [
    {
      id: 'L1',
      name: 'CUT_OUTER',
      colorHex: '#ef4444',
      operation: 'OscillatingKnife',
      headIndex: 0,
      speedMmPerSec: 30,
      depthMm: 1.5,
      passes: 1,
      overcutMm: 0.5,
      visible: true,
      order: 1,
      paths: [
        {
          isClosed: true,
          points: [
            { x: 50, y: 50 },
            { x: 450, y: 50 },
            { x: 450, y: 320 },
            { x: 50, y: 320 },
            { x: 50, y: 50 },
          ],
        },
      ],
    },
    {
      id: 'L2',
      name: 'CREASE',
      colorHex: '#22c55e',
      operation: 'CreasingWheel',
      headIndex: 1,
      speedMmPerSec: 40,
      depthMm: 0.8,
      passes: 1,
      overcutMm: 0,
      visible: true,
      order: 0,
      paths: [
        { isClosed: false, points: [{ x: 150, y: 50 }, { x: 150, y: 320 }] },
        { isClosed: false, points: [{ x: 350, y: 50 }, { x: 350, y: 320 }] },
      ],
    },
    {
      id: 'L3',
      name: 'KISS_CUT',
      colorHex: '#3b82f6',
      operation: 'KissCut',
      headIndex: 0,
      speedMmPerSec: 45,
      depthMm: 0.2,
      passes: 1,
      overcutMm: 0.3,
      visible: true,
      order: 2,
      paths: [
        {
          isClosed: true,
          points: Array.from({ length: 37 }, (_, i) => {
            const a = (i / 36) * Math.PI * 2;
            return { x: 250 + 45 * Math.cos(a), y: 185 + 45 * Math.sin(a) };
          }),
        },
      ],
    },
  ],
};

function buildMockCutPlan(doc: VectorDocument): CutPlan {
  const segments: CutPlan['segments'] = [];
  let cx = 0;
  let cy = 0;
  let totalCut = 0;
  let totalRapid = 0;
  let totalSec = 0;

  const layers = [...doc.layers]
    .filter((l) => l.visible && l.operation !== 'Ignore')
    .sort((a, b) => a.order - b.order);

  for (const l of layers) {
    const passes = l.operation === 'Router' ? Math.max(1, l.passes) : 1;
    if (l.operation === 'Router') {
      segments.push({ type: 'SpindleOn', x1: cx, y1: cy, x2: cx, y2: cy, z: 10, tangentialAngleDeg: 0, speedMmPerSec: l.speedMmPerSec, layerId: l.id, operation: l.operation, passIndex: 1 });
    }
    for (const p of l.paths) {
      if (p.points.length < 2) continue;
      for (let pass = 1; pass <= passes; pass++) {
        const z = -(l.depthMm * pass) / passes;
        const start = p.points[0];
        const rapid = Math.hypot(start.x - cx, start.y - cy);
        const startAngle = ((Math.atan2(p.points[1].y - start.y, p.points[1].x - start.x) * 180) / Math.PI + 360) % 360;
        if (rapid > 0.01) {
          segments.push({ type: 'Rapid', x1: cx, y1: cy, x2: start.x, y2: start.y, z: 10, tangentialAngleDeg: startAngle, speedMmPerSec: 120, layerId: l.id, operation: l.operation, passIndex: pass });
          totalRapid += rapid;
          totalSec += rapid / 120;
        }
        segments.push({ type: 'ToolDown', x1: start.x, y1: start.y, x2: start.x, y2: start.y, z, tangentialAngleDeg: startAngle, speedMmPerSec: l.speedMmPerSec, layerId: l.id, operation: l.operation, passIndex: pass });
        for (let i = 0; i < p.points.length - 1; i++) {
          const p1 = p.points[i];
          const p2 = p.points[i + 1];
          const len = Math.hypot(p2.x - p1.x, p2.y - p1.y);
          const ang = ((Math.atan2(p2.y - p1.y, p2.x - p1.x) * 180) / Math.PI + 360) % 360;
          segments.push({ type: 'Cut', x1: p1.x, y1: p1.y, x2: p2.x, y2: p2.y, z, tangentialAngleDeg: ang, speedMmPerSec: l.speedMmPerSec, layerId: l.id, operation: l.operation, passIndex: pass });
          totalCut += len;
          totalSec += len / Math.max(1, l.speedMmPerSec);
        }
        const end = p.points[p.points.length - 1];
        segments.push({ type: 'ToolUp', x1: end.x, y1: end.y, x2: end.x, y2: end.y, z: 10, tangentialAngleDeg: startAngle, speedMmPerSec: l.speedMmPerSec, layerId: l.id, operation: l.operation, passIndex: pass });
        cx = end.x;
        cy = end.y;
      }
    }
    if (l.operation === 'Router') {
      segments.push({ type: 'SpindleOff', x1: cx, y1: cy, x2: cx, y2: cy, z: 10, tangentialAngleDeg: 0, speedMmPerSec: l.speedMmPerSec, layerId: l.id, operation: l.operation, passIndex: 1 });
    }
  }

  return {
    segments,
    totalCutLengthMm: Number(totalCut.toFixed(1)),
    totalRapidLengthMm: Number(totalRapid.toFixed(1)),
    estimatedDurationSec: Number(totalSec.toFixed(1)),
    segmentCount: segments.length,
  };
}

class NativeBridge {
  private pending = new Map<string, { resolve: (val: unknown) => void; reject: (err: Error) => void }>();
  private telemetryListeners = new Set<TelemetryListener>();
  private mockProfiles = [...SAMPLE_PROFILES];
  private mockActiveProfile = SAMPLE_PROFILES[0];
  private mockDoc: VectorDocument = JSON.parse(JSON.stringify(SAMPLE_PACKAGING_DOC));
  private mockSimTimer: number | null = null;
  private mockPaused = false;
  private mockJobOptions: JobExecutionOptions = {
    dryRun: false,
    applyHeightMap: false,
    repeatCount: 1,
    conveyorAdvanceMm: 0,
  };
  private mockSpindleConfig: SpindleConfig = {
    enabled: false,
    comPort: 'COM3',
    baudRate: 9600,
    slaveAddress: 1,
    maxRpm: 60000,
  };
  private mockState: ControllerState = {
    mode: 'Simulation',
    runState: 'Idle',
    isHomed: true,
    servoEnabled: true,
    monitorOnly: false,
    speedLimitPercent: 100,
    eStopActiveLow: true,
    outputsActiveLow: true,
    gtsDllPath: null,
    calibratedToolZ: 0,
    dryRunActive: false,
    x: 0,
    y: 0,
    z: 10,
    angleDeg: 0,
    conveyorPosMm: 0,
    workOriginX: 0,
    workOriginY: 0,
    activeSegmentIndex: -1,
    totalSegments: 0,
    jobProgress: 0,
    statusMessage: 'Simulador pronto (TPS X9 2516)',
    io: {
      eStopActive: false,
      collisionTriggered: false,
      vacuumMasterOn: false,
      vacuumZonesOn: [false, false, false, false],
      spindleOn: false,
      spindleRpm: 0,
      conveyorMoving: false,
      penDown: false,
      rawDiMask: 0xFFFE,
      rawDoMask: 0,
      limitPosMask: 0,
      limitNegMask: 0,
      homeMask: 0,
      alarmMask: 0,
      axisStatusMasks: [0x200, 0x200, 0x200, 0x200, 0, 0, 0, 0],
    },
  };

  constructor() {
    if (this.isHosted()) {
      window.chrome!.webview!.addEventListener('message', (ev) => {
        const msg = ev.data as RpcResponse & RpcEvent;
        if (msg.event === 'telemetry') {
          const st = msg.data as ControllerState;
          this.telemetryListeners.forEach((cb) => cb(st));
          return;
        }
        if (msg.id && this.pending.has(msg.id)) {
          const entry = this.pending.get(msg.id)!;
          this.pending.delete(msg.id);
          if (msg.ok) entry.resolve(msg.data);
          else entry.reject(new Error(msg.error || 'Erro desconhecido no motor CNC'));
        }
      });
    }
  }

  public isHosted(): boolean {
    return Boolean(window.chrome?.webview);
  }

  public subscribeTelemetry(cb: TelemetryListener): () => void {
    this.telemetryListeners.add(cb);
    if (!this.isHosted()) {
      cb(this.cloneMockState());
    }
    return () => {
      this.telemetryListeners.delete(cb);
    };
  }

  public async invoke<T = unknown>(method: string, params: Record<string, unknown> = {}): Promise<T> {
    if (this.isHosted()) {
      const id = `${Date.now()}-${Math.random().toString(36).slice(2, 8)}`;
      return new Promise<T>((resolve, reject) => {
        this.pending.set(id, { resolve: resolve as (v: unknown) => void, reject });
        window.chrome!.webview!.postMessage({ id, method, params });
      });
    }
    return this.handleMock(method, params) as Promise<T>;
  }

  private emitMock() {
    const snap = this.cloneMockState();
    this.telemetryListeners.forEach((cb) => cb(snap));
  }

  private cloneMockState(): ControllerState {
    return JSON.parse(JSON.stringify(this.mockState));
  }

  private async handleMock(method: string, params: Record<string, unknown>): Promise<unknown> {
    switch (method) {
      case 'app.init':
        return {
          profiles: this.mockProfiles,
          activeProfileId: this.mockActiveProfile.id,
          document: this.mockDoc,
          plan: buildMockCutPlan(this.mockDoc),
          state: this.cloneMockState(),
          jobOptions: this.mockJobOptions,
          spindleConfig: this.mockSpindleConfig,
          gtsAvailable: false,
        };
      case 'profile.select': {
        const found = this.mockProfiles.find((p) => p.id === params.profileId);
        if (found) {
          this.mockActiveProfile = found;
          this.mockState.statusMessage = `Perfil activo: ${found.name}`;
          this.emitMock();
        }
        return this.mockActiveProfile;
      }
      case 'file.importContent': {
        const fileName = String(params.fileName || 'trabalho.dxf');
        const ext = fileName.split('.').pop()?.toUpperCase() || 'DXF';
        this.mockDoc = {
          ...JSON.parse(JSON.stringify(SAMPLE_PACKAGING_DOC)),
          fileName,
          format: ext,
        };
        return { document: this.mockDoc, plan: buildMockCutPlan(this.mockDoc) };
      }
      case 'layer.update': {
        const layer = params.layer as VectorLayer;
        this.mockDoc.layers = this.mockDoc.layers.map((l) => (l.id === layer.id ? layer : l));
        return { document: this.mockDoc, plan: buildMockCutPlan(this.mockDoc) };
      }
      case 'layer.reorder': {
        const layerId = String(params.layerId);
        const dir = Number(params.direction);
        const sorted = [...this.mockDoc.layers].sort((a, b) => a.order - b.order);
        const idx = sorted.findIndex((l) => l.id === layerId);
        const target = idx + dir;
        if (idx >= 0 && target >= 0 && target < sorted.length) {
          [sorted[idx], sorted[target]] = [sorted[target], sorted[idx]];
          sorted.forEach((l, i) => (l.order = i));
          this.mockDoc.layers = sorted;
        }
        return { document: this.mockDoc, plan: buildMockCutPlan(this.mockDoc) };
      }
      case 'material.apply': {
        const mat = this.mockActiveProfile.materials.find((m) => m.name === params.materialName);
        if (mat) {
          this.mockDoc.layers = this.mockDoc.layers.map((l) =>
            l.operation === ('Ignore' as CutOperationType)
              ? l
              : { ...l, speedMmPerSec: mat.cuttingSpeedMmPerSec, depthMm: Math.max(0.2, mat.thicknessMm) }
          );
        }
        return { document: this.mockDoc, plan: buildMockCutPlan(this.mockDoc) };
      }
      case 'document.transform': {
        const action = String(params.action);
        if (action === 'alignOrigin') {
          let minX = Infinity, minY = Infinity;
          this.mockDoc.layers.forEach((l) => l.paths.forEach((p) => p.points.forEach((pt) => { minX = Math.min(minX, pt.x); minY = Math.min(minY, pt.y); })));
          if (isFinite(minX)) {
            this.mockDoc.layers.forEach((l) => l.paths.forEach((p) => (p.points = p.points.map((pt) => ({ x: pt.x - minX, y: pt.y - minY })))));
          }
        } else if (action === 'rotate90') {
          let minX = Infinity, minY = Infinity, maxX = -Infinity, maxY = -Infinity;
          this.mockDoc.layers.forEach((l) => l.paths.forEach((p) => p.points.forEach((pt) => { minX = Math.min(minX, pt.x); minY = Math.min(minY, pt.y); maxX = Math.max(maxX, pt.x); maxY = Math.max(maxY, pt.y); })));
          const cx = (minX + maxX) / 2, cy = (minY + maxY) / 2;
          this.mockDoc.layers.forEach((l) => l.paths.forEach((p) => (p.points = p.points.map((pt) => ({ x: cx + (pt.y - cy), y: cy - (pt.x - cx) })))));
        } else if (action === 'mirrorH' || action === 'mirrorV') {
          let minX = Infinity, minY = Infinity, maxX = -Infinity, maxY = -Infinity;
          this.mockDoc.layers.forEach((l) => l.paths.forEach((p) => p.points.forEach((pt) => { minX = Math.min(minX, pt.x); minY = Math.min(minY, pt.y); maxX = Math.max(maxX, pt.x); maxY = Math.max(maxY, pt.y); })));
          const cx = (minX + maxX) / 2, cy = (minY + maxY) / 2;
          this.mockDoc.layers.forEach((l) => l.paths.forEach((p) => (p.points = p.points.map((pt) => ({ x: action === 'mirrorH' ? 2 * cx - pt.x : pt.x, y: action === 'mirrorV' ? 2 * cy - pt.y : pt.y })))));
        } else if (action === 'array') {
          const cols = Math.max(1, Number(params.cols || 2));
          const rows = Math.max(1, Number(params.rows || 1));
          const gapX = Number(params.gapX ?? 10);
          const gapY = Number(params.gapY ?? 10);
          let minX = Infinity, minY = Infinity, maxX = -Infinity, maxY = -Infinity;
          this.mockDoc.layers.forEach((l) => l.paths.forEach((p) => p.points.forEach((pt) => { minX = Math.min(minX, pt.x); minY = Math.min(minY, pt.y); maxX = Math.max(maxX, pt.x); maxY = Math.max(maxY, pt.y); })));
          const stepX = maxX - minX + gapX;
          const stepY = maxY - minY + gapY;
          this.mockDoc.layers.forEach((l) => {
            const orig = [...l.paths];
            for (let r = 0; r < rows; r++) {
              for (let c = 0; c < cols; c++) {
                if (r === 0 && c === 0) continue;
                orig.forEach((p) => l.paths.push({ isClosed: p.isClosed, points: p.points.map((pt) => ({ x: pt.x + c * stepX, y: pt.y + r * stepY })) }));
              }
            }
          });
        }
        return { document: this.mockDoc, plan: buildMockCutPlan(this.mockDoc) };
      }
      case 'spindle.configure':
        this.mockSpindleConfig = {
          ...this.mockSpindleConfig,
          ...(params as Partial<SpindleConfig>),
        };
        return this.mockSpindleConfig;
      case 'job.setOptions':
        this.mockJobOptions = {
          ...this.mockJobOptions,
          ...(params as Partial<JobExecutionOptions>),
        };
        return { jobOptions: this.mockJobOptions, plan: buildMockCutPlan(this.mockDoc) };
      case 'motion.setServo':
        this.mockState.servoEnabled = Boolean(params.enabled);
        this.mockState.statusMessage = this.mockState.servoEnabled ? 'Servos activos' : 'Servos desligados';
        this.emitMock();
        return this.mockState.servoEnabled;
      case 'motion.setSafetyOptions':
        if (params.monitorOnly !== undefined) this.mockState.monitorOnly = Boolean(params.monitorOnly);
        if (params.speedLimitPercent !== undefined) this.mockState.speedLimitPercent = Number(params.speedLimitPercent);
        if (params.eStopActiveLow !== undefined) this.mockState.eStopActiveLow = Boolean(params.eStopActiveLow);
        if (params.outputsActiveLow !== undefined) this.mockState.outputsActiveLow = Boolean(params.outputsActiveLow);
        if (this.mockState.monitorOnly) this.mockState.servoEnabled = false;
        this.emitMock();
        return this.cloneMockState();
      case 'motion.setOutputBit': {
        const bit = Number(params.bit);
        const on = Boolean(params.enabled);
        if (bit >= 1 && bit <= 16) {
          const m = 1 << (bit - 1);
          if (on) this.mockState.io.rawDoMask |= m;
          else this.mockState.io.rawDoMask &= ~m;
          this.emitMock();
        }
        return true;
      }
      case 'motion.home':
        if (this.mockState.monitorOnly || !this.mockState.servoEnabled) return false;
        this.mockState.x = 0;
        this.mockState.y = 0;
        this.mockState.z = 10;
        this.mockState.angleDeg = 0;
        this.mockState.isHomed = true;
        this.mockState.statusMessage = 'Homing concluído (0, 0)';
        this.emitMock();
        return true;
      case 'motion.jog': {
        if (this.mockState.monitorOnly || !this.mockState.servoEnabled) return false;
        const axis = String(params.axis || 'X');
        const delta = Number(params.deltaMm || 0);
        if (axis === 'X') this.mockState.x = Math.max(0, Math.min(this.mockActiveProfile.tableWidthMm, this.mockState.x + delta));
        if (axis === 'Y') this.mockState.y = Math.max(0, Math.min(this.mockActiveProfile.tableHeightMm, this.mockState.y + delta));
        if (axis === 'Z') this.mockState.z = Math.max(-50, Math.min(60, this.mockState.z + delta));
        this.mockState.statusMessage = `Jog ${axis} → X:${this.mockState.x.toFixed(1)} Y:${this.mockState.y.toFixed(1)}`;
        this.emitMock();
        return true;
      }
      case 'motion.setOrigin':
        this.mockState.workOriginX = this.mockState.x;
        this.mockState.workOriginY = this.mockState.y;
        this.mockState.statusMessage = `Origem definida em (${this.mockState.x.toFixed(1)}, ${this.mockState.y.toFixed(1)})`;
        this.emitMock();
        return true;
      case 'motion.measureHeight':
        this.mockState.calibratedToolZ = -2.5;
        this.mockState.z = 10;
        this.mockState.statusMessage = 'Altura calibrada (AKI Z = -2.50 mm)';
        this.emitMock();
        return true;
      case 'motion.vacuum':
        if (params.zoneIndex !== undefined) {
          const zIdx = Number(params.zoneIndex);
          this.mockState.io.vacuumZonesOn[zIdx] = Boolean(params.enabled);
        } else {
          this.mockState.io.vacuumMasterOn = Boolean(params.enabled);
        }
        this.emitMock();
        return true;
      case 'motion.spindle':
        this.mockState.io.spindleOn = Boolean(params.enabled);
        this.mockState.io.spindleRpm = params.enabled ? Number(params.rpm || 24000) : 0;
        this.emitMock();
        return true;
      case 'motion.conveyor':
        this.mockState.conveyorPosMm += Number(params.distanceMm || 0);
        this.mockState.statusMessage = `Tapete deslocado para ${this.mockState.conveyorPosMm.toFixed(1)} mm`;
        this.emitMock();
        return true;
      case 'motion.estop':
        if (this.mockSimTimer) window.clearInterval(this.mockSimTimer);
        this.mockState.runState = 'EmergencyStop';
        this.mockState.servoEnabled = false;
        this.mockState.dryRunActive = false;
        this.mockState.io.eStopActive = true;
        this.mockState.io.vacuumMasterOn = false;
        this.mockState.io.spindleOn = false;
        this.mockState.io.penDown = false;
        this.mockState.statusMessage = 'PARAGEM DE EMERGÊNCIA ACTIVA';
        this.emitMock();
        return true;
      case 'motion.reset':
        this.mockState.io.eStopActive = false;
        this.mockState.runState = 'Idle';
        this.mockState.statusMessage = 'Alarme limpo — pronto';
        this.emitMock();
        return true;
      case 'motion.pause':
        this.mockPaused = true;
        this.mockState.runState = 'Paused';
        this.mockState.statusMessage = 'Trabalho em pausa';
        this.emitMock();
        return true;
      case 'motion.resume':
        this.mockPaused = false;
        this.mockState.runState = 'Running';
        this.mockState.statusMessage = 'A retomar trabalho...';
        this.emitMock();
        return true;
      case 'motion.stop':
        if (this.mockSimTimer) window.clearInterval(this.mockSimTimer);
        this.mockState.runState = 'Idle';
        this.mockState.dryRunActive = false;
        this.mockState.io.penDown = false;
        this.mockState.statusMessage = 'Parado';
        this.emitMock();
        return true;
      case 'motion.startJob': {
        if (this.mockState.io.eStopActive) return false;
        const dryRun = Boolean(params.dryRun);
        const plan = buildMockCutPlan(this.mockDoc);
        if (plan.segments.length === 0) return false;
        if (this.mockSimTimer) window.clearInterval(this.mockSimTimer);
        this.mockPaused = false;
        let idx = 0;
        this.mockState.runState = 'Running';
        this.mockState.dryRunActive = dryRun;
        this.mockState.totalSegments = plan.segments.length;
        this.mockState.statusMessage = dryRun ? 'Corte no Ar (Z +10 mm)...' : 'A executar simulação visual...';
        this.emitMock();
        this.mockSimTimer = window.setInterval(() => {
          if (this.mockPaused) return;
          if (idx >= plan.segments.length) {
            window.clearInterval(this.mockSimTimer!);
            this.mockSimTimer = null;
            this.mockState.runState = 'Idle';
            this.mockState.dryRunActive = false;
            this.mockState.jobProgress = 1;
            this.mockState.io.penDown = false;
            this.mockState.z = 10;
            this.mockState.statusMessage = 'Simulação concluída';
            this.emitMock();
            return;
          }
          const seg = plan.segments[idx];
          this.mockState.x = seg.x2;
          this.mockState.y = seg.y2;
          this.mockState.z = dryRun ? 10 : seg.z;
          this.mockState.angleDeg = seg.tangentialAngleDeg;
          this.mockState.activeSegmentIndex = idx;
          this.mockState.jobProgress = (idx + 1) / plan.segments.length;
          this.mockState.io.penDown = !dryRun && (seg.type === 'Cut' || seg.type === 'ToolDown');
          idx++;
          this.emitMock();
        }, 55);
        return true;
      }
      case 'ccd.detectMarks':
        this.mockDoc.registrationMarks = this.mockDoc.registrationMarks.map((m) => ({ ...m, detected: true }));
        this.mockState.statusMessage = `CCD: ${this.mockDoc.registrationMarks.length} marcas detectadas`;
        this.emitMock();
        return this.mockDoc.registrationMarks;
      default:
        return null;
    }
  }
}

export const bridge = new NativeBridge();
