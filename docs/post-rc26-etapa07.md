# RC.27 — 07 — Execução e recuperação seletivas

## Estado

Entrega técnica parcial em `feature/post-rc26-improvements`. O executável permanece em **1.0.0-rc.26**. A implementação cobre arquivos individuais em escopo permitido e itens transacionáveis do HKCU. A Etapa 07 continua aberta para a rota privilegiada de máquina e a recuperação de diretórios selecionados como unidade. A homologação manual cabe ao proprietário. A versão permanece local.

- Base documental `fa03cc9160bd14a45ab079a63f347dd33727a11f`
- Sessão `01a26517-de51-7fd0-a70c-48ecdd34b845`
- Codex baseado em GPT-6. Variante comercial e nível de raciocínio efetivo indisponíveis na sessão. Referência do pedido GPT 6.2 Sol, Extra High, complexidade 10/10.

## Contratos de execução

- **Revisão e consentimento.** A confirmação lista os objetos exatos, incluindo nomes e valores padrão do Registro. O executor seletivo reexecuta a investigação por item, compara a revisão consentida, exige ausência verificada e rejeita duplicidade ou seleção sobreposta. Seleção em massa, navegação de pastas mistas, explicações de proteção, abertura de localização e cobertura parcial continuam na revisão. Configuração, backup e licença preservam o consentimento específico. Após interrupção, os itens pendentes exigem nova revisão e autorização.
- **Arquivos.** O vínculo inclui identidade NTFS e identidade do diretório pai. O executor fixa ancestrais, verifica acesso de recuperação no pai e abre o arquivo por handle sem compartilhamento de gravação ou exclusão. O backup usa renomeação sem substituição no volume original. A verificação inclui o arquivo guardado, streams, ACL, proprietário e grupo. Caminhos indiretos, arquivos com hard links, destino ocupado, volume incompatível e escopo protegido bloqueiam a operação.
- **Registro.** O mutador transaciona o valor específico ou a chave folha exclusiva no HKCU. Verifica a origem física, visão, timestamp e bytes nativos. O backup conserva tipo e dados binários da representação nativa, inclusive valor padrão e texto expandível. A folha conserva proprietário, grupo e DACL. O mutador reabre ou mantém handles verificáveis e confirma a ausência após efetivar a transação. A recuperação exige o contexto do destino e recusa colisões. Chaves ancestrais e valores irmãos ficam preservados.
- **Diário e recuperação.** Um recibo por item vincula operação, snapshot, identidade revisada, SID, caminho, consentimento e resultado. A gravação publica checkpoints completos e os dados do Registro passam por leitura e verificação antes do commit. Em execução interrompida, o Histórico abre os recibos e permite validar um backup de arquivo recuperável por ID. Um resultado inconclusivo fica registrado como tal. A recuperação de um arquivo exige o mesmo pai, ausência do destino e integridade do conteúdo. Operações seletivas usam a reserva de alterações e o lock exclusivo do diário.
- **Execução legada.** Planejador, executor de limpeza e rota supervisionada preservam o bloqueio para os novos itens. Os itens legados mantêm o caminho de execução e recuperação existente.

## Limites

- A rota seletiva usa o token padrão e preserva os bloqueios de Program Files, ProgramData, HKLM e ramificações críticas ou redirecionadas do Registro. O executor autorizado por UAC com escopo independente e armazenamento de máquina é pendência. A validação de recusa UAC nova depende dessa rota.
- O executor seletivo opera sobre arquivos individuais. A recuperação de diretórios inteiros é pendência, inclusive diretórios vazios. Ao navegar numa pasta mista, cada filho comprovado precisa ser escolhido.
- O Registro exige transação disponível, ancestral acessível e contexto verificável. Uma interrupção entre o commit nativo e a confirmação no diário conserva o backup com estado inconclusivo. A restauração automática desse objeto fica bloqueada. Uma alteração no carimbo da chave ou do pai pode bloquear a recuperação para preservar a instalação atual.
- A recuperação tem verificação própria e depende do estado atual e das permissões do destino. Se o original reaparecer entre a movimentação e a verificação, o recibo registra resultado não confirmado. Não há confirmação de durabilidade contra perda de energia no hardware.
- Da Etapa 06 permanecem a origem do Registro consultável e copiável, sem abertura direta na chave, e a homologação sob mudança real de DPI. Os diretórios descartáveis anteriores cuja remoção foi bloqueada por política permanecem registrados na [Etapa 06](post-rc26-etapa06.md).

## Arquivos modificados

| Área | Arquivos |
| --- | --- |
| Composição, modelo e recursos | `App.xaml.cs`, `Models/ResidueModels.cs`, `Localization/Strings.resx`, `Localization/Strings.en-US.resx` |
| Serviços de resíduos | `ResidueFileGuard.cs`, `ResidueFileInvestigator.cs`, `ResidueInvestigationEvidence.cs`, `ResidueOwnershipPolicy.cs`, `ResidueProgramData.cs`, `ResidueRegistryInvestigationReader.cs`, `ResidueRegistryMutation.cs`, `ResidueRegistryMutation.Selective.cs`, `SelectiveResidueExecution.cs`, `SelectiveResidueJournal.cs` |
| Histórico, revisão e confirmação | `HistoryService.cs`, `HistoryViewModel.cs`, `MainViewModel.cs`, `ResidueScanViewModel.cs`, `ResidueCleanupConfirmDialog.xaml`, `ResidueScanWindow.xaml`, `ResidueScanWindow.xaml.cs` |
| Testes | `Rc27SelectiveExecutionTests.cs`, `ResidueSupervisedRemovalTests.cs` |
| Documentação | `post-rc26-etapa07.md`, `post-rc26-roadmap.md`, `post-rc26-backlog.md` |
