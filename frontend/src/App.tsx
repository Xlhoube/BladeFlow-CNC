import React, { useEffect, useMemo, useRef, useState } from 'react';
import { AlertTriangle, Home } from 'lucide-react';
import { bridge } from './bridge/nativeBridge';
import { resolveKeyboardJog, type KeyboardJogTier } from './constants/jog';
import { buildLayerToolUpdate, type LayerToolTarget } from './constants/canvasHitTest';
import { TopBar } from './components/TopBar';
import { LeftToolbar } from './components/LeftToolbar';
import { BedCanvas } from './components/BedCanvas';
import { CameraPip } from './components/CameraPip';
import { RightPanel } from './components/RightPanel';
import { CommissioningModal } from './components/CommissioningModal';
import { UpdateModal } from './components/UpdateModal';
import { MachineLibraryModal } from './components/MachineLibraryModal';
import { WelcomeSetupScreen } from './components/WelcomeSetupScreen';
import { PasswordModal } from './components/PasswordModal';
import { ToolParamsModal } from './components/ToolParamsModal';
import { CalibrationModal, type CalibrationTab } from './components/CalibrationModal';
import { SystemParamsModal } from './components/SystemParamsModal';
import { NestingModal } from './components/NestingModal';
import type {
  AlignmentResultDto,
  AxisConfig,
  CameraFrameDto,
  CatalogFamilyDto,
  CommissioningSnapshotDto,
  CommissioningStepRunResultDto,
  CommissioningStepStatus,
  ControllerState,
  CutterHeadConfig,
  CutPlan,
  DiagnosticExportResultDto,
  HeightMapScanProgressDto,
  JobExecutionOptions,
  MachineProfile,
  NestingOptionsDto,
  NestingSummaryDto,
  SpindleConfig,
  TpsScanCandidateDto,
  TpsScanResultDto,
  UpdateCheckResultDto,
  UpdateInstallResultDto,
  UpdateProgressDto,
  VectorDocument,
  VectorLayer,
} from './types/cnc';

export const App: React.FC = () => {
  const [appVersion, setAppVersion] = useState<string>('0.7.37');
  const [appInitialized, setAppInitialized] = useState<boolean>(false);
  const [catalog, setCatalog] = useState<CatalogFamilyDto[]>([]);
  const [profiles, setProfiles] = useState<MachineProfile[]>([]);
  const [activeProfile, setActiveProfile] = useState<MachineProfile | null>(null);
  const [adminUnlocked, setAdminUnlocked] = useState<boolean>(false);
  const [pendingAuthAction, setPendingAuthAction] = useState<
    'machineLibrary' | 'technicianMode' | 'systemParams' | 'commissioning' | null
  >(null);
  const [technicianMode, setTechnicianMode] = useState<boolean>(false);
  const [productionReady, setProductionReady] = useState<boolean>(false);
  const [showMachineLibrary, setShowMachineLibrary] = useState<boolean>(false);
  const [doc, setDoc] = useState<VectorDocument>({
    fileName: 'Sem ficheiro',
    format: '',
    layers: [],
    registrationMarks: [],
  });
  const [plan, setPlan] = useState<CutPlan>({
    segments: [],
    totalCutLengthMm: 0,
    totalRapidLengthMm: 0,
    estimatedDurationSec: 0,
    segmentCount: 0,
  });
  const [state, setState] = useState<ControllerState | null>(null);
  const [gtsAvailable, setGtsAvailable] = useState(false);
  const [mvAvailable, setMvAvailable] = useState(false);
  const [alignment, setAlignment] = useState<AlignmentResultDto | null>(null);
  const [jobOptions, setJobOptions] = useState<JobExecutionOptions>({
    dryRun: false,
    applyHeightMap: false,
    repeatCount: 1,
    conveyorAdvanceMm: 0,
  });
  const [spindleConfig, setSpindleConfig] = useState<SpindleConfig>({
    enabled: false,
    comPort: 'COM3',
    baudRate: 9600,
    slaveAddress: 1,
    maxRpm: 60000,
  });

  const [showToolpath, setShowToolpath] = useState(true);
  const [showVacuumZones, setShowVacuumZones] = useState(true);
  const [showCameraPip, setShowCameraPip] = useState(false);
  const [showCommissioning, setShowCommissioning] = useState(false);
  const [mandatoryCommissioning, setMandatoryCommissioning] = useState(false);
  const [commissioning, setCommissioning] = useState<CommissioningSnapshotDto | null>(null);
  const [diagExportResult, setDiagExportResult] = useState<DiagnosticExportResultDto | null>(null);
  const [updateInfo, setUpdateInfo] = useState<UpdateCheckResultDto | null>(null);
  const [showUpdateModal, setShowUpdateModal] = useState(false);
  const [updateProgress, setUpdateProgress] = useState<UpdateProgressDto | null>(null);
  const [updateError, setUpdateError] = useState<string | null>(null);
  const [checkingUpdates, setCheckingUpdates] = useState(false);
  const [installingUpdate, setInstallingUpdate] = useState(false);
  const [fitSignal, setFitSignal] = useState(0);
  const [activeToolHead, setActiveToolHead] = useState<number>(0);
  const [editingToolIndex, setEditingToolIndex] = useState<number | null>(null);
  const [showCalibrationModal, setShowCalibrationModal] = useState(false);
  const [calibrationTab, setCalibrationTab] = useState<CalibrationTab>('height');
  const [calibrationWizardMode, setCalibrationWizardMode] = useState(false);
  const [pendingCalibrationWizard, setPendingCalibrationWizard] = useState(false);
  const [showSystemParamsModal, setShowSystemParamsModal] = useState(false);
  const jogInFlightRef = useRef(false);
  const [activeJogTier, setActiveJogTier] = useState<KeyboardJogTier | null>(null);
  const jogHudTimerRef = useRef<number | null>(null);
  const stateRef = useRef(state);
  stateRef.current = state;
  const activeProfileRef = useRef(activeProfile);
  activeProfileRef.current = activeProfile;
  const [heightMapProgress, setHeightMapProgress] = useState<HeightMapScanProgressDto | null>(null);
  const [selectedLayerIds, setSelectedLayerIds] = useState<string[]>([]);
  const [showNestingModal, setShowNestingModal] = useState(false);
  const [nestingSummary, setNestingSummary] = useState<NestingSummaryDto | null>(null);
  const [canUndoNest, setCanUndoNest] = useState(false);
  const [nestingSheet, setNestingSheet] = useState<{ widthMm: number; heightMm: number } | null>(null);

  useEffect(() => {
    setSelectedLayerIds((prev) => {
      if (prev.length === 0) return prev;
      const valid = prev.filter((id) => doc.layers.some((l) => l.id === id));
      return valid.length === prev.length ? prev : valid;
    });
  }, [doc.layers]);

  const documentBounds = useMemo(() => {
    let minX = Infinity;
    let minY = Infinity;
    let maxX = -Infinity;
    let maxY = -Infinity;
    for (const layer of doc.layers) {
      if (!layer.visible || layer.operation === 'Ignore') continue;
      for (const path of layer.paths) {
        for (const pt of path.points) {
          if (pt.x < minX) minX = pt.x;
          if (pt.y < minY) minY = pt.y;
          if (pt.x > maxX) maxX = pt.x;
          if (pt.y > maxY) maxY = pt.y;
        }
      }
    }
    if (!Number.isFinite(minX) || !Number.isFinite(minY)) return null;
    return { minX, minY, width: maxX - minX, height: maxY - minY };
  }, [doc]);

  const refreshCommissioning = async (): Promise<CommissioningSnapshotDto | null> => {
    const snap = await bridge.invoke<CommissioningSnapshotDto>('commissioning.get');
    if (snap) setCommissioning(snap);
    return snap ?? null;
  };

  const openMandatoryValidationIfNeeded = (snap: CommissioningSnapshotDto | null) => {
    setPendingCalibrationWizard(true);
    if (snap && !snap.readyForProduction) {
      setShowMachineLibrary(false);
      setDiagExportResult(null);
      setMandatoryCommissioning(true);
      setShowCommissioning(true);
      return;
    }

    setShowMachineLibrary(false);
    setCalibrationTab('height');
    setCalibrationWizardMode(true);
    setShowCalibrationModal(true);
    setPendingCalibrationWizard(false);
  };

  const checkForUpdates = async (manual: boolean) => {
    setCheckingUpdates(true);
    if (manual) setUpdateError(null);
    try {
      const res = await bridge.invoke<UpdateCheckResultDto>('update.check', { manual });
      if (res) {
        setUpdateInfo(res);
        if (manual || (res.updateAvailable && !res.skippedByUser)) {
          setShowUpdateModal(true);
        }
      }
    } catch (err) {
      if (manual) {
        setUpdateError(err instanceof Error ? err.message : 'Falha ao verificar actualizações.');
        setShowUpdateModal(true);
      }
    } finally {
      setCheckingUpdates(false);
    }
  };

  useEffect(() => {
    let unsub: (() => void) | undefined;
    let unsubUpd: (() => void) | undefined;
    let unsubHm: (() => void) | undefined;
    let autoCheckTimer: number | undefined;
    (async () => {
      const init = await bridge.invoke<{
        appVersion?: string;
        profiles: MachineProfile[];
        catalog?: CatalogFamilyDto[];
        activeProfileId: string;
        adminUnlocked?: boolean;
        technicianMode?: boolean;
        productionReady?: boolean;
        document: VectorDocument;
        plan: CutPlan;
        state: ControllerState;
        jobOptions?: JobExecutionOptions;
        spindleConfig?: SpindleConfig;
        gtsAvailable: boolean;
        mvAvailable?: boolean;
        commissioning?: CommissioningSnapshotDto;
      }>('app.init');

      if (init.appVersion) setAppVersion(init.appVersion);
      if (init.catalog) setCatalog(init.catalog);
      setAdminUnlocked(Boolean(init.adminUnlocked));
      setTechnicianMode(Boolean(init.technicianMode));
      setProductionReady(Boolean(init.productionReady));
      setProfiles(init.profiles);
      setActiveProfile(
        init.profiles.find((p) => p.id === init.activeProfileId) || init.profiles[0] || null
      );
      setDoc(init.document);
      setPlan(init.plan);
      setState(init.state);
      if (init.jobOptions) setJobOptions(init.jobOptions);
      if (init.spindleConfig) setSpindleConfig(init.spindleConfig);
      setGtsAvailable(init.gtsAvailable);
      setMvAvailable(Boolean(init.mvAvailable));
      if (init.commissioning) setCommissioning(init.commissioning);
      setAppInitialized(true);

      unsub = bridge.subscribeTelemetry((st) => setState(st));
      unsubUpd = bridge.subscribeUpdateProgress((prog) => setUpdateProgress(prog));
      unsubHm = bridge.subscribeHeightMapProgress((prog) => setHeightMapProgress(prog));
      autoCheckTimer = window.setTimeout(() => {
        void checkForUpdates(false);
      }, 1500);
    })();
    return () => {
      unsub?.();
      unsubUpd?.();
      unsubHm?.();
      if (autoCheckTimer !== undefined) window.clearTimeout(autoCheckTimer);
    };
  }, []);

  useEffect(() => {
    if (showCommissioning) {
      void refreshCommissioning();
    }
  }, [showCommissioning, activeProfile?.id, state?.mode, alignment]);

  const handleSelectProfile = async (id: string) => {
    const res = await bridge.invoke<
      MachineProfile | { activeProfile: MachineProfile; productionReady: boolean; document?: VectorDocument; plan?: CutPlan; jobOptions?: JobExecutionOptions; state?: ControllerState }
    >('profile.select', { profileId: id });
    if (!res) return;
    if ('activeProfile' in res) {
      setActiveProfile(res.activeProfile);
      setProductionReady(Boolean(res.productionReady));
      if (res.document) setDoc(res.document);
      if (res.plan) setPlan(res.plan);
      if (res.jobOptions) setJobOptions(res.jobOptions);
      if (res.state) setState(res.state);
    } else {
      setActiveProfile(res);
    }
    await refreshCommissioning();
  };

  const handleConfigureCustomMachine = async (
    familyCode: string,
    widthMm: number,
    heightMm: number,
    name: string
  ) => {
    const res = await bridge.invoke<{
      profiles: MachineProfile[];
      activeProfile: MachineProfile;
      productionReady: boolean;
      document?: VectorDocument;
      plan?: CutPlan;
      state?: ControllerState;
    }>('profile.configureCustom', {
      familyCode,
      widthMm,
      heightMm,
      name,
    });
    if (res?.activeProfile) {
      setProfiles(res.profiles);
      setActiveProfile(res.activeProfile);
      setProductionReady(Boolean(res.productionReady));
      if (res.document) setDoc(res.document);
      if (res.plan) setPlan(res.plan);
      if (res.state) setState(res.state);
      const snap = await refreshCommissioning();
      openMandatoryValidationIfNeeded(snap);
    }
  };

  const handleDeleteProfile = async (profileId: string) => {
    const res = await bridge.invoke<{
      profiles: MachineProfile[];
      activeProfile: MachineProfile | null;
      productionReady: boolean;
      document?: VectorDocument;
      plan?: CutPlan;
      state?: ControllerState;
    }>('profile.delete', { profileId });
    if (res?.profiles) {
      setProfiles(res.profiles);
      setActiveProfile(res.activeProfile ?? null);
      setProductionReady(Boolean(res.productionReady));
      if (res.document) setDoc(res.document);
      if (res.plan) setPlan(res.plan);
      if (res.state) setState(res.state);
      if (!res.activeProfile || res.profiles.length === 0) {
        setShowMachineLibrary(false);
        setShowCommissioning(false);
        setShowCalibrationModal(false);
        setShowSystemParamsModal(false);
        return;
      }
      const snap = await refreshCommissioning();
      openMandatoryValidationIfNeeded(snap);
    }
  };

  const handleLoadDemoMachine = async (familyCode: 'X9' | 'S2' | 'CZ') => {
    const res = await bridge.invoke<{
      profiles: MachineProfile[];
      activeProfile: MachineProfile | null;
      productionReady: boolean;
      document?: VectorDocument;
      plan?: CutPlan;
      state?: ControllerState;
      commissioning?: CommissioningSnapshotDto;
    }>('profile.loadDemo', { familyCode });
    if (res?.activeProfile) {
      setProfiles(res.profiles);
      setActiveProfile(res.activeProfile);
      setProductionReady(Boolean(res.productionReady));
      if (res.document) setDoc(res.document);
      if (res.plan) setPlan(res.plan);
      if (res.state) setState(res.state);
      if (res.commissioning) {
        setCommissioning(res.commissioning);
      } else {
        await refreshCommissioning();
      }
      setShowMachineLibrary(false);
    }
  };

  const handleSetOriginPosition = async (originPosition: string | null, useFactory = false) => {
    const res = await bridge.invoke<{
      profiles: MachineProfile[];
      activeProfile: MachineProfile;
    }>('profile.setOrigin', useFactory ? { useFactory: true } : { originPosition });
    if (res?.activeProfile) {
      setProfiles(res.profiles);
      setActiveProfile(res.activeProfile);
    }
  };

  const handleSetVacuumZones = async (cols: number, rows: number, useAuto = false) => {
    const res = await bridge.invoke<{
      profiles: MachineProfile[];
      activeProfile: MachineProfile;
      state?: ControllerState;
    }>('profile.setVacuumZones', useAuto ? { useAuto: true } : { cols, rows });
    if (res?.activeProfile) {
      setProfiles(res.profiles);
      setActiveProfile(res.activeProfile);
      if (res.state) setState(res.state);
    }
  };

  const handleOpenMachineLibrary = () => {
    if (adminUnlocked) {
      setShowMachineLibrary(true);
    } else {
      setPendingAuthAction('machineLibrary');
    }
  };

  const handleOpenSystemParams = () => {
    if (adminUnlocked) {
      setShowSystemParamsModal(true);
    } else {
      setPendingAuthAction('systemParams');
    }
  };

  const handleOpenCommissioning = () => {
    if (adminUnlocked) {
      setDiagExportResult(null);
      setMandatoryCommissioning(false);
      setShowCommissioning(true);
    } else {
      setPendingAuthAction('commissioning');
    }
  };

  const handleToggleTechnicianMode = async () => {
    if (technicianMode) {
      const res = await bridge.invoke<{ technicianMode: boolean }>('app.setTechnicianMode', {
        enabled: false,
      });
      setTechnicianMode(Boolean(res?.technicianMode));
      return;
    }

    if (!adminUnlocked) {
      setPendingAuthAction('technicianMode');
      return;
    }

    const res = await bridge.invoke<{ technicianMode: boolean }>('app.setTechnicianMode', {
      enabled: true,
    });
    setTechnicianMode(Boolean(res?.technicianMode ?? true));
  };

  const handleUnlockAdmin = async (password: string) => {
    const res = await bridge.invoke<{ unlocked: boolean; error?: string }>('auth.unlock', { password });
    if (res?.unlocked) {
      setAdminUnlocked(true);
      const action = pendingAuthAction;
      setPendingAuthAction(null);
      if (action === 'machineLibrary') {
        setShowMachineLibrary(true);
      } else if (action === 'systemParams') {
        setShowSystemParamsModal(true);
      } else if (action === 'commissioning') {
        setDiagExportResult(null);
        setMandatoryCommissioning(false);
        setShowCommissioning(true);
      } else if (action === 'technicianMode') {
        const tm = await bridge.invoke<{ technicianMode: boolean }>('app.setTechnicianMode', { enabled: true });
        setTechnicianMode(Boolean(tm?.technicianMode ?? true));
      }
    }
    return res ?? { unlocked: false, error: 'Palavra-passe incorrecta.' };
  };

  const handleLockAdmin = async () => {
    await bridge.invoke('auth.lock');
    setAdminUnlocked(false);
    setTechnicianMode(false);
    setShowMachineLibrary(false);
  };

  const handleSaveToolParams = async (
    headIndex: number,
    updated: CutterHeadConfig,
    toolColors: Record<number, string>
  ) => {
    const res = await bridge.invoke<{
      activeProfile: MachineProfile;
      document?: VectorDocument;
      plan: CutPlan;
    }>('tool.update', {
      headIndex,
      cutter: updated,
      toolColors,
    });
    if (res?.activeProfile) {
      setActiveProfile(res.activeProfile);
      setProfiles((prev) =>
        prev.map((p) => (p.id === res.activeProfile.id ? res.activeProfile : p))
      );
      if (res.document) setDoc(res.document);
      if (res.plan) setPlan(res.plan);
    }
  };

  const handleSetToolColor = async (toolCode: number, colorHex: string) => {
    const res = await bridge.invoke<{
      activeProfile: MachineProfile;
      document?: VectorDocument;
      plan: CutPlan;
    }>('tool.setColor', {
      toolCode,
      colorHex,
    });
    if (res?.activeProfile) {
      setActiveProfile(res.activeProfile);
      setProfiles((prev) =>
        prev.map((p) => (p.id === res.activeProfile.id ? res.activeProfile : p))
      );
      if (res.document) setDoc(res.document);
      if (res.plan) setPlan(res.plan);
    }
  };

  const handleLaserPreview = async () => {
    try {
      await bridge.invoke('motion.laserPreview');
    } catch (err) {
      alert(err instanceof Error ? err.message : 'Não foi possível iniciar a pré-visualização laser.');
    }
  };

  const handleToggleEot = async (enabled: boolean) => {
    try {
      await bridge.invoke('motion.eot', { enabled });
    } catch (err) {
      alert(err instanceof Error ? err.message : 'Não foi possível controlar a faca oscilante EOT.');
    }
  };

  const handleToggleLaser = async (enabled: boolean) => {
    try {
      await bridge.invoke('motion.laser', { enabled });
    } catch (err) {
      alert(err instanceof Error ? err.message : 'Não foi possível controlar o ponteiro laser.');
    }
  };

  const handleHomeAxes = async (
    axes: 'XY' | 'Z' | 'ZA' | 'ALL',
    opts?: { autoEnableServos?: boolean }
  ): Promise<boolean> => {
    try {
      const ok = Boolean(
        await bridge.invoke<boolean>('motion.home', {
          axes,
          autoEnableServos: Boolean(opts?.autoEnableServos),
        })
      );
      if (!ok) {
        if (state?.monitorOnly) {
          alert('Modo Só Leitura activo — desactive em Controlo Manual para movimentar os eixos.');
        } else if (state?.mode === 'GtsHardware' && !state?.servoEnabled) {
          alert('Active os servos antes de executar o reset dos eixos.');
        }
      }
      return ok;
    } catch (err) {
      alert(err instanceof Error ? err.message : 'Não foi possível executar o reset dos eixos.');
      return false;
    }
  };

  useEffect(() => {
    const onKeyDown = (e: KeyboardEvent) => {
      const target = e.target as HTMLElement | null;
      if (
        target &&
        (target.tagName === 'INPUT' ||
          target.tagName === 'TEXTAREA' ||
          target.tagName === 'SELECT' ||
          target.isContentEditable)
      ) {
        return;
      }
      if (!state) return;

      if (
        e.key === 'Escape' &&
        selectedLayerIds.length > 0 &&
        !showMachineLibrary &&
        !showCommissioning &&
        !showUpdateModal &&
        !showCalibrationModal &&
        !showSystemParamsModal &&
        !showNestingModal &&
        editingToolIndex === null &&
        pendingAuthAction === null
      ) {
        setSelectedLayerIds([]);
        return;
      }

      if (e.key === 'F5') {
        e.preventDefault();
        if (state.runState === 'Running') void bridge.invoke('motion.pause');
        else if (state.runState === 'Paused') void bridge.invoke('motion.resume');
        else if (state.runState !== 'Homing' && state.runState !== 'EmergencyStop' && !state.io.eStopActive) {
          if (state.mode === 'GtsHardware' && productionReady && !state.isHomed) {
            alert('Reset obrigatório: executa primeiro o Reset de Todos os Eixos (Homing) antes de iniciar o corte.');
            return;
          }
          void bridge.invoke('motion.startJob', { simulateOnly: false, ...jobOptions });
        }
        return;
      }

      if (e.key === 'F6') {
        e.preventDefault();
        void bridge.invoke('motion.stop');
        return;
      }

      if (e.key === 'F8') {
        if (
          state.runState === 'Running' ||
          state.runState === 'Homing' ||
          state.runState === 'EmergencyStop' ||
          state.io.eStopActive
        ) {
          return;
        }
        e.preventDefault();
        void handleGoToOrigin();
        return;
      }

      if (e.key === 'F10') {
        e.preventDefault();
        void handleSetOriginAtLaser();
        return;
      }

      if (e.key !== 'F7') return;
      if (
        state.runState === 'Running' ||
        state.runState === 'Homing' ||
        state.runState === 'EmergencyStop' ||
        state.io.eStopActive
      ) {
        return;
      }
      e.preventDefault();
      void handleHomeAxes('XY');
    };
    window.addEventListener('keydown', onKeyDown);
    return () => window.removeEventListener('keydown', onKeyDown);
  }, [
    state,
    jobOptions,
    selectedLayerIds,
    showMachineLibrary,
    showCommissioning,
    showUpdateModal,
    showCalibrationModal,
    showSystemParamsModal,
    showNestingModal,
    editingToolIndex,
    pendingAuthAction,
  ]);

  useEffect(() => {
    return () => {
      if (jogHudTimerRef.current !== null) {
        window.clearTimeout(jogHudTimerRef.current);
        jogHudTimerRef.current = null;
      }
    };
  }, []);

  useEffect(() => {
    const onArrowJogKeyDown = (e: KeyboardEvent) => {
      if (
        showMachineLibrary ||
        showCommissioning ||
        showUpdateModal ||
        showCalibrationModal ||
        showSystemParamsModal ||
        showNestingModal ||
        editingToolIndex !== null ||
        pendingAuthAction !== null
      ) {
        return;
      }
      const target = e.target as HTMLElement | null;
      if (
        target &&
        (target.tagName === 'INPUT' ||
          target.tagName === 'TEXTAREA' ||
          target.tagName === 'SELECT' ||
          target.isContentEditable)
      ) {
        return;
      }
      const curProfile = activeProfileRef.current;
      const curState = stateRef.current;
      if (!curProfile || !curState) return;

      const cmd = resolveKeyboardJog(e.key, e.shiftKey, e.ctrlKey, curProfile.originPosition);
      if (!cmd) return;

      e.preventDefault();
      if (
        curState.runState === 'Running' ||
        curState.runState === 'Homing' ||
        curState.runState === 'EmergencyStop' ||
        curState.io.eStopActive
      ) {
        return;
      }
      if (jogInFlightRef.current) return;

      jogInFlightRef.current = true;
      setActiveJogTier(cmd.tier);
      if (jogHudTimerRef.current !== null) {
        window.clearTimeout(jogHudTimerRef.current);
      }
      jogHudTimerRef.current = window.setTimeout(() => {
        setActiveJogTier(null);
        jogHudTimerRef.current = null;
      }, 700);

      void bridge
        .invoke('motion.jog', {
          axis: cmd.axis,
          deltaMm: cmd.deltaMm,
          speedMmPerSec: cmd.speedMmPerSec,
        })
        .catch(() => {})
        .finally(() => {
          jogInFlightRef.current = false;
        });
    };

    window.addEventListener('keydown', onArrowJogKeyDown, true);
    return () => {
      window.removeEventListener('keydown', onArrowJogKeyDown, true);
    };
  }, [
    showMachineLibrary,
    showCommissioning,
    showUpdateModal,
    showCalibrationModal,
    showSystemParamsModal,
    showNestingModal,
    editingToolIndex,
    pendingAuthAction,
  ]);

  const syncProfilePayload = (res?: { profiles?: MachineProfile[]; activeProfile?: MachineProfile; plan?: CutPlan; document?: VectorDocument; state?: ControllerState; jobOptions?: JobExecutionOptions }) => {
    if (!res) return;
    if (res.activeProfile) {
      setActiveProfile(res.activeProfile);
      setProfiles((prev) =>
        res.profiles ? res.profiles : prev.map((p) => (p.id === res.activeProfile!.id ? res.activeProfile! : p))
      );
    }
    if (res.document) setDoc(res.document);
    if (res.plan) setPlan(res.plan);
    if (res.jobOptions) setJobOptions(res.jobOptions);
    if (res.state) setState(res.state);
  };

  const handleConfigureHeightMap = async (params: Record<string, unknown>) => {
    const res = await bridge.invoke<{
      profiles: MachineProfile[];
      activeProfile: MachineProfile;
      plan: CutPlan;
      jobOptions: JobExecutionOptions;
    }>('heightMap.configure', params);
    syncProfilePayload(res);
  };

  const handleScanHeightMap = async (params: Record<string, unknown>) => {
    const res = await bridge.invoke<{
      completed?: boolean;
      profiles: MachineProfile[];
      activeProfile: MachineProfile;
      plan: CutPlan;
      jobOptions: JobExecutionOptions;
    }>('heightMap.scan', params);
    syncProfilePayload(res);
  };

  const handleCancelHeightMapScan = async () => {
    await bridge.invoke('heightMap.cancelScan');
  };

  const handleClearHeightMap = async (isLocal: boolean) => {
    const res = await bridge.invoke<{
      profiles: MachineProfile[];
      activeProfile: MachineProfile;
      plan: CutPlan;
      jobOptions: JobExecutionOptions;
    }>('heightMap.clear', { isLocal });
    syncProfilePayload(res);
  };

  const handleImportHeightMap = async (isLocal: boolean) => {
    if (!bridge.isHosted()) {
      alert('Na aplicação desktop (.exe), selecciona o ficheiro HeightMap.ini.');
      return;
    }
    const res = await bridge.invoke<{
      imported?: boolean;
      profiles?: MachineProfile[];
      activeProfile?: MachineProfile;
      plan?: CutPlan;
    }>('heightMap.importIni', { isLocal });
    syncProfilePayload(res);
  };

  const handleExportHeightMap = async (isLocal: boolean) => {
    if (!bridge.isHosted()) {
      alert('Exportação .ini disponível na aplicação desktop (.exe).');
      return;
    }
    await bridge.invoke('heightMap.exportIni', { isLocal });
  };

  const handleSetOriginAtLaser = async () => {
    await bridge.invoke('motion.setOriginAtLaser');
  };

  const handleGoToOrigin = async () => {
    try {
      await bridge.invoke('motion.goToOrigin');
    } catch (err) {
      alert(err instanceof Error ? err.message : 'Não foi possível deslocar até à origem.');
    }
  };

  const handleSaveSystemParams = async (payload: {
    axes: AxisConfig[];
    autoToolHeightX: number;
    autoToolHeightY: number;
    largeAngleDeg: number;
    publicAcc: number;
    creasingHeightStepMm: number;
    corrugationDirection: 'X' | 'Y';
    vCutSideCompensationMm: number;
    ports: MachineProfile['ports'];
  }) => {
    const res = await bridge.invoke<{ profiles: MachineProfile[]; activeProfile: MachineProfile; plan: CutPlan; state: ControllerState }>(
      'profile.updateSystemParams',
      payload
    );
    syncProfilePayload(res);
  };

  const handleQuickCreasingUpdate = async (corrugationDirection: 'X' | 'Y', creasingHeightStepMm: number) => {
    const res = await bridge.invoke<{ profiles: MachineProfile[]; activeProfile: MachineProfile; plan: CutPlan; state: ControllerState }>(
      'profile.updateSystemParams',
      { quickCreasingOnly: true, corrugationDirection, creasingHeightStepMm }
    );
    syncProfilePayload(res);
  };

  const handleSaveToolHeight = async (headIndex: number, maximalDepth: number, autoHeightComp: number) => {
    const res = await bridge.invoke<{ activeProfile: MachineProfile }>('calibration.saveToolHeight', {
      headIndex,
      maximalDepth,
      autoHeightComp,
    });
    syncProfilePayload(res);
  };

  const handleSaveAAxisHomeOffset = async (axisIndex: number, homeOffset: number) => {
    const res = await bridge.invoke<{ activeProfile: MachineProfile }>('calibration.saveAAxisHomeOffset', {
      axisIndex,
      homeOffset,
    });
    syncProfilePayload(res);
  };

  const handleSaveCameraOffset = async (offsetToLightX: number, offsetToLightY: number, mmPerPixel?: number) => {
    const res = await bridge.invoke<{ activeProfile: MachineProfile }>('calibration.saveCameraOffset', {
      offsetToLightX,
      offsetToLightY,
      mmPerPixel,
    });
    syncProfilePayload(res);
  };

  const handleSaveCutterOffset = async (headIndex: number, offsetToLightX: number, offsetToLightY: number) => {
    const res = await bridge.invoke<{ activeProfile: MachineProfile }>('calibration.saveCutterOffset', {
      headIndex,
      offsetToLightX,
      offsetToLightY,
    });
    syncProfilePayload(res);
  };

  const handleSaveVCut = async (
    headIndex: number,
    inclinedAngle: number,
    eccentricX: number,
    eccentricY: number,
    vCutSideCompensationMm: number
  ) => {
    const res = await bridge.invoke<{ activeProfile: MachineProfile }>('calibration.saveVCut', {
      headIndex,
      inclinedAngle,
      eccentricX,
      eccentricY,
      vCutSideCompensationMm,
    });
    syncProfilePayload(res);
  };

  const handleCutTestCircle = async (headIndex: number, diameterMm: number) => {
    await bridge.invoke('calibration.cutTestCircle', { headIndex, diameterMm });
  };

  const handleGenerateVCutTest = async (headIndex: number, lengthMm: number, spacingMm: number) => {
    const res = await bridge.invoke<{ document: VectorDocument; plan: CutPlan }>('calibration.generateVCutTest', {
      headIndex,
      lengthMm,
      spacingMm,
    });
    syncProfilePayload(res);
  };

  const handleSetProductionReady = async (ready: boolean) => {
    const res = await bridge.invoke<{ productionReady: boolean; state?: ControllerState }>(
      'profile.setProductionReady',
      { ready }
    );
    if (res) {
      setProductionReady(Boolean(res.productionReady));
      if (res.state) setState(res.state);
    }
  };

  const handleImportTpsFolder = async () => {
    if (!bridge.isHosted()) {
      alert('Na aplicação desktop (.exe), abre a pasta TPSParameters da máquina.');
      return;
    }
    const res = await bridge.invoke<{
      profiles: MachineProfile[];
      activeProfile: MachineProfile;
      document?: VectorDocument;
      plan?: CutPlan;
      state?: ControllerState;
      gtsAvailable?: boolean;
      mvAvailable?: boolean;
      commissioning?: CommissioningSnapshotDto;
    }>('profile.importFolder');
    if (res?.activeProfile) {
      setProfiles(res.profiles);
      setActiveProfile(res.activeProfile);
      if (res.document) setDoc(res.document);
      if (res.plan) setPlan(res.plan);
      if (res.state) setState(res.state);
      if (typeof res.gtsAvailable === 'boolean') setGtsAvailable(res.gtsAvailable);
      if (typeof res.mvAvailable === 'boolean') setMvAvailable(res.mvAvailable);
      const snap = res.commissioning
        ? (setCommissioning(res.commissioning), res.commissioning)
        : await refreshCommissioning();
      openMandatoryValidationIfNeeded(snap);
    }
  };

  const handleScanTpsFolder = async (): Promise<TpsScanResultDto | null> => {
    return await bridge.invoke<TpsScanResultDto | null>('profile.scanTpsFolder');
  };

  const handleScanTpsZip = async (): Promise<TpsScanResultDto | null> => {
    return await bridge.invoke<TpsScanResultDto | null>('profile.scanTpsZip');
  };

  const handleImportScannedTps = async (
    candidate: TpsScanCandidateDto,
    customName?: string,
    replaceProfileId?: string,
    replaceAllPrevious?: boolean
  ) => {
    const res = await bridge.invoke<{
      profiles: MachineProfile[];
      activeProfile: MachineProfile;
      productionReady: boolean;
      document?: VectorDocument;
      plan?: CutPlan;
      state?: ControllerState;
      gtsAvailable?: boolean;
      mvAvailable?: boolean;
      commissioning?: CommissioningSnapshotDto;
    }>('profile.importScanned', {
      candidate,
      customName: customName ?? '',
      replaceProfileId: replaceProfileId ?? '',
      replaceAllPrevious: Boolean(replaceAllPrevious),
    });
    if (res?.activeProfile) {
      setProfiles(res.profiles);
      setActiveProfile(res.activeProfile);
      setProductionReady(Boolean(res.productionReady));
      if (res.document) setDoc(res.document);
      if (res.plan) setPlan(res.plan);
      if (res.state) setState(res.state);
      if (typeof res.gtsAvailable === 'boolean') setGtsAvailable(res.gtsAvailable);
      if (typeof res.mvAvailable === 'boolean') setMvAvailable(res.mvAvailable);
      const snap = res.commissioning
        ? (setCommissioning(res.commissioning), res.commissioning)
        : await refreshCommissioning();
      openMandatoryValidationIfNeeded(snap);
    }
  };

  const handleSaveAkiPosition = async (akiX: number, akiY: number) => {
    const res = await bridge.invoke<{
      profiles?: MachineProfile[];
      activeProfile?: MachineProfile;
      plan?: CutPlan;
      state?: ControllerState;
    }>('profile.updateSystemParams', {
      quickAkiOnly: true,
      autoToolHeightX: akiX,
      autoToolHeightY: akiY,
    });
    if (res?.profiles) setProfiles(res.profiles);
    if (res?.activeProfile) setActiveProfile(res.activeProfile);
    if (res?.plan) setPlan(res.plan);
    if (res?.state) setState(res.state);
  };

  const handleClearAllProfiles = async () => {
    const res = await bridge.invoke<{
      profiles: MachineProfile[];
      activeProfile: MachineProfile | null;
      productionReady: boolean;
      document?: VectorDocument;
      plan?: CutPlan;
      state?: ControllerState;
    }>('profile.clearAll');
    if (res) {
      setProfiles(res.profiles ?? []);
      setActiveProfile(res.activeProfile ?? null);
      setProductionReady(Boolean(res.productionReady));
      if (res.document) setDoc(res.document);
      if (res.plan) setPlan(res.plan);
      if (res.state) setState(res.state);
      setShowMachineLibrary(false);
      setShowCommissioning(false);
      setShowCalibrationModal(false);
      setShowSystemParamsModal(false);
    }
  };

  const handleExportBackupZip = async (profileId: string) => {
    return await bridge.invoke<{ path?: string; fileCount?: number; cancelled?: boolean } | null>(
      'profile.exportBackupZip',
      { profileId }
    );
  };

  const handleImportFile = async () => {
    if (bridge.isHosted()) {
      const res = await bridge.invoke<{ document: VectorDocument; plan: CutPlan } | null>('file.openDialog');
      if (res?.document) {
        setDoc(res.document);
        setPlan(res.plan);
        setAlignment(null);
        setCanUndoNest(false);
        setNestingSummary(null);
        setNestingSheet(null);
      }
      return;
    }
    const input = window.document.createElement('input');
    input.type = 'file';
    input.accept = '.dxf,.plt,.hpgl,.svg,.pdf,.ai,.gcode,.nc,.tap';
    input.onchange = async () => {
      const file = input.files?.[0];
      if (!file) return;
      const buf = await file.arrayBuffer();
      let bin = '';
      new Uint8Array(buf).forEach((b) => (bin += String.fromCharCode(b)));
      const res = await bridge.invoke<{ document: VectorDocument; plan: CutPlan }>('file.importContent', {
        fileName: file.name,
        contentBase64: btoa(bin),
      });
      setDoc(res.document);
      setPlan(res.plan);
      setAlignment(null);
      setCanUndoNest(false);
      setNestingSummary(null);
      setNestingSheet(null);
    };
    input.click();
  };

  const handleFileDropped = async (fileName: string, contentBase64: string) => {
    const res = await bridge.invoke<{ document: VectorDocument; plan: CutPlan }>('file.importContent', {
      fileName,
      contentBase64,
    });
    if (res?.document) {
      setDoc(res.document);
      setPlan(res.plan);
      setAlignment(null);
      setCanUndoNest(false);
      setNestingSummary(null);
      setNestingSheet(null);
    }
  };

  const handleRunNesting = async (opts: NestingOptionsDto) => {
    const res = await bridge.invoke<{
      document: VectorDocument;
      plan: CutPlan;
      summary: NestingSummaryDto;
      canUndoNest: boolean;
    }>('document.nest', opts as unknown as Record<string, unknown>);
    if (res?.document) {
      setDoc(res.document);
      setPlan(res.plan);
      setAlignment(null);
      setNestingSummary(res.summary);
      setCanUndoNest(Boolean(res.canUndoNest));
      setNestingSheet({ widthMm: opts.sheetWidthMm, heightMm: opts.sheetHeightMm });
    }
  };

  const handleUndoNesting = async () => {
    const res = await bridge.invoke<{
      document: VectorDocument;
      plan: CutPlan;
      canUndoNest: boolean;
    }>('document.undoNest');
    if (res?.document) {
      setDoc(res.document);
      setPlan(res.plan);
      setAlignment(null);
      setCanUndoNest(Boolean(res.canUndoNest));
      setNestingSummary(null);
      setNestingSheet(null);
    }
  };

  const handleUpdateLayer = async (layer: VectorLayer) => {
    const res = await bridge.invoke<{ document: VectorDocument; plan: CutPlan }>('layer.update', { layer });
    setDoc(res.document);
    setPlan(res.plan);
  };

  const handleAssignLayersTool = async (layerIds: string[], target: LayerToolTarget) => {
    if (!activeProfile || layerIds.length === 0) return;
    let currentDoc = doc;
    let lastPlan = plan;
    for (const layerId of layerIds) {
      const layer = currentDoc.layers.find((l) => l.id === layerId);
      if (!layer) continue;
      const updated = buildLayerToolUpdate(layer, activeProfile, target);
      const res = await bridge.invoke<{ document: VectorDocument; plan: CutPlan }>('layer.update', {
        layer: updated,
      });
      if (res?.document) {
        currentDoc = res.document;
        lastPlan = res.plan;
      }
    }
    setDoc(currentDoc);
    setPlan(lastPlan);
  };

  const handleToggleLayersVisible = async (layerIds: string[]) => {
    if (layerIds.length === 0) return;
    const targets = doc.layers.filter((l) => layerIds.includes(l.id));
    if (targets.length === 0) return;
    const nextVisible = !targets.every((l) => l.visible);
    let currentDoc = doc;
    let lastPlan = plan;
    for (const layerId of layerIds) {
      const layer = currentDoc.layers.find((l) => l.id === layerId);
      if (!layer || layer.visible === nextVisible) continue;
      const res = await bridge.invoke<{ document: VectorDocument; plan: CutPlan }>('layer.update', {
        layer: { ...layer, visible: nextVisible },
      });
      if (res?.document) {
        currentDoc = res.document;
        lastPlan = res.plan;
      }
    }
    setDoc(currentDoc);
    setPlan(lastPlan);
  };

  const handleReorderLayer = async (layerId: string, direction: -1 | 1) => {
    const res = await bridge.invoke<{ document: VectorDocument; plan: CutPlan }>('layer.reorder', {
      layerId,
      direction,
    });
    setDoc(res.document);
    setPlan(res.plan);
  };

  const handleApplyMaterial = async (materialName: string) => {
    const res = await bridge.invoke<{ document: VectorDocument; plan: CutPlan }>('material.apply', {
      materialName,
    });
    setDoc(res.document);
    setPlan(res.plan);
  };

  const handleTransform = async (action: string, params: Record<string, unknown> = {}) => {
    const res = await bridge.invoke<{ document: VectorDocument; plan: CutPlan }>('document.transform', {
      action,
      ...params,
    });
    setDoc(res.document);
    setPlan(res.plan);
    setAlignment(null);
  };

  const handleUpdateJobOptions = async (opts: Partial<JobExecutionOptions>) => {
    const next = { ...jobOptions, ...opts };
    setJobOptions(next);
    const res = await bridge.invoke<{ jobOptions: JobExecutionOptions; plan: CutPlan }>('job.setOptions', next);
    if (res?.plan) setPlan(res.plan);
  };

  const handleConfigureSpindle = async (cfg: SpindleConfig) => {
    const saved = await bridge.invoke<SpindleConfig>('spindle.configure', cfg as unknown as Record<string, unknown>);
    if (saved) setSpindleConfig(saved);
  };

  const handleModeChange = async (mode: 'Simulation' | 'GtsHardware') => {
    try {
      const next = await bridge.invoke<ControllerState>('motion.connect', { mode });
      if (next) setState(next);
    } catch (err) {
      alert(err instanceof Error ? err.message : 'Não foi possível ligar à placa Googoltech GTS.');
    }
  };

  const handleGenerateMarks = async () => {
    const res = await bridge.invoke<{ document: VectorDocument }>('ccd.generateMarks');
    if (res?.document) setDoc(res.document);
  };

  const handleScanAndAlign = async () => {
    const res = await bridge.invoke<{
      document: VectorDocument;
      plan: CutPlan;
      alignment: AlignmentResultDto;
    }>('ccd.scanAndAlign');
    if (res?.document) {
      setDoc(res.document);
      setPlan(res.plan);
      setAlignment(res.alignment);
    }
  };

  const handleResetAlignment = async () => {
    const res = await bridge.invoke<{ document: VectorDocument; plan: CutPlan }>('ccd.resetAlignment');
    if (res?.document) {
      setDoc(res.document);
      setPlan(res.plan);
      setAlignment(null);
    }
  };

  const handleSetCommissioningStep = async (
    stepId: string,
    status: CommissioningStepStatus,
    note: string
  ) => {
    const snap = await bridge.invoke<CommissioningSnapshotDto>('commissioning.setStep', {
      stepId,
      status,
      note,
    });
    if (snap) setCommissioning(snap);
  };

  const handleResetCommissioning = async () => {
    const snap = await bridge.invoke<CommissioningSnapshotDto>('commissioning.reset');
    if (snap) setCommissioning(snap);
  };

  const handleRunCommissioningStep = async (
    stepId: string,
    opts?: Record<string, unknown>
  ): Promise<CommissioningStepRunResultDto | null> => {
    const res = await bridge.invoke<CommissioningStepRunResultDto>('commissioning.runStep', {
      stepId,
      ...(opts ?? {}),
    });
    if (res) {
      if (res.snapshot) setCommissioning(res.snapshot);
      if (res.state) setState(res.state);
      if (typeof res.gtsAvailable === 'boolean') setGtsAvailable(res.gtsAvailable);
      if (typeof res.mvAvailable === 'boolean') setMvAvailable(res.mvAvailable);
      if (res.jobOptions) setJobOptions(res.jobOptions);
      if (res.alignment !== undefined) setAlignment(res.alignment ?? null);
    }
    return res ?? null;
  };

  const handlePickMvDll = async () => {
    const res = await bridge.invoke<{
      cancelled?: boolean;
      mvAvailable?: boolean;
      path?: string | null;
      message?: string;
      error?: string;
      snapshot?: CommissioningSnapshotDto;
    }>('commissioning.pickMvDll');
    if (res) {
      if (typeof res.mvAvailable === 'boolean') setMvAvailable(res.mvAvailable);
      if (res.snapshot) setCommissioning(res.snapshot);
    }
    return res ?? null;
  };

  const handleBypassAllCommissioningForSimulation = async () => {
    const snap = await bridge.invoke<CommissioningSnapshotDto>('commissioning.completeForSimulation');
    if (snap) setCommissioning(snap);
  };

  const handleExportDiagnostics = async () => {
    const res = await bridge.invoke<DiagnosticExportResultDto>('diagnostics.export');
    if (res) setDiagExportResult(res);
  };

  const handleInstallUpdate = async () => {
    setInstallingUpdate(true);
    setUpdateError(null);
    setUpdateProgress({ stage: 'downloading', percent: 0, message: 'A iniciar transferência...' });
    try {
      const res = await bridge.invoke<UpdateInstallResultDto>('update.install');
      if (!res?.started) {
        setUpdateError(res?.message || 'Não foi possível iniciar a actualização.');
        setInstallingUpdate(false);
      }
    } catch (err) {
      setUpdateError(err instanceof Error ? err.message : 'Erro ao instalar actualização.');
      setInstallingUpdate(false);
    }
  };

  const handleSkipUpdateVersion = async (version: string) => {
    await bridge.invoke('update.skip', { version });
    if (updateInfo) setUpdateInfo({ ...updateInfo, skippedByUser: true });
    setShowUpdateModal(false);
  };

  if (!appInitialized || !state) {
    return (
      <div className="h-screen w-screen bg-[#0b0f17] text-slate-300 flex items-center justify-center text-sm">
        A carregar estúdio BladeFlow CNC...
      </div>
    );
  }

  if (!activeProfile || profiles.length === 0) {
    return (
      <WelcomeSetupScreen
        appVersion={appVersion}
        onScanTpsFolder={handleScanTpsFolder}
        onScanTpsZip={handleScanTpsZip}
        onImportScanned={handleImportScannedTps}
        onLoadDemo={handleLoadDemoMachine}
      />
    );
  }

  const requiresStartupHoming = Boolean(
    state.mode === 'GtsHardware' && productionReady && !state.isHomed
  );

  return (
    <div className="h-screen w-screen flex flex-col bg-[#0b0f17] text-slate-100 overflow-hidden">
      <TopBar
        appVersion={appVersion}
        activeProfile={activeProfile}
        state={state}
        gtsAvailable={gtsAvailable}
        dryRun={jobOptions.dryRun}
        technicianMode={technicianMode}
        productionReady={productionReady}
        onOpenMachineLibrary={handleOpenMachineLibrary}
        onImportFile={handleImportFile}
        onModeChange={handleModeChange}
        onToggleDryRun={() => handleUpdateJobOptions({ dryRun: !jobOptions.dryRun })}
        onLaserPreview={() => void handleLaserPreview()}
        onToggleLaser={(enabled) => void handleToggleLaser(enabled)}
        onSetOriginAtLaser={() => void handleSetOriginAtLaser()}
        onGoToOrigin={() => void handleGoToOrigin()}
        onHomeAxes={(axes) => void handleHomeAxes(axes)}
        onStartJob={(simulateOnly) => {
          if (!simulateOnly && requiresStartupHoming) {
            alert('Reset obrigatório: executa primeiro o Reset de Todos os Eixos (Homing) antes de iniciar o corte.');
            return;
          }
          void bridge.invoke('motion.startJob', {
            simulateOnly,
            ...jobOptions,
          });
        }}
        onPauseResume={() =>
          bridge.invoke(state.runState === 'Paused' ? 'motion.resume' : 'motion.pause')
        }
        onStop={() => bridge.invoke('motion.stop')}
        onEStop={() => bridge.invoke('motion.estop')}
        onResetAlarm={() => bridge.invoke('motion.reset')}
      />

      {requiresStartupHoming && (
        <div
          data-testid="startup-homing-banner"
          className="px-4 py-2 bg-amber-500/15 border-b border-amber-500/40 flex flex-wrap items-center justify-between gap-3 text-xs"
        >
          <div className="flex items-center gap-2 text-amber-200 font-medium">
            <AlertTriangle size={15} className="shrink-0 text-amber-400" />
            <span>
              <strong>Reset obrigatório de arranque (Máquina Real GTS):</strong> executa o Reset de Todos os Eixos (Z → X → Y → A) para referenciar a mesa antes de iniciar o corte.
            </span>
          </div>
          <button
            type="button"
            data-testid="startup-homing-btn"
            disabled={
              state.runState === 'Homing' ||
              state.runState === 'EmergencyStop' ||
              state.io.eStopActive
            }
            onClick={() => void handleHomeAxes('ALL', { autoEnableServos: true })}
            className="flex items-center gap-1.5 px-3 py-1.5 rounded-md bg-amber-500 hover:bg-amber-400 disabled:opacity-50 text-slate-950 font-bold text-xs transition shrink-0"
          >
            <Home size={14} />
            <span>
              {state.runState === 'Homing'
                ? 'A executar Reset (Z → X → Y → A)...'
                : 'Fazer Reset de Todos os Eixos'}
            </span>
          </button>
        </div>
      )}

      <div className="flex-1 flex min-h-0 relative">
        <LeftToolbar
          cutters={activeProfile.cutters}
          toolColors={activeProfile.toolColors}
          activeToolHead={activeToolHead}
          selectedLayerName={
            selectedLayerIds.length === 1
              ? (doc.layers.find((l) => l.id === selectedLayerIds[0])?.name ?? null)
              : selectedLayerIds.length > 1
                ? `${selectedLayerIds.length} camadas`
                : null
          }
          showToolpath={showToolpath}
          showVacuumZones={showVacuumZones}
          showCameraPip={showCameraPip}
          technicianMode={technicianMode}
          adminUnlocked={adminUnlocked}
          commissioningCount={commissioning?.completedCount ?? 0}
          commissioningTotal={commissioning?.totalCount ?? 8}
          updateAvailable={Boolean(updateInfo?.updateAvailable)}
          latestVersion={updateInfo?.latestVersion}
          onSelectToolHead={(idx) => {
            setActiveToolHead(idx);
            const validIds = selectedLayerIds.filter((id) => doc.layers.some((l) => l.id === id));
            if (validIds.length > 0) {
              void handleAssignLayersTool(validIds, { kind: 'slot', headIndex: idx });
            }
          }}
          onOpenToolParams={(idx) => setEditingToolIndex(idx)}
          onToggleToolpath={() => setShowToolpath((v) => !v)}
          onToggleVacuumZones={() => setShowVacuumZones((v) => !v)}
          onToggleCameraPip={() => setShowCameraPip((v) => !v)}
          onTransform={handleTransform}
          onFitView={() => setFitSignal((n) => n + 1)}
          onOpenNesting={() => setShowNestingModal(true)}
          hasActiveNest={canUndoNest}
          onToggleTechnicianMode={() => void handleToggleTechnicianMode()}
          onLockAdmin={() => void handleLockAdmin()}
          onOpenMachineLibrary={handleOpenMachineLibrary}
          onOpenCalibration={(t) => {
            setCalibrationTab(t ?? 'height');
            setCalibrationWizardMode(false);
            setShowCalibrationModal(true);
          }}
          onOpenCalibrationWizard={() => {
            setCalibrationTab('height');
            setCalibrationWizardMode(true);
            setShowCalibrationModal(true);
          }}
          onOpenSystemParams={handleOpenSystemParams}
          onImportTpsFolder={handleOpenMachineLibrary}
          onOpenCommissioning={handleOpenCommissioning}
          onOpenUpdates={() => {
            setShowUpdateModal(true);
            void checkForUpdates(true);
          }}
        />

        <div className="flex-1 relative flex min-w-0">
          <BedCanvas
            profile={activeProfile}
            document={doc}
            plan={plan}
            state={state}
            showToolpath={showToolpath}
            showVacuumZones={showVacuumZones}
            fitSignal={fitSignal}
            activeJogTier={activeJogTier}
            nestingSheet={nestingSheet}
            selectedLayerIds={selectedLayerIds}
            onSelectLayers={setSelectedLayerIds}
            onAssignLayersTool={(layerIds, target) => void handleAssignLayersTool(layerIds, target)}
            onToggleLayersVisible={(layerIds) => void handleToggleLayersVisible(layerIds)}
            onSetVacuumZone={(z, enabled) =>
              bridge.invoke('motion.vacuum', {
                zoneIndex: z,
                enabled,
              })
            }
            onFileDropped={handleFileDropped}
          />

          {showCameraPip && (
            <CameraPip
              camera={activeProfile.camera}
              marks={doc.registrationMarks}
              mvAvailable={mvAvailable}
              alignment={alignment}
              onGenerateMarks={handleGenerateMarks}
              onScanAndAlign={handleScanAndAlign}
              onResetAlignment={handleResetAlignment}
              onClose={() => setShowCameraPip(false)}
            />
          )}
        </div>

        <RightPanel
          profile={activeProfile}
          document={doc}
          plan={plan}
          state={state}
          jobOptions={jobOptions}
          spindleConfig={spindleConfig}
          technicianMode={technicianMode}
          activeToolHead={activeToolHead}
          selectedLayerIds={selectedLayerIds}
          onSelectLayers={setSelectedLayerIds}
          onUpdateLayer={handleUpdateLayer}
          onReorderLayer={handleReorderLayer}
          onOpenToolParams={(idx) => setEditingToolIndex(idx)}
          onSetToolColor={(toolCode, hex) => void handleSetToolColor(toolCode, hex)}
          onApplyMaterial={handleApplyMaterial}
          onUpdateJobOptions={handleUpdateJobOptions}
          onConfigureSpindle={handleConfigureSpindle}
          onHomeAll={() => void handleHomeAxes('ALL')}
          onHomeAxes={(axes) => void handleHomeAxes(axes)}
          onJog={(axis, deltaMm) => bridge.invoke('motion.jog', { axis, deltaMm })}
          onSetOrigin={() => void handleSetOriginAtLaser()}
          onGoToOrigin={() => void handleGoToOrigin()}
          onMeasureHeight={(headIndex) => void bridge.invoke('motion.measureHeight', { headIndex })}
          onOpenCalibration={(t) => {
            setCalibrationTab(t ?? 'height');
            setCalibrationWizardMode(false);
            setShowCalibrationModal(true);
          }}
          onQuickCreasingUpdate={(dir, step) => void handleQuickCreasingUpdate(dir, step)}
          onToggleVacuumMaster={(enabled) => bridge.invoke('motion.vacuum', { enabled })}
          onToggleBlowback={(enabled) => bridge.invoke('motion.blowback', { enabled })}
          onToggleVacuumZone={(zoneIndex, enabled) =>
            bridge.invoke('motion.vacuum', { zoneIndex, enabled })
          }
          onToggleSpindle={(enabled, rpm) => bridge.invoke('motion.spindle', { enabled, rpm })}
          onFeedConveyor={(distanceMm) => bridge.invoke('motion.conveyor', { distanceMm })}
          onImportTpsFolder={handleImportTpsFolder}
          onSetServo={(enabled) => bridge.invoke('motion.setServo', { enabled })}
          onUpdateSafetyOptions={(opts) => bridge.invoke('motion.setSafetyOptions', opts)}
          onSetOutputBit={(bit, enabled) => bridge.invoke('motion.setOutputBit', { bit, enabled })}
        />
      </div>

      {showCommissioning && commissioning && (
        <CommissioningModal
          snapshot={commissioning}
          profile={activeProfile}
          state={state}
          alignment={alignment}
          mvAvailable={mvAvailable}
          productionReady={productionReady}
          mandatoryOnboarding={mandatoryCommissioning}
          exportResult={diagExportResult}
          onSetStep={handleSetCommissioningStep}
          onRunStep={handleRunCommissioningStep}
          onPickMvDll={handlePickMvDll}
          onBypassAllForSimulation={handleBypassAllCommissioningForSimulation}
          onUpdateSafetyOptions={async (opts) => {
            await bridge.invoke('motion.setSafetyOptions', opts);
          }}
          onSetServo={async (enabled) => {
            await bridge.invoke('motion.setServo', { enabled });
          }}
          onResetAlarm={async () => {
            await bridge.invoke('motion.reset');
          }}
          onJog={async (axis, deltaMm, speedMmPerSec = 15) => {
            return Boolean(await bridge.invoke<boolean>('motion.jog', { axis, deltaMm, speedMmPerSec }));
          }}
          onStopMotion={async () => {
            await bridge.invoke('motion.stop');
          }}
          onHomeAxes={(axes) => handleHomeAxes(axes)}
          onMeasureHeight={async (headIndex) => {
            await bridge.invoke('motion.measureHeight', { headIndex });
          }}
          onSaveAkiPosition={handleSaveAkiPosition}
          onToggleVacuumMaster={async (enabled) => {
            await bridge.invoke('motion.vacuum', { enabled });
          }}
          onToggleVacuumZone={async (zoneIndex, enabled) => {
            await bridge.invoke('motion.vacuum', { zoneIndex, enabled });
          }}
          onToggleBlowback={async (enabled) => {
            await bridge.invoke('motion.blowback', { enabled });
          }}
          onToggleEot={handleToggleEot}
          onToggleLaser={handleToggleLaser}
          onSetProductionReady={handleSetProductionReady}
          onReset={handleResetCommissioning}
          onRefresh={() => void refreshCommissioning()}
          onExportDiagnostics={() => void handleExportDiagnostics()}
          onClose={() => {
            const shouldLaunchCalibration =
              (mandatoryCommissioning || pendingCalibrationWizard) &&
              Boolean(commissioning?.readyForProduction);
            setShowCommissioning(false);
            setMandatoryCommissioning(false);
            if (shouldLaunchCalibration) {
              setPendingCalibrationWizard(false);
              setCalibrationTab('height');
              setCalibrationWizardMode(true);
              setShowCalibrationModal(true);
            }
          }}
        />
      )}

      {showMachineLibrary && (
        <MachineLibraryModal
          catalog={catalog}
          profiles={profiles}
          activeProfile={activeProfile}
          technicianMode={technicianMode}
          productionReady={productionReady}
          onSelectProfile={(id) => void handleSelectProfile(id)}
          onConfigureCustom={handleConfigureCustomMachine}
          onSetOriginPosition={handleSetOriginPosition}
          onSetVacuumZones={handleSetVacuumZones}
          onToggleHeightMapSensor={(enabled) =>
            handleConfigureHeightMap({ hasHeightMapSensor: enabled, isLocal: false })
          }
          onDeleteProfile={handleDeleteProfile}
          onImportTpsFolder={() => void handleImportTpsFolder()}
          onScanTpsFolder={handleScanTpsFolder}
          onScanTpsZip={handleScanTpsZip}
          onImportScanned={handleImportScannedTps}
          onExportBackupZip={handleExportBackupZip}
          onClearAllProfiles={handleClearAllProfiles}
          onLoadDemo={handleLoadDemoMachine}
          onSetProductionReady={handleSetProductionReady}
          onLockAdmin={() => void handleLockAdmin()}
          onClose={() => setShowMachineLibrary(false)}
        />
      )}

      {showCalibrationModal && (
        <CalibrationModal
          profile={activeProfile}
          state={state}
          initialTab={calibrationTab}
          wizardMode={calibrationWizardMode}
          onCompleteWizard={async (summary) => {
            await bridge.invoke('calibration.markCompleted', summary ?? {});
            setPendingCalibrationWizard(false);
          }}
          documentBounds={documentBounds}
          heightMapProgress={heightMapProgress}
          onClose={() => {
            setShowCalibrationModal(false);
            setCalibrationWizardMode(false);
            setPendingCalibrationWizard(false);
          }}
          onJog={async (axis, deltaMm, speedMmPerSec) => {
            await bridge.invoke('motion.jog', { axis, deltaMm, speedMmPerSec });
          }}
          onHomeAxes={async (axes) => {
            await handleHomeAxes(axes);
          }}
          onMeasureHeight={(headIndex) => bridge.invoke<boolean>('motion.measureHeight', { headIndex })}
          onToggleLaser={(enabled) => handleToggleLaser(enabled)}
          onCaptureCamera={() => bridge.invoke<CameraFrameDto>('ccd.captureFrame')}
          onUpdateCameraParams={async (camPrm) => {
            await bridge.invoke('ccd.setParams', camPrm);
          }}
          onCutTestCircle={handleCutTestCircle}
          onGenerateVCutTest={handleGenerateVCutTest}
          onSaveToolHeight={handleSaveToolHeight}
          onSaveAAxisHomeOffset={handleSaveAAxisHomeOffset}
          onSaveCameraOffset={handleSaveCameraOffset}
          onSaveCutterOffset={handleSaveCutterOffset}
          onSaveVCut={handleSaveVCut}
          onConfigureHeightMap={handleConfigureHeightMap}
          onScanHeightMap={handleScanHeightMap}
          onCancelHeightMapScan={handleCancelHeightMapScan}
          onClearHeightMap={handleClearHeightMap}
          onImportHeightMap={handleImportHeightMap}
          onExportHeightMap={handleExportHeightMap}
        />
      )}

      {showSystemParamsModal && (
        <SystemParamsModal
          profile={activeProfile}
          state={state}
          onClose={() => setShowSystemParamsModal(false)}
          onSetOutputBit={async (bit, enabled) => {
            await bridge.invoke('motion.setOutputBit', { bit, enabled });
          }}
          onSaveSystemParams={handleSaveSystemParams}
        />
      )}

      {showNestingModal && (
        <NestingModal
          profile={activeProfile}
          lastSummary={nestingSummary}
          canUndo={canUndoNest}
          onRunNesting={handleRunNesting}
          onUndoNesting={handleUndoNesting}
          onClose={() => setShowNestingModal(false)}
        />
      )}

      {pendingAuthAction && (
        <PasswordModal
          onUnlock={handleUnlockAdmin}
          onClose={() => setPendingAuthAction(null)}
        />
      )}

      {editingToolIndex !== null && (
        <ToolParamsModal
          headIndex={editingToolIndex}
          cutters={activeProfile.cutters}
          toolColors={activeProfile.toolColors}
          onSelectHead={(idx) => {
            setActiveToolHead(idx);
            setEditingToolIndex(idx);
          }}
          onSave={handleSaveToolParams}
          onClose={() => setEditingToolIndex(null)}
        />
      )}

      {showUpdateModal && (
        <UpdateModal
          updateInfo={updateInfo}
          progress={updateProgress}
          error={updateError}
          checking={checkingUpdates}
          installing={installingUpdate}
          runState={state.runState}
          onInstall={() => void handleInstallUpdate()}
          onSkipVersion={(ver) => void handleSkipUpdateVersion(ver)}
          onCheckAgain={() => void checkForUpdates(true)}
          onOpenReleasePage={() => void bridge.invoke('update.openReleasePage')}
          onClose={() => setShowUpdateModal(false)}
        />
      )}
    </div>
  );
};

export default App;
