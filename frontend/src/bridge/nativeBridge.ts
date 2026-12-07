import type {
  AlignmentResultDto,
  CameraFrameDto,
  CameraParametersDto,
  CatalogFamilyDto,
  CommissioningSnapshotDto,
  CommissioningStepDto,
  CommissioningStepStatus,
  ControllerState,
  CutOperationType,
  CutPlan,
  CutterHeadConfig,
  HeightMapDto,
  HeightMapScanProgressDto,
  JobExecutionOptions,
  MachineProfile,
  NestingSummaryDto,
  SpindleConfig,
  UpdateCheckResultDto,
  UpdateInstallResultDto,
  UpdateProgressDto,
  VectorDocument,
  VectorLayer,
} from '../types/cnc';
import {
  buildToolColorMap,
  defaultToolCodeForOperation,
  getToolColor,
  getToolLabel,
  IGNORE_COLOR_HEX,
  IGNORE_TOOL_CODE,
  isValidHexColor,
  normalizeHexColor,
  toolCodeToOperation,
  toolSupportsAki,
} from '../constants/tools';
import { computeDefaultVacuumGrid, normalizeVacuumGrid, resolveProfileVacuumGrid } from '../constants/vacuum';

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
type UpdateProgressListener = (progress: UpdateProgressDto) => void;
type HeightMapProgressListener = (progress: HeightMapScanProgressDto) => void;

const EXPECTED_TECH_HASH = 'eeb2d2bec53a678e3b7bc11d3cc9d2fe09822f46e7eb6077283fcbcfff67cc17';

const MOCK_CATALOG: CatalogFamilyDto[] = [
  {
    familyCode: 'X9',
    displayName: 'TPS X9',
    modelType: 'X9_2516',
    subtitle: 'Corte Digital Flatbed Industrial',
    highlights: 'Tripla Cabeça · Router 1.8 kW (60 000 RPM) · 6 Zonas Vácuo · Tapete · AKI · CCD',
    standardSizes: [
      { id: 'x9-1612', code: 'X9-1612', label: '1600 × 1200 mm', widthMm: 1600, heightMm: 1200, notes: 'Compacta industrial' },
      { id: 'x9-2516', code: 'X9-2516', label: '2500 × 1600 mm', widthMm: 2500, heightMm: 1600, notes: 'Formato standard 2.5 × 1.6 m' },
      { id: 'x9-2525', code: 'X9-2525', label: '2500 × 2500 mm', widthMm: 2500, heightMm: 2500, notes: 'Mesa quadrada ampla' },
      { id: 'x9-3020', code: 'X9-3020', label: '3000 × 2000 mm', widthMm: 3000, heightMm: 2000, notes: 'Grande formato 3 × 2 m' },
      { id: 'x9-3225', code: 'X9-3225', label: '3200 × 2500 mm', widthMm: 3200, heightMm: 2500, notes: 'Produção contínua extra-larga' },
    ],
  },
  {
    familyCode: 'S2',
    displayName: 'TPS S2 / S2+',
    modelType: 'S2',
    subtitle: 'Corte Digital c/ Alimentação Automática',
    highlights: 'Cabeça Dupla · Alimentador Automático Folha/Rolo · EOT/UCT · CCD',
    standardSizes: [
      { id: 's2-4060', code: 'S2+ 4060', label: '600 × 400 mm', widthMm: 600, heightMm: 400, notes: 'Espessura até 10 mm' },
      { id: 's2-6090', code: 'S2+ 6090', label: '900 × 600 mm', widthMm: 900, heightMm: 600, notes: 'Espessura até 20 mm' },
      { id: 's2-9062', code: 'S2 9062', label: '900 × 620 mm', widthMm: 900, heightMm: 620, notes: 'Curso estendido 900×620' },
    ],
  },
  {
    familyCode: 'CZ',
    displayName: 'TPS CZ',
    modelType: 'CZ',
    subtitle: 'Router CNC Multifuncional Híbrida',
    highlights: 'Spindle Refrigerado a Água 2.2–4.5 kW + Faca Oscilante (EOT/POT) · AKI · CCD · ±0.05 mm',
    standardSizes: [
      { id: 'cz-2513', code: 'CZ-2513 (C-2513Z)', label: '2500 × 1300 mm', widthMm: 2500, heightMm: 1300, notes: 'Chapa standard 1.3 × 2.5 m' },
      { id: 'cz-2516', code: 'CZ-2516 (C-2516Z)', label: '2500 × 1600 mm', widthMm: 2500, heightMm: 1600, notes: 'Formato híbrido 2.5 × 1.6 m' },
      { id: 'cz-2525', code: 'CZ-2525 (C-2525Z)', label: '2500 × 2500 mm', widthMm: 2500, heightMm: 2500, notes: 'Mesa larga rígidos/espumas' },
      { id: 'cz-3020', code: 'CZ-3020 (C-3020Z)', label: '3000 × 2000 mm', widthMm: 3000, heightMm: 2000, notes: 'Grande formato 3 × 2 m' },
    ],
  },
];

const SAMPLE_PROFILES: MachineProfile[] = [
  {
    id: 'x9-2516',
    name: 'TPS X9-2516 (2500×1600)',
    modelType: 'X9_2516',
    modelFamily: 'X9',
    isCatalogPreset: true,
    tableWidthMm: 2500,
    tableHeightMm: 1600,
    vacuumZonesX: 3,
    vacuumZonesY: 2,
    vacuumZonesIsManualOverride: false,
    originPosition: 'RightBottom',
    factoryOriginPosition: 'RightBottom',
    originIsManualOverride: false,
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
      hasHeightMapSensor: true,
    },
    axes: [
      { index: 0, name: 'X1', pulseStep: 119.873, maxTravel: 2560, minTravel: 0, homingSpeed: 7, machiningSpeed: 15, manualAcc: 1, manualDec: 0.8 },
      { index: 1, name: 'Y', pulseStep: 200, maxTravel: 1620, minTravel: 0, homingSpeed: 4, machiningSpeed: 15, manualAcc: 1, manualDec: 0.8 },
      { index: 2, name: 'Z', pulseStep: 200, maxTravel: 120, minTravel: 0, homingSpeed: 1, machiningSpeed: 2, manualAcc: 1, manualDec: 0.8 },
      { index: 3, name: 'A (Rot)', pulseStep: 10, maxTravel: 36000, minTravel: -36000, homingSpeed: 5, machiningSpeed: 10, manualAcc: 0.5, manualDec: 0.5 },
      { index: 7, name: 'Conveyor', pulseStep: 10, maxTravel: 100000, minTravel: -100000, homingSpeed: 2, machiningSpeed: 40, manualAcc: 0.5, manualDec: 0.5 },
    ],
    cutters: [
      { index: 0, currentTool: 0, colorHex: getToolColor(undefined, 0), offsetToLightX: -65.6, offsetToLightY: 186.2, cuttingSpeed: 30, maximalDepth: 6.8, sequence: 4, active: true },
      { index: 1, currentTool: 6, colorHex: getToolColor(undefined, 6), offsetToLightX: -65.57, offsetToLightY: 111.01, cuttingSpeed: 20, maximalDepth: 12, sequence: 3, active: true },
      { index: 2, currentTool: 13, colorHex: getToolColor(undefined, 13), offsetToLightX: -65.06, offsetToLightY: 28.94, cuttingSpeed: 15, maximalDepth: 19.97, sequence: 2, active: true },
    ],
    toolColors: buildToolColorMap(),
    ports: {
      stopPort: 3,
      collisionAvoidancePort: 1,
      vacuumPumpPort: 1,
      spindlePort: 0,
      penPort: 16,
      tapeCutPort: 16,
      eotPort: 5,
      laserPort: 0,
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
    name: 'TPS S2 9062 (900×620)',
    modelType: 'S2',
    modelFamily: 'S2',
    isCatalogPreset: true,
    tableWidthMm: 900,
    tableHeightMm: 620,
    vacuumZonesX: 2,
    vacuumZonesY: 1,
    vacuumZonesIsManualOverride: false,
    originPosition: 'RightBottom',
    factoryOriginPosition: 'RightBottom',
    originIsManualOverride: false,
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
      hasHeightMapSensor: false,
    },
    axes: [
      { index: 0, name: 'X1', pulseStep: 200, maxTravel: 975, minTravel: -115, homingSpeed: 4, machiningSpeed: 15, manualAcc: 1, manualDec: 0.8 },
      { index: 1, name: 'Y', pulseStep: 200, maxTravel: 630, minTravel: -180, homingSpeed: 4, machiningSpeed: 15, manualAcc: 1, manualDec: 0.8 },
      { index: 2, name: 'Z', pulseStep: 200, maxTravel: 120, minTravel: 0, homingSpeed: 1, machiningSpeed: 2, manualAcc: 1, manualDec: 0.8 },
      { index: 3, name: 'A (Rot)', pulseStep: 10, maxTravel: 36000, minTravel: -36000, homingSpeed: 5, machiningSpeed: 10, manualAcc: 0.5, manualDec: 0.5 },
    ],
    cutters: [
      { index: 0, currentTool: 0, colorHex: getToolColor(undefined, 0), offsetToLightX: -65.6, offsetToLightY: 186.2, cuttingSpeed: 30, maximalDepth: 6.8, sequence: 1, active: true },
      { index: 1, currentTool: 6, colorHex: getToolColor(undefined, 6), offsetToLightX: -65.57, offsetToLightY: 111.01, cuttingSpeed: 20, maximalDepth: 12, sequence: 2, active: true },
    ],
    toolColors: buildToolColorMap(),
    ports: {
      stopPort: 3,
      collisionAvoidancePort: 1,
      vacuumPumpPort: 1,
      spindlePort: 0,
      penPort: 16,
      tapeCutPort: 16,
      eotPort: 13,
      laserPort: 0,
      vacuumZonePorts: [6, 7],
    },
    materials: [
      { name: 'Cartao_0.5000', thicknessMm: 0.5, cuttingSpeedMmPerSec: 30, toolIndex: 0, depthAddMm: 0 },
      { name: 'Vinil_KissCut_0.2', thicknessMm: 0.2, cuttingSpeedMmPerSec: 40, toolIndex: 0, depthAddMm: 0 },
    ],
    camera: { radiusPt0: 47, threshold0: 80, exposure: 17800, gain: 5, frameRate: 60 },
    heightMapSummary: { enabled: false, countX: 50, countY: 50, sizeX: 740, sizeY: 1100 },
  },
  {
    id: 'cz-2513',
    name: 'TPS CZ-2513 (C-2513Z) (2500×1300)',
    modelType: 'CZ',
    modelFamily: 'CZ',
    isCatalogPreset: true,
    tableWidthMm: 2500,
    tableHeightMm: 1300,
    vacuumZonesX: 3,
    vacuumZonesY: 2,
    vacuumZonesIsManualOverride: false,
    originPosition: 'LeftBottom',
    factoryOriginPosition: 'LeftBottom',
    originIsManualOverride: false,
    cutterMode: 'TripleHead',
    autoToolHeightX: 10,
    autoToolHeightY: -40,
    largeAngleDeg: 15,
    features: {
      airDivision: true,
      router: true,
      tapeFunction: false,
      gcodeFunction: true,
      cameraEnabled: true,
      hasHeightMapSensor: true,
    },
    axes: [
      { index: 0, name: 'X1', pulseStep: 119.873, maxTravel: 2560, minTravel: 0, homingSpeed: 7, machiningSpeed: 15, manualAcc: 1, manualDec: 0.8 },
      { index: 1, name: 'Y', pulseStep: 200, maxTravel: 1320, minTravel: 0, homingSpeed: 4, machiningSpeed: 15, manualAcc: 1, manualDec: 0.8 },
      { index: 2, name: 'Z', pulseStep: 200, maxTravel: 120, minTravel: 0, homingSpeed: 1, machiningSpeed: 2, manualAcc: 1, manualDec: 0.8 },
      { index: 3, name: 'A (Rot)', pulseStep: 10, maxTravel: 36000, minTravel: -36000, homingSpeed: 5, machiningSpeed: 10, manualAcc: 0.5, manualDec: 0.5 },
    ],
    cutters: [
      { index: 0, currentTool: 0, colorHex: getToolColor(undefined, 0), offsetToLightX: -65.6, offsetToLightY: 186.2, cuttingSpeed: 30, maximalDepth: 10, sequence: 3, active: true },
      { index: 1, currentTool: 6, colorHex: getToolColor(undefined, 6), offsetToLightX: -65.57, offsetToLightY: 111.01, cuttingSpeed: 24, maximalDepth: 20, sequence: 2, active: true },
      { index: 2, currentTool: 13, colorHex: getToolColor(undefined, 13), offsetToLightX: -65.06, offsetToLightY: 28.94, cuttingSpeed: 18, maximalDepth: 30, sequence: 1, active: true },
    ],
    toolColors: buildToolColorMap(),
    ports: {
      stopPort: 3,
      collisionAvoidancePort: 1,
      vacuumPumpPort: 1,
      spindlePort: 0,
      penPort: 16,
      tapeCutPort: 16,
      eotPort: 4,
      laserPort: 0,
      vacuumZonePorts: [6, 7, 8, 9, 10, 11],
    },
    materials: [
      { name: 'Acrílico_5mm', thicknessMm: 5.0, cuttingSpeedMmPerSec: 18, toolIndex: 2, depthAddMm: 0.3 },
      { name: 'Dibond_ACM_3mm', thicknessMm: 3.0, cuttingSpeedMmPerSec: 22, toolIndex: 2, depthAddMm: 0.2 },
      { name: 'MDF_12mm', thicknessMm: 12.0, cuttingSpeedMmPerSec: 14, toolIndex: 2, depthAddMm: 0.4 },
      { name: 'EVA_Espuma_20mm', thicknessMm: 20.0, cuttingSpeedMmPerSec: 28, toolIndex: 1, depthAddMm: 0.5 },
    ],
    camera: { radiusPt0: 47, threshold0: 80, exposure: 17800, gain: 5, frameRate: 60 },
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
      colorHex: getToolColor(undefined, 0),
      operation: 'OscillatingKnife',
      toolCode: 0,
      headIndex: 0,
      speedMmPerSec: 30,
      depthMm: 1.5,
      materialThicknessMm: 1.5,
      cutThrough: true,
      additionalDepthMm: 0,
      safetyHeightMm: 5,
      passes: 1,
      stepDepthMm: 0,
      lastPassEnabled: false,
      lastPassDepthMm: 0,
      overcutMm: 0.5,
      reverseDirection: false,
      offsetMode: 'Middle',
      toolDiameterMm: 0,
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
      colorHex: getToolColor(undefined, 2),
      operation: 'CreasingWheel',
      toolCode: 2,
      headIndex: -1,
      speedMmPerSec: 40,
      depthMm: 0.8,
      materialThicknessMm: 0.8,
      cutThrough: true,
      additionalDepthMm: 0,
      safetyHeightMm: 5,
      passes: 1,
      stepDepthMm: 0,
      lastPassEnabled: false,
      lastPassDepthMm: 0,
      overcutMm: 0,
      reverseDirection: false,
      offsetMode: 'Middle',
      toolDiameterMm: 0,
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
      colorHex: getToolColor(undefined, 6),
      operation: 'KissCut',
      toolCode: 6,
      headIndex: 1,
      speedMmPerSec: 45,
      depthMm: 0.2,
      materialThicknessMm: 0.2,
      cutThrough: true,
      additionalDepthMm: 0,
      safetyHeightMm: 5,
      passes: 1,
      stepDepthMm: 0,
      lastPassEnabled: false,
      lastPassDepthMm: 0,
      overcutMm: 0.3,
      reverseDirection: false,
      offsetMode: 'Middle',
      toolDiameterMm: 0,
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
    const matThickness = (l.materialThicknessMm ?? 0) > 0 ? l.materialThicknessMm! : Math.max(0.1, l.depthMm);
    const baseDepth = (l.cutThrough ?? true) ? matThickness : Math.min(matThickness, Math.max(0.05, l.depthMm));
    const finalDepth = Math.max(0.05, baseDepth + (l.additionalDepthMm ?? 0));
    const safeZ = (l.safetyHeightMm ?? 5) > 0 ? (l.safetyHeightMm ?? 5) : 5;
    const useLastPass = Boolean(l.lastPassEnabled) && (l.lastPassDepthMm ?? 0) > 0 && (l.lastPassDepthMm ?? 0) < finalDepth;
    const mainDepth = useLastPass ? finalDepth - (l.lastPassDepthMm ?? 0) : finalDepth;
    const passDepths: number[] = [];
    if ((l.stepDepthMm ?? 0) > 0) {
      const cnt = Math.max(1, Math.ceil(mainDepth / l.stepDepthMm!));
      for (let i = 1; i <= cnt; i++) passDepths.push(i === cnt ? mainDepth : Math.min(mainDepth, i * l.stepDepthMm!));
    } else {
      const cnt = Math.max(1, l.passes);
      for (let i = 1; i <= cnt; i++) passDepths.push(i === cnt ? mainDepth : (mainDepth * i) / cnt);
    }
    if (useLastPass) passDepths.push(finalDepth);

    if (l.operation === 'Router') {
      segments.push({ type: 'SpindleOn', x1: cx, y1: cy, x2: cx, y2: cy, z: safeZ, tangentialAngleDeg: 0, speedMmPerSec: l.speedMmPerSec, layerId: l.id, operation: l.operation, passIndex: 1 });
    }
    for (const p of l.paths) {
      if (p.points.length < 2) continue;
      const pts = l.reverseDirection ? [...p.points].reverse() : p.points;
      for (let pIdx = 0; pIdx < passDepths.length; pIdx++) {
        const pass = pIdx + 1;
        const z = -passDepths[pIdx];
        const start = pts[0];
        const rapid = Math.hypot(start.x - cx, start.y - cy);
        const startAngle = ((Math.atan2(pts[1].y - start.y, pts[1].x - start.x) * 180) / Math.PI + 360) % 360;
        if (rapid > 0.01) {
          segments.push({ type: 'Rapid', x1: cx, y1: cy, x2: start.x, y2: start.y, z: safeZ, tangentialAngleDeg: startAngle, speedMmPerSec: 120, layerId: l.id, operation: l.operation, passIndex: pass });
          totalRapid += rapid;
          totalSec += rapid / 120;
        }
        segments.push({ type: 'ToolDown', x1: start.x, y1: start.y, x2: start.x, y2: start.y, z, tangentialAngleDeg: startAngle, speedMmPerSec: l.speedMmPerSec, layerId: l.id, operation: l.operation, passIndex: pass });
        for (let i = 0; i < pts.length - 1; i++) {
          const p1 = pts[i];
          const p2 = pts[i + 1];
          const len = Math.hypot(p2.x - p1.x, p2.y - p1.y);
          const ang = ((Math.atan2(p2.y - p1.y, p2.x - p1.x) * 180) / Math.PI + 360) % 360;
          segments.push({ type: 'Cut', x1: p1.x, y1: p1.y, x2: p2.x, y2: p2.y, z, tangentialAngleDeg: ang, speedMmPerSec: l.speedMmPerSec, layerId: l.id, operation: l.operation, passIndex: pass });
          totalCut += len;
          totalSec += len / Math.max(1, l.speedMmPerSec);
        }
        const end = pts[pts.length - 1];
        segments.push({ type: 'ToolUp', x1: end.x, y1: end.y, x2: end.x, y2: end.y, z: safeZ, tangentialAngleDeg: startAngle, speedMmPerSec: l.speedMmPerSec, layerId: l.id, operation: l.operation, passIndex: pass });
        cx = end.x;
        cy = end.y;
      }
    }
    if (l.operation === 'Router') {
      segments.push({ type: 'SpindleOff', x1: cx, y1: cy, x2: cx, y2: cy, z: safeZ, tangentialAngleDeg: 0, speedMmPerSec: l.speedMmPerSec, layerId: l.id, operation: l.operation, passIndex: 1 });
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
  private updateProgressListeners = new Set<UpdateProgressListener>();
  private heightMapProgressListeners = new Set<HeightMapProgressListener>();
  private mockProfiles = [...SAMPLE_PROFILES];
  private mockActiveProfile = SAMPLE_PROFILES[0];
  private mockOrigDoc: VectorDocument = JSON.parse(JSON.stringify(SAMPLE_PACKAGING_DOC));
  private mockDoc: VectorDocument = JSON.parse(JSON.stringify(SAMPLE_PACKAGING_DOC));
  private mockPreNestDoc: VectorDocument | null = null;
  private mockSimTimer: number | null = null;
  private mockPaused = false;
  private mockCamParams: CameraParametersDto = {
    exposure: 17800,
    gain: 5,
    threshold: 80,
    mmPerPixel: 0.0525,
    expectedMarkRadiusMm: 3,
  };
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
  private mockCommissioningStatus: Record<string, Record<string, { status: CommissioningStepStatus; operatorNote: string; verifiedAtUtc: string | null }>> = {};
  private mockAlignmentDone = false;
  private mockAdminUnlocked = false;
  private mockTechnicianMode = false;
  private mockProductionReady = new Set<string>();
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
    laserPreviewActive: false,
    x: 0,
    y: 0,
    z: 10,
    z2: 10,
    z3: 10,
    angleDeg: 0,
    angle2Deg: 0,
    angle3Deg: 0,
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
      vacuumZonesOn: [false, false, false, false, false, false],
      spindleOn: false,
      spindleRpm: 0,
      conveyorMoving: false,
      penDown: false,
      eotOn: false,
      laserOn: false,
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
        if (msg.event === 'updateProgress') {
          const prog = msg.data as UpdateProgressDto;
          this.updateProgressListeners.forEach((cb) => cb(prog));
          return;
        }
        if (msg.event === 'heightMapProgress') {
          const prog = msg.data as HeightMapScanProgressDto;
          this.heightMapProgressListeners.forEach((cb) => cb(prog));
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

  public subscribeUpdateProgress(cb: UpdateProgressListener): () => void {
    this.updateProgressListeners.add(cb);
    return () => {
      this.updateProgressListeners.delete(cb);
    };
  }

  public subscribeHeightMapProgress(cb: HeightMapProgressListener): () => void {
    this.heightMapProgressListeners.add(cb);
    return () => {
      this.heightMapProgressListeners.delete(cb);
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

  private buildMockFrame(): CameraFrameDto {
    const w = 160;
    const h = 120;
    const arr = new Uint8Array(w * h);
    const cx = w / 2 + 12;
    const cy = h / 2 - 8;
    for (let y = 0; y < h; y++) {
      for (let x = 0; x < w; x++) {
        const d = Math.hypot(x - cx, y - cy);
        arr[y * w + x] = d <= 11 ? 24 : 165;
      }
    }
    let bin = '';
    arr.forEach((b) => (bin += String.fromCharCode(b)));
    return {
      width: w,
      height: h,
      grayBase64: btoa(bin),
      detectedMark: {
        found: true,
        centerX: cx,
        centerY: cy,
        radiusPx: 11,
        offsetXPx: 12,
        offsetYPx: 8,
        offsetXMm: 1.8,
        offsetYMm: -1.2,
        circularity: 0.96,
        confidence: 0.96,
      },
      isHardware: false,
      statusMessage: 'Câmara CCD simulada ligada',
      mvAvailable: false,
      parameters: this.mockCamParams,
    };
  }

  private buildMockCommissioning(): CommissioningSnapshotDto {
    const profileId = this.mockActiveProfile.id;
    const saved = this.mockCommissioningStatus[profileId] || {};
    const defs: Array<{ id: string; order: number; title: string; description: string; safetyNote: string; autoOk: boolean; detail: string }> = [
      {
        id: 'env_dlls',
        order: 1,
        title: 'Ambiente 64-bit e DLLs (GTS & Hikvision)',
        description: 'Confirmar que as bibliotecas nativas x64 gts.dll e MvCameraControl.dll estão acessíveis no PC da máquina.',
        safetyNote: 'Sem ambas as bibliotecas x64 carregadas, apenas o modo de simulação pode ser usado.',
        autoOk: false,
        detail: 'Modo browser/simulador offline (gts.dll e MvCameraControl.dll testadas no PC da máquina).',
      },
      {
        id: 'gts_readonly',
        order: 2,
        title: 'Ligação à Placa GTS em Só Leitura',
        description: 'Activar o modo Máquina Real com Só Leitura para ler posições e sinais sem energizar motores.',
        safetyNote: 'Manter servos desligados até concluir a inspecção dos sinais digitais.',
        autoOk: this.mockState.mode === 'GtsHardware' && this.mockState.monitorOnly,
        detail: 'Ligue Máquina Real com Só Leitura activo.',
      },
      {
        id: 'safety_inputs',
        order: 3,
        title: 'Teste Físico de E-Stop e Anticolisão',
        description: 'Testar botão E-Stop e barra anticolisão na matriz DI 1..16.',
        safetyNote: 'Nunca desactivar Só Leitura antes de confirmar o E-Stop físico.',
        autoOk: false,
        detail: 'Requer ligação à placa GTS real.',
      },
      {
        id: 'io_outputs',
        order: 4,
        title: 'Verificação de Saídas I/O (Vácuo e Relés)',
        description: 'Testar bomba de vácuo, zonas e relés confirmando a polaridade ACC2 Active-Low.',
        safetyNote: 'Validar cada saída com a cabeça parada e livre de obstáculos.',
        autoOk: this.mockState.monitorOnly || !this.mockState.servoEnabled,
        detail: `Pronto para testar saídas com segurança (DO=0x${this.mockState.io.rawDoMask.toString(16).toUpperCase().padStart(4, '0')}).`,
      },
      {
        id: 'servos_jog_10',
        order: 5,
        title: 'Activação de Servos e Jog Curto a 10%',
        description: 'Desactivar Só Leitura a 10%, ligar servos e executar movimentos curtos em X, Y e Z.',
        safetyNote: 'Manter uma mão próxima do E-Stop físico caso o sentido esteja invertido.',
        autoOk: this.mockState.mode === 'GtsHardware' && !this.mockState.monitorOnly && this.mockState.servoEnabled && this.mockState.speedLimitPercent <= 10,
        detail: 'Desactive Só Leitura, defina 10% de velocidade e ligue os servos.',
      },
      {
        id: 'homing_aki',
        order: 6,
        title: 'Homing Seguro (Z Primeiro) e Sensor AKI',
        description: 'Executar o Homing completo com subida prévia de Z e validar o sensor AKI.',
        safetyNote: 'Confirmar previamente que os fins de curso respondem nas entradas correctas.',
        autoOk: this.mockState.isHomed,
        detail: this.mockState.isHomed ? `Referência Home concluída (AKI Z=${this.mockState.calibratedToolZ.toFixed(2)} mm).` : 'Execute o Homing completo.',
      },
      {
        id: 'dry_run_air',
        order: 7,
        title: 'Execução de Teste em Corte no Ar',
        description: 'Activar Corte no Ar (Z +10 mm e fresa desligada) e validar o percurso.',
        safetyNote: 'Verificar visualmente a altura segura da lâmina acima do tapete.',
        autoOk: this.mockState.dryRunActive || this.mockState.jobProgress >= 0.99,
        detail: 'Active Corte no Ar e simule/execute um percurso de teste.',
      },
      {
        id: 'ccd_alignment',
        order: 8,
        title: 'Câmara CCD Hikvision e Alinhamento de 4 Marcas',
        description: 'Ligar câmara Hikvision MVS e validar o alinhamento afim de 4 marcas.',
        safetyNote: 'Confirmar os desvios OffsetToLightX/Y entre a câmara e a ferramenta.',
        autoOk: this.mockAlignmentDone,
        detail: this.mockAlignmentDone ? 'Alinhamento com erro máx. 0.010 mm.' : 'Ainda sem leitura e alinhamento CCD nesta sessão.',
      },
    ];

    const steps: CommissioningStepDto[] = defs.map((d) => {
      const rec = saved[d.id];
      return {
        id: d.id,
        order: d.order,
        title: d.title,
        description: d.description,
        safetyNote: d.safetyNote,
        status: rec?.status ?? 'Pending',
        autoCheckPassed: d.autoOk,
        autoCheckDetail: d.detail,
        operatorNote: rec?.operatorNote ?? '',
        verifiedAtUtc: rec?.verifiedAtUtc ?? null,
      };
    });

    const completedCount = steps.filter((s) => s.status === 'Passed').length;
    return {
      profileId,
      profileName: this.mockActiveProfile.name,
      modelType: this.mockActiveProfile.modelType,
      completedCount,
      totalCount: steps.length,
      readyForProduction: completedCount === steps.length,
      steps,
    };
  }

  private syncMockProfileAndDoc() {
    const colorMap = buildToolColorMap(this.mockActiveProfile.toolColors);
    const serializedColors: Record<string, string> = {};
    for (const [k, v] of Object.entries(colorMap)) {
      serializedColors[k] = v;
    }

    const syncedCutters = this.mockActiveProfile.cutters.map((c) => {
      const hex = getToolColor(serializedColors, c.currentTool);
      serializedColors[String(c.currentTool)] = hex;
      return { ...c, colorHex: hex };
    });

    this.mockActiveProfile = {
      ...this.mockActiveProfile,
      toolColors: serializedColors,
      cutters: syncedCutters,
    };
    this.mockProfiles = this.mockProfiles.map((p) =>
      p.id === this.mockActiveProfile.id ? this.mockActiveProfile : p
    );

    const mountedSlots = syncedCutters.filter((c) => c.index >= 0 && c.index <= 2).sort((a, b) => a.index - b.index);
    const syncLayers = (doc: VectorDocument): VectorDocument => ({
      ...doc,
      layers: doc.layers.map((l) => {
        if (l.operation === 'Ignore' || l.toolCode === IGNORE_TOOL_CODE) {
          return {
            ...l,
            operation: 'Ignore',
            toolCode: IGNORE_TOOL_CODE,
            headIndex: -1,
            colorHex: IGNORE_COLOR_HEX,
          };
        }
        const toolCode =
          typeof l.toolCode === 'number' && l.toolCode >= 0
            ? l.toolCode
            : defaultToolCodeForOperation(l.operation);
        const exact = mountedSlots.find((c) => c.index === l.headIndex && c.currentTool === toolCode);
        const match =
          exact ||
          mountedSlots.find((c) => c.active && c.currentTool === toolCode) ||
          mountedSlots.find((c) => c.currentTool === toolCode);
        return {
          ...l,
          toolCode,
          operation: toolCodeToOperation(toolCode),
          headIndex: match ? match.index : -1,
          colorHex: getToolColor(serializedColors, toolCode),
        };
      }),
    });

    const vacGrid = resolveProfileVacuumGrid(this.mockActiveProfile);
    const nextZones = new Array<boolean>(vacGrid.count).fill(false);
    for (let i = 0; i < Math.min(this.mockState.io.vacuumZonesOn.length, nextZones.length); i++) {
      nextZones[i] = this.mockState.io.vacuumZonesOn[i];
    }
    this.mockState.io.vacuumZonesOn = nextZones;

    this.mockDoc = syncLayers(this.mockDoc);
    this.mockOrigDoc = syncLayers(this.mockOrigDoc);
  }

  private async handleMock(method: string, params: Record<string, unknown>): Promise<unknown> {
    switch (method) {
      case 'app.init':
        this.syncMockProfileAndDoc();
        return {
          appVersion: '0.7.36',
          profiles: this.mockProfiles,
          catalog: MOCK_CATALOG,
          activeProfileId: this.mockActiveProfile.id,
          adminUnlocked: this.mockAdminUnlocked,
          technicianMode: this.mockAdminUnlocked && this.mockTechnicianMode,
          productionReady: this.mockProductionReady.has(this.mockActiveProfile.id),
          document: this.mockDoc,
          plan: buildMockCutPlan(this.mockDoc),
          state: this.cloneMockState(),
          jobOptions: this.mockJobOptions,
          spindleConfig: this.mockSpindleConfig,
          gtsAvailable: false,
          mvAvailable: false,
          commissioning: this.buildMockCommissioning(),
        };
      case 'catalog.get':
        return MOCK_CATALOG;
      case 'auth.unlock': {
        const raw = String(params.password || '').trim().toUpperCase();
        if (!raw) return { unlocked: false, error: 'Palavra-passe incorrecta.' };
        const buf = new TextEncoder().encode(raw);
        const digest = await window.crypto.subtle.digest('SHA-256', buf);
        const hex = Array.from(new Uint8Array(digest))
          .map((b) => b.toString(16).padStart(2, '0'))
          .join('');
        if (hex === EXPECTED_TECH_HASH) {
          this.mockAdminUnlocked = true;
          return { unlocked: true };
        }
        return { unlocked: false, error: 'Palavra-passe incorrecta.' };
      }
      case 'auth.lock':
        this.mockAdminUnlocked = false;
        this.mockTechnicianMode = false;
        return { unlocked: false, technicianMode: false };
      case 'app.setTechnicianMode': {
        const enabled = Boolean(params.enabled);
        if (enabled && !this.mockAdminUnlocked) {
          throw new Error('Introduza a palavra-passe técnica para activar o Modo Técnico.');
        }
        this.mockTechnicianMode = enabled;
        return { technicianMode: this.mockTechnicianMode };
      }
      case 'profile.loadDemo': {
        const fam = String(params.familyCode || 'X9').toUpperCase();
        const found = this.mockProfiles.find(
          (p) => (p.modelFamily || '').toUpperCase() === fam
        ) || this.mockProfiles[0];
        this.mockActiveProfile = { ...found };
        this.syncMockProfileAndDoc();
        const pid = this.mockActiveProfile.id;
        if (!this.mockCommissioningStatus[pid]) this.mockCommissioningStatus[pid] = {};
        for (const sid of [
          'env_dlls',
          'gts_readonly',
          'safety_inputs',
          'io_outputs',
          'servos_jog_10',
          'homing_aki',
          'dry_run_air',
          'ccd_alignment',
        ]) {
          this.mockCommissioningStatus[pid][sid] = {
            status: 'Passed',
            operatorNote: '[Simulação] Demo',
            verifiedAtUtc: new Date().toISOString(),
          };
        }
        return {
          profiles: this.mockProfiles,
          activeProfile: this.mockActiveProfile,
          productionReady: false,
          commissioning: this.buildMockCommissioning(),
          document: this.mockDoc,
          plan: buildMockCutPlan(this.mockDoc),
          state: this.cloneMockState(),
        };
      }
      case 'profile.delete': {
        if (!this.mockAdminUnlocked) {
          throw new Error('Acesso técnico necessário para eliminar máquinas.');
        }
        const id = String(params.profileId || '');
        const target = this.mockProfiles.find((p) => p.id === id);
        if (!target) throw new Error('Máquina não encontrada.');
        if (target.isCatalogPreset) throw new Error('Não é possível eliminar modelos standard do catálogo TPS.');
        this.mockProfiles = this.mockProfiles.filter((p) => p.id !== id);
        if (this.mockActiveProfile.id === id) {
          this.mockActiveProfile = this.mockProfiles[0];
          this.syncMockProfileAndDoc();
          this.mockState.monitorOnly = !this.mockProductionReady.has(this.mockActiveProfile.id);
          this.emitMock();
        }
        return {
          profiles: this.mockProfiles,
          activeProfile: this.mockActiveProfile,
          productionReady: this.mockProductionReady.has(this.mockActiveProfile.id),
          document: this.mockDoc,
          plan: buildMockCutPlan(this.mockDoc),
          state: this.cloneMockState(),
        };
      }
      case 'profile.clearAll': {
        if (!this.mockAdminUnlocked) {
          throw new Error('Acesso técnico necessário para limpar a biblioteca.');
        }
        this.mockProfiles = [];
        return {
          profiles: [],
          activeProfile: null,
          productionReady: false,
          document: this.mockDoc,
          plan: buildMockCutPlan(this.mockDoc),
          state: this.cloneMockState(),
        };
      }
      case 'profile.scanTpsFolder':
      case 'profile.scanTpsZip': {
        if (!this.mockAdminUnlocked) {
          throw new Error('Acesso técnico necessário para procurar parâmetros TPS.');
        }
        const isZip = method === 'profile.scanTpsZip';
        const cur = this.mockActiveProfile;
        return {
          cancelled: false,
          sourceLabel: isZip ? 'TPSParameters.zip (Demo)' : 'C:\\TPSCuttingStudio\\TPSParameters (Demo)',
          candidates: [
            {
              sourcePath: isZip ? 'TPSParameters.zip' : 'C:\\TPSCuttingStudio\\TPSParameters',
              isFromZip: isZip,
              zipFilePath: isZip ? 'TPSParameters.zip' : null,
              zipInnerDir: '',
              suggestedName: cur.name,
              modelFamily: cur.modelFamily || 'X9',
              modelType: cur.modelType,
              tpsMachineTypeCode: cur.modelType === 'CZ' ? 1 : cur.modelType === 'S2' ? 4 : 2,
              tableWidthMm: cur.tableWidthMm,
              tableHeightMm: cur.tableHeightMm,
              originPosition: cur.originPosition,
              cutterMode: cur.cutterMode,
              hasRouter: cur.features.router,
              hasTape: cur.features.tapeFunction,
              hasHeightMapData: Boolean(cur.heightMap?.stats?.hasData),
              hasGtsConfig: true,
              hasExtMdlConfig: true,
              hasNestPar: true,
              fingerprint: cur.configFingerprint || '78FE5C71',
              bundleFingerprint: 'DEMO0001',
              filesFound: [
                'EightAxis.ini',
                'TPSTechEightAxis.cfg',
                'tps_extmdl.cfg',
                'MaterialInfo.lib',
                'ToolInfo.lib',
                'CameraPara.ini',
                'HeightMap.ini',
                'TPS_NESTPAR.ini',
              ],
              matchStatus: 'Identical',
              matchedProfileId: cur.id,
              matchedProfileName: cur.name,
              matchedSourceLabel: 'Predefinição de Fábrica (Demo)',
              differences: [],
            },
          ],
        };
      }
      case 'profile.importScanned': {
        if (!this.mockAdminUnlocked) {
          throw new Error('Acesso técnico necessário para importar máquinas.');
        }
        return {
          profiles: this.mockProfiles,
          activeProfile: this.mockActiveProfile,
          productionReady: this.mockProductionReady.has(this.mockActiveProfile.id),
          document: this.mockDoc,
          plan: buildMockCutPlan(this.mockDoc),
          state: this.cloneMockState(),
        };
      }
      case 'profile.exportBackupZip': {
        if (!this.mockAdminUnlocked) {
          throw new Error('Acesso técnico necessário para exportar backups.');
        }
        return { cancelled: false, path: 'TPSParameters_backup.zip', fileCount: 10 };
      }
      case 'profile.setProductionReady': {
        const ready = Boolean(params.ready);
        if (ready) this.mockProductionReady.add(this.mockActiveProfile.id);
        else this.mockProductionReady.delete(this.mockActiveProfile.id);
        this.mockState.monitorOnly = !ready;
        this.emitMock();
        return { productionReady: ready, state: this.cloneMockState() };
      }
      case 'profile.setOrigin': {
        if (!this.mockAdminUnlocked) {
          throw new Error('Acesso técnico (S3M) necessário para alterar o ponto zero da máquina.');
        }
        const useFactory = Boolean(params.useFactory);
        const factory =
          this.mockActiveProfile.factoryOriginPosition ||
          (this.mockActiveProfile.modelFamily === 'CZ' ? 'LeftBottom' : 'RightBottom');
        const originPosition = useFactory
          ? factory
          : String(params.originPosition || factory);
        const isManual = !useFactory && originPosition !== factory;
        this.mockActiveProfile = {
          ...this.mockActiveProfile,
          originPosition,
          factoryOriginPosition: factory,
          originIsManualOverride: isManual,
        };
        this.mockProfiles = this.mockProfiles.map((p) =>
          p.id === this.mockActiveProfile.id
            ? {
                ...p,
                originPosition,
                factoryOriginPosition: factory,
                originIsManualOverride: isManual,
              }
            : p
        );
        this.mockState.statusMessage = useFactory
          ? `Ponto zero reposto de fábrica (${originPosition})`
          : `Ponto zero alterado para ${originPosition}`;
        this.emitMock();
        return {
          profiles: this.mockProfiles,
          activeProfile: this.mockActiveProfile,
        };
      }
      case 'profile.setVacuumZones': {
        if (!this.mockAdminUnlocked) {
          throw new Error('Acesso técnico (S3M) necessário para alterar as zonas de vácuo da máquina.');
        }
        const auto = computeDefaultVacuumGrid(
          this.mockActiveProfile.tableWidthMm,
          this.mockActiveProfile.tableHeightMm
        );
        const useAuto = Boolean(params.useAuto);
        const nextGrid = useAuto
          ? auto
          : normalizeVacuumGrid(
              Number(params.cols ?? this.mockActiveProfile.vacuumZonesX ?? auto.cols),
              Number(params.rows ?? this.mockActiveProfile.vacuumZonesY ?? auto.rows)
            );
        const isManual = !useAuto && (nextGrid.cols !== auto.cols || nextGrid.rows !== auto.rows);
        this.mockActiveProfile = {
          ...this.mockActiveProfile,
          vacuumZonesX: nextGrid.cols,
          vacuumZonesY: nextGrid.rows,
          vacuumZonesIsManualOverride: isManual,
        };
        this.mockProfiles = this.mockProfiles.map((p) =>
          p.id === this.mockActiveProfile.id ? this.mockActiveProfile : p
        );
        this.syncMockProfileAndDoc();
        this.mockState.statusMessage = `Zonas de vácuo: ${nextGrid.cols}×${nextGrid.rows} (${nextGrid.cols * nextGrid.rows} zonas)`;
        this.emitMock();
        return {
          profiles: this.mockProfiles,
          activeProfile: this.mockActiveProfile,
          state: this.cloneMockState(),
        };
      }
      case 'profile.configureCustom': {
        const fam = String(params.familyCode || 'X9').toUpperCase();
        const w = Math.max(200, Math.min(6000, Number(params.widthMm) || 2500));
        const h = Math.max(200, Math.min(6000, Number(params.heightMm) || 1600));
        const vacAuto = computeDefaultVacuumGrid(w, h);
        const id = `custom-${fam.toLowerCase()}-${Math.round(w)}x${Math.round(h)}`;
        const name = String(params.name || '').trim() || `TPS ${fam} Personalizada (${Math.round(w)}×${Math.round(h)})`;
        const base = this.mockProfiles.find((p) => p.modelFamily === fam) || this.mockProfiles[0];
        const customProf: MachineProfile = {
          ...JSON.parse(JSON.stringify(base)),
          id,
          name,
          modelFamily: fam,
          isCatalogPreset: false,
          tableWidthMm: w,
          tableHeightMm: h,
          vacuumZonesX: vacAuto.cols,
          vacuumZonesY: vacAuto.rows,
          vacuumZonesIsManualOverride: false,
        };
        this.mockProfiles = [...this.mockProfiles.filter((p) => p.id !== id), customProf];
        this.mockActiveProfile = customProf;
        this.syncMockProfileAndDoc();
        this.mockState.statusMessage = `Perfil activo: ${customProf.name}`;
        this.emitMock();
        return {
          profiles: this.mockProfiles,
          activeProfile: this.mockActiveProfile,
          productionReady: this.mockProductionReady.has(this.mockActiveProfile.id),
          document: this.mockDoc,
          plan: buildMockCutPlan(this.mockDoc),
          state: this.cloneMockState(),
        };
      }
      case 'profile.select': {
        const found = this.mockProfiles.find((p) => p.id === params.profileId);
        if (found) {
          this.mockActiveProfile = found;
          this.syncMockProfileAndDoc();
          this.mockState.monitorOnly = !this.mockProductionReady.has(found.id);
          this.mockState.statusMessage = `Perfil activo: ${found.name}`;
          this.emitMock();
        } else {
          const fam = MOCK_CATALOG.find((f) => f.standardSizes.some((s) => s.id === params.profileId));
          const sz = fam?.standardSizes.find((s) => s.id === params.profileId);
          if (fam && sz) {
            const base = this.mockProfiles.find((p) => p.modelFamily === fam.familyCode) || this.mockProfiles[0];
            const vacAuto = computeDefaultVacuumGrid(sz.widthMm, sz.heightMm);
            const created: MachineProfile = {
              ...JSON.parse(JSON.stringify(base)),
              id: sz.id,
              name: `TPS ${sz.code} (${sz.widthMm}×${sz.heightMm})`,
              modelType: fam.modelType,
              modelFamily: fam.familyCode,
              isCatalogPreset: true,
              tableWidthMm: sz.widthMm,
              tableHeightMm: sz.heightMm,
              vacuumZonesX: vacAuto.cols,
              vacuumZonesY: vacAuto.rows,
              vacuumZonesIsManualOverride: false,
            };
            this.mockProfiles = [...this.mockProfiles, created];
            this.mockActiveProfile = created;
            this.syncMockProfileAndDoc();
            this.mockState.statusMessage = `Perfil activo: ${created.name}`;
            this.emitMock();
          }
        }
        return {
          activeProfile: this.mockActiveProfile,
          productionReady: this.mockProductionReady.has(this.mockActiveProfile.id),
          document: this.mockDoc,
          plan: buildMockCutPlan(this.mockDoc),
          state: this.cloneMockState(),
        };
      }
      case 'file.importContent': {
        const fileName = String(params.fileName || 'trabalho.dxf');
        const ext = fileName.split('.').pop()?.toUpperCase() || 'DXF';
        this.mockDoc = { ...JSON.parse(JSON.stringify(SAMPLE_PACKAGING_DOC)), fileName, format: ext };
        this.mockOrigDoc = JSON.parse(JSON.stringify(this.mockDoc));
        this.syncMockProfileAndDoc();
        return { document: this.mockDoc, plan: buildMockCutPlan(this.mockDoc) };
      }
      case 'layer.update': {
        const layer = params.layer as VectorLayer;
        this.mockDoc.layers = this.mockDoc.layers.map((l) => (l.id === layer.id ? layer : l));
        this.mockOrigDoc.layers = this.mockOrigDoc.layers.map((l) => (l.id === layer.id ? layer : l));
        this.syncMockProfileAndDoc();
        return { document: this.mockDoc, plan: buildMockCutPlan(this.mockDoc) };
      }
      case 'tool.update': {
        const headIndex = Number(params.headIndex ?? 0);
        const cutter = params.cutter as Record<string, unknown> | undefined;
        const incomingColors = params.toolColors as Record<string, string> | undefined;
        const nextToolColors: Record<string, string> = { ...(this.mockActiveProfile.toolColors || {}) };
        if (incomingColors) {
          for (const [k, v] of Object.entries(incomingColors)) {
            if (isValidHexColor(v)) nextToolColors[k] = normalizeHexColor(v);
          }
        }
        if (cutter) {
          const nextTool = Number(cutter.currentTool ?? 0);
          if (typeof cutter.colorHex === 'string' && isValidHexColor(cutter.colorHex)) {
            nextToolColors[String(nextTool)] = normalizeHexColor(cutter.colorHex);
          }
          const idx = this.mockActiveProfile.cutters.findIndex((c) => c.index === headIndex);
          if (idx >= 0) {
            this.mockActiveProfile.cutters[idx] = {
              ...this.mockActiveProfile.cutters[idx],
              ...cutter,
              index: headIndex,
              currentTool: nextTool,
            };
          } else {
            this.mockActiveProfile.cutters.push({
              index: headIndex,
              currentTool: nextTool,
              offsetToLightX: Number(cutter.offsetToLightX ?? 0),
              offsetToLightY: Number(cutter.offsetToLightY ?? 0),
              cuttingSpeed: Number(cutter.cuttingSpeed ?? 25),
              maximalDepth: Number(cutter.maximalDepth ?? 10),
              sequence: Number(cutter.sequence ?? headIndex + 1),
              active: Boolean(cutter.active ?? true),
              ...(cutter as Partial<CutterHeadConfig>),
            });
          }
        }
        this.mockActiveProfile = { ...this.mockActiveProfile, toolColors: nextToolColors };
        this.syncMockProfileAndDoc();
        return {
          activeProfile: this.mockActiveProfile,
          document: this.mockDoc,
          plan: buildMockCutPlan(this.mockDoc),
        };
      }
      case 'tool.setColor': {
        const toolCode = Number(params.toolCode ?? -1);
        const rawHex = String(params.colorHex || '');
        if (toolCode >= 0 && isValidHexColor(rawHex)) {
          const nextToolColors: Record<string, string> = {
            ...(this.mockActiveProfile.toolColors || {}),
            [String(toolCode)]: normalizeHexColor(rawHex),
          };
          this.mockActiveProfile = { ...this.mockActiveProfile, toolColors: nextToolColors };
          this.syncMockProfileAndDoc();
        }
        return {
          activeProfile: this.mockActiveProfile,
          document: this.mockDoc,
          plan: buildMockCutPlan(this.mockDoc),
        };
      }
      case 'motion.eot': {
        const enabled = Boolean(params.enabled);
        this.mockState.io.eotOn = enabled;
        this.mockState.statusMessage = enabled ? 'Faca oscilante EOT ligada' : 'Faca oscilante EOT desligada';
        this.emitMock();
        return true;
      }
      case 'motion.laser': {
        const enabled = Boolean(params.enabled);
        this.mockState.io.laserOn = enabled;
        this.mockState.statusMessage = enabled ? 'Ponteiro laser ligado' : 'Ponteiro laser desligado';
        this.emitMock();
        return true;
      }
      case 'motion.laserPreview': {
        if (this.mockState.monitorOnly) {
          throw new Error('Modo Só Leitura activo — desactive para movimentar o ponteiro laser.');
        }
        let minX = Infinity;
        let minY = Infinity;
        let maxX = -Infinity;
        let maxY = -Infinity;
        for (const l of this.mockDoc.layers) {
          if (!l.visible || l.operation === 'Ignore') continue;
          for (const p of l.paths) {
            for (const pt of p.points) {
              if (pt.x < minX) minX = pt.x;
              if (pt.y < minY) minY = pt.y;
              if (pt.x > maxX) maxX = pt.x;
              if (pt.y > maxY) maxY = pt.y;
            }
          }
        }
        if (!Number.isFinite(minX)) {
          throw new Error('Não existem linhas de corte activas para pré-visualizar com o laser.');
        }
        if (this.mockSimTimer !== null) window.clearInterval(this.mockSimTimer);
        const x0 = Math.max(0, Math.min(this.mockActiveProfile.tableWidthMm, this.mockState.workOriginX + minX));
        const y0 = Math.max(0, Math.min(this.mockActiveProfile.tableHeightMm, this.mockState.workOriginY + minY));
        const x1 = Math.max(0, Math.min(this.mockActiveProfile.tableWidthMm, this.mockState.workOriginX + maxX));
        const y1 = Math.max(0, Math.min(this.mockActiveProfile.tableHeightMm, this.mockState.workOriginY + maxY));
        const pts: [number, number][] = [];
        const corners: [number, number][] = [[x0, y0], [x1, y0], [x1, y1], [x0, y1], [x0, y0]];
        for (let c = 0; c < corners.length - 1; c++) {
          for (let s = 1; s <= 6; s++) {
            const t = s / 6;
            pts.push([
              corners[c][0] + (corners[c + 1][0] - corners[c][0]) * t,
              corners[c][1] + (corners[c + 1][1] - corners[c][1]) * t,
            ]);
          }
        }
        let step = 0;
        this.mockState.runState = 'Running';
        this.mockState.laserPreviewActive = true;
        this.mockState.io.eotOn = false;
        this.mockState.io.laserOn = true;
        this.mockState.io.spindleOn = false;
        this.mockState.z = 10;
        this.mockState.statusMessage = `Pré-visualização Laser (${Math.round(x1 - x0)} × ${Math.round(y1 - y0)} mm)...`;
        this.emitMock();
        this.mockSimTimer = window.setInterval(() => {
          if (step >= pts.length) {
            window.clearInterval(this.mockSimTimer!);
            this.mockSimTimer = null;
            this.mockState.runState = 'Idle';
            this.mockState.laserPreviewActive = false;
            this.mockState.io.laserOn = false;
            this.mockState.jobProgress = 0;
            this.mockState.statusMessage = 'Pré-visualização laser concluída';
            this.emitMock();
            return;
          }
          this.mockState.x = pts[step][0];
          this.mockState.y = pts[step][1];
          this.mockState.jobProgress = (step + 1) / pts.length;
          step++;
          this.emitMock();
        }, 45);
        return { started: true, minX, minY, maxX, maxY, widthMm: maxX - minX, heightMm: maxY - minY };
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
              : {
                  ...l,
                  speedMmPerSec: mat.cuttingSpeedMmPerSec,
                  materialThicknessMm: Math.max(0.2, mat.thicknessMm),
                  additionalDepthMm: mat.depthAddMm ?? 0,
                  depthMm: (l.cutThrough ?? true)
                    ? Math.max(0.2, mat.thicknessMm)
                    : Math.min(Math.max(0.1, l.depthMm), Math.max(0.2, mat.thicknessMm)),
                }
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
        }
        this.mockOrigDoc = JSON.parse(JSON.stringify(this.mockDoc));
        this.mockPreNestDoc = null;
        return { document: this.mockDoc, plan: buildMockCutPlan(this.mockDoc) };
      }
      case 'document.nest': {
        if (!this.mockPreNestDoc) {
          this.mockPreNestDoc = JSON.parse(JSON.stringify(this.mockDoc));
        }
        const sheetW = Math.max(50, Number(params.sheetWidthMm ?? this.mockActiveProfile.tableWidthMm));
        const sheetH = Math.max(50, Number(params.sheetHeightMm ?? this.mockActiveProfile.tableHeightMm));
        const spacing = Math.max(0, Number(params.partSpacingMm ?? 5));
        const margin = Math.max(0, Number(params.sheetMarginMm ?? 10));
        const autoFill = params.autoFill !== false;
        const copies = Math.max(1, Number(params.copies ?? 1));

        let minX = Infinity, minY = Infinity, maxX = -Infinity, maxY = -Infinity;
        this.mockPreNestDoc!.layers.forEach((l) =>
          l.paths.forEach((p) =>
            p.points.forEach((pt) => {
              minX = Math.min(minX, pt.x);
              minY = Math.min(minY, pt.y);
              maxX = Math.max(maxX, pt.x);
              maxY = Math.max(maxY, pt.y);
            })
          )
        );
        const pw = Math.max(10, isFinite(maxX - minX) ? maxX - minX : 100);
        const ph = Math.max(10, isFinite(maxY - minY) ? maxY - minY : 100);
        const usableW = Math.max(10, sheetW - 2 * margin);
        const usableH = Math.max(10, sheetH - 2 * margin);
        const cols = Math.max(1, Math.floor((usableW + spacing) / (pw + spacing)));
        const rows = Math.max(1, Math.floor((usableH + spacing) / (ph + spacing)));
        const maxFit = cols * rows;
        const placedCount = autoFill ? Math.min(maxFit, 400) : Math.min(copies, maxFit);

        const base = JSON.parse(JSON.stringify(this.mockPreNestDoc)) as VectorDocument;
        const outDoc: VectorDocument = {
          ...base,
          layers: base.layers.map((l) => ({ ...l, paths: [] })),
        };
        for (let i = 0; i < placedCount; i++) {
          const c = i % cols;
          const r = Math.floor(i / cols);
          const ox = margin + c * (pw + spacing) - (isFinite(minX) ? minX : 0);
          const oy = margin + r * (ph + spacing) - (isFinite(minY) ? minY : 0);
          base.layers.forEach((srcLayer, li) => {
            srcLayer.paths.forEach((sp) => {
              outDoc.layers[li].paths.push({
                isClosed: sp.isClosed,
                points: sp.points.map((pt) => ({ x: pt.x + ox, y: pt.y + oy })),
              });
            });
          });
        }
        this.mockDoc = outDoc;
        this.mockOrigDoc = JSON.parse(JSON.stringify(outDoc));
        const usedCols = Math.min(cols, placedCount);
        const usedRows = Math.ceil(placedCount / cols);
        const usedW = Math.min(sheetW, 2 * margin + usedCols * pw + Math.max(0, usedCols - 1) * spacing);
        const usedH = Math.min(sheetH, 2 * margin + usedRows * ph + Math.max(0, usedRows - 1) * spacing);
        const area = placedCount * pw * ph;
        const summary: NestingSummaryDto = {
          distinctPartsDetected: 1,
          requestedCount: autoFill ? placedCount : copies,
          placedCount,
          unplacedCount: autoFill ? 0 : Math.max(0, copies - placedCount),
          sheetWidthMm: sheetW,
          sheetHeightMm: sheetH,
          usedWidthMm: usedW,
          usedHeightMm: usedH,
          partAreaMm2: area,
          utilizationPercent: Number(((area / (sheetW * sheetH)) * 100).toFixed(1)),
          usedAreaUtilizationPercent: Number(((area / Math.max(1, usedW * usedH)) * 100).toFixed(1)),
        };
        return { document: this.mockDoc, plan: buildMockCutPlan(this.mockDoc), summary, canUndoNest: true };
      }
      case 'document.undoNest': {
        if (this.mockPreNestDoc) {
          this.mockDoc = JSON.parse(JSON.stringify(this.mockPreNestDoc));
          this.mockOrigDoc = JSON.parse(JSON.stringify(this.mockDoc));
          this.mockPreNestDoc = null;
        }
        return { document: this.mockDoc, plan: buildMockCutPlan(this.mockDoc), canUndoNest: false };
      }
      case 'ccd.connect':
        if (params.hardware) throw new Error('MvCameraControl.dll não encontrada neste PC.');
        return { isHardware: false, isConnected: true, statusMessage: 'Simulador CCD ligado', parameters: this.mockCamParams, mvAvailable: false };
      case 'ccd.setParams':
        this.mockCamParams = { ...this.mockCamParams, ...(params as Partial<CameraParametersDto>) };
        return this.mockCamParams;
      case 'ccd.captureFrame':
        return this.buildMockFrame();
      case 'ccd.generateMarks':
        return { document: this.mockDoc };
      case 'ccd.scanAndAlign': {
        this.mockDoc = JSON.parse(JSON.stringify(this.mockOrigDoc));
        this.mockDoc.layers.forEach((l) =>
          l.paths.forEach((p) => (p.points = p.points.map((pt) => ({ x: pt.x + 1.8, y: pt.y - 1.2 }))))
        );
        this.mockDoc.registrationMarks = this.mockDoc.registrationMarks.map((m) => ({ ...m, detected: true }));
        this.mockAlignmentDone = true;
        const alignment: AlignmentResultDto = {
          success: true,
          rotationDeg: 0.0,
          scaleX: 1.0,
          scaleY: 1.0,
          translationXMm: 1.8,
          translationYMm: -1.2,
          maxResidualMm: 0.01,
          rmsErrorMm: 0.005,
          marksUsed: this.mockDoc.registrationMarks.length,
          message: 'Alinhamento concluído (4 marcas · erro máx. 0.010 mm)',
        };
        return { document: this.mockDoc, plan: buildMockCutPlan(this.mockDoc), alignment };
      }
      case 'ccd.resetAlignment':
        this.mockAlignmentDone = false;
        this.mockDoc = JSON.parse(JSON.stringify(this.mockOrigDoc));
        return { document: this.mockDoc, plan: buildMockCutPlan(this.mockDoc), alignment: null };
      case 'commissioning.get':
        return this.buildMockCommissioning();
      case 'commissioning.setStep': {
        const pid = this.mockActiveProfile.id;
        const stepId = String(params.stepId || '');
        const status = (String(params.status || 'Pending') as CommissioningStepStatus);
        const note = String(params.note || '');
        if (!this.mockCommissioningStatus[pid]) this.mockCommissioningStatus[pid] = {};
        this.mockCommissioningStatus[pid][stepId] = {
          status,
          operatorNote: note,
          verifiedAtUtc: status === 'Pending' ? null : new Date().toISOString(),
        };
        return this.buildMockCommissioning();
      }
      case 'commissioning.pickMvDll': {
        return {
          cancelled: false,
          mvAvailable: true,
          path: 'C:\\Program Files (x86)\\Common Files\\MVS\\Runtime\\Win64_x64\\MvCameraControl.dll',
          message: 'Modo demo web: MvCameraControl.dll (Simulada) configurada.',
          snapshot: this.buildMockCommissioning(),
        };
      }
      case 'commissioning.runStep': {
        const pid = this.mockActiveProfile.id;
        const stepId = String(params.stepId || '');
        if (!this.mockCommissioningStatus[pid]) this.mockCommissioningStatus[pid] = {};
        if (params.bypassSimulation === true) {
          this.mockCommissioningStatus[pid][stepId] = {
            status: 'Passed',
            operatorNote: '[Simulação] Ultrapassado em modo simulação (sem placa/DLL física).',
            verifiedAtUtc: new Date().toISOString(),
          };
          return {
            stepId,
            passed: true,
            status: 'Passed',
            message: 'Passo ultrapassado em Modo Simulação e bloqueado.',
            checks: ['Modo Simulação activo', 'Passo ultrapassado em simulação'],
            snapshot: this.buildMockCommissioning(),
            state: this.cloneMockState(),
          };
        }
        if (stepId === 'env_dlls') {
          this.mockCommissioningStatus[pid][stepId] = {
            status: 'Passed',
            operatorNote: 'Modo demo web: bibliotecas nativas x64 simuladas.',
            verifiedAtUtc: new Date().toISOString(),
          };
          return {
            stepId,
            passed: true,
            status: 'Passed',
            message: 'Modo demo web: verificação simulada OK.',
            checks: ['Arquitectura x64 (Demo)', 'gts.dll (Simulada)', 'MvCameraControl.dll (Simulada)'],
            snapshot: this.buildMockCommissioning(),
            state: this.cloneMockState(),
            gtsAvailable: true,
            mvAvailable: true,
          };
        }
        if (stepId === 'io_outputs') {
          this.mockState.monitorOnly = false;
          this.mockState.servoEnabled = false;
          this.emitMock();
          return {
            stepId,
            passed: false,
            status: 'Pending',
            message: 'Saídas I/O desbloqueadas (Servos continuam DESLIGADOS).',
            checks: ['Modo Só Leitura desactivado', 'Servos DESLIGADOS'],
            snapshot: this.buildMockCommissioning(),
            state: this.cloneMockState(),
          };
        }
        if (stepId === 'gts_readonly') {
          this.mockState.monitorOnly = true;
          this.mockState.servoEnabled = false;
          this.mockCommissioningStatus[pid][stepId] = {
            status: 'Failed',
            operatorNote: 'Placa GTS física indisponível no modo web.',
            verifiedAtUtc: new Date().toISOString(),
          };
          return {
            stepId,
            passed: false,
            status: 'Failed',
            message: 'Sem placa física GTS no browser. Use o executável Windows na máquina.',
            checks: ['Ligação GTS Hardware requer BladeFlow.App.exe'],
            snapshot: this.buildMockCommissioning(),
            state: this.cloneMockState(),
          };
        }
        if (stepId === 'servos_jog_10') {
          this.mockState.monitorOnly = false;
          this.mockState.speedLimitPercent = 10;
          this.mockState.servoEnabled = true;
          this.emitMock();
          return {
            stepId,
            passed: false,
            status: 'Pending',
            message: 'Servos simulados activos a 10%.',
            checks: ['Só Leitura desactivado', 'Limite velocidade 10%', 'Servos ON'],
            snapshot: this.buildMockCommissioning(),
            state: this.cloneMockState(),
          };
        }
        if (stepId === 'dry_run_air') {
          this.mockJobOptions.dryRun = true;
          this.mockState.dryRunActive = true;
          this.emitMock();
          return {
            stepId,
            passed: false,
            status: 'Pending',
            message: 'Corte no Ar iniciado (+10 mm).',
            checks: ['DryRun=+10 mm activo', 'Fresa OFF'],
            snapshot: this.buildMockCommissioning(),
            state: this.cloneMockState(),
            jobOptions: this.mockJobOptions,
          };
        }
        return {
          stepId,
          passed: true,
          status: 'Passed',
          message: 'Passo executado em modo demo.',
          checks: ['OK'],
          snapshot: this.buildMockCommissioning(),
          state: this.cloneMockState(),
        };
      }
      case 'commissioning.completeForSimulation': {
        const pid = this.mockActiveProfile.id;
        if (!this.mockCommissioningStatus[pid]) this.mockCommissioningStatus[pid] = {};
        const defs = [
          'env_dlls',
          'gts_readonly',
          'safety_inputs',
          'io_outputs',
          'servos_jog_10',
          'homing_aki',
          'dry_run_air',
          'ccd_alignment',
        ];
        for (const id of defs) {
          if (this.mockCommissioningStatus[pid][id]?.status !== 'Passed') {
            this.mockCommissioningStatus[pid][id] = {
              status: 'Passed',
              operatorNote:
                '[Simulação] Ultrapassado em modo simulação — validar fisicamente na máquina real antes de cortar.',
              verifiedAtUtc: new Date().toISOString(),
            };
          }
        }
        return this.buildMockCommissioning();
      }
      case 'commissioning.reset':
        this.mockCommissioningStatus[this.mockActiveProfile.id] = {};
        return this.buildMockCommissioning();
      case 'diagnostics.export': {
        const snap = this.buildMockCommissioning();
        return {
          saved: true,
          path: `BladeFlow_Diagnostico_${snap.profileId}.md`,
          jsonPath: `BladeFlow_Diagnostico_${snap.profileId}.json`,
          summary: `Relatório simulado (${snap.completedCount}/${snap.totalCount} passos validados). Execute no .exe para gravar em disco.`,
        };
      }
      case 'update.check': {
        const mockCheck: UpdateCheckResultDto = {
          updateAvailable: false,
          currentVersion: '0.6.0',
          latestVersion: '0.6.0',
          releaseTitle: 'BladeFlow CNC v0.6.0',
          releaseNotes: 'A aplicação encontra-se na versão mais recente.',
          releaseUrl: 'https://github.com/Xlhoube/BladeFlow-CNC/releases',
          assetSizeBytes: 0,
          skippedByUser: false,
          offlineOrError: false,
          statusMessage: 'A aplicação está actualizada (v0.6.0).',
        };
        return mockCheck;
      }
      case 'update.skip':
        return { skipped: true, version: String(params.version || '') };
      case 'update.install': {
        const res: UpdateInstallResultDto = {
          started: false,
          message: 'Actualização automática disponível apenas na aplicação desktop (.exe).',
        };
        return res;
      }
      case 'update.openReleasePage':
        return true;
      case 'spindle.configure':
        this.mockSpindleConfig = { ...this.mockSpindleConfig, ...(params as Partial<SpindleConfig>) };
        return this.mockSpindleConfig;
      case 'job.setOptions':
        this.mockJobOptions = { ...this.mockJobOptions, ...(params as Partial<JobExecutionOptions>) };
        return { jobOptions: this.mockJobOptions, plan: buildMockCutPlan(this.mockDoc) };
      case 'motion.setServo':
        this.mockState.servoEnabled = Boolean(params.enabled);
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
      case 'motion.home': {
        if (this.mockState.monitorOnly) {
          this.mockState.statusMessage = 'Modo Só Leitura activo — desactive para movimentar';
          this.emitMock();
          return false;
        }
        const axes = String(params.axes || 'ALL').toUpperCase();
        if (axes === 'XY') {
          this.mockState.x = 0;
          this.mockState.y = 0;
          this.mockState.z = Math.max(this.mockState.z, 10);
          this.mockState.z2 = Math.max(this.mockState.z2 ?? 10, 10);
          this.mockState.z3 = Math.max(this.mockState.z3 ?? 10, 10);
          this.mockState.isHomed = true;
          this.mockState.statusMessage = 'Reset XY concluído (X:0, Y:0)';
        } else if (axes === 'Z') {
          this.mockState.z = 10;
          this.mockState.z2 = 10;
          this.mockState.z3 = 10;
          this.mockState.statusMessage = 'Reset Z concluído (Z1/Z2/Z3: 10.0)';
        } else if (axes === 'ZA') {
          this.mockState.z = 10;
          this.mockState.z2 = 10;
          this.mockState.z3 = 10;
          this.mockState.angleDeg = 0;
          this.mockState.angle2Deg = 0;
          this.mockState.angle3Deg = 0;
          this.mockState.statusMessage = 'Reset Z/A concluído (Z:10.0, A:0°)';
        } else {
          this.mockState.x = 0;
          this.mockState.y = 0;
          this.mockState.z = 10;
          this.mockState.z2 = 10;
          this.mockState.z3 = 10;
          this.mockState.angleDeg = 0;
          this.mockState.angle2Deg = 0;
          this.mockState.angle3Deg = 0;
          this.mockState.isHomed = true;
          this.mockState.statusMessage = 'Homing concluído (Origem máquina 0, 0)';
        }
        this.emitMock();
        return true;
      }
      case 'motion.jog': {
        if (this.mockState.monitorOnly) {
          this.mockState.statusMessage = 'Modo Só Leitura activo — desactive para movimentar';
          this.emitMock();
          return false;
        }
        const axis = String(params.axis || 'X').toUpperCase();
        const delta = Number(params.deltaMm || 0);
        const speed = Math.max(1, Math.min(500, Number(params.speedMmPerSec ?? 30)));
        if (axis === 'X') this.mockState.x = Math.max(0, Math.min(this.mockActiveProfile.tableWidthMm, this.mockState.x + delta));
        if (axis === 'Y') this.mockState.y = Math.max(0, Math.min(this.mockActiveProfile.tableHeightMm, this.mockState.y + delta));
        if (axis === 'Z' || axis === 'Z1') this.mockState.z = Math.max(-50, Math.min(80, this.mockState.z + delta));
        if (axis === 'Z2') this.mockState.z2 = Math.max(-50, Math.min(80, (this.mockState.z2 ?? 10) + delta));
        if (axis === 'Z3') this.mockState.z3 = Math.max(-50, Math.min(80, (this.mockState.z3 ?? 10) + delta));
        if (axis === 'A' || axis === 'A1') this.mockState.angleDeg = ((this.mockState.angleDeg + delta) % 360 + 360) % 360;
        if (axis === 'A2') this.mockState.angle2Deg = (((this.mockState.angle2Deg ?? 0) + delta) % 360 + 360) % 360;
        if (axis === 'A3') this.mockState.angle3Deg = (((this.mockState.angle3Deg ?? 0) + delta) % 360 + 360) % 360;
        const zInfo =
          axis === 'Z2'
            ? `Z2:${(this.mockState.z2 ?? 0).toFixed(1)}`
            : axis === 'Z3'
              ? `Z3:${(this.mockState.z3 ?? 0).toFixed(1)}`
              : `Z:${this.mockState.z.toFixed(1)}`;
        this.mockState.statusMessage = `Jog ${axis} (${Math.round(speed)} mm/s) → X:${this.mockState.x.toFixed(1)} Y:${this.mockState.y.toFixed(1)} ${zInfo}`;
        this.emitMock();
        return true;
      }
      case 'motion.setOrigin':
      case 'motion.setOriginAtLaser':
        this.mockState.workOriginX = this.mockState.x;
        this.mockState.workOriginY = this.mockState.y;
        this.mockState.statusMessage = `Origem definida no laser: X:${this.mockState.x.toFixed(1)} Y:${this.mockState.y.toFixed(1)}`;
        this.emitMock();
        return true;
      case 'motion.goToOrigin':
        this.mockState.x = this.mockState.workOriginX;
        this.mockState.y = this.mockState.workOriginY;
        this.mockState.z = Math.max(10, this.mockState.z);
        this.mockState.statusMessage = `Posicionado na origem (${this.mockState.x.toFixed(1)}, ${this.mockState.y.toFixed(1)})`;
        this.emitMock();
        return true;
      case 'motion.measureHeight': {
        const headIdx = typeof params.headIndex === 'number' ? params.headIndex : -1;
        if (headIdx >= 0) {
          const cutter = this.mockActiveProfile.cutters.find((c) => c.index === headIdx);
          if (!cutter || !toolSupportsAki(cutter.currentTool)) {
            throw new Error(
              `A sonda AKI não é compatível com '${getToolLabel(cutter?.currentTool ?? -1)}' (T${headIdx + 1}). O sensor AKI apenas pode ser usado em EOT, POT e Drag Knife.`
            );
          }
        } else {
          const anyCompat = this.mockActiveProfile.cutters.some((c) => toolSupportsAki(c.currentTool));
          if (!anyCompat) {
            throw new Error(
              'Nenhuma cabeça montada (T1–T3) possui ferramenta compatível com o sensor AKI (apenas EOT, POT e Drag Knife).'
            );
          }
        }
        this.mockState.calibratedToolZ = -2.5;
        this.emitMock();
        return true;
      }
      case 'motion.vacuum':
        if (params.zoneIndex !== undefined) this.mockState.io.vacuumZonesOn[Number(params.zoneIndex)] = Boolean(params.enabled);
        else {
          this.mockState.io.vacuumMasterOn = Boolean(params.enabled);
          if (params.enabled) this.mockState.io.blowbackOn = false;
        }
        this.emitMock();
        return true;
      case 'motion.blowback':
        this.mockState.io.blowbackOn = Boolean(params.enabled);
        if (params.enabled) this.mockState.io.vacuumMasterOn = false;
        this.mockState.statusMessage = params.enabled ? 'Sopro inverso (Blowback) ligado' : 'Sopro inverso desligado';
        this.emitMock();
        return true;
      case 'profile.updateSystemParams': {
        const quickOnly = Boolean(params.quickCreasingOnly);
        const quickAkiOnly = Boolean(params.quickAkiOnly);
        if (quickOnly) {
          this.mockActiveProfile = {
            ...this.mockActiveProfile,
            corrugationDirection: String(params.corrugationDirection || 'Y') === 'X' ? 'X' : 'Y',
            creasingHeightStepMm: Number(params.creasingHeightStepMm ?? this.mockActiveProfile.creasingHeightStepMm ?? 0),
          };
        } else if (quickAkiOnly) {
          this.mockActiveProfile = {
            ...this.mockActiveProfile,
            autoToolHeightX: Number(params.autoToolHeightX ?? this.mockActiveProfile.autoToolHeightX ?? 0),
            autoToolHeightY: Number(params.autoToolHeightY ?? this.mockActiveProfile.autoToolHeightY ?? 0),
          };
        } else {
          this.mockActiveProfile = {
            ...this.mockActiveProfile,
            autoToolHeightX: Number(params.autoToolHeightX ?? this.mockActiveProfile.autoToolHeightX),
            autoToolHeightY: Number(params.autoToolHeightY ?? this.mockActiveProfile.autoToolHeightY),
            largeAngleDeg: Number(params.largeAngleDeg ?? this.mockActiveProfile.largeAngleDeg),
            publicAcc: Number(params.publicAcc ?? this.mockActiveProfile.publicAcc ?? 2),
            creasingHeightStepMm: Number(params.creasingHeightStepMm ?? this.mockActiveProfile.creasingHeightStepMm ?? 0),
            corrugationDirection: String(params.corrugationDirection || 'Y') === 'X' ? 'X' : 'Y',
            vCutSideCompensationMm: Number(params.vCutSideCompensationMm ?? this.mockActiveProfile.vCutSideCompensationMm ?? 0),
            axes: Array.isArray(params.axes) ? (params.axes as MachineProfile['axes']) : this.mockActiveProfile.axes,
            ports: params.ports ? (params.ports as MachineProfile['ports']) : this.mockActiveProfile.ports,
          };
        }
        this.syncMockProfileAndDoc();
        return {
          profiles: this.mockProfiles,
          activeProfile: this.mockActiveProfile,
          plan: buildMockCutPlan(this.mockDoc),
          state: this.cloneMockState(),
        };
      }
      case 'calibration.saveToolHeight': {
        const hIdx = Number(params.headIndex ?? 0);
        this.mockActiveProfile = {
          ...this.mockActiveProfile,
          cutters: this.mockActiveProfile.cutters.map((c) =>
            c.index === hIdx
              ? { ...c, maximalDepth: Number(params.maximalDepth ?? c.maximalDepth), autoHeightComp: Number(params.autoHeightComp ?? c.autoHeightComp ?? 0) }
              : c
          ),
        };
        this.syncMockProfileAndDoc();
        return { activeProfile: this.mockActiveProfile };
      }
      case 'calibration.saveAAxisHomeOffset': {
        const axIdx = Number(params.axisIndex ?? 3);
        this.mockActiveProfile = {
          ...this.mockActiveProfile,
          axes: this.mockActiveProfile.axes.map((a) =>
            a.index === axIdx ? { ...a, homeOffset: Number(params.homeOffset ?? a.homeOffset ?? 0) } : a
          ),
        };
        this.syncMockProfileAndDoc();
        return { activeProfile: this.mockActiveProfile };
      }
      case 'calibration.saveCameraOffset': {
        this.mockActiveProfile = {
          ...this.mockActiveProfile,
          camera: {
            ...this.mockActiveProfile.camera,
            offsetToLightX: Number(params.offsetToLightX ?? 0),
            offsetToLightY: Number(params.offsetToLightY ?? 0),
          },
        };
        if (Number(params.mmPerPixel ?? 0) > 1e-5) {
          this.mockCamParams.mmPerPixel = Number(params.mmPerPixel);
        }
        this.syncMockProfileAndDoc();
        return { activeProfile: this.mockActiveProfile };
      }
      case 'calibration.saveCutterOffset': {
        const hIdx = Number(params.headIndex ?? 0);
        this.mockActiveProfile = {
          ...this.mockActiveProfile,
          cutters: this.mockActiveProfile.cutters.map((c) =>
            c.index === hIdx
              ? { ...c, offsetToLightX: Number(params.offsetToLightX ?? 0), offsetToLightY: Number(params.offsetToLightY ?? 0) }
              : c
          ),
        };
        this.syncMockProfileAndDoc();
        return { activeProfile: this.mockActiveProfile };
      }
      case 'calibration.saveVCut': {
        const hIdx = Number(params.headIndex ?? 2);
        this.mockActiveProfile = {
          ...this.mockActiveProfile,
          vCutSideCompensationMm: Number(params.vCutSideCompensationMm ?? 0),
          cutters: this.mockActiveProfile.cutters.map((c) =>
            c.index === hIdx
              ? {
                  ...c,
                  inclinedAngle: Number(params.inclinedAngle ?? c.inclinedAngle ?? 45),
                  eccentricX: Number(params.eccentricX ?? c.eccentricX ?? 0),
                  eccentricY: Number(params.eccentricY ?? c.eccentricY ?? 0),
                }
              : c
          ),
        };
        this.syncMockProfileAndDoc();
        return { activeProfile: this.mockActiveProfile };
      }
      case 'calibration.markCompleted':
        return { calibrationCompleted: true };
      case 'calibration.cutTestCircle':
        return { started: true, centerX: this.mockState.x, centerY: this.mockState.y, diameterMm: Number(params.diameterMm ?? 6) };
      case 'calibration.generateVCutTest': {
        const ox = this.mockState.x > 10 ? this.mockState.x : 100;
        const oy = this.mockState.y > 10 ? this.mockState.y : 100;
        const len = Number(params.lengthMm ?? 80);
        const gap = Number(params.spacingMm ?? 6);
        this.mockDoc = {
          fileName: 'vcut_eccentricity_test.dxf',
          format: 'CALIBRATION',
          registrationMarks: [],
          layers: [
            {
              id: 'vcut-test',
              name: 'VCUT_TEST',
              colorHex: getToolColor(this.mockActiveProfile.toolColors, 13),
              operation: 'OscillatingKnife',
              toolCode: 13,
              headIndex: Number(params.headIndex ?? 2),
              speedMmPerSec: 10,
              depthMm: 3,
              materialThicknessMm: 3,
              cutThrough: true,
              additionalDepthMm: 0,
              safetyHeightMm: 6,
              passes: 1,
              overcutMm: 0,
              visible: true,
              order: 0,
              paths: [
                { isClosed: false, points: [{ x: ox, y: oy }, { x: ox + len, y: oy }] },
                { isClosed: false, points: [{ x: ox + len, y: oy + gap }, { x: ox, y: oy + gap }] },
              ],
            },
          ],
        };
        return { document: this.mockDoc, plan: buildMockCutPlan(this.mockDoc) };
      }
      case 'heightMap.configure': {
        if (typeof params.hasHeightMapSensor === 'boolean') {
          this.mockActiveProfile = {
            ...this.mockActiveProfile,
            features: {
              ...this.mockActiveProfile.features,
              hasHeightMapSensor: params.hasHeightMapSensor,
            },
          };
        }
        const isLocal = Boolean(params.isLocal);
        const prevGrid: HeightMapDto = (isLocal ? this.mockActiveProfile.localHeightMap : this.mockActiveProfile.heightMap) ?? {
          startX: 0,
          startY: 0,
          countX: isLocal ? 5 : 10,
          countY: isLocal ? 5 : 10,
          sizeX: isLocal ? 500 : this.mockActiveProfile.tableWidthMm,
          sizeY: isLocal ? 500 : this.mockActiveProfile.tableHeightMm,
          enabled: false,
          displayOnBed: false,
          useTemporaryLocalMap: isLocal,
          measureMode: 1,
          sensorPort: 15,
          referenceZ: 0,
          stats: { hasData: false, minZ: 0, maxZ: 0, meanZ: 0, referenceZ: 0, rangeMm: 0, measuredCount: 0 },
          zGrid: [],
        };
        const cx = Math.max(2, Math.min(50, Number(params.countX ?? prevGrid.countX)));
        const cy = Math.max(2, Math.min(50, Number(params.countY ?? prevGrid.countY)));
        const sizeChanged = cx !== prevGrid.countX || cy !== prevGrid.countY;
        const enabled = typeof params.enabled === 'boolean' ? params.enabled : prevGrid.enabled;
        const nextGrid: HeightMapDto = {
          ...prevGrid,
          startX: Number(params.startX ?? prevGrid.startX),
          startY: Number(params.startY ?? prevGrid.startY),
          sizeX: Number(params.sizeX ?? prevGrid.sizeX),
          sizeY: Number(params.sizeY ?? prevGrid.sizeY),
          countX: cx,
          countY: cy,
          measureMode: Number(params.measureMode ?? prevGrid.measureMode),
          sensorPort: Number(params.sensorPort ?? prevGrid.sensorPort),
          displayOnBed: typeof params.displayOnBed === 'boolean' ? params.displayOnBed : prevGrid.displayOnBed,
          useTemporaryLocalMap:
            typeof params.useTemporaryLocalMap === 'boolean' ? params.useTemporaryLocalMap : prevGrid.useTemporaryLocalMap,
          enabled,
          zGrid: sizeChanged ? Array.from({ length: cx }, () => Array(cy).fill(0)) : prevGrid.zGrid,
          stats: sizeChanged
            ? { hasData: false, minZ: 0, maxZ: 0, meanZ: 0, referenceZ: 0, rangeMm: 0, measuredCount: 0 }
            : prevGrid.stats,
        };
        this.mockActiveProfile = {
          ...this.mockActiveProfile,
          heightMap: isLocal
            ? this.mockActiveProfile.heightMap
              ? { ...this.mockActiveProfile.heightMap, useTemporaryLocalMap: nextGrid.useTemporaryLocalMap }
              : this.mockActiveProfile.heightMap
            : nextGrid,
          localHeightMap: isLocal ? nextGrid : this.mockActiveProfile.localHeightMap,
        };
        if (typeof params.enabled === 'boolean') {
          this.mockJobOptions.applyHeightMap = enabled && Boolean(this.mockActiveProfile.features.hasHeightMapSensor);
        }
        this.syncMockProfileAndDoc();
        return {
          profiles: this.mockProfiles,
          activeProfile: this.mockActiveProfile,
          plan: buildMockCutPlan(this.mockDoc),
          jobOptions: this.mockJobOptions,
        };
      }
      case 'heightMap.scan': {
        const isLocal = Boolean(params.isLocal);
        const cx = Math.max(2, Math.min(50, Number(params.countX ?? (isLocal ? 5 : 10))));
        const cy = Math.max(2, Math.min(50, Number(params.countY ?? (isLocal ? 5 : 10))));
        const startX = Number(params.startX ?? 0);
        const startY = Number(params.startY ?? 0);
        const sizeX = Number(params.sizeX ?? this.mockActiveProfile.tableWidthMm);
        const sizeY = Number(params.sizeY ?? this.mockActiveProfile.tableHeightMm);
        const total = cx * cy;
        const zGrid: number[][] = Array.from({ length: cx }, () => Array(cy).fill(0));
        let minZ = Infinity;
        let maxZ = -Infinity;
        let sumZ = 0;
        let done = 0;
        for (let iy = 0; iy < cy; iy++) {
          for (let ix = 0; ix < cx; ix++) {
            const px = cx > 1 ? startX + (sizeX * ix) / (cx - 1) : startX;
            const py = cy > 1 ? startY + (sizeY * iy) / (cy - 1) : startY;
            const val = Number(
              (
                57.6 +
                0.22 * Math.sin(px / 420) * Math.cos(py / 380) +
                0.12 * (px / Math.max(1, this.mockActiveProfile.tableWidthMm) - 0.5) -
                0.08 * (py / Math.max(1, this.mockActiveProfile.tableHeightMm) - 0.5)
              ).toFixed(4)
            );
            zGrid[ix][iy] = val;
            minZ = Math.min(minZ, val);
            maxZ = Math.max(maxZ, val);
            sumZ += val;
            done++;
          }
        }
        const meanZ = sumZ / total;
        const scanned: HeightMapDto = {
          startX,
          startY,
          countX: cx,
          countY: cy,
          sizeX,
          sizeY,
          enabled: true,
          displayOnBed: true,
          useTemporaryLocalMap: isLocal,
          measureMode: Number(params.measureMode ?? 1),
          sensorPort: Number(params.sensorPort ?? 15),
          referenceZ: meanZ,
          stats: {
            hasData: true,
            minZ,
            maxZ,
            meanZ,
            referenceZ: meanZ,
            rangeMm: maxZ - minZ,
            measuredCount: total,
          },
          zGrid,
        };
        this.heightMapProgressListeners.forEach((cb) =>
          cb({
            active: false,
            isLocal,
            currentPoint: total,
            totalPoints: total,
            ix: cx - 1,
            iy: cy - 1,
            x: startX + sizeX,
            y: startY + sizeY,
            measuredZ: meanZ,
            minZ,
            maxZ,
            statusMessage: `Mapa concluído (${total} pts, desnível ${(maxZ - minZ).toFixed(2)} mm)`,
          })
        );
        this.mockActiveProfile = {
          ...this.mockActiveProfile,
          heightMap: isLocal
            ? this.mockActiveProfile.heightMap
              ? { ...this.mockActiveProfile.heightMap, useTemporaryLocalMap: true }
              : this.mockActiveProfile.heightMap
            : scanned,
          localHeightMap: isLocal ? scanned : this.mockActiveProfile.localHeightMap,
        };
        this.mockJobOptions.applyHeightMap = true;
        this.syncMockProfileAndDoc();
        return {
          completed: true,
          profiles: this.mockProfiles,
          activeProfile: this.mockActiveProfile,
          plan: buildMockCutPlan(this.mockDoc),
          jobOptions: this.mockJobOptions,
        };
      }
      case 'heightMap.cancelScan':
        return { cancelled: true };
      case 'heightMap.clear': {
        const isLocal = Boolean(params.isLocal);
        this.mockActiveProfile = {
          ...this.mockActiveProfile,
          heightMap: isLocal ? this.mockActiveProfile.heightMap : null,
          localHeightMap: isLocal ? null : this.mockActiveProfile.localHeightMap,
        };
        this.mockJobOptions.applyHeightMap = false;
        this.syncMockProfileAndDoc();
        return {
          profiles: this.mockProfiles,
          activeProfile: this.mockActiveProfile,
          plan: buildMockCutPlan(this.mockDoc),
          jobOptions: this.mockJobOptions,
        };
      }
      case 'motion.spindle':
        this.mockState.io.spindleOn = Boolean(params.enabled);
        this.mockState.io.spindleRpm = params.enabled ? Number(params.rpm || 24000) : 0;
        this.emitMock();
        return true;
      case 'motion.conveyor':
        this.mockState.conveyorPosMm += Number(params.distanceMm || 0);
        this.emitMock();
        return true;
      case 'motion.estop':
        if (this.mockSimTimer) window.clearInterval(this.mockSimTimer);
        this.mockState.runState = 'EmergencyStop';
        this.mockState.io.eStopActive = true;
        this.emitMock();
        return true;
      case 'motion.reset':
        this.mockState.io.eStopActive = false;
        this.mockState.runState = 'Idle';
        this.emitMock();
        return true;
      case 'motion.pause':
        this.mockPaused = true; this.mockState.runState = 'Paused'; this.emitMock(); return true;
      case 'motion.resume':
        this.mockPaused = false; this.mockState.runState = 'Running'; this.emitMock(); return true;
      case 'motion.stop':
        if (this.mockSimTimer) window.clearInterval(this.mockSimTimer);
        this.mockState.runState = 'Idle'; this.emitMock(); return true;
      case 'motion.startJob': {
        const dryRun = Boolean(params.dryRun);
        const plan = buildMockCutPlan(this.mockDoc);
        if (plan.segments.length === 0) return false;
        if (this.mockSimTimer) window.clearInterval(this.mockSimTimer);
        this.mockPaused = false;
        let idx = 0;
        this.mockState.runState = 'Running';
        this.mockState.dryRunActive = dryRun;
        this.mockState.totalSegments = plan.segments.length;
        this.emitMock();
        this.mockSimTimer = window.setInterval(() => {
          if (this.mockPaused) return;
          if (idx >= plan.segments.length) {
            window.clearInterval(this.mockSimTimer!);
            this.mockSimTimer = null;
            this.mockState.runState = 'Idle';
            this.mockState.jobProgress = 1;
            this.emitMock();
            return;
          }
          const seg = plan.segments[idx++];
          this.mockState.x = seg.x2; this.mockState.y = seg.y2; this.mockState.z = dryRun ? 10 : seg.z;
          this.mockState.angleDeg = seg.tangentialAngleDeg;
          this.mockState.jobProgress = idx / plan.segments.length;
          this.emitMock();
        }, 55);
        return true;
      }
      default:
        return null;
    }
  }
}

export const bridge = new NativeBridge();
