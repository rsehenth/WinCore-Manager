# RC.27 — 02 — Identidade e snapshot pré-desinstalação

Baseline `f3f692d89d6aaae8b6ccb7db1ee8de22d169dbbd`. Planejamento aprovado no commit `f70ac108280cfebf91ba6475cf908f1485269f44`. O desenvolvimento continua declarado como `1.0.0-rc.26`. [Roadmap](post-rc26-roadmap.md) · [Backlog](post-rc26-backlog.md)

## O que foi entregue

- A captura ocorre antes da execução do desinstalador, tanto no fluxo principal quanto no fluxo de aplicativos opcionais. O `PostUninstallTarget` retém o snapshot e separa observações de identidade das provas já usadas pela política de limpeza. O orçamento da captura existente fica independente do orçamento de enriquecimento. Uma fonte que falha registra a limitação, e uma captura enriquecida anterior sobrevive ao timeout de outro aplicativo do lote. [Fluxo de captura](../src/WinCoreManager/Services/Uninstaller/PostUninstallResidues.cs) · [Lote](../src/WinCoreManager/Services/Uninstaller/UninstallExecution.cs)
- São retidos origem ARP e visão, nome, fabricante, versão, contexto/ProductCode MSI, identidade oficial MSIX quando disponível no inventário e identificador WinGet explícito quando declarado no ARP. Ícone e os dois comandos fornecem pistas distintas. O caminho do instalador é separado do executável do produto. Candidatos locais podem fornecer produto, empresa, nome original, nome interno, versão e identidade de arquivo. Consideram-se o nome registrado e a forma normalizada, com raízes conhecidas e inspeção imediata limitada de executáveis. [Coleta de identidade](../src/WinCoreManager/Services/Uninstaller/PostUninstallIdentityCapture.cs) · [Origem ARP](../src/WinCoreManager/Services/Uninstaller/RegistryProgramInventory.cs)
- O snapshot guarda observações distintas de diretórios, App Paths, configurações de produto, classes vinculadas ao executável, Run/RunOnce, tarefas de inicialização, serviços com caminho observado e atalhos. Caminho, origem e identidade são registrados conforme a categoria. Registros de configuração sem prova suficiente permanecem como observações. [Fontes](../src/WinCoreManager/Services/Uninstaller/PostUninstallIdentityCapture.cs)
- O armazenamento é versionado e independente da entrada ARP. Usa DPAPI de usuário atual, SID, GUID vinculado à identificação criptográfica, diretório sem redirecionamentos, gravação temporária seguida de renomeação, entre 0 e 128 observações e limite de 512 KiB. Capturas têm validade de sete dias. Expiradas são descartadas durante novas gravações, com limite de 256 arquivos retidos. A serialização omite argumentos de comando, conteúdo de documentos, valores arbitrários do Registro e XML de tarefas. [Armazenamento](../src/WinCoreManager/Services/Uninstaller/ResidueIdentitySnapshot.cs)
- O Histórico guarda somente o ID de ligação e migra de forma aditiva. Dois aplicativos com o mesmo nome podem ter snapshots distintos no mesmo lote. A ação **Identidade pré-desinstalação** reabre os candidatos de arquivo e Registro em modo de consulta, com recuperação existente para a quarentena. A ação anterior de recuperar resíduos continua disponível. Os textos novos têm recursos PT-BR e EN-US. [Histórico](../src/WinCoreManager/Services/HistoryService.cs) · [Ação](../src/WinCoreManager/Views/HistoryPage.xaml) · [Consulta](../src/WinCoreManager/Views/ResidueScanWindow.xaml.cs)

## Limites desta etapa

O identificador WinGet vindo do ARP é uma declaração. A captura não associa pacotes por semelhança de nome. O MSIX usa a identidade já fornecida pelo inventário oficial, sem cobrir perfis de outras contas. Para tarefas, a fonte atual cobre gatilhos de inicialização e logon. Para serviços, a captura relaciona caminhos absolutos de executável identificados, sem avaliação de atividade de drivers. Campos sem evidência permanecem vazios.

A retomada usa o registro individual do Histórico. Uma interrupção antes de gravar esse registro pode deixar um snapshot sem link na interface até a expiração. A etapa 07 tratará a reconciliação desses casos com os recibos de operações interrompidas. Novos scanners pós-nativos e regras de elegibilidade são entregas das etapas 03 a 05. O snapshot prévio registra pistas e sustenta a revisão futura. Ele não autoriza remoções nem representa presença atual dos objetos.

## Evidências

Diretório `D:\Testes\WinCoreManager-Evidence\post-rc26`. A etapa 01 contém os documentos aprovados e o código das três reproduções sintéticas. A etapa 02 contém TRX, logs de compilação, rotas do Graphify, pacote portátil de laboratório, relatório de smoke e hashes.

- Regressão final com 394 casos aprovados, incluindo identidade e persistência, migração do Histórico, vínculo por item de lote, política de resíduos e quarentena, cenários entre volumes, inventário, localização e navegação WPF. `regressions-final.trx`.
- Quatro builds independentes de `WinCoreManager.sln` com `-c Release -warnaserror`. Cada build terminou com zero erros e avisos. Logs `release-01.log` a `release-04.log`.
- Smoke isolado com pacote de laboratório win-x64, .NET 10.0.15 autocontido e verificador de layout `--verify-wincore-package 1.0.0-rc.26`. Código de saída 0. `portable-smoke.log` e `portable-sha256.txt`.
- Graphify aplicou extração incremental de código e localizou a coleta, o model de snapshot e a abertura pelo Histórico. 19.290 nós e 61.449 arestas. O parser registrou extração parcial em um arquivo preexistente de benchmark. `graphify-update.log`, `graphify-query.log` e `graphify-count.txt`.

### Falha preexistente da Lixeira

Mesmo binário da RC.26, conta padrão e diretórios descartáveis. O teste original passou com TEMP em C: sob o perfil e falhou com TEMP em D: fora do perfil. No mesmo D:, o teste com staging explícito junto da fixture passou e verificou a preservação de identidade na reciclagem. A rodada final também passou nos três cenários de quarentena entre volumes depois de informar o caminho secundário em formato nativo do Windows. Esses controles reproduzem uma precondição ambiental e uma suposição incorreta da fixture original em relação ao TEMP. A política de produção e a recuperação da quarentena permaneceram intactas. A etapa 07 deve tornar a topologia do fixture explícita. `recycle-baseline-profile.log`, `recycle-baseline-d.log` e `regressions-final.trx`.

## Continuação

A próxima etapa é **03 — Investigação de arquivos, pastas e atalhos**, com GPT 6.2 Sol, raciocínio High e complexidade alta. Recomenda-se nova sessão com o snapshot desta etapa como entrada e os testes existentes como referência. A homologação manual em aplicativos reais é do proprietário.
