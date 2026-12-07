using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using BladeFlow.Core.Config;
using BladeFlow.Core.Models;
using BladeFlow.Core.Motion;
using BladeFlow.Core.Spindle;
using BladeFlow.Core.Vision;

namespace BladeFlow.Core.Commissioning;

/// <summary>
/// Evaluates the 8-step progressive physical validation protocol for TPS X9 and S2 machines and generates diagnostic reports.
/// </summary>
public static class CommissioningService
{
    private sealed record StepDefinition(string Id, int Order, string Title, string Description, string SafetyNote);

    private static readonly IReadOnlyList<StepDefinition> Definitions = new List<StepDefinition>
    {
        new(
            "env_dlls",
            1,
            "Ambiente 64-bit e DLLs (GTS & Hikvision)",
            "Confirmar que o programa corre em 64-bit e que gts.dll (Googoltech — obrigatória) está acessível. MvCameraControl.dll (Hikvision CCD) é opcional se a máquina não usar câmara CCD.",
            "Sem gts.dll (64-bit) carregada, apenas o modo de simulação pode ser usado. MvCameraControl.dll só é necessária para a câmara CCD (Passo 8)."
        ),
        new(
            "gts_readonly",
            2,
            "Ligação à Placa GTS em Só Leitura",
            "Activar o modo Máquina Real com a opção Só Leitura ligada para ler posições e sinais da placa sem energizar motores.",
            "Manter os servos desligados até concluir a inspecção dos sinais digitais."
        ),
        new(
            "safety_inputs",
            3,
            "Teste Físico de E-Stop e Anticolisão",
            "Pressionar o botão físico de E-Stop e testar a barra anticolisão, verificando a mudança imediata de estado na matriz DI 1..16 e polaridade NC/NO.",
            "Nunca desactivar Só Leitura antes de confirmar que o E-Stop dispara alarme imediato."
        ),
        new(
            "io_outputs",
            4,
            "Verificação de Saídas I/O (Vácuo e Relés)",
            "Testar a bomba de vácuo, zonas da mesa e relés auxiliares no painel Afinação & I/O confirmando a polaridade ACC2 Active-Low.",
            "Validar cada saída com a cabeça parada e livre de ferramentas ou obstáculos."
        ),
        new(
            "servos_jog_10",
            5,
            "Activação de Servos e Jog Curto a 10%",
            "Desactivar Só Leitura com o limite de velocidade a 10%, ligar servos e executar deslocamentos curtos (1 a 10 mm) em X, Y e Z.",
            "Manter uma mão próxima do E-Stop físico caso o sentido de algum eixo esteja invertido."
        ),
        new(
            "homing_aki",
            6,
            "Homing Seguro (Z Primeiro) e Sensor AKI",
            "Executar o Homing completo confirmando que o eixo Z sobe primeiro, e testar o apalpador AKI na posição configurada para a mesa.",
            "Confirmar previamente que os fins de curso e o sensor AKI respondem nas entradas correctas."
        ),
        new(
            "dry_run_air",
            7,
            "Execução de Teste em Corte no Ar",
            "Activar Corte no Ar (Z elevado +10 mm e fresa desligada) com um trabalho simples e validar o movimento Look-Ahead e rotação tangencial.",
            "Verificar visualmente a altura segura da lâmina acima do tapete durante todo o percurso."
        ),
        new(
            "ccd_alignment",
            8,
            "Câmara CCD Hikvision e Alinhamento de 4 Marcas",
            "Ligar a câmara Hikvision MVS, calibrar exposição/limiar sobre uma marca impressa e validar o alinhamento afim com erro residual <= 0.50 mm.",
            "Confirmar os desvios OffsetToLightX/Y entre a câmara e a ferramenta antes do primeiro corte real."
        )
    };

    public static CommissioningSnapshot Evaluate(
        MachineProfile profile,
        ControllerState state,
        bool gtsAvailable,
        string? gtsDllPath,
        bool mvAvailable,
        string? mvDllPath,
        AlignmentResult? alignment,
        ProfileCommissioningRecord? saved,
        string? mv32BitPath = null)
    {
        var stepStates = new List<CommissioningStepState>(Definitions.Count);

        foreach (var def in Definitions)
        {
            (bool autoOk, string detail) = EvaluateStepAutoCheck(
                def.Id,
                state,
                gtsAvailable,
                gtsDllPath,
                mvAvailable,
                mvDllPath,
                alignment,
                mv32BitPath);

            CommissioningStepRecord? rec = null;
            saved?.Steps.TryGetValue(def.Id, out rec);

            stepStates.Add(new CommissioningStepState
            {
                Id = def.Id,
                Order = def.Order,
                Title = def.Title,
                Description = def.Description,
                SafetyNote = def.SafetyNote,
                Status = rec?.Status ?? CommissioningStepStatus.Pending,
                AutoCheckPassed = autoOk,
                AutoCheckDetail = detail,
                OperatorNote = rec?.OperatorNote ?? string.Empty,
                VerifiedAtUtc = rec?.VerifiedAtUtc
            });
        }

        int completed = stepStates.Count(s => s.Status == CommissioningStepStatus.Passed);
        return new CommissioningSnapshot
        {
            ProfileId = profile.Id,
            ProfileName = profile.Name,
            ModelType = profile.ModelType,
            CompletedCount = completed,
            TotalCount = stepStates.Count,
            ReadyForProduction = completed == stepStates.Count,
            Steps = stepStates
        };
    }

    public static void SetStepStatus(
        ProfileCommissioningRecord record,
        string stepId,
        CommissioningStepStatus status,
        string? note)
    {
        if (Definitions.All(d => !string.Equals(d.Id, stepId, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException($"Unknown commissioning step: {stepId}", nameof(stepId));

        string canonicalId = Definitions.First(d => string.Equals(d.Id, stepId, StringComparison.OrdinalIgnoreCase)).Id;
        record.Steps[canonicalId] = new CommissioningStepRecord
        {
            Status = status,
            OperatorNote = note?.Trim() ?? string.Empty,
            VerifiedAtUtc = status == CommissioningStepStatus.Pending ? null : DateTimeOffset.UtcNow
        };
    }

    public static void ResetProfile(ProfileCommissioningRecord record)
    {
        record.Steps.Clear();
    }

    public static void CompleteRemainingForSimulation(ProfileCommissioningRecord record)
    {
        foreach (var def in Definitions)
        {
            if (record.Steps.TryGetValue(def.Id, out var existing) &&
                existing.Status == CommissioningStepStatus.Passed)
            {
                continue;
            }

            record.Steps[def.Id] = new CommissioningStepRecord
            {
                Status = CommissioningStepStatus.Passed,
                OperatorNote = "[Simulação] Ultrapassado em modo simulação — validar fisicamente na máquina real antes de cortar.",
                VerifiedAtUtc = DateTimeOffset.UtcNow
            };
        }
    }

    public sealed record StepCheckOutcome(
        bool Passed,
        CommissioningStepStatus Status,
        string Message,
        List<string> Checks,
        string OperatorNote);

    public static bool CanRunStep(ProfileCommissioningRecord? record, string stepId)
    {
        var def = Definitions.FirstOrDefault(d => string.Equals(d.Id, stepId, StringComparison.OrdinalIgnoreCase));
        if (def == null) return false;
        if (def.Order <= 1) return true;

        var prevDef = Definitions.FirstOrDefault(d => d.Order == def.Order - 1);
        if (prevDef == null || record == null) return false;

        return record.Steps.TryGetValue(prevDef.Id, out var prevRec) &&
               prevRec.Status == CommissioningStepStatus.Passed;
    }

    public static StepCheckOutcome EvaluateStep1Dlls(
        bool is64BitProcess,
        bool gtsAvailable,
        string? gtsDllPath,
        bool mvAvailable,
        string? mvDllPath,
        bool allowWithoutCamera = true,
        string? mv32BitPath = null)
    {
        var checks = new List<string>
        {
            is64BitProcess
                ? "Processo Windows 64-bit (x64): OK"
                : "Processo 32-bit detectado (requer execução 64-bit x64)",
            gtsAvailable
                ? $"Googoltech gts.dll x64 encontrada: {gtsDllPath}"
                : "Googoltech gts.dll NÃO encontrada (colocar gts.dll 64-bit na pasta da app ou TPSParameters)",
            mvAvailable
                ? $"Hikvision MvCameraControl.dll x64 encontrada: {mvDllPath}"
                : !string.IsNullOrWhiteSpace(mv32BitPath)
                    ? $"Aviso: encontrada apenas versão 32-bit em {mv32BitPath} — o BladeFlow requer 64-bit (Win64_x64\\MvCameraControl.dll). Instala o MVS x64 ou usa 'Localizar MvCameraControl.dll...'."
                    : allowWithoutCamera
                        ? "Aviso (opcional): Hikvision MvCameraControl.dll ausente — movimento GTS pronto; instala o Hikvision MVS x64 ou usa 'Localizar MvCameraControl.dll...' apenas se a máquina tiver câmara CCD."
                        : "Hikvision MvCameraControl.dll NÃO encontrada (instalar MVS Runtime x64 ou avançar sem CCD se não tiver câmara)"
        };

        if (!is64BitProcess || !gtsAvailable)
        {
            string msg = !is64BitProcess
                ? "Falha no Passo 1: o processo não está a correr em 64-bit (x64)."
                : "Falha no Passo 1: biblioteca nativa gts.dll (64-bit) não encontrada.";
            return new StepCheckOutcome(false, CommissioningStepStatus.Failed, msg, checks, msg);
        }

        if (!mvAvailable && !allowWithoutCamera)
        {
            string msg = "Falha no Passo 1: gts.dll OK, mas MvCameraControl.dll não foi encontrada. Instala o Hikvision MVS x64 ou usa 'Avançar sem Câmara CCD'.";
            return new StepCheckOutcome(false, CommissioningStepStatus.Failed, msg, checks, "MvCameraControl.dll ausente");
        }

        string okMsg = !mvAvailable
            ? "Passo 1 validado — gts.dll x64 pronta (MvCameraControl.dll ausente; câmara CCD opcional)."
            : "Passo 1 validado e bloqueado — bibliotecas nativas GTS e Hikvision CCD prontas.";

        string okNote = !mvAvailable
            ? $"gts.dll OK ({gtsDllPath}) · sem MvCameraControl.dll (CCD opcional)"
            : $"gts.dll OK ({gtsDllPath}) · MvCameraControl.dll OK ({mvDllPath})";

        return new StepCheckOutcome(
            true,
            CommissioningStepStatus.Passed,
            okMsg,
            checks,
            okNote);
    }

    public static StepCheckOutcome EvaluateStep2GtsReadOnly(
        ControllerState state,
        bool connectSucceeded,
        string? connectError = null)
    {
        var checks = new List<string>();
        bool isGts = connectSucceeded &&
                     state.Mode == ControllerMode.GtsHardware &&
                     state.RunState != MachineRunState.Disconnected;

        if (!isGts)
        {
            string reason = string.IsNullOrWhiteSpace(connectError)
                ? state.StatusMessage
                : connectError;
            checks.Add($"Ligação à placa GTS falhou: {reason}");
            checks.Add("Servos mantidos desligados em segurança.");
            string failMsg = $"Falha no Passo 2: não foi possível ligar à placa GTS ({reason}).";
            return new StepCheckOutcome(false, CommissioningStepStatus.Failed, failMsg, checks, failMsg);
        }

        checks.Add("Placa Googoltech GTS ligada em modo Máquina Real.");
        checks.Add(state.MonitorOnly ? "Modo Só Leitura ACTIVO (seguro)." : "Aviso: Só Leitura inactivo.");
        checks.Add(!state.ServoEnabled ? "Servos DESLIGADOS (motores sem energia)." : "Aviso: servos activos.");
        checks.Add($"Posições lidas: X={state.X:0.00} · Y={state.Y:0.00} · Z={state.Z:0.00} mm · A={state.AngleDeg:0.0}°");
        checks.Add($"Sinais placa: DI=0x{state.Io.RawDiMask:X4} · DO=0x{state.Io.RawDoMask:X4} · Lim+=0x{state.Io.LimitPosMask:X2} · Lim-=0x{state.Io.LimitNegMask:X2} · Home=0x{state.Io.HomeMask:X2}");

        if (!state.MonitorOnly || state.ServoEnabled)
        {
            string unsafeMsg = "Falha de segurança no Passo 2: placa não ficou em Só Leitura com servos desligados.";
            return new StepCheckOutcome(false, CommissioningStepStatus.Failed, unsafeMsg, checks, unsafeMsg);
        }

        string okMsg = $"Passo 2 validado — GTS ligada em Só Leitura (DI=0x{state.Io.RawDiMask:X4}).";
        string okNote = $"X={state.X:0.0}, Y={state.Y:0.0}, Z={state.Z:0.0}, DI=0x{state.Io.RawDiMask:X4}";
        return new StepCheckOutcome(true, CommissioningStepStatus.Passed, okMsg, checks, okNote);
    }

    public static DiagnosticReport BuildDiagnosticReport(
        string appVersion,
        MachineProfile profile,
        ControllerState state,
        HardwareSafetyOptions safetyOptions,
        SpindleConfig spindleConfig,
        bool gtsAvailable,
        string? gtsDllPath,
        bool mvAvailable,
        string? mvDllPath,
        AlignmentResult? lastAlignment,
        ProfileCommissioningRecord? savedCommissioning,
        IReadOnlyList<string> recentLogs)
    {
        var snapshot = Evaluate(
            profile,
            state,
            gtsAvailable,
            gtsDllPath,
            mvAvailable,
            mvDllPath,
            lastAlignment,
            savedCommissioning);

        return new DiagnosticReport
        {
            GeneratedAtUtc = DateTimeOffset.UtcNow,
            AppVersion = appVersion,
            OsDescription = RuntimeInformation.OSDescription,
            ProcessArchitecture = RuntimeInformation.ProcessArchitecture.ToString(),
            ProfileId = profile.Id,
            ProfileName = profile.Name,
            ModelType = profile.ModelType,
            TableWidthMm = profile.TableWidthMm,
            TableHeightMm = profile.TableHeightMm,
            GtsAvailable = gtsAvailable,
            GtsDllPath = gtsDllPath,
            MvAvailable = mvAvailable,
            MvDllPath = mvDllPath,
            ControllerState = state,
            SafetyOptions = safetyOptions.Normalize(),
            SpindleConfig = spindleConfig,
            LastAlignment = lastAlignment,
            Commissioning = snapshot,
            RecentLogs = recentLogs.ToList()
        };
    }

    public static string FormatDiagnosticMarkdown(DiagnosticReport r)
    {
        var sb = new StringBuilder();
        var inv = CultureInfo.InvariantCulture;

        sb.AppendLine("# Relatório de Diagnóstico — BladeFlow CNC");
        sb.AppendLine();
        sb.AppendLine($"- **Data/Hora (UTC):** {r.GeneratedAtUtc:yyyy-MM-dd HH:mm:ss} UTC");
        sb.AppendLine($"- **Versão da Aplicação:** v{r.AppVersion}");
        sb.AppendLine($"- **Sistema Operativo / Arquitectura:** {r.OsDescription} ({r.ProcessArchitecture})");
        sb.AppendLine($"- **Perfil Activo:** {r.ProfileName} (`{r.ProfileId}` · {r.ModelType} · {r.TableWidthMm.ToString("0.#", inv)}×{r.TableHeightMm.ToString("0.#", inv)} mm)");
        sb.AppendLine();

        sb.AppendLine("## Bibliotecas Nativas (64-bit)");
        sb.AppendLine($"- **Googoltech (`gts.dll`):** {(r.GtsAvailable ? "Detectada" : "Não encontrada")} — `{r.GtsDllPath ?? "N/D"}`");
        sb.AppendLine($"- **Hikvision MVS (`MvCameraControl.dll`):** {(r.MvAvailable ? "Detectada" : "Não encontrada")} — `{r.MvDllPath ?? "N/D"}`");
        sb.AppendLine();

        sb.AppendLine("## Estado do Controlador & Segurança");
        sb.AppendLine($"- **Modo:** {r.ControllerState.Mode} | **Estado:** {r.ControllerState.RunState}");
        sb.AppendLine($"- **Só Leitura:** {(r.SafetyOptions.MonitorOnly ? "Sim" : "Não")} | **Limite Velocidade:** {r.SafetyOptions.SpeedLimitPercent}%");
        sb.AppendLine($"- **Polaridades:** E-Stop Active-Low=`{r.SafetyOptions.EStopActiveLow}`, Anticolisão Active-Low=`{r.SafetyOptions.CollisionActiveLow}`, Saídas Active-Low=`{r.SafetyOptions.OutputsActiveLow}`");
        sb.AppendLine($"- **Posição (mm):** X={r.ControllerState.X.ToString("0.00", inv)}, Y={r.ControllerState.Y.ToString("0.00", inv)}, Z={r.ControllerState.Z.ToString("0.00", inv)}, A={r.ControllerState.AngleDeg.ToString("0.0", inv)}°");
        sb.AppendLine($"- **Máscaras I/O:** DI=`0x{r.ControllerState.Io.RawDiMask:X4}` | DO=`0x{r.ControllerState.Io.RawDoMask:X4}` | Lim+=`0x{r.ControllerState.Io.LimitPosMask:X2}` | Lim-=`0x{r.ControllerState.Io.LimitNegMask:X2}` | Alarme=`0x{r.ControllerState.Io.AlarmMask:X2}`");
        sb.AppendLine();

        sb.AppendLine("## Fresa / Spindle (Modbus RS-485)");
        sb.AppendLine($"- **Activo:** {(r.SpindleConfig.Enabled ? "Sim" : "Não")} | **Porta:** {r.SpindleConfig.ComPort} @ {r.SpindleConfig.BaudRate} bps | **Escravo:** {r.SpindleConfig.SlaveAddress} | **RPM Máx.:** {r.SpindleConfig.MaxRpm}");
        sb.AppendLine();

        sb.AppendLine("## Alinhamento CCD");
        if (r.LastAlignment == null)
        {
            sb.AppendLine("- Sem alinhamento registado nesta sessão.");
        }
        else
        {
            sb.AppendLine($"- **Sucesso:** {(r.LastAlignment.Success ? "Sim" : "Não")} | **Marcas:** {r.LastAlignment.MarksUsed} | **Erro Máx.:** {r.LastAlignment.MaxResidualMm.ToString("0.000", inv)} mm | **RMS:** {r.LastAlignment.RmsErrorMm.ToString("0.000", inv)} mm");
            sb.AppendLine($"- **Mensagem:** {r.LastAlignment.Message}");
        }
        sb.AppendLine();

        sb.AppendLine($"## Checklist de Validação Progressiva ({r.Commissioning.CompletedCount}/{r.Commissioning.TotalCount})");
        sb.AppendLine();
        sb.AppendLine("| # | Passo | Estado | Verificação Automática | Nota do Operador |");
        sb.AppendLine("|---|---|---|---|---|");
        foreach (var step in r.Commissioning.Steps)
        {
            string statusLabel = step.Status switch
            {
                CommissioningStepStatus.Passed => "Validado OK",
                CommissioningStepStatus.Failed => "Falhou",
                CommissioningStepStatus.Skipped => "Ignorado",
                _ => "Pendente"
            };
            string autoLabel = step.AutoCheckPassed ? "OK" : "A aguardar";
            string note = string.IsNullOrWhiteSpace(step.OperatorNote) ? "-" : step.OperatorNote.Replace("|", "/");
            sb.AppendLine($"| {step.Order} | {step.Title} | {statusLabel} | {autoLabel} ({step.AutoCheckDetail.Replace("|", "/")}) | {note} |");
        }
        sb.AppendLine();

        sb.AppendLine("## Registo Recente de Eventos");
        if (r.RecentLogs.Count == 0)
        {
            sb.AppendLine("- Sem eventos registados.");
        }
        else
        {
            foreach (string line in r.RecentLogs)
                sb.AppendLine($"- {line}");
        }

        return sb.ToString();
    }

    private static (bool AutoOk, string Detail) EvaluateStepAutoCheck(
        string stepId,
        ControllerState state,
        bool gtsAvailable,
        string? gtsDllPath,
        bool mvAvailable,
        string? mvDllPath,
        AlignmentResult? alignment,
        string? mv32BitPath = null)
    {
        switch (stepId)
        {
            case "env_dlls":
            {
                bool ok = gtsAvailable;
                string gtsTxt = gtsAvailable ? $"gts.dll OK ({gtsDllPath})" : "gts.dll ausente";
                string mvTxt = mvAvailable
                    ? $"MvCameraControl.dll OK ({mvDllPath})"
                    : !string.IsNullOrWhiteSpace(mv32BitPath)
                        ? $"MvCameraControl.dll 32-bit encontrada em {mv32BitPath} (requer 64-bit Win64_x64)"
                        : "MvCameraControl.dll ausente (câmara CCD opcional)";
                return (ok, $"{gtsTxt} · {mvTxt}");
            }
            case "gts_readonly":
            {
                bool ok = state.Mode == ControllerMode.GtsHardware
                          && state.MonitorOnly
                          && state.RunState != MachineRunState.Disconnected;
                return (ok, ok
                    ? "Placa GTS ligada em modo Só Leitura."
                    : "Ligue Máquina Real com Só Leitura activo para ler os sinais da placa.");
            }
            case "safety_inputs":
            {
                bool ok = state.Mode == ControllerMode.GtsHardware
                          && !state.Io.EStopActive
                          && !state.Io.CollisionTriggered;
                if (state.Mode != ControllerMode.GtsHardware)
                    return (false, "Requer ligação à placa GTS real para validar entradas físicas.");
                if (state.Io.EStopActive || state.Io.CollisionTriggered)
                    return (false, "E-Stop ou anticolisão actualmente activo.");
                return (ok, "Entradas E-Stop e anticolisão em repouso na placa GTS.");
            }
            case "io_outputs":
            {
                bool ok = state.MonitorOnly || !state.ServoEnabled;
                return (ok, ok
                    ? $"Pronto para testar saídas com segurança (DO=0x{state.Io.RawDoMask:X4})."
                    : "Recomenda-se desligar servos antes de testar saídas I/O.");
            }
            case "servos_jog_10":
            {
                bool ok = state.Mode == ControllerMode.GtsHardware
                          && !state.MonitorOnly
                          && state.ServoEnabled
                          && state.SpeedLimitPercent <= 10;
                return (ok, ok
                    ? "Servos activos com limite de segurança a 10%."
                    : "Desactive Só Leitura, defina 10% de velocidade e ligue os servos.");
            }
            case "homing_aki":
            {
                bool ok = state.IsHomed;
                return (ok, ok
                    ? $"Referência Home concluída (AKI Z={state.CalibratedToolZ:0.00} mm)."
                    : "Execute o Homing completo antes de iniciar trabalhos.");
            }
            case "dry_run_air":
            {
                bool ok = state.DryRunActive || state.JobProgress >= 0.99;
                return (ok, ok
                    ? "Corte no Ar ou ciclo completo verificado."
                    : "Active Corte no Ar e simule/execute um percurso de teste.");
            }
            case "ccd_alignment":
            {
                bool ok = alignment != null && alignment.Success && alignment.MaxResidualMm <= 0.5;
                if (alignment == null)
                    return (false, "Ainda sem leitura e alinhamento CCD nesta sessão.");
                return (ok, alignment.Success
                    ? $"Alinhamento com erro máx. {alignment.MaxResidualMm:0.000} mm."
                    : $"Alinhamento falhou: {alignment.Message}");
            }
            default:
                return (false, "Estado desconhecido.");
        }
    }
}
