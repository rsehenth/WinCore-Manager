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

## Etapa 3 — Limpeza

- [ ] Diminuir o tempo de carregamento inicial e carregar informações assincronamente. Exibir resultados progressivamente quando viável.
- [ ] Exibir “Analisando as categorias de limpeza...” e “Isso pode levar alguns segundos, dependendo da quantidade de arquivos.” durante a análise. Preservar a segurança da limpeza e todas as proteções Temp.

## Etapa 4 — Tweaks

- [ ] Investigar travamentos e lentidão. Separar o carregamento dos aplicativos em segundo plano das demais consultas e manter a interface responsiva durante operações demoradas.

## Etapa 5 — Central de Apps

- [ ] Atualizar os logos de Opera, Visual C++ Redistributable All-in-One, uv, K-Lite Mega Codec Pack e .NET Framework 3.5 com os arquivos fornecidos em `C:\Users\sehen\OneDrive\Imagens\icones\icones`.
- [ ] Remover exclusivamente a entrada recomendada Microsoft Visual C++ Redistributable individual. Manter Visual C++ Redistributable All-in-One e incluir o botão “Baixar” para abrir o endereço abaixo. O botão deve apenas abrir o link. [TechPowerUp](https://www.techpowerup.com/download/visual-c-redistributable-runtime-package-all-in-one/)
- [ ] Preservar comportamentos externos obrigatórios de compatibilidade e tratar referências existentes em kits, filas e históricos sem substituições silenciosas.
- [ ] Avaliar logos entre 48 e 56 pixels, remover a moldura quadrada do cartão e preservar proporção, transparência, acessibilidade e legibilidade em Dark/Light.

## Etapa 6 — Bandeja e hibernação lógica

- [ ] Minimizar para a bandeja e restaurar a janela existente. Encerrar efetivamente ao fechar pelo X ou selecionar Sair.
- [ ] Pausar atividades dispensáveis e liberar recursos desnecessários durante o recolhimento. Preservar operações ativas, instância única, atualizador, operações delegadas, encerramento e recuperação. O modo atua no aplicativo, sem suspensão do processo e sem inicialização automática com o Windows.

## Etapa 7 — Validação final

- [ ] Executar regressões integradas, suíte completa, builds, comparação de desempenho e validação técnica. O proprietário realiza a homologação manual.
