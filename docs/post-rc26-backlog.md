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
- **Modelo e complexidade.** GPT 6.2 Sol, High. Alta pela convergência dos dois caminhos de descoberta. DeepSeek 4.1 Flash recomendado para extensões mecânicas de fixtures.
- **Dependências e arquivos.** 02. `ResidueDetection.cs`, `PostUninstallResidueSources.cs`, `ResidueSafety.cs`, `ResidueFileGuard.cs`, `ResidueSimilarity.cs`, `ResidueModels.cs` e fontes de atalhos em `Services/Startup`.
- **Testes.** Program Files x64 e x86, ProgramData, AppData Local/LocalLow/Roaming, instalação personalizada noutro volume, atalhos válidos e indiretos, filhos mistos, alias, nome semelhante, reparse points, hard links e acesso negado.
- **Aceite.** Encontrar o produto em superfícies atribuíveis e manter vizinhos fora da seleção. Limite e cancelamento reportam o que foi verificado. Linhas e bytes refletem recursos únicos sem dupla contagem.
- **Riscos e evidências.** Pai escolhido por evidência de um filho, mesma árvore referenciada por duas fontes e escaneamento amplo. Anexar mapa de candidatos, razões e contagem em fixture mista.

## 04 — Registro multi-hive/multi-view

- [ ] Implementar scanners estritos de Software, ARP, App Paths, Run/RunOnce/StartupApproved, classes, associações, protocolos, COM, serviços, tarefas e referências MSI. Tratar HKU carregado dentro de autorização explícita. Usar caminhos de origem, visões físicas e referências exatas. Estender `ReadSmallLeaf` com resultados de cobertura distinguindo subárvore, tamanho, acesso negado e ausência.
- [ ] Separar chaves exclusivas, filhos exclusivos e valores. Definir operações simétricas para backup, exclusão verificada e recuperação. Guardar bytes e tipos nativos, nome padrão/vazio e visor correto. Fazer a revisão de segurança antes de expor escrita nas novas superfícies. Tratar ARP remanescente como possível instalação ainda presente até confirmação por outras fontes.
- **Modelo e complexidade.** GPT 6.2 Sol, Extra High. Muito alta.
- **Dependências e arquivos.** 03. `ResidueRegistry.cs`, `ResidueRegistryMutation.cs`, `ResidueQuarantine.cs`, `PostUninstallResidueSources.cs`, `ResidueDetection.cs`, `ResidueModels.cs` e `WindowsMsiInventory.cs`.
- **Testes.** HKCU/HKLM, 32/64 e visão compartilhada, HKU autorizado versus indisponível, subchave e valor padrão, tipos expandível/multi/binário, siblings intactos, CLSID/ProgID/AppID/TypeLib correlacionados, chave simbólica, ProductCode exato e áreas MSI mantidas. Cenários após remoção ARP.
- **Aceite.** Item preserva identidade e granularidade do objeto real. Remoção e restauração de valor deixam chave compartilhada e vizinhos intactos. Entradas sem evidência forte mantêm estado explicável. Serviços, tarefas, Windows Installer e componentes compartilhados usam proteção explícita.
- **Riscos e evidências.** Visão incorreta, alteração de vizinho, volta incompleta após falha e classes dependentes. Anexar snapshots simulados antes/depois, prova de round-trip e matriz de fontes × política.

## 05 — Política de propriedade, proteção e consentimento

- [ ] Consolidar resultado e política de mutação. Alta confiança com evidência direta e exclusividade. Moderada selecionável individualmente com evidências revisáveis. Dados do app com confirmação e aviso separados. Fracas, compartilhadas, estruturais, ativas e escopo desconhecido ficam preservadas. Evitar uma chave de configuração que ignore as proteções.
- [ ] Remover a rejeição por ancestral de máquina quando provas e capacidade da operação permitem e as proteções estruturais permanecem satisfeitas. Tratar descendentes elegíveis de uma pasta mista seletivamente. Usar serviço ativo, associação a dispositivo e pacote de driver como evidências de bloqueio. Registrar procedimento nativo apropriado para casos comprovados e suportados de driver, deixando a execução fora da limpeza de arquivos.
- **Modelo e complexidade.** GPT 6.2 Sol, Extra High. Muito alta pela consequência de falso positivo.
- **Dependências e arquivos.** 04. `ResidueSafety.cs`, `ResidueDetection.cs`, `PostUninstallResidues.cs`, `ResidueModels.cs`, `ResidueProgramData.cs`, `ResidueCleanup.cs`.
- **Testes.** Raízes, Windows, Common Files, diretórios de outro produto, fabricantes multiproduto, mesmo nome com ID diferente, presença de driver ou serviço ativo, pasta de dados e licenças, arquivos pessoais misturados, escopo desconhecido, prova repetida por fontes correlacionadas.
- **Aceite.** Equivalentes de vMix em Program Files/ProgramData tornam-se selecionáveis item a item se comprovados. Seleção em massa inclui somente alta confiança elegível sem dados do app. Itens com impedimento técnico exibem o motivo concreto.
- **Riscos e evidências.** Promover diretório por nome, apagar dados úteis ou usar permissão como prova de propriedade. Anexar tabela de decisão com exemplos positivos, negativos e ambíguos.

## 06 — Interface Revisar resíduos e localização

- [ ] Evoluir a janela WPF atual com abas Arquivos e pastas e Registro, árvore onde pertinente, detalhes completos copiáveis, categoria, confiança, localização, tamanho, evidências, motivos e estado. Abertura segura de localização e chave, com indicação da visão. Detalhes de valores sensíveis ficam protegidos.
- [ ] Disponibilizar seleção por item, selecionar alta confiança, desmarcar tudo, contagem e bytes selecionados, confirmação e concluir preservando. Representar elegível, confirmação requerida, dados do aplicativo, protegido, removido, preservado, falha e reinício efetivamente pendente. Preservar achados confirmados em análise parcial. Completar PT-BR/EN-US, foco e teclado.
- **Modelo e complexidade.** GPT 6.1 Terra, High, para apresentação e verificação visual. Gemini Hydrogen 4, Medium, para cobertura mecânica das traduções. Média.
- **Dependências e arquivos.** 05. `ResidueScanWindow.xaml` e `.xaml.cs`, `ResidueCleanupConfirmDialog.xaml`, `PostUninstallOfferDialog.xaml`, `ResidueScanViewModel.cs`, `UninstallersViewModel.Leftovers.cs`, `Strings.resx` e `Strings.en-US.resx`.
- **Testes.** WPF/STA em ferramentas e dados sintéticos, localização e parity de chaves, navegação por teclado, texto longo, tamanho desconhecido, seleção combinada, cobertura parcial, tabela extensa e prevenção de mutação sem confirmação.
- **Aceite.** Todas as classificações e razões são legíveis. O usuário controla a seleção e pode encerrar preservando. Aparência e padrões atuais mantidos. Próximas ações compreensíveis nas duas localidades.
- **Riscos e evidências.** Barra de seleção inclui dados sem consentimento, razões truncadas, janela bloqueia ou caminho abre alvo executável. Anexar capturas sintéticas PT-BR/EN-US e assertions das ações.

## 07 — Execução, privilégio, quarentena e recuperação

- [ ] Vincular plano confirmado a objeto, origem, versão e evidências. Revalidar a posse, atividade, estado do instalador, inventário, caminhos ancestrais e ID do recurso na entrada do mutador. Usar lock e handle quando aplicável. Elevação mínima, com escopo delimitado e validação independente. Respeitar token/usuário explícito e registrar recusa UAC.
- [ ] Reusar guardas, backup, manifests e restauração. Estender quarentena segura por volume e diário recuperável com checkpoints. Cobrir chave, subchave e valor, preservar tipos, visões e irmãos. Verificar original ausente após ação, backup legível e recuperação sem sobrescrita silenciosa. Distinguir recurso que sumiu por terceiro de remoção concluída.
- [ ] Exibir acesso negado, arquivo em uso, reinstalação, falha parcial e reinício efetivamente registrado. Permitir cancelamento entre itens, retomar após interrupção e reconstruir estado pelo Histórico.
- **Modelo e complexidade.** GPT 6.2 Sol, Extra High. Muito alta.
- **Dependências e arquivos.** 06. `ResidueCleanup.cs`, `ResidueQuarantine.cs`, `ResidueRecoveryIntegrity.cs`, `ResidueRegistryMutation.cs`, `ResidueFileGuard.cs`, `ResidueProgramData.cs`, `AdministratorRestart.cs`, `HistoryService.cs`, `HistoryViewModel.cs`, `HistoryModels.cs`.
- **Testes.** Quarentena em outro volume com destino seguro no volume original, ACL/reparse/hard links, arquivo em uso e renomeado simultaneamente, UAC negado, reinstalação, cancelamento após primeiro item, falha entre checkpoints, restauração após reinício e colisão com instalação nova. Corrigir o arranjo do teste `PastaDescartavelCriadaPeloTesteVaiParaALixeira` para fixture/staging no mesmo volume e manter variante negativa entre volumes.
- **Aceite.** Nenhum sucesso sem remoção verificada e backup recuperável. Cada resultado, inclusive falhas, deixa recibo e opção coerente no Histórico. O escopo de privilégio não se amplia por referência externa ou mudança concorrente. Dados pessoais de canários permanecem intactos.
- **Riscos e evidências.** Troca de identidade entre verificação e ação, duplicidade de execução, perda de backup e restauração em destino errado. Anexar relatório de injeção de falhas e diário redigido por checkpoint.
- **Diagn?stico da fixture de Lixeira.** Na RC.26, staging padr?o passou com TEMP no perfil em C: e falhou com TEMP em D: fora do perfil. Staging expl?cito junto da fixture em D: passou no controle. Ajustar o fixture para declarar a topologia e manter a negativa de ambiente. Os controles preservam a prote??o aplicada pelo c?digo de produ??o. [Evid?ncias da etapa 02](post-rc26-etapa02.md#falha-preexistente-da-lixeira)

## 08 — Fallbacks para instaladores e metadados incompletos

- [ ] Completar e testar enriquecedores progressivos por instalador. Combinar `DisplayIcon`, os dois comandos, PE, atalhos, candidato de Registro, identidades de pacote e nomes internos. Reconhecer Electron/NSIS, Squirrel, MSI, Inno e instaladores genéricos por conjunto de sinais. IDs e diretórios customizados são pistas independentes. Sem heurística exclusiva de Streamlabs.
- [ ] Revisar todos os retornos antecipados e propagar limitações por fonte, alvo e etapa. Permitir coleta diagnóstica quando confirmação nativa falhar, preservando as restrições de mutação. Reanálise deve reter evidências sólidas e atualizar as descartadas.
- **Modelo e complexidade.** GPT 6.2 Sol, High. Alta para precedência e limites dos sinais. Gemini Hydrogen 4, Medium, para montar fixtures realistas e saídas localizadas.
- **Dependências e arquivos.** 07. Enriquecedores introduzidos em 02, `RegistryProgramInventory.cs`, `PostUninstallResidues.cs`, `PostUninstallResidueSources.cs`, `ResidueSimilarity.cs` e `UninstallersViewModel.Leftovers.cs`.
- **Testes.** Matriz sem um ou todos os campos opcionais, Electron com nome comercial e appData divergentes, NSIS por usuário e máquina, Squirrel com Update.exe e pacote alternativo, Inno, MSI, WinGet/MSIX correlacionados, parent bootstrapper compartilhado e DLL genérica. Nativo completo, parcial e ARP removido.
- **Aceite.** Cenário Streamlabs equivalente descobre alvos suportados mesmo com campos ausentes. Há linha acessível por fonte indisponível e seus motivos. Resultados confirmados aparecem enquanto outras fontes permanecem parciais.
- **Riscos e evidências.** Alias comum promovido por múltiplas derivações do mesmo comando, falso negativo em dados personalizados e falsa conclusão de ausência. Anexar comparação RC.26 × RC.27 nas mesmas fixtures e causas de cobertura.

## 09 — Desempenho, concorrência e observabilidade

- [ ] Capturar baseline reproduzível da RC.26 e comparar RC.27 com as mesmas fixtures, hardware e topologia. Medir captura, scanner por fase, atualização de UI, memória, CPU, I/O, handles, latência de cancelamento, saturação de fila e cobertura obtida.
- [ ] Limitar concorrência por fonte, reutilizar cache por operação, indexar concorrentes e resultados e evitar repetir o inventário por linha. Usar modo padrão e aprofundado com orçamentos calibrados. Atualizar UI por lotes e indicar a fase atual. Conflitos com desinstalação, WinGet, limpeza ou restauração usam os gates existentes.
- **Modelo e complexidade.** GPT 6.2 Sol, High, para limites e desenho de concorrência. DeepSeek 4.1 Flash, Medium, para coleta e consolidação mecânica. Alta.
- **Dependências e arquivos.** 08. `PostUninstallResidues.cs`, `RegistryProgramInventory.cs`, `ResidueDetection.cs`, `UninstallersViewModel.Leftovers.cs`, `ResidueScanViewModel.cs` e harness de desempenho isolado.
- **Testes.** Windows com cache quente/frio, volumes distintos e perfis pequeno/grande, permissões limitadas, atrasos simulados, múltiplos alvos, cancelamento e relatório após reanálise.
- **Aceite.** Fixar meta com medição da baseline e repetir com mesmo ambiente. Meta inicial proposta para calibrar depois da medição: atualização de progresso até 500 ms após troca de fase e cancelamento cooperativo até 1 s em fontes sob controle, com chamada do SO bloqueada destacada como atraso da fonte. Publicar mediana e p95 de pelo menos dez repetições por cenário, memória máxima e tendência de handles. Explicar regressões com ganho de cobertura medido e tratar as que violarem o orçamento acordado.
- **Riscos e evidências.** Comparar cargas diferentes, confundir cancelamento visual com worker encerrado ou mascarar fontes com timeout. Anexar dados brutos redigidos, versão, volumes, método e relatório antes/depois.

## 10 — Matriz de integração automatizada

- [ ] Transformar as reproduções temporárias em testes permanentes de regressão. Usar diretórios descartáveis, fixtures do Registro e VMs para testes nativos. Exercitar inventário → captura → nativo simulado/controlado → investigação → revisão → limpeza → pós-verificação → recuperação → Histórico.
- [ ] Cobrir positivos e canários negativos por fonte, tecnologia, privilégio e estado. Executar a suíte integral e auxiliares pertinentes. Preservar logs e evidência de skips com motivo e execução alternativa onde forem exigidos.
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

- [ ] Opus 5.5 audita associação, falsos positivos/negativos, perda de dados, escopos e proteções, Registro e recuperação, elevação, concorrência, performance, regressões, licenças, localização e usabilidade. Fixar commit analisado e registrar achados por severidade, cenário, evidência, correção e risco residual.
- [ ] Executar testes integrais e auxiliares pertinentes, incluindo scripts de empacotamento/testes se afetados. Gerar quatro builds Release independentes com SDK fixado em `global.json`, diretórios de artefatos distintos, log e contagem de erros/avisos. Usar `dotnet build WinCoreManager.sln -c Release -warnaserror` ou equivalente com o mesmo escopo e registrar os comandos reais.
- [ ] Atualizar documentação e Graphify a partir da árvore aprovada, com `uv tool run --from graphifyy graphify update .` se houver grafo/manifesto. Se ausentes, gerar para a branch de trabalho conforme a skill. Registrar resultados e identidade do artefato. Após correções, reexecutar verificações afetadas e garantir que as quatro builds de aceite correspondam ao commit candidato final.
- **Modelo e complexidade.** Opus 5.5, Extra High. Muito alta.
- **Dependências e arquivos.** 10. Diff completo do Desinstalador Avançado, testes, `WinCoreManager.sln`, ferramentas pertinentes, `docs/post-rc26-*.md` e registros de auditoria/Graphify.
- **Testes e aceite.** Quatro builds Release com zero erros e avisos, suíte integral e auxiliares pertinentes aprovados, matriz de segurança e restauração com evidências, atualização do grafo e atribuições conferidas. Achados críticos de segurança, integridade e restauração corrigidos e retestados.
- **Riscos e evidências.** Build incremental esconder problema, teste verde com skip crítico, confiança excessiva no grafo. Anexar logs por build, resultados de teste, desempenho e relatório da auditoria com o commit examinado.

## 12 — Revisão independente e entrega ao proprietário

- [ ] GPT 6.2 Sol Extra High revisa os achados do Opus, diff final, testes, ameaças, evidências e critérios. Verificar que cada correção mantém o que o usuário precisa preservar. Se houver correção que altere o binário, retornar à qualificação do novo commit e revisar o delta.
- [ ] Entregar ao proprietário o resultado, riscos residuais e roteiro de homologação, com versão ainda declarada RC.26. A validação manual em aplicações reais e a decisão pública pertencem ao proprietário.
- **Modelo e complexidade.** GPT 6.2 Sol, Extra High, em sessão independente da auditoria. Muito alta.
- **Dependências e arquivos.** 11 aprovada tecnicamente. Evidências da auditoria, logs de build, TRX, diff, docs e matriz de aceitação.
- **Testes e aceite.** Escolher verificações direcionadas a partir dos achados independentes, confirmar vínculo dos quatro builds e da suíte com commit final e fechar achados que violem critérios obrigatórios. Proprietário recebe informação suficiente para homologar vMix e Streamlabs e validar remoção e recuperação.
- **Riscos e evidências.** Revisor validar só o endereço dos achados ou usar resultados de commit anterior. Anexar decisão independente por achado e critérios pendentes de homologação do proprietário.
