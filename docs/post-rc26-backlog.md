# Backlog RC.27 — Desinstalador Avançado

O [roadmap](post-rc26-roadmap.md) fixa o diagnóstico, a arquitetura proposta e os critérios do ciclo. Os itens abaixo são sequenciais. Os nomes de arquivos novos representam pontos de extensão propostos, sujeitos ao desenho aprovado. Modelos e raciocínio são recomendações para as sessões de execução. A primeira entrega foi conduzida nesta sessão, sem delegação.

## 01 — Preparação, auditoria e decisão do proprietário

- **Objetivo e escopo.** Fixar a RC.26 pública como baseline, reproduzir os mecanismos dos relatos em laboratório e mapear reuso, lacunas e proteções.
- **Modelo e complexidade.** GPT 6.2 Sol, Extra High. Alta pela revisão de segurança e arquitetura.
- **Dependências e arquivos.** Release oficial, `AGENTS.md`, Graphify, código em `Services/Uninstaller`, view models, Histórico, `distribution/Licencas/NOTICE-BCUninstaller.md` e documentação upstream. Entregas em `docs/post-rc26-roadmap.md` e neste backlog.
- **Testes.** Casos temporários vMix e Streamlabs, suíte de resíduos direcionada e consulta local somente de existência.
- **Aceite.** Worktree e branch no commit correto. Explicações por arquivo e condição, com distinção entre mecanismos reproduzidos e dados históricos desconhecidos. Arquitetura, sequência e evidências registradas.
- **Risco e evidências.** Grafo de outro checkout e dados pós-evento limitam inferências. Registrar commit, paths consultados, 3/3 reproduções sintéticas e resultado 133 aprovados, 3 ignorados, 1 falha da suíte direcionada.
- **Estado.** Primeira entrega concluída. Aprovação do proprietário é a dependência da etapa 02.

## 02 — Identidade e snapshot pré-desinstalação

- [x] Evoluir `PostUninstallTarget` com snapshot versionado e um contrato de observações que identifica origem e objeto. Manter leitura dos dados existentes. Capturar antes do nativo e carregar em retomada com escopo de conta e retenção definidos.
- [x] Incorporar ARP bruto necessário, MSI ProductCode/contexto, WinGet e MSIX quando verificáveis, candidatos provenientes dos dois comandos e do ícone, metadados PE, aliases, caminhos, atalhos e referências de startup, Registro, classes, tarefas e serviços. Guardar identidade ou fingerprint proporcional. Ler as fontes independentes mesmo na ausência de metadados.
- **Modelo e complexidade.** GPT 6.2 Sol, Extra High. Alta pelo contrato, escopo de conta e persistência.
- **Dependências e arquivos.** 01 aprovada. `PostUninstallResidues.cs`, `PostUninstallResidueSources.cs`, `UninstallerModels.cs`, `RegistryProgramInventory.cs`, `WindowsMsiInventory.cs`, `OfficialAppx.cs`, serviços WinGet existentes, `RegisteredProgramIcon.cs`, `UninstallCommandSplitter.cs`, fontes de `Services/Startup` e `UninstallersViewModel.cs`.
- **Testes.** Snapshot com ARP completo, parcial e removido depois do nativo. Comparar contexto MSI usuário/máquina e múltiplos usuários. Falha isolada de provedor, pacote genérico, metadado adulterado, hífen/nome curto, reinício e reabertura do snapshot.
- **Aceite.** Reidentificação após remoção do ARP com trilha por fonte. Coleta segue com campos vazios e permanece limitada a informação necessária. Contrato anterior e executores nativos seguem compatíveis.
- **Riscos e evidências.** Confundir instalador com aplicação, persistir argumento confidencial, incorporar referência não confiável e interpretar mesmo ProductCode em contextos diferentes. Anexar esquema, testes de round-trip e inventário redigido de campos persistidos.
- **Estado.** Implementada e validada. Consulte a entrega, as evid?ncias e os limites de retomada. [Etapa 02](post-rc26-etapa02.md)

## 03 — Investigação de arquivos, pastas e atalhos

- [x] Investigar raízes conhecidas e personalizadas, volumes associados, AppData, Menu Iniciar, Área de Trabalho e inicialização de usuário e máquina. Registrar candidatos e cobertura por fonte.
- [x] Deduplicar caminhos, investigar descendentes sob orçamento, preservar resultados parciais e cruzar a identidade anterior com o inventário concorrente. Manter os novos candidatos em modo de consulta.
- **Estado.** Implementada e validada em fixtures de Windows. A [entrega da etapa 03](post-rc26-etapa03.md) registra cobertura, limites e evidências. A retomada em outros perfis, a política final de propriedade e a homologação em aplicativos reais pertencem às entregas correspondentes.
- **Regressão de idioma.** A Etapa 03 observou divergência de PT-BR/EN-US na execução paralela com o singleton de localização. O controle serial passou. Manter a investigação aberta até reproduzir e validar a concorrência, no escopo de localização da Etapa 06.
- **Modelo e complexidade.** GPT 6.2 Sol, High. Alta pela convergência dos dois caminhos de descoberta. DeepSeek 4.1 Flash recomendado para extensões mecânicas de fixtures.
- **Dependências e arquivos.** 02. `ResidueDetection.cs`, `PostUninstallResidueSources.cs`, `ResidueSafety.cs`, `ResidueFileGuard.cs`, `ResidueSimilarity.cs`, `ResidueModels.cs` e fontes de atalhos em `Services/Startup`.
- **Testes.** Program Files x64 e x86, ProgramData, AppData Local/LocalLow/Roaming, instalação personalizada noutro volume, atalhos válidos e indiretos, filhos mistos, alias, nome semelhante, reparse points, hard links e acesso negado.
- **Aceite.** Encontrar o produto em superfícies atribuíveis e manter vizinhos fora da seleção. Limite e cancelamento reportam o que foi verificado. Linhas e bytes refletem recursos únicos sem dupla contagem.
- **Riscos e evidências.** Pai escolhido por evidência de um filho, mesma árvore referenciada por duas fontes e escaneamento amplo. Anexar mapa de candidatos, razões e contagem em fixture mista.

## 04 — Registro multi-hive/multi-view

- [x] Implementar investigação pós-nativa somente leitura por hive, visão e fonte. Consultar Software, VirtualStore, ARP, App Paths, Run/RunOnce, StartupApproved, aplicações registradas, classes, associações, protocolos, COM, MSI/MSIX, serviços e tarefas dentro dos vínculos permitidos.
- [x] Identificar chave, subchave e valor individual, inclusive valor padrão. Registrar caminho físico, visão/SID, tipo, vínculo, fatores de proteção e cobertura parcial na aba Registro. Preservar candidatos já observados em cancelamento e detectar mudanças durante a leitura.
- **Modelo e complexidade.** GPT 6.2 Sol, Extra High. Muito alta.
- **Dependências e arquivos.** 03. Snapshot, investigação de arquivos, scanners de Registro, regras existentes e janela Revisar resíduos.
- **Aceite.** Fixture vMix com ARP removida passou de zero para oito candidatos, sem atribuir a chave inteira do fabricante. Fixture Streamlabs com dados incompletos, cenários COM, visões, acesso negado, cancelamento e timeout validados. A consulta real somente leitura identificou uma referência vMix e zero candidatos para Streamlabs no escopo investigado.
- **Estado.** Implementada. A política de elegibilidade segue na Etapa 05. Operações simétricas de backup, remoção e recuperação seletiva seguem na Etapa 07, com preservação de tipos, irmãos, origem/visão e verificação antes da mutação. [Entrega da Etapa 04](post-rc26-etapa04.md)

- **Regressão ampliada.** A primeira rodada da Etapa 04 teve 1.535 aprovações em 1.540 casos. Os controles isolaram dois timeouts de WinGet, `restart` e `claimed` em Atualizações, e o descompasso entre recursos compilados e código-fonte. `claimed` excedeu o prazo em um controle, passou isolado e passou no A/B com ambos os binários. Preservar os cinco resultados iniciais e os controles. A divergência paralela de idioma da Etapa 03 continua aberta. [Execuções e controles](post-rc26-etapa04.md#validação-e-evidências)

## 05 — Política de propriedade, proteção e consentimento

- [x] Consolidar resultado e política de mutação. Alta confiança com evidência direta e exclusividade. Moderada selecionável individualmente com evidências revisáveis. Dados do app com confirmação e aviso separados. Fracas, compartilhadas, estruturais, ativas e escopo desconhecido ficam preservadas. Evitar uma chave de configuração que ignore as proteções.
- [x] Remover a rejeição por ancestral de máquina quando provas e capacidade da operação permitem e as proteções estruturais permanecem satisfeitas. Tratar descendentes elegíveis de uma pasta mista seletivamente. Usar serviço ativo, associação a dispositivo e pacote de driver como evidências de bloqueio. Registrar procedimento nativo apropriado para casos comprovados e suportados de driver, deixando a execução fora da limpeza de arquivos.
- **Modelo e complexidade.** GPT 6.2 Sol, Extra High. Muito alta pela consequência de falso positivo.
- **Dependências e arquivos.** 04. `ResidueSafety.cs`, `ResidueDetection.cs`, `PostUninstallResidues.cs`, `ResidueModels.cs`, `ResidueProgramData.cs`, `ResidueCleanup.cs`.
- **Testes.** Raízes, Windows, Common Files, diretórios de outro produto, fabricantes multiproduto, mesmo nome com ID diferente, presença de driver ou serviço ativo, pasta de dados e licenças, arquivos pessoais misturados, escopo desconhecido, prova repetida por fontes correlacionadas.
- **Aceite.** Equivalentes de vMix em Program Files/ProgramData tornam-se selecionáveis item a item se comprovados. Seleção em massa inclui somente alta confiança elegível sem dados do app. Itens com impedimento técnico exibem o motivo concreto.
- **Riscos e evidências.** Promover diretório por nome, apagar dados úteis ou usar permissão como prova de propriedade. A matriz de decisão e os resultados comparativos estão documentados. [Entrega da Etapa 05](post-rc26-etapa05.md)
- **Estado.** Política e seleção implementadas. O executor legado bloqueia itens recém-elegíveis. A Etapa 07 fará a execução verificada, com recuperação seletiva. Aprovação técnica concedida pelo proprietário. A homologação manual pelo proprietário ocorrerá após a Etapa 07 e novamente ao final do ciclo; está pendente e não bloqueia etapas tecnicamente aprovadas, salvo necessidade técnica concreta e justificada.

## 06 — Interface Revisar resíduos e localização

- **Estado.** Implementação e verificações disponíveis para revisão técnica. A homologação manual permanece com o proprietário após a Etapa 07 e ao final do ciclo. A abertura direta de chave no editor do Registro e a verificação sob mudança real da escala DPI permanecem limitações documentadas. [Entrega e evidências](post-rc26-etapa06.md)
- [ ] Evoluir a janela WPF atual com abas Arquivos e pastas e Registro, árvore onde pertinente, detalhes completos copiáveis, categoria, confiança, localização, tamanho, evidências, motivos e estado. Abertura segura de localização e chave, com indicação da visão. Detalhes de valores sensíveis ficam protegidos.
- [ ] Disponibilizar seleção por item, selecionar alta confiança, desmarcar tudo, contagem e bytes selecionados, confirmação e concluir preservando. Representar elegível, confirmação requerida, dados do aplicativo, protegido, removido, preservado, falha e reinício efetivamente pendente. Preservar achados confirmados em análise parcial. Completar PT-BR/EN-US, foco e teclado.
- **Modelo e complexidade.** GPT 6.1 Terra, High, para apresentação e verificação visual. Gemini Hydrogen 4, Medium, para cobertura mecânica das traduções. Média.
- **Dependências e arquivos.** 05. `ResidueScanWindow.xaml` e `.xaml.cs`, `ResidueCleanupConfirmDialog.xaml`, `PostUninstallOfferDialog.xaml`, `ResidueScanViewModel.cs`, `UninstallersViewModel.Leftovers.cs`, `Strings.resx` e `Strings.en-US.resx`.
- **Testes.** WPF/STA em ferramentas e dados sintéticos, localização e parity de chaves, navegação por teclado, texto longo, tamanho desconhecido, seleção combinada, cobertura parcial, tabela extensa e prevenção de mutação sem confirmação.
- **Aceite.** Todas as classificações e razões são legíveis. O usuário controla a seleção e pode encerrar preservando. Aparência e padrões atuais mantidos. Próximas ações compreensíveis nas duas localidades.
- **Riscos e evidências.** Barra de seleção inclui dados sem consentimento, razões truncadas, janela bloqueia ou caminho abre alvo executável. Anexar capturas sintéticas PT-BR/EN-US e assertions das ações.

## 07 — Execução, privilégio, quarentena e recuperação

- **Estado.** Etapa aberta. A homologação manual do proprietário aguarda a conclusão integral.
- **07A.** Execução e recuperação individual aceitas tecnicamente como base, com arquivos e HKCU. A injeção após o commit nativo do Registro confirmou que o diário preserva o backup inconclusivo.
- **07B.** Complementação implementada na instância elevada existente, com atestado protegido, verificação da origem do portátil, quarentena reversível de chaves folha de configuração quando KTM retorna 6801 e nova análise de aplicativos desinstalados com âncora atual verificável. Valores avulsos exigem KTM. Qualificação nativa de UAC, HKLM, Program Files e raiz protegida pendente. [Complementação 07B](post-rc26-etapa07b-complementacao.md)
- **07C.** Diretórios exclusivos não vazios, remoção seletiva de conteúdo misto e arquivos de máquina em outros volumes NTFS fixos implementados. A qualificação nativa deve cobrir a criação e recusa do armazenamento protegido secundário, restauração com ACL de máquina, syscalls sob UAC real, volume fisicamente indisponível e pressão real de espaço. [Entrega e protocolo consolidado](post-rc26-etapa07c.md)
- **Pendências nativas da 07B.** Aceite e recusa de UAC, escrita e commit em HKLM, Program Files real, criação elevada do armazenamento protegido, Administrator Protection e dois testes de valores avulsos dependentes de KTM em hive de aplicação. A análise histórica ainda depende de executável remanescente assinado e App Paths de HKLM protegido. [Complementação 07B](post-rc26-etapa07b-complementacao.md)

- [ ] Vincular plano confirmado a objeto, origem, versão e evidências. Revalidar a posse, atividade, estado do instalador, inventário, caminhos ancestrais e ID do recurso na entrada do mutador. Usar lock e handle quando aplicável. Elevação mínima, com escopo delimitado e validação independente. Respeitar token/usuário explícito e registrar recusa UAC.
- [ ] Reusar guardas, backup, manifests e restauração. Estender quarentena segura por volume e diário recuperável com checkpoints. Cobrir chave, subchave e valor, preservar tipos, visões e irmãos. Verificar original ausente após ação, backup legível e recuperação sem sobrescrita silenciosa. Distinguir recurso que sumiu por terceiro de remoção concluída.
- [ ] Exibir acesso negado, arquivo em uso, reinstalação, falha parcial e reinício efetivamente registrado. Permitir cancelamento entre itens, retomar após interrupção e reconstruir estado pelo Histórico.
- **Modelo e complexidade.** GPT 6.2 Sol, Extra High. Muito alta.
- **Dependências e arquivos.** 06. `ResidueCleanup.cs`, `ResidueQuarantine.cs`, `ResidueRecoveryIntegrity.cs`, `ResidueRegistryMutation.cs`, `ResidueFileGuard.cs`, `ResidueProgramData.cs`, `AdministratorRestart.cs`, `HistoryService.cs`, `HistoryViewModel.cs`, `HistoryModels.cs`.
- **Testes.** Quarentena em outro volume com destino seguro no volume original, ACL/reparse/hard links, arquivo em uso e renomeado simultaneamente, UAC negado, reinstalação, cancelamento após primeiro item, falha entre checkpoints, restauração após reinício e colisão com instalação nova. Corrigir o arranjo do teste `PastaDescartavelCriadaPeloTesteVaiParaALixeira` para fixture/staging no mesmo volume e manter variante negativa entre volumes.
- **Aceite.** Nenhum sucesso sem remoção verificada e backup recuperável. Cada resultado, inclusive falhas, deixa recibo e opção coerente no Histórico. O escopo de privilégio não se amplia por referência externa ou mudança concorrente. Dados pessoais de canários permanecem intactos.
- **Riscos e evidências.** Troca de identidade entre verificação e ação, duplicidade de execução, perda de backup e restauração em destino errado. Anexar relatório de injeção de falhas e diário redigido por checkpoint.
- **Diagnóstico da fixture da Lixeira.** Na RC.26, o staging padrão passou com TEMP no perfil em C: e falhou com TEMP em D: fora do perfil. O staging explícito junto da fixture em D: passou no controle. O ajuste definitivo da topologia da fixture e sua variante negativa seguem nesta etapa. [Evidências da Etapa 02](post-rc26-etapa02.md#falha-preexistente-da-lixeira)
- **Snapshots sem vínculo no Histórico.** Reconciliar snapshots que sobrevivem a uma interrupção anterior à gravação da entrada individual do Histórico. Usar os recibos de operações interrompidas. [Limites da Etapa 02](post-rc26-etapa02.md#limites-desta-etapa)

## 08 — Fallbacks para instaladores e metadados incompletos

- [x] Completar e testar enriquecedores progressivos por instalador (`InstallerMetadataEnricher`, `RegistryProgramInventory`, `PostUninstallIdentityCapture`, `ResidueInvestigationSources`). Combinar `DisplayIcon`, os dois comandos, `Inno Setup: App Path`, `BundleCachePath`, PE, `app-<versão>`, `resources\app.asar`, atalhos, candidato de Registro, identidades de pacote e nomes internos. Reconhecer Electron/NSIS, Squirrel, MSI, Inno, InstallShield, WiX e MSIX por conjunto de sinais, isolando caches compartilhados de bootstrappers. Sem heurística exclusiva de Streamlabs ou vMix.
- [x] Revisar retornos antecipados e propagar limitações por fonte, alvo e etapa (`PostUninstallResidues`, `ResidueOwnershipPolicy`, `PostUninstallReview.Intersect`). Resolver entradas ARP órfãs em HKCU e HKLM 64/32 bits via prova independente (`OrphanArpVerifier`) com consentimento individual (Classe B) e backup/restauração transacional com tipos nativos. Ampliar investigação histórica (máquina sem `App Paths`, ARP de máquina órfã e perfil por usuário) preservando bloqueios sem evidência suficiente.
- **Estado.** Implementada e validada em laboratório (25/25 direcionados, 939/942 regressão com as 2 falhas já registradas de KTM 6801 e 1 symlink sem privilégio, 35/35 WPF, 33/33 localização, 54/54 Nebula, 4 builds Release sem avisos/erros, portátil 311/311 e smoke PT-BR/EN-US). Qualificação nativa em VM e homologação manual consolidada permanecem pendentes para o encerramento da RC.27. [Entrega da Etapa 08](post-rc26-etapa08.md)
- **Modelo e complexidade.** GPT 6.2 Sol, High. Alta para precedência e limites dos sinais. Gemini Hydrogen 4, Medium, para montar fixtures realistas e saídas localizadas.
- **Dependências e arquivos.** 07. `InstallerMetadataEnricher.cs`, `OrphanArpVerifier.cs`, `RegistryProgramInventory.cs`, `PostUninstallIdentityCapture.cs`, `PostUninstallResidues.cs`, `PostUninstallResidues.Historical.cs`, `ResidueInvestigationSources.cs`, `ResidueOwnershipPolicy.cs`, `ResidueRegistryInvestigator.cs`, `ResidueRegistryMutation.Selective.cs`, `SelectiveResidueExecution.cs`, `UninstallersViewModel.Leftovers.cs`, `MainViewModel.cs`.
- **Testes.** Matriz sem campos opcionais, Electron com `app.asar` empacotado, NSIS por usuário/máquina, Squirrel `app-<versão>` vs `Update.exe` isolado, Inno `App Path`, InstallShield/WiX caches isolados, MSIX, matriz positiva/negativa de ARP órfã (HKCU real transacional + HKLM 64/32 bits), histórico sem `App Paths`, histórico de perfil e paridade bilíngue (`Rc27Stage08FallbacksTests.cs`).
- **Aceite.** Cenários vMix e Streamlabs equivalentes cobertos por fallbacks genéricos sem exceções dedicadas; cobertura parcial transparente por fonte; controles negativos e proteções da Etapa 05/07 preservados.
- **Riscos e evidências.** Evidências em `D:\Testes\WinCoreManager-Evidence\post-rc26\08-fallbacks-instaladores`. Remoção de ARP órfã exige KTM ativo; validação nativa de Authenticode e ACL real em HKLM segue no protocolo de homologação em VM.

## 09 — Desempenho, concorrência e observabilidade

Definir gestão de capacidade e descarte explícito de backups de máquina com distinção entre recibos restaurados, pendentes e inconclusivos.

- [x] Capturar baseline reproduzível da RC.26 e comparar RC.27 com as mesmas fixtures, hardware e topologia. Medir captura, scanner por fase, atualização de UI, memória, CPU, I/O, handles, latência de cancelamento, saturação de fila e cobertura obtida.
- [x] Limitar concorrência por fonte, reutilizar cache por operação, indexar concorrentes e resultados e evitar repetir o inventário por linha. Usar modo padrão e aprofundado com orçamentos calibrados. Atualizar UI por lotes e indicar a fase atual. Conflitos com desinstalação, WinGet, limpeza ou restauração usam os gates existentes.
- **Estado.** Implementada e validada em laboratório. Baseline medida no commit `d1b7264` e árvore final em `243e62e`, com 10 repetições por cenário. Interface em lote reduziu a p95 de 20.000 linhas em 88,7%. População e seleção em massa, cache de normalização por sessão, progresso com contadores, cancelamento cooperativo e guarda de resultados obsoletos foram implementados. O inventário único de backups/quarentena distingue disponível, recuperado, concluído, pendente, inconclusivo, conflito, volume indisponível e acesso negado, com descarte explícito e recusa de operações pendentes/inconclusivas. 11/11 testes direcionados, 265 aprovados e 2 falhas conhecidas de KTM na regressão, 35/35 WPF por classe, 33/33 localização, 54/54 Nebula, 4 builds Release sem avisos e portátil com 311/311 entradas de manifesto (316 no ZIP) e smoke PT-BR/EN-US. A operação elevada real do armazenamento de máquina, a indisponibilidade física de volume e a homologação manual permanecem pendentes. [Entrega da Etapa 09](post-rc26-etapa09.md)
- **Modelo e complexidade.** GPT 6.2 Sol, High, para limites e desenho de concorrência. DeepSeek 4.1 Flash, Medium, para coleta e consolidação mecânica. Alta.
- **Dependências e arquivos.** 08. `PostUninstallResidues.cs`, `RegistryProgramInventory.cs`, `ResidueDetection.cs`, `UninstallersViewModel.Leftovers.cs`, `ResidueScanViewModel.cs` e harness de desempenho isolado.
- **Testes.** Windows com cache quente/frio, volumes distintos e perfis pequeno/grande, permissões limitadas, atrasos simulados, múltiplos alvos, cancelamento e relatório após reanálise.
- **Aceite.** Fixar meta com medição da baseline e repetir com mesmo ambiente. Meta inicial proposta para calibrar depois da medição: atualização de progresso até 500 ms após troca de fase e cancelamento cooperativo até 1 s em fontes sob controle, com chamada do SO bloqueada destacada como atraso da fonte. Publicar mediana e p95 de pelo menos dez repetições por cenário, memória máxima e tendência de handles. Explicar regressões com ganho de cobertura medido e tratar as que violarem o orçamento acordado.
- **Riscos e evidências.** Comparar cargas diferentes, confundir cancelamento visual com worker encerrado ou mascarar fontes com timeout. Anexar dados brutos redigidos, versão, volumes, método e relatório antes/depois.

## 10 — Matriz de integração automatizada

**Estado.** Matriz de integração executada em laboratório, com 291 aprovados e um skip de symlink na rodada instrumentada. A suíte integral executou 3.509 casos, com 3.506 aprovados e três timeouts de WinGet. O controle combinado de 77 casos passou. O portátil continua em 1.0.0-rc.26. A análise de Administrator Protection estabeleceu o ponto de recusa com SID isolado e preservou as guardas. [Matriz, evidências e roteiro consolidado](post-rc26-etapa10.md)

- [ ] Qualificar em ambiente Windows isolado. UAC real com usuário padrão, admin filtrado/elevado, aceite, recusa e outra conta. Qualificar Administrator Protection com SID isolado, continuidade, consentimento explícito, atestado protegido, quarentena e recuperação. Preservar guardas de SID e procedência.
- [ ] Qualificar escrita e commit em HKLM, Program Files, criação elevada do armazenamento protegido, ACLs de máquina, descarte administrativo real, symlinks com privilégio, volume fisicamente indisponível, falta real de espaço e âncoras históricas nativas da Etapa 08. Aplicar o roteiro consolidado da Etapa 10.
- [ ] Reavaliar com carga controlada a recusa intermitente de árvore e os três timeouts de WinGet observados durante a suíte integral. Preservar as guardas de revalidação e os limites temporais.
- **KTM.** A hive de aplicação retornou 6801 na linha de base. O teste nativo de leitura obteve 0 em HKCU e HKLM. A rota de valores exige transação e a de chave folha conserva recuperação por renomeação. O commit e a recuperação de valor de máquina aguardam a fixture nativa elevada.

- [x] Transformar as reproduções temporárias em testes permanentes de regressão. Usar diretórios descartáveis, fixtures do Registro e VMs para testes nativos. Exercitar inventário → captura → nativo simulado/controlado → investigação → revisão → limpeza → pós-verificação → recuperação → Histórico.
- [x] Cobrir positivos e canários negativos por fonte, tecnologia, privilégio e estado. Executar a suíte integral e auxiliares pertinentes. Preservar logs e evidência de skips com motivo e execução alternativa onde forem exigidos.
- **Modelo e complexidade.** DeepSeek 4.1 Flash e Gemini Hydrogen 4, Medium, para casos combinatórios e evidências. GPT 6.2 Sol, High, para revisão de fixtures de mutação e análise de falhas. Alta pela matriz de ambientes.
- **Dependências e arquivos.** 09. `tests/WinCoreManager.Tests/Rc20PostUninstallTests.cs`, `PostRc24Etapa4ResidueTests.cs`, `ResidueHardeningTests.cs`, `ResidueQuarantineTests.cs`, `ResidueSupervisedRemovalTests.cs`, testes de inventário/execução/Histórico e projetos auxiliares impactados. Acrescentar testes dedicados RC.27 junto aos equivalentes.
- **Testes.** `dotnet test WinCoreManager.sln -c Release` com artefatos isolados, filtros de reprodução, harness WPF e testes de Windows necessários em VMs de usuário padrão/admin. Exercitar matriz a seguir.
- **Aceite.** Fluxo integral restitui estado de fixture. Casos negativos demonstram preservação. Nenhum teste desinstala o vMix ou Streamlabs real. Skips de volume ou privilégio têm evidência em ambiente compatível ou bloqueiam o aceite do cenário obrigatório.
- **Riscos e evidências.** Mocks pularem guardas Win32, topologia errada de volume ou teste manipular dados reais. Anexar TRX, logs do harness, topologia e matriz de execução.

| Grupo | Positivo e preservação exigida |
| --- | --- |
| Arquivos e volumes | Program Files, Program Files (x86), ProgramData, AppData (três perfis de dados) e instalação personalizada em volume fixo. Observação de rede/removível fora do escopo de mutação. Pasta mista, drivers ativos, arquivo aberto, link simbólico, junction, reparse points e hard links. |
| Tecnologia e inventário | Electron, NSIS usuário/máquina, MSI 32/64, Inno, Squirrel e bootstrapper genérico. Campos completos e incompletos, nativo com sucesso e parcial, reinício pendente, ARP ausente, reaparecimento concorrente, WinGet/MSIX quando aplicável. |
| Propriedade e dados | Alta e moderada, backup, licença e preferências, arquivos pessoais, múltiplos produtos do fabricante, nomes semelhantes, duas instalações lado a lado, arquivo novo de terceiro e referências compartilhadas. |
| Registro | Chave, subchave e valor individual, vistas WOW64 dedicadas/compartilhadas, links de Registro, tipo desconhecido preservado, default, binário, expandível, múltiplas strings, associação e irmãos intactos. HKU restrito, MSI interno preservado. |
| Transporte e recuperação | Cancelamento antes e durante, falha por item, edição pós-confirmação, staging por volume, backup corrompido, recuperação após interrupção e restauração em conflito. A fonte fica verificável e o Histórico explica o estado real. |
| Interface e desempenho | Textos completos PT-BR/EN-US, teclado, seleção em massa e individual, resumo, progresso, resultados parciais, abrir local/chave, terminar preservando e Histórico. Inventário grande e comparação de cobertura/latências. |

## 11 — Auditoria técnica final e qualificação

**Estado.** Auditoria concluída sobre `8a25bb446a411042ec75d1dc756351d6488136fe`, sem correções de produção. Parecer: candidato não apto à homologação definitiva. Os achados incluem dois altos (E11-A01 ProgramData, E11-A02 rota sem KTM), três médios, cinco baixos e sete informativos. Quatro builds Release passaram sem avisos. A suíte integral executou 3.509 de 3.510 casos e aprovou 3.499. Nebula passou com 54/54. O portátil foi verificado com procedência e smoke PT-BR/EN-US. As correções aguardam a revisão independente da Etapa 12. [Relatório da Etapa 11](post-rc26-etapa11-auditoria.md) · Evidências em `D:\Testes\WinCoreManager-Evidence\post-rc26\11-auditoria-final`.

- [x] Opus 5.5 audita associação, falsos positivos/negativos, perda de dados, escopos e proteções, Registro e recuperação, elevação, concorrência, performance, regressões, licenças, localização e usabilidade. Fixar commit analisado e registrar achados por severidade, cenário, evidência, correção e risco residual.
- [x] Executar testes integrais e auxiliares pertinentes, incluindo scripts de empacotamento/testes se afetados. Gerar quatro builds Release independentes com SDK fixado em `global.json`, diretórios de artefatos distintos, log e contagem de erros/avisos. Usar `dotnet build WinCoreManager.sln -c Release -warnaserror` ou equivalente com o mesmo escopo e registrar os comandos reais.
- [ ] Corrigir os achados aceitos na Etapa 12, no mínimo E11-A01, E11-A02 e E11-M01, e requalificar com KTM ativo e inativo e com ACL real de ProgramData. Os critérios de bloqueio estão na seção 14 do relatório.
- [ ] Atualizar documentação e Graphify a partir da árvore aprovada. Usar `uv tool run --from graphifyy graphify update .` se houver grafo/manifesto. Se ausentes, gerar para a branch de trabalho conforme a skill. Na Etapa 11 o grafo foi apenas consultado, porque o código não mudou. Registrar resultados e identidade do artefato. Após correções, reexecutar verificações afetadas e garantir que as quatro builds de aceite correspondam ao commit candidato final.
- **Modelo e complexidade.** Opus 5.5, Extra High. Muito alta.
- **Dependências e arquivos.** 10. Diff completo do Desinstalador Avançado, testes, `WinCoreManager.sln`, ferramentas pertinentes, `docs/post-rc26-*.md` e registros de auditoria/Graphify.
- **Testes e aceite.** Quatro builds Release com zero erros e avisos, suíte integral e auxiliares pertinentes aprovados, matriz de segurança e restauração com evidências, atualização do grafo e atribuições conferidas. Achados críticos de segurança, integridade e restauração corrigidos e retestados.
- **Riscos e evidências.** Build incremental esconder problema, teste verde com skip crítico, confiança excessiva no grafo. Anexar logs por build, resultados de teste, desempenho e relatório da auditoria com o commit examinado.

## 12 — Revisão independente e entrega ao proprietário

- [x] GPT 6.2 Sol Extra High revisa os achados do Opus, diff final, testes, ameaças, evidências e critérios. Verificar que cada correção mantém o que o usuário precisa preservar. Se houver correção que altere o binário, retornar à qualificação do novo commit e revisar o delta.
- [x] Entregar ao proprietário o resultado, riscos residuais e roteiro de homologação, com versão ainda declarada RC.26. A validação manual em aplicações reais e a decisão pública pertencem ao proprietário.
- **Modelo e complexidade.** GPT 6.2 Sol, Extra High, em sessão independente da auditoria. Muito alta.
- **Dependências e arquivos.** 11 aprovada tecnicamente. Evidências da auditoria, logs de build, TRX, diff, docs e matriz de aceitação.
- **Testes e aceite.** Escolher verificações direcionadas a partir dos achados independentes, confirmar vínculo dos quatro builds e da suíte com commit final e fechar achados que violem critérios obrigatórios. Proprietário recebe informação suficiente para homologar vMix e Streamlabs e validar remoção e recuperação.
- **Riscos e evidências.** Revisor validar só o endereço dos achados ou usar resultados de commit anterior. Anexar decisão independente por achado e critérios pendentes de homologação do proprietário.

## 13A — ProgramData e segurança administrativa

- [x] E11-A01. Aplicar a guarda diferenciada de vínculo e objeto à execução seletiva de máquina em ProgramData. Preservar a autoridade de máquina (E11-I05), os demais consumidores da guarda e o armazenamento protegido.
- [x] Corrigir BusyAndDenied com DELETE no arquivo e DELETE_CHILD no pai isolado da fixture.
- [ ] Qualificar a execução e a recuperação sob ACL normal com token elevado real. Verificar vMix pelo roteiro do proprietário após os grupos seguintes.
- **Evidências e matriz.** [Entrega 13A](post-rc26-etapa13a-correcoes-pos-auditoria.md).

## 13B — Registro, KTM, estados, recibos e recuperação

- [x] E11-A02, B02 e I01. Provar a renomeação nas duas direções sem depender do nome do handle antigo. Persistir fases e validar bytes, tipos, visão, ACL, concorrência e retomada. Manter KTM para valores avulsos e ARP enquanto não houver alternativa segura.
- [x] E11-M01, B01 e B05. Unificar estados parciais, contagens, recibos, Histórico e Backups. Reconciliar registros antigos e distinguir descarte irreversível.
- [ ] Qualificar nativamente a rota transacional com KTM ativo, o commit com resultado desconhecido e a perda de KTM entre remoção e recuperação em hive real. O KTM ficou em 6801 durante toda a sessão de implementação.
- **Evidências e matriz.** [Entrega 13B](post-rc26-etapa13b-correcoes-pos-auditoria.md).

## 13C — Cobertura, exclusividade e demais correções

- [x] E11-M02 e I05 para folhas exclusivas. Capturar e conferir dados nativos e escopo físico. Preservar a prova pós-rename da 13B e separar a autoridade de máquina das pistas de perfil.
- [x] E11-M02 na complementação. Proteger protocolos ativos ou compartilhados, exigir manifesto completo para subárvores e oferecer poda de uma chave esvaziada mediante nova prova e consentimento. Retomar protocolos e árvores com KTM disponível. Manter folhas elegíveis selecionáveis pela rota sem KTM.
- [x] E11-M03, B03, B04, I02 e I04. Investigação focalizada com revalidação, foco e seleção acessíveis, proteção de dados pessoais e cobertura com motivos distintos.
- [ ] E11-M02. Qualificar a detecção de SACL exclusivamente de auditoria. Estruturas com ACL de sistema detectável permanecem preservadas na rota transacionada.
- [ ] Qualificar a ampliação do Registro em HKLM real e as rotas nativas restantes da matriz.
- **Evidências e matriz.** [Entrega 13C](post-rc26-etapa13c-correcoes-pos-auditoria.md) · [Complementação 13C](post-rc26-etapa13c-complementacao.md).

## 14 — Novos atalhos nativos e refinamento da experiência

- [x] Manutenção: Gerenciador de Dispositivos e Gerenciamento de Disco, abertos pelo mecanismo `IWindowsTools`, sem alterar dispositivos, discos ou drivers.
- [x] Manutenção: reinicialização do Explorer da sessão atual, com confirmação, token padrão quando o WinCore está elevado e resultado conforme a evidência.
- [x] Tweaks: atalho para `ms-settings:notifications` logo após Opções de Pasta, sem alterar configurações.
- [x] Inicializar: barra de progresso real, pertencente à sessão ativa, no lugar dos três pontos durante a leitura.
- [x] Meu Computador: aba Resumo do Meu Computador, primeira e padrão, sobre o inventário já lido.
- [ ] Homologação manual do proprietário: abrir cada atalho, reiniciar o Explorer real e conferir as seções. O roteiro está no relatório.
- **Evidências.** [Relatório da Etapa 14](post-rc26-etapa14-refinamentos-finais.md).

## 15A — Revalidação técnica independente

- [x] Revalidação do candidato completo: suíte integral, dirigidos, builds, portátil, procedência e smoke. Sete achados, nenhum alto. [Relatório](post-rc26-etapa15a-revalidacao-independente.md)
- [x] E15A-M01. Reconciliação inicial dos estados interrompidos. A política de descarte de cópias legadas foi revista na 15B.
- [x] E15A-B01. A notificação passou a relatar a escrita da última janela. A 15B retirou a exclusão sem KTM para impedir a perda.
- [x] E15A-B02. Classe e volatilidade preservadas e verificadas; SACL capturada quando legível, recusada quando conhecida e não gravável, declarada quando não lida.
- [x] E15A-B03. Identidade física da cópia antes de qualquer gravação.
- [x] E15A-B04. Guarda preventivo em fontes, scripts, metadados, binários de teste e pacote portátil.
- [x] E15A-B05. Atalhos elevados sem associações de arquivo ou protocolo; páginas e endereços no contexto padrão do usuário.
- [x] E15A-B06. Explorer relançado com o ambiente do perfil, sem herdar handles, e sem segundo shell quando o Windows já o está iniciando.
- [ ] E11-M02 continua parcial. A preservação da SACL de auditoria depende do privilégio habilitado. O ciclo nativo positivo fica para a VM.
- **Evidências.** [Complementação](post-rc26-etapa15a-complementacao.md).

## 15B — Verificação técnica final direcionada

- [x] B01. Impedir exclusões de Registro sem KTM e preservar backup verificado para folhas elegíveis. Revalidar a visão confirmada depois de preparar a mutação transacional.
- [x] M01. Reconciliar os quatro estados da 15A com retenção de cópias legadas sem prova de propriedade. Retomar com KTM somente quando o destino estiver livre e o backup for válido.
- [x] B02–B06. Verificar metadados, identidade física, guarda preventivo, fronteira de privilégios e ambiente do Explorer. Liberar os objetos de processo enumerados.
- [x] Parecer técnico favorável ao encaminhamento do candidato à Etapa 16, com as pendências nativas registradas.
- **Evidências.** [Parecer, candidato e roteiro](post-rc26-etapa15b-verificacao-final.md).

## 16 — Homologação do proprietário

- [x] Registrar o aceite do proprietário na homologação manual e a autorização para preparar a publicação como pré-lançamento.
- [ ] Registrar evidência individual para os cenários específicos de qualificação nativa ainda abertos na matriz da Etapa 15B.

## 17 — Preparação da publicação

- [x] Declarar 1.0.0-rc.27 e atualizar READMEs, changelog e notas bilíngues preservando as imagens existentes.
- [x] Validar localmente os builds, os testes, o empacotamento e a procedência do candidato em sessão padrão.
- [ ] Acompanhar a requalificação do CI oficial após ajustar o contexto das fixtures. Integrar em `main` e associar a tag após o CI do commit integrado. O PR e a tag registram o resultado. [Relatório da Etapa 17](post-rc26-etapa17-preparacao-publicacao.md).
- [ ] Preparar e assinar os artefatos oficiais e publicar a pre-release pelo menu. Responsável: proprietário.
