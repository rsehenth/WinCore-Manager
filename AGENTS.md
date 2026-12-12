# Instruções para agentes

## Investigação eficiente de defeitos

- Antes de investigar, defina hipóteses verificáveis, testes direcionados e critérios de parada proporcionais à gravidade e ao impacto.
- Priorize erros reproduzíveis, regressões confirmadas e riscos de segurança. Evite repetir testes ou suítes sem novas evidências ou justificativa técnica.
- Arquive defeitos históricos não reproduzidos sem declará-los corrigidos. Registre as evidências, as hipóteses e os riscos residuais; reabra a investigação quando surgirem evidências técnicas relevantes.
- Não use o arquivamento para ignorar indícios de problemas críticos de segurança, integridade ou perda de dados. Avalie o risco e tome as medidas proporcionais.
- Preserve diagnósticos úteis e seguros: limite a coleta, proteja dados sensíveis e não masque exceções originais. Documente limitações e riscos residuais.

## DFC-02

**ARQUIVADO — NÃO REPRODUZIDO RECENTEMENTE.** O erro histórico de arquivo ausente na primeira execução não foi reproduzido nas verificações recentes; sua causa raiz permanece desconhecida. Preserve a instrumentação e o histórico existentes. Reabra a investigação somente com evidências técnicas relevantes, como uma ocorrência real, log, stack trace ou reprodução confiável.

## Chamadas que derrubam o Windows

- Nunca use `RegRenameKey`, `NtRenameKey` ou `ZwRenameKey`, no produto ou em testes. No Windows 11 build 26300 o `NtRenameKey` causou três telas azuis (0x3B em `nt!CmpKeySecurityIncrementReferenceCount`, 2026-12-11). Para mover uma chave, recrie, verifique e apague pelo handle verificado, como em `ResidueRegistryMutation.MoveRegistryLeaf`.
- Os testes `Stage13B_NoAssemblyImportsRegistryKeyRename` e `RegistryRenameGuardTests` aplicam a regra sem chamar o kernel: fontes e scripts de `src`, `tests` e `tools` (comentários ignorados), importações e cadeias dos assemblies e os binários da saída de testes. `tools/Test-ReleaseChecksums.ps1` varre os binários do pacote portátil. Não os remova nem os enfraqueça.
- Não crie testes que reproduzam uma queda do sistema. Identifique o defeito lendo o código e o dump. Um teste só pode exercitar a rota corrigida.
- Cargas de E/S real de disco ficam atrás de `WINCORE_REAL_DISK_IO=1` (`[RealDiskIoFact]`). Rode a suíte inteira pelo script com log à prova de queda em `D:\Testes\WinCoreManager-TestRuns\Run-VerifiedTests.ps1`.
