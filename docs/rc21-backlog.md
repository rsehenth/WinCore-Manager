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

- [ ] Diminuir o tempo de carregamento inicial e carregar informações assincronamente. Exibir resultados progressivamente quando viável.
- [ ] Exibir “Analisando as categorias de limpeza...” e “Isso pode levar alguns segundos, dependendo da quantidade de arquivos.” durante a análise. Preservar a segurança da limpeza e todas as proteções Temp.

## Etapa 4 — Responsividade da página Tweaks

- [ ] Investigar travamentos e lentidão. Separar o carregamento dos aplicativos em segundo plano das demais consultas e manter a interface responsiva durante operações demoradas.

## Etapa 5 — Central de Apps: logos, layout e catálogo

- [ ] Atualizar os logos de Opera, Visual C++ Redistributable All-in-One, uv, K-Lite Mega Codec Pack e .NET Framework 3.5 com os arquivos fornecidos em `C:\Users\sehen\OneDrive\Imagens\icones\icones`.
- [ ] Remover exclusivamente a entrada recomendada Microsoft Visual C++ Redistributable individual. Manter Visual C++ Redistributable All-in-One e incluir o botão “Baixar” para abrir o endereço abaixo. O botão deve apenas abrir o link. [TechPowerUp](https://www.techpowerup.com/download/visual-c-redistributable-runtime-package-all-in-one/)
- [ ] Preservar comportamentos externos obrigatórios de compatibilidade e tratar referências existentes em kits, filas e históricos sem substituições silenciosas.
- [ ] Avaliar logos entre 48 e 56 pixels, remover a moldura quadrada do cartão e preservar proporção, transparência, acessibilidade e legibilidade em Dark/Light.

## Etapa 6 — Ampliação da Manutenção

Implementação futura, fora do escopo da Etapa 3. Manter todas as ferramentas existentes.

- [ ] Inserir imediatamente abaixo de Flush DNS o cartão **Remoção de Software Mal-Intencionado** / **Malicious Software Removal Tool**. Descrição PT-BR: “Ferramenta nativa do Windows que verifica e remove determinados softwares mal-intencionados comuns. Não substitui um antivírus atualizado.” O botão **Abrir ferramenta** abre a interface gráfica original de `mrt.exe`, obtido pelo diretório confiável do sistema Windows, sem resolução pelo PATH ou diretório de trabalho. Respeitar UAC e permissões; não iniciar verificação silenciosa ou remoção automática.
- [ ] Ao lado, inserir **Diagnóstico de Memória do Windows** / **Windows Memory Diagnostic**. Descrição PT-BR: “Ferramenta nativa do Windows que verifica a memória RAM em busca de erros e possíveis falhas de funcionamento. O diagnóstico é realizado durante a reinicialização do computador.” O botão **Abrir diagnóstico** abre a interface nativa de `mdsched.exe` e informa que o diagnóstico requer reinicialização. Não reiniciar automaticamente, modificar BCD ou implementar teste próprio de memória. Considerar operações ativas, recibos pendentes, atualizador, rollback e demais estados críticos antes de permitir ações que possam resultar em reinicialização.
- [ ] Abaixo dos dois cartões, inserir seção de largura completa **Diagnóstico e recuperação avançada**, identificando **WinPE 11-10-8 Sergei Strelec** como ferramenta externa de terceiros: “Ambiente inicializável por pendrive para manutenção, recuperação de dados e diagnóstico de computadores fora do Windows instalado.” Preferir a [página do autor](https://sergeistrelec.name/). O [link FileCR sugerido](https://filecr.com/windows/winpe-sergei-strelec/?id=656318016000) depende de verificação de procedência e autorização de distribuição; confirmar a decisão do link público na Etapa 6. Não incorporar, baixar, executar ou redistribuir a ISO ou ferramentas comerciais incluídas. Não automatizar criação ou formatação de pendrive, Secure Boot ou inicialização.
- [ ] Incorporar aos recursos locais os PNGs `mrt.png` e `mem.png` fornecidos pelo proprietário, sem registrar caminhos pessoais nos arquivos versionados. Preservar Dark/Light, PT-BR/EN-US, navegação por teclado e responsividade.
- [ ] Não bloquear módulos independentes indiscriminadamente. MRT pode remover arquivos e o diagnóstico de memória pode resultar em reinicialização; não classificá-los automaticamente como diagnóstico somente leitura. O lançamento não comprova sucesso de verificação. Não incluí-los no Reparo Completo automático.

## Arquivado para versão futura sem previsão

Minimização para a bandeja, ícone próximo ao relógio, hibernação lógica, menu da bandeja e mudanças no comportamento de minimizar e fechar a janela saem do escopo ativo da RC.21. Preservar as otimizações gerais de desempenho já implementadas.

## Etapa 7 — Validação integrada e regressões

- [ ] Executar regressões integradas, suíte completa, builds, comparação de desempenho e validação técnica. O proprietário realiza a homologação manual.
