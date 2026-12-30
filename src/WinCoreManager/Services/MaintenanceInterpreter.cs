using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using WinCoreManager.Models;
using static WinCoreManager.Models.MaintenanceFinding;

namespace WinCoreManager.Services;

internal static partial class MaintenanceInterpreter
{
    private const int RebootRequired = 3010;
    private const int WmiRepositoryInconsistentCode = 1358;
    private const uint AccessDeniedHResult = 0x80070005;
    private const uint SourceMissingHResult = 0x800F081F;
    private const uint SourceDownloadHResult = 0x800F0906;
    private const uint ImageUnserviceableHResult = 0x800F0830;
    private static readonly string[] FullRepairTools = ["dism_restorehealth", "sfc_scannow"];

    public static MaintenanceDiagnostic Interpret(MaintenanceOutcome outcome)
    {
        if (outcome.Status == MaintenanceStatus.Cancelled)
            return new(Cancelled);
        // The reservation can require recovery after a confirmed reboot result. Reading that
        // result here must never advance the repair or release the reservation.
        var restartCapableDism = outcome.Tool.Key is "dism_restorehealth" or "dism_restorehealth_local" or "dism_startcomponentcleanup";
        var observedRestart = restartCapableDism && outcome.ExitCode == RebootRequired &&
            outcome.Process is { HasExitCode: true, Cancelled: false, Interrupted: false, StartFailed: false,
                Observation.IsConclusive: true };
        if (outcome.Status == MaintenanceStatus.Interrupted && !observedRestart)
            return new(Interrupted);
        if (outcome.Process is null || outcome.Process.StartFailed)
            return new(outcome.Process?.StartErrorCode is 5 or 740 ? AccessDenied : StartFailed);
        if (outcome.ExitCode is not int code)
            return new(Inconclusive);
        if (outcome.Process.OutputIncomplete)
            return new(Inconclusive, restartCapableDism && code == RebootRequired);

        var evidence = new Evidence(outcome.Process);
        return outcome.Tool.Key switch
        {
            "sfc_verifyonly" => Sfc(evidence, code, repair: false),
            "sfc_scannow" => Sfc(evidence, code, repair: true),
            "dism_checkhealth" or "dism_scanhealth" => Dism(evidence, code, repair: false),
            "dism_analyzecomponentstore" => DismAnalyze(evidence, code),
            "dism_restorehealth" or "dism_restorehealth_local" => Dism(evidence, code, repair: true),
            "dism_startcomponentcleanup" => DismCleanup(evidence, code),
            "chkdsk_scan" when OnlineScanArguments().IsMatch(outcome.Arguments ?? "") => Disk(evidence, code),
            "flushdns" => Dns(evidence, code),
            "winsock_reset" => Winsock(evidence, code),
            "wmi_verifyrepository" => Wmi(evidence, code),
            _ => new(Inconclusive),
        };
    }

    public static MaintenanceSummary FullRepair(IReadOnlyList<MaintenanceOutcome> outcomes)
    {
        var phases = FullRepairTools.Select(key =>
        {
            var tool = MaintenanceService.Tools.Single(tool => tool.Key == key);
            var outcome = outcomes.FirstOrDefault(result => result.Tool.Key == key);
            return new MaintenancePhase(key, tool.DisplayName, outcome is null ? new(NotRun) : Interpret(outcome),
                outcome?.Process is { StartFailed: false });
        }).ToArray();

        var dism = phases[0].Diagnostic;
        var sfc = phases[1].Diagnostic;
        var finding = (dism.Finding, sfc.Finding) switch
        {
            (DismRestored or DismClean, SfcRepaired or SfcClean) => FullCompleted,
            (Cancelled, _) or (_, Cancelled) => Cancelled,
            (Interrupted, _) or (_, Interrupted) => Interrupted,
            (Inconclusive, _) or (_, Inconclusive) => Inconclusive,
            (DismRestored or DismClean or DismPartial, _) or (_, SfcRepaired or SfcPartial) => FullPartial,
            _ => FullFailed,
        };
        return new(MaintenanceSummary.FullRepairKey, null,
            new(finding, dism.RestartRequired || sfc.RestartRequired), phases);
    }

    private static MaintenanceDiagnostic Sfc(Evidence evidence, int code, bool repair)
    {
        var clean = evidence.Has("windows resource protection did not find any integrity violations",
            "a protecao de recursos do windows nao encontrou nenhuma violacao de integridade",
            "proteccion de recursos de windows no encontro ninguna infraccion de integridad",
            "proteccion de recursos de windows no encontro ninguna violacion de integridad");
        var violations = evidence.Has("windows resource protection found integrity violations",
            "a protecao de recursos do windows encontrou violacoes de integridade",
            "proteccion de recursos de windows encontro infracciones de integridad",
            "proteccion de recursos de windows encontro violaciones de integridad");
        var repaired = evidence.Has("windows resource protection found corrupt files and successfully repaired them",
            "a protecao de recursos do windows encontrou arquivos corrompidos e os reparou com exito",
            "a protecao de recursos do windows encontrou arquivos corrompidos e os reparou com sucesso",
            "proteccion de recursos de windows encontro archivos danados y los reparo correctamente",
            "proteccion de recursos de windows encontro archivos danados y los reparo con exito");
        var unrepaired = evidence.Has("windows resource protection found corrupt files but was unable to fix some of them",
            "a protecao de recursos do windows encontrou arquivos corrompidos, mas nao conseguiu corrigir alguns deles",
            "a protecao de recursos do windows encontrou arquivos corrompidos, mas nao pode corrigir alguns deles",
            "proteccion de recursos de windows encontro archivos danados pero no pudo corregir algunos de ellos",
            "proteccion de recursos de windows encontro archivos danados pero no pudo reparar algunos de ellos");
        var partial = evidence.Has("windows resource protection found corrupt files and successfully repaired some of them",
            "a protecao de recursos do windows encontrou arquivos corrompidos e reparou alguns deles",
            "proteccion de recursos de windows encontro archivos danados y reparo correctamente algunos de ellos",
            "proteccion de recursos de windows encontro archivos danados y reparo algunos de ellos");
        var restart = evidence.Has("there is a system repair pending which requires reboot to complete",
            "ha um reparo de sistema pendente que requer a reinicializacao para ser concluido",
            "ha um reparo do sistema pendente que requer reinicializacao para ser concluido",
            "ha um reparo de sistema pendente; e preciso reinicializar o computador para concluir a operacao",
            "ha um reparo de sistema pendente que requer uma reinicializacao para ser concluido",
            "hay una reparacion del sistema pendiente que requiere reiniciar",
            "hay una reparacion del sistema pendiente que requiere un reinicio",
            "hay una reparacion pendiente del sistema que requiere reiniciar para completarse");
        var failed = evidence.Has("windows resource protection could not perform the requested operation",
            "a protecao de recursos do windows nao pode executar a operacao solicitada",
            "a protecao de recursos do windows nao pode executar a opercao solicitada", // Windows PT-BR ships this typo
            "a protecao de recursos do windows nao conseguiu executar a operacao solicitada",
            "windows resource protection could not start the repair service",
            "a protecao de recursos do windows nao pode iniciar o servico de reparo",
            "proteccion de recursos de windows no pudo realizar la operacion solicitada",
            "proteccion de recursos de windows no pudo iniciar el servicio de reparacion");
        var finding = Resolve(
            (clean, SfcClean), (violations && !(unrepaired || partial), SfcViolations),
            (repaired, SfcRepaired), (unrepaired && !partial, SfcUnrepaired),
            (partial, SfcPartial), (failed || restart, SfcOperationFailed));
        if ((!repair && finding is SfcRepaired or SfcPartial or SfcUnrepaired) ||
            (finding is SfcClean or SfcRepaired && code != 0) ||
            (finding is SfcViolations or SfcUnrepaired or SfcPartial && code is not (0 or 1)))
            finding = Inconclusive;
        return new(finding, restart);
    }

    private static MaintenanceDiagnostic Dism(Evidence evidence, int code, bool repair)
    {
        var clean = evidence.Has("no component store corruption detected",
            "nenhuma corrupcao de repositorio de componentes detectada",
            "nenhuma corrupcao do repositorio de componentes detectada",
            "nenhuma corrupcao detectada no repositorio de componentes",
            "nenhuma corrupcao do armazenamento de componentes detectada",
            "no se detecto ninguna corrupcion del almacen de componentes",
            "no se detecto corrupcion en el almacen de componentes",
            "no se detectaron danos en el almacen de componentes");
        var repairable = evidence.Has("the component store is repairable",
            "o repositorio de componentes pode ser reparado", "o armazenamento de componentes e reparavel",
            "o armazenamento de componentes pode ser reparado", "o repositorio de componentes e reparavel",
            "el almacen de componentes se puede reparar", "el almacen de componentes es reparable");
        // This failure names two possible causes, so it proves neither of them.
        var ambiguousFailure = evidence.Has(
            "either the repair source was not found or the component store cannot be repaired",
            "a fonte do reparo nao foi encontrada ou o repositorio de componentes nao pode ser reparado");
        var notRepairable = evidence.HasError(code, ImageUnserviceableHResult) || !ambiguousFailure &&
            evidence.Has("the component store cannot be repaired", "the component store is not repairable",
                "o repositorio de componentes nao pode ser reparado", "o armazenamento de componentes nao pode ser reparado",
                "el almacen de componentes no se puede reparar", "el almacen de componentes no es reparable");
        var restored = evidence.Has("the restore operation completed successfully",
            "operacao de restauracao concluida com exito",
            "a operacao de restauracao foi concluida com exito", "a operacao de restauracao foi concluida com sucesso",
            "la operacion de restauracion se completo correctamente", "la operacion de restauracion se completo con exito");
        var sourceMissing = evidence.HasError(code, SourceMissingHResult, SourceDownloadHResult) ||
            evidence.Has("the source files could not be found", "the source files could not be downloaded",
                "nao foi possivel localizar os arquivos de origem", "os arquivos de origem nao puderam ser encontrados",
                "nao foi possivel encontrar os arquivos de origem", "nao foi possivel baixar os arquivos de origem",
                "os arquivos de origem nao foram encontrados", "nao foi possivel fazer o download dos arquivos de origem",
                "no se pudieron encontrar los archivos de origen", "no se pudieron descargar los archivos de origen",
                "no se pudo encontrar los archivos de origen");
        var restart = repair && (code == RebootRequired ||
            evidence.Has("a restart is required to complete the operation", "restart windows to complete this operation",
                "e necessario reiniciar para concluir a operacao", "reinicie o windows para concluir esta operacao",
                "es necesario reiniciar para completar la operacion", "reinicie windows para completar esta operacion",
                "se requiere reiniciar para completar la operacion"));
        var failed = evidence.Has("the restore operation failed", "a operacao de restauracao falhou",
            "falha na operacao de restauracao",
            "nao foi possivel concluir a operacao de restauracao",
            "error en la operacion de restauracion", "la operacion de restauracion fallo",
            "no se pudo completar la operacion de restauracion");
        var access = code is 5 or 740 || evidence.HasError(code, AccessDeniedHResult);
        var badArguments = code == 87;
        var partial = repair && evidence.HasPartialDismCounts();
        var finding = Resolve(
            (clean, DismClean), (repairable && !partial, repair ? DismRepairPending : DismRepairable), (notRepairable, DismNotRepairable),
            (restored && repair && !clean, DismRestored), (sourceMissing && !partial, DismSourceMissing), (partial, DismPartial),
            (access, AccessDenied), (badArguments, DismInvalidArguments),
            (failed && repair && !(sourceMissing || partial || notRepairable || access || badArguments), DismRepairFailed));
        if ((finding is DismClean or DismRepairable or DismRestored or DismRepairPending && code != 0 && !(repair && code == RebootRequired)) ||
            (!repair && restored))
            finding = Inconclusive;
        return new(finding, restart, finding == DismPartial && sourceMissing);
    }

    private static MaintenanceDiagnostic DismAnalyze(Evidence evidence, int code)
    {
        var recommended = evidence.Has(
            "component store cleanup recommended : yes", "component store cleanup recommended: yes",
            "limpeza do repositorio de componentes recomendada : sim", "limpeza do repositorio de componentes recomendada: sim",
            "limpeza do armazenamento de componentes recomendada : sim", "limpeza do armazenamento de componentes recomendada: sim",
            "limpieza de almacen de componentes recomendada : si", "limpieza de almacen de componentes recomendada: si",
            "limpieza del almacen de componentes recomendada : si", "limpieza del almacen de componentes recomendada: si");
        var notNeeded = evidence.Has(
            "component store cleanup recommended : no", "component store cleanup recommended: no",
            "limpeza do repositorio de componentes recomendada : nao", "limpeza do repositorio de componentes recomendada: nao",
            "limpeza do armazenamento de componentes recomendada : nao", "limpeza do armazenamento de componentes recomendada: nao",
            "limpieza de almacen de componentes recomendada : no", "limpieza de almacen de componentes recomendada: no",
            "limpieza del almacen de componentes recomendada : no", "limpieza del almacen de componentes recomendada: no");
        var access = code is 5 or 740 || evidence.HasError(code, AccessDeniedHResult);
        var badArguments = code == 87;

        if (recommended && notNeeded) return new(Inconclusive);
        if (access && (recommended || notNeeded)) return new(Inconclusive);
        if (access) return new(AccessDenied);
        if (badArguments) return new(DismInvalidArguments);
        if ((recommended || notNeeded) && code != 0) return new(Inconclusive);
        if (recommended) return new(DismCleanupRecommended);
        if (notNeeded) return new(DismCleanupNotNeeded);
        return code == 0 ? new(Inconclusive) : new(DismAnalyzeFailed);
    }

    private static MaintenanceDiagnostic DismCleanup(Evidence evidence, int code)
    {
        var completed = evidence.Has(
            "the operation completed successfully",
            "a operacao foi concluida com exito", "a operacao foi concluida com sucesso",
            "la operacion se completo correctamente", "la operacion se completo con exito");
        var failed = evidence.Has(
            "the cleanup operation failed", "an error occurred",
            "ocorreu um erro", "a operacao de limpeza falhou",
            "se produjo un error", "la operacion de limpieza fallo");
        var access = code is 5 or 740 || evidence.HasError(code, AccessDeniedHResult);
        var badArguments = code == 87;
        var restart = code == RebootRequired || evidence.Has(
            "a restart is required to complete the operation", "restart windows to complete this operation",
            "e necessario reiniciar para concluir a operacao", "reinicie o windows para concluir esta operacao",
            "es necesario reiniciar para completar la operacion", "reinicie windows para completar esta operacion",
            "se requiere reiniciar para completar la operacion");

        if (access) return new(AccessDenied);
        if (badArguments) return new(DismInvalidArguments);
        if (completed && failed) return new(Inconclusive, restart);
        if (completed && code is 0 or RebootRequired) return new(DismCleanupCompleted, restart);
        if (code is not (0 or RebootRequired) || failed) return new(DismCleanupFailed, restart);
        return new(Inconclusive, restart);
    }

    private static MaintenanceDiagnostic Winsock(Evidence evidence, int code)
    {
        var reset = evidence.Has(
            "sucessfully reset the winsock catalog", "successfully reset the winsock catalog",
            "catalogo winsock redefinido com exito", "catalogo winsock redefinido com sucesso",
            "catalogo do winsock redefinido com exito", "catalogo do winsock redefinido com sucesso",
            "redefinicao do catalogo winsock bem-sucedida",
            "el catalogo winsock se restablecio correctamente", "el catalogo de winsock se restablecio correctamente",
            "se restablecio correctamente el catalogo winsock", "se restablecio correctamente el catalogo de winsock");
        var access = code is 5 or 740 || evidence.HasError(code, AccessDeniedHResult) ||
            evidence.Has("the requested operation requires elevation", "access is denied",
                "a operacao solicitada requer elevacao", "acesso negado",
                "la operacion solicitada requiere elevacion", "acceso denegado");

        if (access && reset) return new(Inconclusive);
        if (access) return new(AccessDenied);
        if (reset && code != 0) return new(Inconclusive);
        if (reset) return new(WinsockReset, RestartRequired: true);
        return code == 0 ? new(Inconclusive) : new(WinsockFailed);
    }

    private static MaintenanceDiagnostic Disk(Evidence evidence, int code)
    {
        var clean = evidence.Has("windows has scanned the file system and found no problems",
            "nao ha problemas no sistema de arquivos",
            "o windows examinou o sistema de arquivos e nao encontrou problemas",
            "o windows verificou o sistema de arquivos e nao encontrou problemas",
            "o windows verificou o sistema de arquivos e nao encontrou nenhum problema",
            "windows ha examinado el sistema de archivos y no ha encontrado problemas",
            "windows examino el sistema de archivos y no encontro problemas");
        var changes = evidence.Has("windows has made corrections to the file system",
            "windows has found problems and they were all fixed online",
            "o windows encontrou problemas e todos foram resolvidos online",
            "o windows fez correcoes no sistema de arquivos", "o windows realizou correcoes no sistema de arquivos",
            "windows ha realizado correcciones en el sistema de archivos",
            "windows realizo correcciones en el sistema de archivos");
        var problems = evidence.Has("windows found problems with the file system",
            "o windows encontrou problemas no sistema de arquivos",
            "o windows verificou o sistema de arquivos e encontrou problemas",
            "windows ha encontrado problemas en el sistema de archivos",
            "windows encontro problemas en el sistema de archivos");
        var offline = evidence.Has("windows has found problems that must be fixed offline",
            "o windows encontrou problemas que devem ser resolvidos offline",
            "os problemas restantes devem ser resolvidos offline",
            "o windows encontrou problemas que devem ser corrigidos offline",
            "o windows encontrou problemas que precisam ser corrigidos offline",
            "please run chkdsk /spotfix", "please run \"chkdsk /spotfix\"", "please run chkdsk /f to fix",
            "please run chkdsk /scan to find the problems and queue them for repair",
            "execute \"chkdsk /spotfix\"", "execute \"chkdsk /f\"", "\"chkdsk /f\" exigido",
            "execute chkdsk /scan para encontrar os problemas",
            "execute chkdsk /spotfix", "execute chkdsk /f para corrigir",
            "windows ha encontrado problemas que deben corregirse sin conexion",
            "windows encontro problemas que deben corregirse sin conexion",
            "ejecute chkdsk /spotfix", "ejecute chkdsk /f para corregir",
            "ejecute chkdsk /scan para encontrar los problemas");
        var access = evidence.Has("cannot open volume for direct access", "cannot lock current drive",
            "access denied as you do not have sufficient privileges", "nao e possivel abrir o volume para acesso direto",
            "nao e possivel bloquear a unidade atual", "acesso negado porque voce nao tem privilegios suficientes",
            "acesso negado, pois voce nao tem privilegios suficientes",
            "no se puede abrir el volumen para acceso directo", "no se puede bloquear la unidad actual",
            "acceso denegado porque no tiene privilegios suficientes");
        var finding = Resolve((clean, DiskClean), (changes, DiskRepaired), (problems && !offline && !changes, DiskProblems),
            (offline, DiskOfflineRepair), (access, AccessDenied));
        if ((finding == DiskClean && code != 0) || (finding == DiskRepaired && code != 1) ||
            (finding is DiskProblems or DiskOfflineRepair && code is not (2 or 3)))
            finding = Inconclusive;
        return new(finding);
    }

    private static MaintenanceDiagnostic Dns(Evidence evidence, int code)
    {
        var flushed = evidence.Has("successfully flushed the dns resolver cache", "liberacao do cache do dns resolver bem-sucedida",
            "cache de resolucao de dns liberado com exito", "cache do resolvedor dns liberado com exito",
            "cache do resolvedor de dns liberado com exito", "cache de resolucao dns esvaziado com exito",
            "liberacao bem-sucedida do cache do dns resolver",
            "se vacio correctamente la cache de resolucion de dns",
            "se ha vaciado correctamente la cache de resolucion de dns",
            "vaciamiento correcto de la cache del resolver dns",
            "cache del resolver dns vaciada correctamente");
        var failed = evidence.Has("could not flush the dns resolver cache", "nao foi possivel liberar o cache do dns resolver",
            "nao foi possivel liberar o cache do resolvedor dns", "nao foi possivel limpar o cache de resolucao dns",
            "no se pudo vaciar la cache del resolver dns", "no se pudo vaciar la cache de resolucion de dns");
        return new(Resolve((flushed, code == 0 ? DnsFlushed : Inconclusive), (failed, DnsFailed)));
    }

    private static MaintenanceDiagnostic Wmi(Evidence evidence, int code)
    {
        var consistent = evidence.Has(
            "wmi repository is consistent", "repository is consistent",
            "repositorio wmi e consistente", "repositorio wmi esta consistente",
            "repositorio wmi consistente", "repositorio do wmi e consistente",
            "repositorio do wmi esta consistente", "repositorio do wmi consistente",
            "repositorio wmi es coherente", "repositorio de wmi es coherente",
            "repositorio wmi esta coherente", "repositorio de wmi esta coherente",
            "repositorio wmi es consistente", "repositorio de wmi es consistente",
            "repositorio wmi esta consistente", "repositorio de wmi esta consistente");
        var inconsistent = evidence.Has(
            "wmi repository is inconsistent", "wmi repository is not consistent",
            "repository is inconsistent", "repository is not consistent",
            "error_internal_db_corruption", "internal db corruption",
            "repositorio wmi e inconsistente", "repositorio wmi esta inconsistente",
            "repositorio wmi inconsistente", "repositorio wmi nao e consistente",
            "repositorio wmi nao esta consistente", "repositorio wmi nao consistente",
            "repositorio do wmi e inconsistente", "repositorio do wmi esta inconsistente",
            "repositorio do wmi nao e consistente", "repositorio do wmi nao esta consistente",
            "repositorio wmi es incoherente", "repositorio de wmi es incoherente",
            "repositorio wmi esta incoherente", "repositorio de wmi esta incoherente",
            "repositorio wmi no es coherente", "repositorio de wmi no es coherente",
            "repositorio wmi no esta coherente", "repositorio de wmi no esta coherente",
            "repositorio wmi es inconsistente", "repositorio de wmi es inconsistente",
            "repositorio wmi no es consistente", "repositorio de wmi no es consistente",
            "repositorio wmi no esta consistente", "repositorio de wmi no esta consistente");
        var access = code is 5 or 740 || evidence.HasError(code, AccessDeniedHResult) ||
            evidence.Has("access denied", "acesso negado", "acceso denegado",
                "permission denied", "permissao negada", "permiso denegado",
                "insufficient privileges", "privilegios insuficientes");
        if (consistent && inconsistent) return new(Inconclusive);
        if (access && (consistent || inconsistent)) return new(Inconclusive);
        if (inconsistent) return new(WmiRepositoryInconsistent);
        if (access) return new(AccessDenied);
        if (consistent && code != 0) return new(Inconclusive);
        if (consistent) return new(WmiRepositoryConsistent);
        if (code == WmiRepositoryInconsistentCode) return new(WmiRepositoryInconsistent);
        if (code == 0) return new(Inconclusive);
        return new(WmiCheckFailed);
    }

    private static MaintenanceFinding Resolve(params (bool Matches, MaintenanceFinding Finding)[] candidates)
    {
        var finding = Inconclusive;
        var matched = false;
        foreach (var candidate in candidates)
        {
            if (!candidate.Matches) continue;
            if (matched) return Inconclusive;
            finding = candidate.Finding;
            matched = true;
        }
        return finding;
    }

    private sealed class Evidence(ProcessRunResult process)
    {
        private readonly string[] _streams = [Normalize(string.Join('\n', process.Output)), Normalize(string.Join('\n', process.Errors))];

        public bool Has(params string[] phrases)
        {
            return phrases.Any(phrase => _streams.Any(stream => Regex.IsMatch(stream,
                @"(?<![\p{L}\p{N}])" + Regex.Escape(phrase) + @"(?![\p{L}\p{N}])",
                RegexOptions.CultureInvariant)));
        }

        public bool HasError(int exitCode, params uint[] codes) => codes.Any(code =>
            unchecked((uint)exitCode) == code || _streams.Any(stream => ErrorCode().Matches(stream)
                .Any(match => uint.TryParse(match.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture,
                    out var reported) && reported == code)));

        public bool HasPartialDismCounts()
        {
            return _streams.Any(stream =>
            {
                var detected = CorruptionDetected().Matches(stream);
                var repaired = CorruptionRepaired().Matches(stream);
                return detected.Count == 1 && repaired.Count == 1 &&
                    int.TryParse(detected[0].Groups[1].Value, CultureInfo.InvariantCulture, out var total) &&
                    int.TryParse(repaired[0].Groups[1].Value, CultureInfo.InvariantCulture, out var fixedCount) &&
                    fixedCount > 0 && fixedCount < total;
            });
        }

        private static string Normalize(string text)
        {
            var builder = new StringBuilder(text.Length);
            foreach (var character in text.Replace("\0", "").Replace("\uFEFF", "").Normalize(NormalizationForm.FormD))
            {
                if (CharUnicodeInfo.GetUnicodeCategory(character) != UnicodeCategory.NonSpacingMark)
                    builder.Append(char.ToLowerInvariant(character));
            }
            return Whitespaces().Replace(builder.ToString(), " ");
        }
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespaces();

    [GeneratedRegex(@"^[A-Z]:\s+/scan$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex OnlineScanArguments();

    [GeneratedRegex(@"(?:total detected corruption|total de corrupcoes detectadas|total de danos detectados|total de danos de corrupcion detectados):\s*([0-9]+)\b")]
    private static partial Regex CorruptionDetected();

    [GeneratedRegex(@"(?:total repaired corruption|total de corrupcoes reparadas|total de danos reparados|total de danos de corrupcion reparados):\s*([0-9]+)\b")]
    private static partial Regex CorruptionRepaired();

    [GeneratedRegex(@"\b(?:error|erro)\s*:\s*0x([0-9a-f]{8})\b")]
    private static partial Regex ErrorCode();
}
