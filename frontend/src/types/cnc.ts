export type CutOperationType =
  | 'OscillatingKnife'
  | 'CreasingWheel'
  | 'KissCut'
  | 'Router'
  | 'Pen'
  | 'Ignore';

export interface AxisConfig {
  index: number;
  name: string;
  pulseStep: number;
  encodePulseStep?: number;
  backlash?: number;
  homeOffset?: number;
  maxTravel: number;
  minTravel: number;
  homingSpeed: number;
  machiningSpeed: number;
  dirFlag?: number;
  homeDir?: number;
  manualAcc: number;
  manualDec: number;
}

export interface CutterHeadConfig {
  index: number;
  currentTool: number;
  currentToolIndex?: number;
  colorHex?: string;
  rotationEnabled?: boolean;
  angleWithX?: number;
  upCompensation?: number;
  downCompensation?: number;
  cuttingSpeed: number;
  upSpeed?: number;
  downSpeed?: number;
  upDownFastSpeed?: number;
  cuttingAcc?: number;
  toolUpDownAcc?: number;
  maximalDepth: number;
  safeHeight?: number;
  inclinedAngle?: number;
  xyAirSpeed?: number;
  aAxisAirSpeed?: number;
  punchAtCenter?: boolean;
  eccentricX?: number;
  eccentricY?: number;
  waitTimeBeforeUpMs?: number;
  waitTimeAfterUpMs?: number;
  waitTimeBeforeDownMs?: number;
  waitTimeAfterDownMs?: number;
  autoHeightComp?: number;
  offsetToLightX: number;
  offsetToLightY: number;
  secondaryOffsetX?: number;
  secondaryOffsetY?: number;
  vCutRoundEnabled?: boolean;
  vCutRoundDepth?: number;
  depthAdd?: number;
  sequence: number;
  active: boolean;
}

export interface MaterialPreset {
  name: string;
  thicknessMm: number;
  cuttingSpeedMmPerSec: number;
  toolIndex: number;
  depthAddMm: number;
}

export interface CameraConfig {
  radiusPt0: number;
  threshold0: number;
  exposure: number;
  gain: number;
  frameRate: number;
  firstPointX?: number;
  firstPointY?: number;
  offsetToLightX?: number;
  offsetToLightY?: number;
  scaleA?: number;
  scaleB?: number;
}

export interface CatalogTableSizeDto {
  id: string;
  code: string;
  label: string;
  widthMm: number;
  heightMm: number;
  notes: string;
}

export interface CatalogFamilyDto {
  familyCode: string;
  displayName: string;
  modelType: 'X9_2516' | 'S2' | 'CZ' | 'Custom';
  subtitle: string;
  highlights: string;
  standardSizes: CatalogTableSizeDto[];
}

export interface NestingDefaultsDto {
  sheetMarginMm: number;
  partSpacingMm: number;
  partInPart: boolean;
  loadedFromFile: boolean;
}

export interface TpsScanCandidateDto {
  sourcePath: string;
  scanRootPath?: string | null;
  isFromZip: boolean;
  zipFilePath?: string | null;
  zipInnerDir?: string | null;
  suggestedName: string;
  modelFamily: string;
  modelType: 'X9_2516' | 'S2' | 'CZ' | 'Custom';
  tpsMachineTypeCode: number;
  tableWidthMm: number;
  tableHeightMm: number;
  originPosition: string;
  cutterMode: string;
  hasRouter: boolean;
  hasTape: boolean;
  hasHeightMapData: boolean;
  hasGtsConfig: boolean;
  hasExtMdlConfig: boolean;
  hasNestPar: boolean;
  fingerprint: string;
  bundleFingerprint: string;
  filesFound: string[];
  matchStatus: 'Identical' | 'SameModelDifferentConfig' | 'New';
  matchedProfileId?: string | null;
  matchedProfileName?: string | null;
  matchedSourceLabel?: string | null;
  differences: string[];
}

export interface TpsScanResultDto {
  cancelled: boolean;
  sourceLabel: string;
  candidates: TpsScanCandidateDto[];
}

export interface MachineProfile {
  id: string;
  name: string;
  modelType: 'X9_2516' | 'S2' | 'CZ' | 'Custom';
  modelFamily?: string;
  isCatalogPreset?: boolean;
  isAutoDetected?: boolean;
  isManagedLibraryProfile?: boolean;
  sourceFolderPath?: string;
  configFingerprint?: string;
  tpsMachineTypeCode?: number;
  nestingDefaults?: NestingDefaultsDto;
  tableWidthMm: number;
  tableHeightMm: number;
  vacuumZonesX?: number;
  vacuumZonesY?: number;
  vacuumZonesIsManualOverride?: boolean;
  originPosition: string;
  factoryOriginPosition?: string;
  originIsManualOverride?: boolean;
  cutterMode: string;
  autoToolHeightX: number;
  autoToolHeightY: number;
  largeAngleDeg: number;
  publicAcc?: number;
  creasingHeightStepMm?: number;
  corrugationDirection?: 'X' | 'Y' | string;
  vCutSideCompensationMm?: number;
  features: {
    airDivision: boolean;
    router: boolean;
    tapeFunction: boolean;
    gcodeFunction: boolean;
    cameraEnabled: boolean;
    hasHeightMapSensor?: boolean;
  };
  axes: AxisConfig[];
  cutters: CutterHeadConfig[];
  toolColors?: Record<string, string>;
  ports: {
    stopPort: number;
    pausePort?: number;
    collisionAvoidancePort: number;
    vacuumPumpPort: number;
    dualVacuumPumpPort?: number;
    spindlePort: number;
    penPort: number;
    tapeCutPort: number;
    autoHeightPort?: number;
    vCutPort?: number;
    eotPort?: number;
    laserPort?: number;
    blowbackPort?: number;
    dustCoverPort?: number;
    dustVacuumPort?: number;
    potPort?: number;
    useExtendIo?: boolean;
    vacuumZonesUseExtIo?: boolean;
    vacuumExtModuleIndex?: number;
    vacuumZonePorts: number[];
  };
  materials: MaterialPreset[];
  camera: CameraConfig;
  heightMapSummary?: {
    enabled: boolean;
    countX: number;
    countY: number;
    sizeX: number;
    sizeY: number;
  };
  heightMap?: HeightMapDto | null;
  localHeightMap?: HeightMapDto | null;
}

export interface HeightMapStatsDto {
  hasData: boolean;
  minZ: number;
  maxZ: number;
  meanZ: number;
  referenceZ: number;
  rangeMm: number;
  measuredCount: number;
}

export interface HeightMapDto {
  startX: number;
  startY: number;
  countX: number;
  countY: number;
  sizeX: number;
  sizeY: number;
  enabled: boolean;
  displayOnBed: boolean;
  useTemporaryLocalMap: boolean;
  measureMode: number;
  sensorPort: number;
  referenceZ: number;
  stats: HeightMapStatsDto;
  zGrid: number[][];
}

export interface HeightMapScanProgressDto {
  active: boolean;
  isLocal: boolean;
  currentPoint: number;
  totalPoints: number;
  ix: number;
  iy: number;
  x: number;
  y: number;
  measuredZ: number;
  minZ: number;
  maxZ: number;
  statusMessage: string;
}

export interface Point2D {
  x: number;
  y: number;
}

export interface VectorPath {
  points: Point2D[];
  isClosed: boolean;
}

export type CutOffsetMode = 'Middle' | 'Outer' | 'Inner' | 'Automatic';

export interface VectorLayer {
  id: string;
  name: string;
  colorHex: string;
  operation: CutOperationType;
  toolCode?: number;
  headIndex: number;
  speedMmPerSec: number;
  depthMm: number;
  materialThicknessMm?: number;
  cutThrough?: boolean;
  additionalDepthMm?: number;
  safetyHeightMm?: number;
  passes: number;
  stepDepthMm?: number;
  lastPassEnabled?: boolean;
  lastPassDepthMm?: number;
  overcutMm: number;
  reverseDirection?: boolean;
  offsetMode?: CutOffsetMode;
  toolDiameterMm?: number;
  visible: boolean;
  order: number;
  paths: VectorPath[];
}

export interface RegistrationMark {
  id: string;
  x: number;
  y: number;
  radiusMm: number;
  detected: boolean;
  measuredX?: number;
  measuredY?: number;
}

export interface VectorDocument {
  fileName: string;
  format: string;
  layers: VectorLayer[];
  registrationMarks: RegistrationMark[];
}

export interface MotionSegment {
  type: 'Rapid' | 'Cut' | 'ToolDown' | 'ToolUp' | 'SpindleOn' | 'SpindleOff' | 'ConveyorFeed';
  x1: number;
  y1: number;
  x2: number;
  y2: number;
  z: number;
  tangentialAngleDeg: number;
  speedMmPerSec: number;
  layerId: string;
  operation: CutOperationType;
  passIndex: number;
}

export interface CutPlan {
  segments: MotionSegment[];
  totalCutLengthMm: number;
  totalRapidLengthMm: number;
  estimatedDurationSec: number;
  segmentCount: number;
}

export interface JobExecutionOptions {
  dryRun: boolean;
  applyHeightMap: boolean;
  repeatCount: number;
  conveyorAdvanceMm: number;
}

export interface SpindleConfig {
  enabled: boolean;
  comPort: string;
  baudRate: number;
  slaveAddress: number;
  maxRpm: number;
}

export interface CameraParametersDto {
  exposure: number;
  gain: number;
  threshold: number;
  mmPerPixel: number;
  expectedMarkRadiusMm: number;
}

export interface DetectedMarkDto {
  found: boolean;
  centerX: number;
  centerY: number;
  radiusPx: number;
  offsetXPx: number;
  offsetYPx: number;
  offsetXMm: number;
  offsetYMm: number;
  circularity: number;
  confidence: number;
}

export interface CameraFrameDto {
  width: number;
  height: number;
  grayBase64: string;
  detectedMark: DetectedMarkDto;
  isHardware: boolean;
  statusMessage: string;
  mvAvailable: boolean;
  parameters: CameraParametersDto;
}

export interface AlignmentResultDto {
  success: boolean;
  rotationDeg: number;
  scaleX: number;
  scaleY: number;
  translationXMm: number;
  translationYMm: number;
  maxResidualMm: number;
  rmsErrorMm: number;
  marksUsed: number;
  message: string;
}

export interface ControllerState {
  mode: 'Simulation' | 'GtsHardware';
  runState: 'Disconnected' | 'Idle' | 'Homing' | 'Running' | 'Paused' | 'EmergencyStop' | 'Alarm';
  isHomed: boolean;
  servoEnabled: boolean;
  monitorOnly: boolean;
  speedLimitPercent: number;
  eStopActiveLow: boolean;
  outputsActiveLow: boolean;
  gtsDllPath?: string | null;
  calibratedToolZ: number;
  dryRunActive: boolean;
  laserPreviewActive?: boolean;
  x: number;
  y: number;
  z: number;
  z2?: number;
  z3?: number;
  angleDeg: number;
  angle2Deg?: number;
  angle3Deg?: number;
  conveyorPosMm: number;
  workOriginX: number;
  workOriginY: number;
  activeSegmentIndex: number;
  totalSegments: number;
  jobProgress: number;
  statusMessage: string;
  io: {
    eStopActive: boolean;
    collisionTriggered: boolean;
    vacuumMasterOn: boolean;
    vacuumZonesOn: boolean[];
    spindleOn: boolean;
    spindleRpm: number;
    conveyorMoving: boolean;
    penDown: boolean;
    eotOn?: boolean;
    laserOn?: boolean;
    blowbackOn?: boolean;
    extMdlOpened?: boolean;
    extMdlConfigFound?: boolean;
    extMdlActiveLow?: boolean;
    extMdlStatusDetail?: string | null;
    rawDiMask: number;
    rawDoMask: number;
    limitPosMask: number;
    limitNegMask: number;
    homeMask: number;
    alarmMask: number;
    axisStatusMasks: number[];
  };
}

export type CommissioningStepStatus = 'Pending' | 'Passed' | 'Failed' | 'Skipped';

export interface CommissioningStepDto {
  id: string;
  order: number;
  title: string;
  description: string;
  safetyNote: string;
  status: CommissioningStepStatus;
  autoCheckPassed: boolean;
  autoCheckDetail: string;
  operatorNote: string;
  verifiedAtUtc?: string | null;
}

export interface CommissioningSnapshotDto {
  profileId: string;
  profileName: string;
  modelType: 'X9_2516' | 'S2' | 'CZ' | 'Custom';
  completedCount: number;
  totalCount: number;
  readyForProduction: boolean;
  steps: CommissioningStepDto[];
}

export interface CommissioningStepRunResultDto {
  stepId: string;
  passed: boolean;
  status: CommissioningStepStatus;
  message: string;
  checks: string[];
  snapshot: CommissioningSnapshotDto;
  state?: ControllerState;
  gtsAvailable?: boolean;
  mvAvailable?: boolean;
  jobOptions?: JobExecutionOptions;
  alignment?: AlignmentResultDto | null;
}

export interface DiagnosticExportResultDto {
  saved: boolean;
  path?: string | null;
  jsonPath?: string | null;
  summary: string;
}

export interface UpdateCheckResultDto {
  updateAvailable: boolean;
  currentVersion: string;
  latestVersion: string;
  releaseTitle: string;
  releaseNotes: string;
  releaseUrl: string;
  publishedAtUtc?: string | null;
  assetName?: string | null;
  downloadUrl?: string | null;
  assetSizeBytes: number;
  skippedByUser: boolean;
  offlineOrError: boolean;
  statusMessage: string;
}

export interface UpdateProgressDto {
  stage: 'downloading' | 'verifying' | 'ready' | 'applying' | 'error' | string;
  percent: number;
  message: string;
}

export interface UpdateInstallResultDto {
  started: boolean;
  message: string;
  stagingZipPath?: string | null;
  updaterScriptPath?: string | null;
}

export type NestingRotationMode = 'None' | 'Flip180' | 'Orthogonal90';
export type NestingGroupMode = 'AutoParts' | 'WholeDocument';

export interface NestingOptionsDto {
  sheetWidthMm: number;
  sheetHeightMm: number;
  partSpacingMm: number;
  sheetMarginMm: number;
  copies: number;
  autoFill: boolean;
  rotationMode: NestingRotationMode;
  groupMode: NestingGroupMode;
}

export interface NestingSummaryDto {
  distinctPartsDetected: number;
  requestedCount: number;
  placedCount: number;
  unplacedCount: number;
  sheetWidthMm: number;
  sheetHeightMm: number;
  usedWidthMm: number;
  usedHeightMm: number;
  partAreaMm2: number;
  utilizationPercent: number;
  usedAreaUtilizationPercent: number;
}
