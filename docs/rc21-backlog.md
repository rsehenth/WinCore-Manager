# WinCore Manager — Backlog 1.0.0-rc.21

## Etapa 1 — Otimização de desempenho

- [x] Medir a base oficial e comparar memória, alocações, GC, CPU, I/O, handles, threads, abertura, primeira apresentação, responsividade, auxiliares e ciclos de navegação em Release.
- [x] Eliminar a segunda consulta ao histórico no retorno ao Painel e limitar a resolução decodificada dos 40 logos empacotados.
- [x] Executar regressões direcionadas e builds Release da solução e de VisualHarness com `-warnaserror`. Registrar evidências, ganhos, limites e hipóteses arquivadas. [Relatório da Etapa 1](rc21-etapa1.md)
- O smoke portátil isolado acompanha a reconstrução do candidato com o SHA final e fica registrado nas evidências da entrega.
- Acompanhar o p95 de quadro no percurso completo. O teste focado da Central de Apps não reproduziu a piora do percurso completo. O candidato de alocações na Limpeza foi arquivado após aumento de latência da Dispatcher.
- Preservar WCS-1, monitoramento térmico em uso, inventário, concorrência por operação e recurso, `WindowsServicingGate`, `BatchLease`, recibos, resultado incerto, quarentena, restauração, SQLite, histórico, P-256, pinning SPKI, F2, S4, rollback autenticado, segurança de Temp, privacidade, splash, encerramento, acessibilidade e localização. Manter a independência entre Manutenção e Desinstalador.

## Etapa 2 — Atualizador em modo administrador

- [x] Reproduzir o bloqueio por elevação e restaurar o fluxo com verificação da identidade do desktop, helper padrão e autenticação do pacote. [Relatório](rc21-etapa2.md)
- [x] Validar a aplicação portátil e a reabertura com token padrão real e a comunicação entre processos em fixture isolada.
- [ ] Homologar o fluxo completo com UAC real, incluindo elevação da mesma conta e a recusa com credenciais de outra conta.

## Etapa 3 — Carregamento e responsividade da Limpeza

- [x] Apresentar o volume independentemente da análise de categorias e impedir a reutilização de seleção anterior após cancelamento ou falha. A leitura já ocorria em segundo plano; não foi demonstrada redução significativa do tempo total. [Relatório](rc21-etapa3.md)
- [x] Exibir o carregamento na seção de categorias, com três pontos e mensagens localizadas, inclusive na janela mínima. Preservar a segurança da limpeza e todas as proteções Temp.
- [x] Medir separadamente resolução de caminhos, permissões e duração por categoria no laboratório da Etapa 4B. A publicação progressiva de categorias continua pendente de comprovação de segurança e benefício. [Relatório da Etapa 4B](rc21-etapa4b.md)

## Etapa 4 — Responsividade da página Tweaks

- [x] Reproduzir o bloqueio da Dispatcher na sondagem de política e o atraso de disponibilidade dos controles durante uma espera assíncrona de AppX. [Relatório](rc21-etapa4.md)
- [x] Publicar as categorias de Tweaks independentemente, reaproveitar o inventário recente de apps, cancelar consultas obsoletas e preservar confirmação, revalidação, reversão e histórico.
- [x] Verificar em Release com fixtures, regressões direcionadas, capturas localizadas e smoke portátil isolado.

## Etapa 4B — Otimização da Dispatcher, responsividade e memória

Etapa complementar obrigatória antes da Central de Apps. [Relatório](rc21-etapa4b.md)

- [x] Repetir em Release as comparações históricas separadas de navegação, Limpeza e Tweaks. Correlacionar a fila da Dispatcher com o trabalho da interface e cronometrar as fases da análise da Limpeza.
- [x] Investigar o pico residente de Tweaks e medir retenção por ciclos e repouso prolongado. A primeira entrega associou o patamar alto do VisualHarness a imagens compartilháveis de DLLs e mediu a retenção separadamente no executável.
- [x] Validar a continuação de renderização e Dispatcher nos percursos focados e integrado. A retomada concluiu as validações de ecf006f. A revisão independente refez as séries com a metodologia original e com uma sonda de atribuição.
- [x] Corrigir os gargalos confirmados, preservar as proteções e a disponibilidade independente dos controles, e repetir o perfil com os binários finais. As barras de rolagem não mantêm mais relógios com valor constante. Isso acabou com a fome de `Input` causada por quadros NOPRESENT.
- Registrar evidências, limites e a classificação técnica antes da decisão de prosseguir para a Etapa 5. O manifesto e o comparativo posterior ao commit ficam no diretório de evidências indicado no relatório.

## Etapa 5 — Central de Apps: logos, layout e catálogo

- [ ] Atualizar os logos de Opera, Visual C++ Redistributable All-in-One, uv, K-Lite Mega Codec Pack e .NET Framework 3.5 com os arquivos fornecidos em `C:\Users\sehen\OneDrive\Imagens\icones\icones`.
- [ ] Remover exclusivamente a entrada recomendada Microsoft Visual C++ Redistributable individual. Manter Visual C++ Redistributable All-in-One e incluir o botão “Baixar” para abrir o endereço abaixo. O botão deve apenas abrir o link. [TechPowerUp](https://www.techpowerup.com/download/visual-c-redistributable-runtime-package-all-in-one/)
- [ ] Preservar comportamentos externos obrigatórios de compatibilidade e tratar referências existentes em kits, filas e históricos sem substituições silenciosas.
- [ ] Avaliar logos entre 48 e 56 pixels, remover a moldura quadrada do cartão e preservar proporção, transparência, acessibilidade e legibilidade em Dark/Light.
- [ ] Incluir o Soulseek, cliente de compartilhamento de arquivos P2P, em Utilitários ou na categoria existente mais apropriada. Usar o ícone fornecido em `C:\Users\sehen\OneDrive\Imagens\icones\icones\soulseek.png` como recurso local incorporado ao aplicativo.
  - **PT-BR** — Cliente de compartilhamento de arquivos ponto a ponto (P2P), voltado principalmente à música, com pesquisa de arquivos, compartilhamento de pastas e comunicação entre usuários.
  - **EN-US** — Peer-to-peer (P2P) file-sharing client focused primarily on music, featuring file search, folder sharing and communication between users.
  - Os botões **Baixar** e **Download** abrem exclusivamente a página no navegador padrão. Manter o Soulseek fora da fila de instalação automática. O aplicativo não baixa nem executa instaladores. [Página de download do Soulseek](https://www.slsknet.org/news/node/1)
- [ ] Conferir a contagem após remover a entrada individual do Microsoft Visual C++ Redistributable e incluir o Soulseek. A previsão permanece em 72 aplicativos.

## Etapa 6 — Ampliação da Manutenção

Implementação futura, fora do escopo da Etapa 3. Manter todas as ferramentas existentes.

- [ ] Inserir imediatamente abaixo de Flush DNS o cartão **Remoção de Software Mal-Intencionado** / **Malicious Software Removal Tool**. Descrição PT-BR: “Ferramenta nativa do Windows que verifica e remove determinados softwares mal-intencionados comuns. Não substitui um antivírus atualizado.” O botão **Abrir ferramenta** abre a interface gráfica original de `mrt.exe`, obtido pelo diretório confiável do sistema Windows, sem resolução pelo PATH ou diretório de trabalho. Respeitar UAC e permissões; não iniciar verificação silenciosa ou remoção automática.
- [ ] Ao lado, inserir **Diagnóstico de Memória do Windows** / **Windows Memory Diagnostic**. Descrição PT-BR: “Ferramenta nativa do Windows que verifica a memória RAM em busca de erros e possíveis falhas de funcionamento. O diagnóstico é realizado durante a reinicialização do computador.” O botão **Abrir diagnóstico** abre a interface nativa de `mdsched.exe` e informa que o diagnóstico requer reinicialização. Não reiniciar automaticamente, modificar BCD ou implementar teste próprio de memória. Considerar operações ativas, recibos pendentes, atualizador, rollback e demais estados críticos antes de permitir ações que possam resultar em reinicialização.
- [ ] Abaixo dos dois cartões, inserir seção de largura completa **Diagnóstico e recuperação avançada**, identificando **WinPE 11-10-8 Sergei Strelec** como ferramenta externa de terceiros: “Ambiente inicializável por pendrive para manutenção, recuperação de dados e diagnóstico de computadores fora do Windows instalado.” Preferir a [página do autor](https://sergeistrelec.name/). O endereço FileCR sugerido `https://filecr.com/windows/winpe-sergei-strelec/?id=656318016000` deve ser apresentado como texto não clicável, com opção de copiar, e identificado como sugestão de terceiro sem vínculo com o WinCore Manager. Sua procedência e autorização de distribuição permanecem pendentes de verificação; confirmar a decisão de exibi-lo publicamente na Etapa 6. Não incorporar, baixar, executar ou redistribuir a ISO ou ferramentas comerciais incluídas. Não automatizar criação ou formatação de pendrive, Secure Boot ou inicialização.
- [ ] Incorporar aos recursos locais os PNGs `mrt.png` e `mem.png` fornecidos pelo proprietário, sem registrar caminhos pessoais nos arquivos versionados. Preservar Dark/Light, PT-BR/EN-US, navegação por teclado e responsividade.
- [ ] Não bloquear módulos independentes indiscriminadamente. MRT pode remover arquivos e o diagnóstico de memória pode resultar em reinicialização; não classificá-los automaticamente como diagnóstico somente leitura. O lançamento não comprova sucesso de verificação. Não incluí-los no Reparo Completo automático.

## Arquivado para versão futura sem previsão

Minimização para a bandeja, ícone próximo ao relógio, hibernação lógica, menu da bandeja e mudanças no comportamento de minimizar e fechar a janela saem do escopo ativo da RC.21. Preservar as otimizações gerais de desempenho já implementadas.

## Etapa 7 — Validação integrada e regressões

- [ ] Executar regressões integradas, suíte completa, builds, comparação de desempenho e validação técnica. O proprietário realiza a homologação manual.
- [ ] Repetir as medições de p50, p95 e maiores intervalos da Dispatcher no percurso integrado. Acompanhar as caudas de latência e comparar CPU e memória de Tweaks em ambiente representativo.
- Acompanhar na Etapa 7 as transições curtas dos templates de controle (120 a 160 ms) e a marca de quadro da sonda herdada. Essa marca inclui a espera do interlock do WPF até o vblank.
