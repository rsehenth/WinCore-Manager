# Backlog do WinCore Manager 1.0.0 Stable

O desenvolvimento segue em ordem na worktree isolada. Cada etapa tem evidências e commits locais próprios. A primeira entrega cobre a preparação e a Etapa 01.

1. **Desinstalador Avançado.** Investigar relações entre instalação e dados, nomes, AppData, ProgramData, logs, configurações, caches, instaladores, identificadores e limites do snapshot. Permitir seleção voluntária de resíduos plausíveis inconclusivos com advertência, confirmação específica e consentimento individual. Selecionar alta confiança inclui somente os itens de alta confiança elegíveis. Validar as proteções de sistema, dados pessoais e de terceiros, alterações entre seleção e execução, redirecionamentos, conta, sessão, escopo e segurança administrativa. Manter a regra da RC.27 para mutações do Registro com KTM e preservar backups verificados, quarentena, histórico, recuperação e proteção contra sobrescrita. Reproduzir AudioRouter 0.0.38 e cobrir vMix e Streamlabs Desktop com cenários representativos. Documentar a comparação e entregar ZIP portátil de laboratório.
2. **Manutenção e Central de Apps.** Inserir os avisos PT-BR e EN-US ao lado do botão Corrigir, com ícone discreto se compatível. Validar confirmação existente, localização, teclado, temas e dimensões. Cadastrar o MarkText no catálogo recomendado com o logo fornecido, reutilizando a instalação WinGet, a detecção, a fila, os kits e os contadores existentes, sem downloader próprio e sem versão fixa.
3. **Sensores.** Abrir Saúde dos Discos em modal próprio, reutilizando o conteúdo e as consultas. Validar rolagem, fechamento, estado da página, acesso pela Manutenção, idiomas, temas, DPI e acessibilidade.
4. **Menu lateral.** Adicionar alternância global no rodapé do menu. Preservar aparência expandida, ícones, indicação da página, operações em andamento e foco. Disponibilizar tooltips no modo recolhido, ampliar a área útil e persistir a preferência se a configuração existente permitir. Validar Central de Apps, Desinstalador Avançado, Sensores, Monitor de Processos, Benchmark e Meu Computador.
5. **Modo administrador.** Adicionar opção explícita à confirmação de reinício elevado e às Configurações. Preferência por usuário, desativada por padrão. Usar o UAC existente na abertura manual e continuar em modo padrão se recusado. Preservar instância única, bandeja, operações, conta, Administrator Protection e independência do logon.
6. **Instalador próprio EXE e distribuição portátil ZIP.** Produzir o EXE x64 offline em Inno Setup 7.1.1 e o ZIP portátil com os mesmos binários. Selecionar no atualizador o artefato da distribuição em uso, autenticar EXE e metadados com ECDSA P-256 e preservar os dados do usuário. Entregar instalação assistida e silenciosa, desinstalação e o conjunto dual no fluxo de release. Implementada com [evidências de laboratório](stable-1.0.0-etapa06-instalador-distribuicao-dupla.md). O ciclo real do instalador aguarda Windows descartável.
7. **Internacionalização em espanhol.** Traduzir e revisar a aplicação e a distribuição, incluindo os 75 aplicativos, instalador, atualizador e recuperação. Preservar preferências, detectar culturas regionais, verificar paridade, parâmetros, layout, acessibilidade e formatação; testar os três idiomas e produzir os candidatos de laboratório. Implementada com [evidências de laboratório](stable-1.0.0-etapa07-internacionalizacao-espanhol.md): 5.190 chaves traduzidas, quatro builds Release, Nebula 54/54, testes direcionados e smoke do pacote nos três idiomas.
8. **Integração e validação consolidada.** Executar regressões direcionadas, suíte integral segura, NebulaFeaturesHarness.Tests, quatro builds Release independentes com `-warnaserror --no-incremental`, validação do ZIP portátil, procedência, manifesto, smoke nos três idiomas, SQLite, encerramento e processos residuais. Atualizar Graphify e revalidar desinstalador, instalador e atualizador.
9. **Revisão técnica direcionada.** Uma revisão independente das alterações deste ciclo, cobrindo remoção e recuperação, consentimento, elevação, inicialização, instância única e regressões visuais. Corrigir e retestar achados concretos.
10. **Homologação manual pelo proprietário.** Preparar candidatos e roteiro objetivo. O proprietário executa os testes manuais e decide se aprova.
11. **Screenshots oficiais e READMEs.** Produzir screenshots exclusivamente EN-US e atualizar os READMEs com Haiku 5.5 após a homologação. **Concluída na Etapa 11** ([relatório](stable-1.0.0-etapa11-screenshots-readme.md)); pendentes as capturas do instalador e do modal de Saúde dos Discos.
12. **Preparação e publicação Stable.** Após autorização explícita, atualizar versão, notas de release, descrições, atualizador e automação. Verificar a migração RC.27 para Stable. Comunicar desenvolvimento ativo, validação externa e em outras máquinas, ECDSA P-256 e ausência de Authenticode. O proprietário assina e publica a release regular.

## Etapa 01

A implementação, a comparação com a RC.27 e os resultados do laboratório estão no [relatório da Etapa 01](stable-1.0.0-etapa01-desinstalador.md). O avanço para a Etapa 02 aguarda autorização.

- **Hipótese A.** O escopo de dados fica sem prova de propriedade quando o diretório da instalação desaparece. Uma pasta de dados com identidade física preservada deve continuar visível como associação inconclusiva, com seleção voluntária.
- **Hipótese B.** A classificação, a revisão em tela e o executor podem aplicar critérios diferentes. O mesmo alvo reobservado deve exigir o consentimento específico e usar a rota existente de quarentena e recuperação.
- **Hipótese C.** Limitações globais da captura podem coexistir com prova técnica suficiente para um alvo. Ausência sem verificação, identidade alterada, árvore incompleta ou KTM indisponível para a operação exigida continuam sujeitos às proteções correspondentes.
- **Critério de parada.** Demonstrar antes e depois no mesmo cenário, testar recusa e confirmação, integridade dos dados protegidos, recuperação, comportamento do Registro e pacote de laboratório. Registrar claramente os limites de instalação descartável e de homologação.

## Etapa 02

A implementação, os metadados confirmados, os testes e a validação do portátil estão no [relatório da Etapa 02](stable-1.0.0-etapa02-aviso-explorer-marktext.md). Esta etapa foi concluída; a Etapa 03 foi autorizada depois.

- **Aviso do cartão Corrigir.** As frases PT-BR e EN-US ficam imediatamente à direita do botão, com a geometria de advertência no tom âmbar do tema. O botão, a confirmação e a reinicialização do Explorer não mudam; o cartão continua com um único botão e a altura cresce no máximo o equivalente a duas linhas de legenda.
- **Categorias e contadores.** A Central de Apps passa a contar 75 aplicativos recomendados, com o MarkText em Produtividade; contadores de categoria, subtítulo e About derivam do catálogo, sem números fixos em código.
- **MarkText.** `MarkText.MarkText` na fonte `winget`, origem GitHub, licença MIT, sem versão fixa e sem identidade curada. Instalação, fila, kits, histórico, detecção, progresso, cancelamento e falhas usam o pipeline existente.
- **Logo.** Arte fornecida pelo proprietário, reduzida a PNG RGBA 256×256 com transparência preservada e incorporada por `Themes/Icons.xaml` e pelo glob `Assets/AppLogos/*.png`.
- **Testes.** Casos direcionados em `StableEtapa02Tests` cobrem aviso, localização, temas, quebra de texto, cadastro, identidade WinGet, logo, pesquisa, contadores e detecção, sem instalar o MarkText e sem reiniciar o Explorer.

## Etapa 03

A implementação, os testes e a validação do portátil estão no [relatório da Etapa 03](stable-1.0.0-etapa03-modal-saude-discos.md). A Etapa 04 foi autorizada e concluída depois.

- **Hipótese A.** O fluxo de Sensores só precisa de uma janela própria: o cartão detalhado, o modelo compartilhado e o serviço com cache de Manutenção já têm os dados, os estados de carregamento, erro e indisponibilidade e a janela de detalhes SMART. Nenhum leitor novo.
- **Hipótese B.** Um modal sobre a janela principal preserva a seção, a página e a telemetria porque não navega nem recria a página. O foco volta ao botão que o abriu.
- **Hipótese C.** A leitura iniciada pelo modal pertence ao cartão que ele hospeda; ao fechar, só essa espera é cancelada, a leitura compartilhada do serviço segue para os demais consumidores.
- **Critério de parada.** Provar abertura sem navegação, modelo e serviço únicos, múltiplos discos, dados ausentes sem aparência de saúde, fechamento por Fechar, X e Esc, ausência de janelas duplicadas, retorno do foco, idiomas, temas, DPI e rolagem, mais as regressões de Sensores, Saúde dos Discos e Manutenção.

## Etapa 04

A implementação, os testes e a validação do portátil estão no [relatório da Etapa 04](stable-1.0.0-etapa04-menu-lateral-recolhivel.md). O smoke complementar de saída, SQLite, instância única, bandeja e geometria está no [relatório da Etapa 05](stable-1.0.0-etapa05-preferencia-administrador.md).

- **Hipótese A.** Recolher é só layout: uma coluna animada e uma propriedade anexada herdada bastam, sem recriar páginas nem ViewModels.
- **Hipótese B.** A preferência cabe no `settings.json` existente como booleano opcional; arquivos antigos e valores inválidos caem em expandido.
- **Hipótese C.** A faixa recolhida precisa caber os ícones inteiros mesmo com a navegação rolando; por isso a barra de rolagem fica oculta nesse estado.
- **Critério de parada.** Provar alternância sem recriar a página, navegação recolhida, persistência e compatibilidade, dicas localizadas, temas, idiomas, alternâncias consecutivas, redimensionamento, ícones sem corte e portátil de laboratório.
## Etapa 05

A preferência de modo administrador foi implementada e validada em laboratório. O [relatório da Etapa 05](stable-1.0.0-etapa05-preferencia-administrador.md) registra o código, os cenários, a procedência do ZIP e os limites.

- **Consentimento.** A confirmação oferece elevação pontual e uma opção inicialmente desmarcada para salvar a escolha. Configurações permite ativar e desativar em PT-BR e EN-US.
- **Escopo.** O mesmo SID governa a preferência e a transferência automática. O logon continua independente. Aberturas duplicadas restauram a instância existente, inclusive da bandeja.
- **Verificação.** Foram validados o relançamento e suas recusas com fixtures, 688 casos de regressão direcionada, os quatro builds Release, o portátil e o smoke complementar da Etapa 04.
- **Etapa seguinte.** O [relatório da Etapa 06](stable-1.0.0-etapa06-instalador-distribuicao-dupla.md) registra a entrega das duas distribuições.

## Etapa 06

- **Instalador.** Assistente com logo, licença e seleção English, Español e Português (Brasil). Pasta protegida, atalhos, registro e desinstalação com preservação dos perfis. Teste de ciclo completo integrado ao CI em Windows descartável.
- **Distribuição.** Manifesto com versão, commit e SHA-256 de EXE, ZIP e fontes. Mesmo processo de build para os dois pacotes. Assinatura de produção sob controle do proprietário.
- **Atualização.** Portátil usa o ZIP e a recuperação existentes. Instalação usa exclusivamente o EXE autenticado e preserva o conteúdo gravável.
- **Integração.** Regressões, quatro builds Release, Nebula, Graphify e smoke do portátil registrados. Ciclo real do instalador, UAC e coexistência instalada dependem de Windows descartável.

## Etapa 07

- **Internacionalização.** Espanhol integrado ao produto, ao atualizador, à recuperação e ao instalador. A paridade de 5.190 chaves por idioma, as 75 descrições da Central de Apps e os resultados de laboratório estão no [relatório da Etapa 07](stable-1.0.0-etapa07-internacionalizacao-espanhol.md).

## Etapa 08

- **Versão.** Candidatos de laboratório declarados como `1.0.0`, com EXE e ZIP do mesmo commit, ZIP de fontes, manifestos e hashes.
- **Regressões tratadas.** O pacote Stable carrega os satélites espanhóis pela raiz para que a RC.27 consiga extraí-lo. A saída aguarda o histórico, e as três sessões do smoke final encerraram com SQLite íntegro. O roteiro descartável verifica a limpeza da entrada de inicialização instalada e a preservação da portátil.
- **Condição de publicação.** Executar a instalação, atualização via aplicativo, reparo e desinstalação em Windows descartável. Incluir cancelamento e interrupção reais, UAC, inicialização com Windows, coexistência, idiomas e integridade dos dados. Registrar resultado de cada cenário e tratar as demais pendências do [relatório da Etapa 08](stable-1.0.0-etapa08-integracao-validacao.md).

## Etapa 09

- **Revisão.** O [relatório da Etapa 09](stable-1.0.0-etapa09-revisao-tecnica.md) não registra achados Críticos nem defeitos Altos no código.
- **Achados Médios.** M-01: desinstalação e reinstalação são bloqueadas quando `Deployment\Path` falta e o registro do Inno permanece. M-02: com Administrator Protection, a preferência de administrador pede elevação a cada abertura sem concluí-la. M-03: falta teste de ponta a ponta para o Registro inconclusivo. As correções aguardam autorização.
- **Falhas e ignorados da Etapa 08.** As falhas de instância única foram arquivadas como não reproduzidas, sem declaração de correção, depois de 7 execuções direcionadas. Quatro dos seis ignorados passaram nesta etapa (12 casos). Os dois que exigem elevação seguem pendentes.
- **Condição de publicação.** Ampliar o roteiro descartável com os oito cenários listados no relatório e executá-lo. A distribuição instalada não está validada.

## Etapa 09B

- **Correções.** O [relatório da Etapa 09B](stable-1.0.0-etapa09b-correcoes.md) registra cada achado, a correção, o teste e o resultado.
  - M-01: prova pelo marcador quando falta `Deployment\Path`, e desinstalação interrompida marcada como pendente.
  - M-02: com Administrator Protection, aviso único, preferência desativada e opção bloqueada.
  - M-03: testes de ponta a ponta do Registro inconclusivo.
  - B-01 e B-03 a B-06: restrição de DLL nos trabalhadores, mensagem para instalação antiga, proteção do espanhol sem versão fixa, limite do teste de progresso e tempo limite do CI.
- **B-02 revertido por decisão do proprietário.** O atualizador instalado continua elevando diretamente o EXE autenticado e fixado, sem reabertura automática. O handshake e `ExecAsOriginalUser` foram removidos.
- **Validação de `53a73c1`.**
  - Regressão direcionada: 623 aprovados, nenhuma falha e 23 ignorados por KTM, elevação ou volume.
  - Atualizador instalado: 12 de 12 testes, incluindo recusa do UAC, integridade e preservação de dados.
  - Quatro builds Release, Nebula 54/54, recuperação 13/13 e smoke nos três idiomas.
  - Paridade do instalador, procedência e Graphify atualizados.
  - Candidatos em `etapa09b-final\candidatos`.
- **Condições obrigatórias antes da publicação.**
  - Executar o ciclo instalado no CI e em VM: abertura real, atualização com UAC aceito e recusado, interrupção da instalação e da desinstalação, desinstalação com o app aberto, downgrade, Administrator Protection, segundo perfil, queda de energia e os dois testes elevados.
  - Executar os testes `[HkcuKtmFact]` com KTM disponível.
  - Medir a duração do CI.
  - Fazer o ciclo físico do AudioRouter.

## Etapa 09C

- **Ajuste único.** O [relatório da Etapa 09C](stable-1.0.0-etapa09c-menu-show-delay.md) registra **Acelerar abertura de menus** em `HKCU\Control Panel\Desktop\MenuShowDelay`, de 400 ms convencional para 50 ms, por `SPI_GETMENUSHOWDELAY` e `SPI_SETMENUSHOWDELAY` com persistência e notificação.
- **Backup e reversão.** A condição original exata, inclusive valor ausente e tipo `REG_DWORD`, é gravada uma vez por SID no diretório dos Tweaks. Aplicações consecutivas não a substituem. A reversão restaura primeiro o valor efetivo e depois o conteúdo exato do Registro, conferindo os dois.
- **Estados e interface.** O cartão distingue convencional, otimizado, personalizado, ausente e inválido, mostra o valor atual e usa Aplicar e Reverter. Reverter só habilita com backup válido da própria conta.
- **Validação.** 22 casos novos e 151 na regressão direcionada, quatro builds Release sem avisos, Nebula 54/54, candidatos EXE e ZIP de `ec736c9` e smoke nos três idiomas com SQLite íntegro e saída limpa.
- **Erro corrigido.** O primeiro smoke falhou na inicialização porque o serviço tinha construtor interno. O registro por fábrica em `App.xaml.cs` corrigiu o erro e recebeu teste de regressão.
- **Limite.** A escrita real na configuração desta conta não foi executada nos testes automatizados. O comportamento real da API deve ser conferido na homologação manual.

## Etapa 09D

- **Revisão final.** O [relatório da Etapa 09D](stable-1.0.0-etapa09d-revisao-final.md) revisou as correções da 09B, a reversão do B-02, o `Deployment\Path` ausente, o Administrator Protection, o Registro inconclusivo, a restrição de DLL, o MenuShowDelay e a injeção de dependência da 09C.
- **D-01 corrigido.** O MenuShowDelay recusa tipos de Registro que não podem ser restaurados exatamente (`REG_EXPAND_SZ`, `REG_MULTI_SZ`, `REG_BINARY`, `REG_QWORD`) antes de qualquer backup ou escrita. Commit `f944571`, com teste.
- **I-01 registrado.** `Rc27Stage10IntegrationTests.NativeFixtureFlowsFromInventoryThroughHistoryAndExplicitDiscard` falha sem KTM, porque não está marcado como dependente de KTM. O produto preserva a chave com backup verificado. O teste deve rodar onde houver KTM.
- **I-02 informativo.** Dois empacotamentos do mesmo commit não são idênticos byte a byte em cinco binários. A paridade EXE↔ZIP está garantida. A causa só precisa ser investigada se a publicação exigir builds verificáveis por terceiros.
- **Candidatos para a Etapa 10.** `etapa09d\candidatos`, de `f944571`: setup `f6713d2e…`, ZIP `03b4c81c…`.
- **Condições de publicação inalteradas.** Ciclo instalado no CI e em VM, UAC real, Administrator Protection, KTM, testes elevados, duração do CI, AudioRouter físico e homologação manual.

## Etapa 09E — Efeitos sonoros

Validada em laboratório. O [relatório](stable-1.0.0-etapa09e-efeitos-sonoros.md) registra eventos, testes, limites e candidatos de `4b46a34`, que substituíram os da 09D para a Etapa 10. O proprietário confirmou os direitos de redistribuição dos dois áudios na Etapa 12.

## Etapa 11 — Screenshots oficiais e READMEs

Concluída com commit local. O [relatório](stable-1.0.0-etapa11-screenshots-readme.md) registra o método, o inventário (26 atualizadas, 4 novas, 1 mantida e a pasta PT-BR removida), a cobertura das funcionalidades e a validação dos links.

- **Pendente:** captura do instalador, em Windows descartável autorizado.
- **Pendente:** captura do modal de Saúde dos Discos. O modo `--rc22-disk-health` do harness não concluiu a captura do modal nesta etapa.
- **Pendente:** captura do aviso de MarkText na Central de Apps. O cartão não é renderizado na lista virtualizada do harness.
- **Pendente:** atualizar a captura de Espaço de Disco com dados sintéticos. A captura atual usaria o disco real deste computador.
- **Manter:** a aprovação da homologação manual é informada pelo proprietário. As condições das Etapas 09D e 09E permanecem.

## Correção bloqueante — MenuShowDelay

- **Defeito:** `WindowsMenuShowDelayPlatform.cs` usa `0x0069` para ler (é `SPI_SETWHEELSCROLLLINES`) e `0x006A` para gravar (é `SPI_GETMENUSHOWDELAY`). Confirmado pelo `WinUser.h` do SDK 10.0.26100.0.
- **Efeito:** a leitura altera a rolagem da roda do mouse para `0`. O Apply não altera o atraso dos menus. O cartão mostra "0 ms".
- **Correção:** GET `0x006A`, SET `0x006B`, commit `e9f85e1`, com teste que compara as constantes com o `WinUser.h`. Testes `StableEtapa09c` aprovados em série (25/25).
- **Concluído na Etapa 11B:** novos candidatos gerados em `42edc3e`, com cartão traduzido e captura EN-US. Ver [Etapa 11B](stable-1.0.0-etapa11b-menu-delay-candidatos.md).
- **Encerrado na Etapa 12:** o proprietário aprovou a homologação e encerrou as rodadas na VM.
- **Reversão já feita:** o valor ativo da roda foi restaurado para `3`, igual ao Registro, na máquina de desenvolvimento.

## Etapa 11B — Correção do MenuShowDelay e novos candidatos

- **Concluído:** constantes do MenuShowDelay corrigidas (`e9f85e1`); teste live opt-in de rolagem (`3bb3608`); tradução da família `MenuDelay.` no catálogo de apresentação e captura EN-US do cartão (`e311bab`, `42edc3e`).
- **Concluído:** builds Release 4/4 sem erros e avisos, MenuShowDelay 27/27, localização 92/92, sons 18/18, guardas 15/15, Nebula 54/54, recuperação portátil 13/13, smoke pt-BR/en-US/es-ES sem processos residuais.
- **Concluído:** candidatos não assinados em `42edc3e` (`D:\Testes\WinCoreManager-Evidence\stable-1.0.0\etapa11b\candidatos-42edc3e`), com checksums verificados.
- **Pendente:** paridade EXE↔ZIP byte a byte. Não confirmada; ver o relatório 11B.
- **Pendente:** instalação em Windows descartável, incluindo captura do instalador, UAC, Administrator Protection, KTM, AudioRouter físico e direitos de redistribuição dos MP3.
- **Pendente:** capturas do modal de Saúde dos Discos, do MarkText e da análise de espaço sintética.
- **Pendente:** extração semântica do Graphify para documentos (`/graphify --update`).
- **Histórico:** a Etapa 11B aguardava homologação de `42edc3e`. A decisão do proprietário sobre a homologação está registrada na Etapa 12.

## Etapa 12 — Preparação final para publicação

- **Paridade resolvida.** O EXE incluía uma pasta vazia do staging que o ZIP não registrava. Recriar a pasta reproduziu o EXE antigo byte a byte. O empacotamento e a publicação agora exigem que o Inno gere o mesmo SHA-256 a partir do ZIP.
- **Validação local concluída.** 3.819 testes aprovados, zero falhas e nove ignorados na suíte base. Os quatro métodos entre volumes passaram em 12 casos e os três testes de I/O real passaram em reexecução. KTM retornou `0` e os dois casos de I-01 passaram. Quatro builds sem avisos, Nebula 54/54, recuperação portátil 13/13 e smoke nos três idiomas com SQLite íntegro.
- **Distribuição e automação preparadas.** Candidatos de `e013802` com manifesto, checksums e notas bilíngues. O fluxo publicado exige paridade local e confirma os oito artefatos no rascunho privado antes de promovê-lo.
- **Homologação aprovada pelo proprietário.** Rodadas na VM encerradas. Redistribuição de `bootstart.mp3` e `success.mp3` autorizada, inclusive no binário e no ZIP de código-fonte. Push de `feature/stable-1.0.0` autorizado para executar o CI oficial.
- **Evidências da VM.** Passaram recusa de destino inseguro, instalação inicial, recusa de downgrade, UAC direto na mesma versão, Administrator Protection, Stage07C e aplicação/reversão de MenuShowDelay. O roteiro parou na confirmação de saída, e o Stage13A falhou ao verificar a remoção. As duas causas foram corrigidas. As etapas posteriores do ciclo, a queda de energia e o áudio físico permanecem NOT-RUN na VM.
- **Publicação.** Exige CI oficial com os dois testes elevados executados, CI do SHA integrado em `main` e assinatura com a chave oficial pelo proprietário. Os cenários opcionais não executados ficam registrados como limites da homologação. [Relatório da Etapa 12](stable-1.0.0-etapa12-preparacao-publicacao.md)
