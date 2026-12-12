# RC.27 — Etapa 09 — Desempenho, concorrência e observabilidade

Implementação local em `feature/post-rc26-improvements`, worktree `D:\Testes\Worktrees\WinCoreManager\post-rc26`. A versão declarada permanece **1.0.0-rc.26**, sem alterar a RC.26 publicada. A homologação manual consolidada continua sob responsabilidade do proprietário ao final da RC.27. [Roadmap](post-rc26-roadmap.md) · [Backlog](post-rc26-backlog.md)

## 1. Método e linha de base

- **Commit de implementação:** `243e62ed085da51507c8aa9512c2f3cf10e8ae6a`.
- **Linha de base medida:** `d1b7264aba8da9241ce6c0a47b13d30cfd2ac989`, exportado com `git archive` e compilado no mesmo SDK `10.0.404`.
- **Método:** harness `Rc27Stage09BenchmarkTests` executado 10 vezes por cenário, na mesma máquina, com fixtures sintéticas idênticas criadas em `Program Files` temporário. Cenários: pequeno (6 arquivos), médio (401) e grande (4.801), com profundidade dentro do limite de 6 níveis do scanner.
- **Medição:** tempo de parede mediana e p95, sondas de arquivo processadas e candidatos encontrados. A alocação gerenciada foi registrada apenas na árvore final; CPU não foi isolada do tempo de parede e não é apresentada como medida independente.
- **Interface:** população de 20.000 linhas comparando `ObservableCollection.Add` por item (antes) com `BulkObservableCollection.AddRange` (depois), cinco repetições.

## 2. Gargalos identificados

1. **População de listas extensas:** cada `Rows.Add` disparava `CollectionChanged`, propriedades derivadas e atualização WPF por item. Em listas de milhares de candidatos, o custo dominava a abertura da revisão.
2. **Seleção em massa:** `SelectEligible` varria todas as linhas para cada item (`O(n²)`) e a leitura de `SelectAllEligible` recriava o conjunto de selecionados a cada linha.
3. **Resultados obsoletos:** uma sessão de investigação substituída podia continuar publicando estado e resultados na janela, e o cancelamento anterior não era propagado antes da nova sessão no fluxo em lote.
4. **Progresso pobre:** a barra informava apenas a fonte atual, sem quantidade processada, candidatos encontrados ou tempo decorrido. A atualização podia ocorrer a cada fonte sem controle de frequência.
5. **Normalização repetida:** o investigador de arquivos recalculava a normalização do mesmo caminho em fontes e validações sucessivas.
6. **Backups sem visão consolidada:** quarentena legada e recibos de execução seletiva eram recuperáveis, mas não havia inventário único de capacidade, estado real, volume e descarte explícito. Operações pendentes e inconclusivas não eram distinguidas de backups já consolidados.

## 3. Otimizações implementadas

- **`BulkObservableCollection<T>`** (`Helpers/BulkObservableCollection.cs`): `AddRange`/`ReplaceAll` publicam uma única notificação de redefinição. A revisão de resíduos e o gerenciador de backups passaram a popular listas em lote.
- **Seleção em massa `O(n·k)`:** a verificação de sobreposição considera somente as linhas já selecionadas; a seleção em lote suspende o tratamento individual de eventos e recalcula o resumo uma vez.
- **Cache de normalização por sessão:** o investigador de arquivos memoriza caminhos normalizados (limite de 8.192 entradas por sessão), sem reutilizar o cache entre investigações.
- **Progresso com contadores:** `ResidueScanProgress` passou a carregar itens processados, candidatos encontrados e tempo decorrido. Arquivos e Registro publicam início e fim de cada fonte; a interface limita atualizações da mesma fase a quatro por segundo e mantém a troca de fase imediata.
- **Guarda de resultados obsoletos:** a revisão e o fluxo em lote usam versão monotônica; uma sessão superada não sobrescreve a nova. O cancelamento anterior é propagado antes de iniciar outra investigação.
- **Cancelamento cooperativo:** o token da sessão anterior não é descartado durante a execução; a sessão é responsável por liberar o próprio token, e o estado visual só é encerrado pela sessão vigente.

Não houve redução de profundidade, orçamento de sondas ou cobertura de fontes. O cache é local à operação e nunca autoriza mutação: a revalidação imediatamente anterior à remoção permanece no executor.

## 4. Métricas antes e depois

Condições equivalentes, 10 repetições por cenário, mesma máquina e fixtures.

| Cenário | Mediana antes | Mediana depois | p95 antes | p95 depois | Sondas antes | Sondas depois | Candidatos |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Pequeno (6 arquivos) | 11,26 ms | **10,19 ms** | 68,28 ms | 68,21 ms | 33 | 33 | 8 |
| Médio (401 arquivos) | 248,80 ms | **227,89 ms** | 626,53 ms | 624,05 ms | 861 | 861 | 422 |
| Grande (4.801 arquivos) | 3.647,50 ms | 3.701,16 ms | 3.777,85 ms | 3.780,22 ms | 6.633 | **6.681** | 4.922 |

- Pequeno: **−9,5%** na mediana; médio: **−8,4%**. O cenário grande variou **+1,5%** na mediana, dentro da faixa observada entre execuções, com **+0,7% de sondas** e o mesmo número de candidatos. Não houve ganho obtido por redução de cobertura.
- Interface, 20.000 linhas: mediana **0,758 ms → 0,417 ms** (−45%); p95 **7,142 ms → 0,809 ms** (−88,7%).
- Alocação gerenciada na varredura grande final: ~359,9 MB por execução (soma das 10 repetições não é acumulada no relatório).
- **Escopo da medição de parede:** o harness cobre o scanner de arquivos e a população da interface, que dominam o custo observado na abertura da revisão. Captura de identidade, investigação de Registro, remoção, quarentena, recuperação e análise histórica foram exercitadas pelos testes direcionados e pela regressão, sem uma medição de parede dedicada nesta etapa. Essas operações mantêm os orçamentos e as revalidações existentes.
- Dados brutos: `baseline.json`, `after.json`, `stage09-benchmark.trx` em `D:\Testes\WinCoreManager-Evidence\post-rc26\09-desempenho-observabilidade`.

## 5. Concorrência

- Investigações simultâneas: a sessão anterior é cancelada e uma versão monotônica impede que resultados antigos substituam os novos.
- Desinstalações em lote: a reanálise pós-revisão também usa versão e cancelamento; uma sessão superada não atualiza linhas.
- Resultados parciais, timeout, acesso negado e cancelamento continuam representados por fonte na revisão. Nenhum paralelismo indiscriminado foi introduzido.
- Identidade por aplicativo e candidato, reserva de operação, diário transacional e locks existentes foram preservados. A remoção e a recuperação continuam revalidando no mutador.

## 6. Observabilidade

- Fase atual, fonte investigada, itens processados, candidatos encontrados e tempo decorrido são exibidos durante a análise.
- Cobertura parcial, acesso negado, timeout e falhas individuais continuam nos detalhes por fonte e no resumo da revisão.
- Percentuais e estimativas não são inventados; o tempo restante não é apresentado quando não há base técnica.
- O Histórico e os registros técnicos não passaram a expor credenciais, licenças, dados pessoais ou conteúdo desnecessário.

## 7. Gerenciamento de backups e quarentena

Novo `ResidueBackupInventory` reúne, em um único lugar:

- quarentena legada e recibos de execução seletiva de usuário e de máquina;
- quantidade de itens, bytes ocupados e espaço livre/total por volume;
- aplicativo, categoria, data, local original, volume e detalhe do recibo;
- estados distintos: **disponível**, **recuperado**, **concluído**, **pendente**, **inconclusivo**, **conflito**, **volume indisponível** e **acesso negado**;
- disponibilidade de recuperação e possibilidade de descarte por item.

O descarte é **explicitamente confirmado** e revalidado imediatamente antes da exclusão. São recusados:

- operações pendentes, em restauração, inconclusivas ou com falha;
- recibos de outro perfil no armazenamento de usuário;
- armazenamento de máquina sem elevação;
- volume indisponível;
- caminho que não seja filho direto do armazenamento esperado;
- qualquer estado que ainda possa ser necessário à recuperação de operação interrompida.

Não há expiração automática, prazo de sete dias aplicado a backups nem exclusão automática. A separação entre armazenamento de usuário e de máquina foi preservada. A tela é aberta pelo Histórico em **Backups e quarentena**.

## 8. Segurança preservada

- Política de propriedade da Etapa 05, consentimento individual, atestados protegidos, revalidação de identidade, ACL, quarentena, backup do Registro, recuperação, proteções contra alterações concorrentes, identificação de conta e componentes compartilhados permanecem inalterados.
- O cache é de leitura e por operação; nenhuma decisão de remoção passou a usar informação antiga como autorização.
- O descarte de backups é uma operação destrutiva separada da remoção de resíduos e exige confirmação explícita do usuário.

## 9. Testes e resultados

| Verificação | Resultado | Evidência |
| --- | --- | --- |
| Testes direcionados da Etapa 09 (`Rc27Stage09*`) | **11 / 11 aprovados** (backups, estados, descarte, volume indisponível, recibo corrompido, lista extensa, progresso, cancelamento e janela WPF) | `stage09-targeted-final.trx`, `stage09-benchmark.trx` |
| Regressão Etapas 02–09 | **265 aprovados, 2 falhas conhecidas de KTM 6801, 5 ignorados** (total 272). O teste transitório `BusyAndDeniedFilesStayInPlaceAndIndependentItemCompletes` passou no controle isolado e na regressão final. | `stage09-residue-regression-final3.trx`, `stage09-busy-control.trx` |
| WPF por classe | **12 / 12** (`PostRc22Etapa6bTests`) e **23 / 23** (`ResidueProtectedPanelTests` + `UninstallerSelectionTests`). A execução combinada apresentou uma falha intermitente de `Real_winget_conpty...`, que passa isoladamente; pendência já registrada de WPF sob carga. | `stage09-wpf-etapa6b.trx`, `stage09-wpf-panels.trx`, `stage09-wpf-winget-control.trx` |
| Localização | **33 / 33 aprovados** | `stage09-localization-final.trx` |
| `NebulaFeaturesHarness.Tests` | **54 / 54 aprovados** | `stage09-nebula-final.trx` |
| Quatro builds Release independentes (`-warnaserror --no-incremental`) | Solução, `VisualHarness`, `PortableReleaseVerifier` e `NebulaFeaturesHarness.Tests` — **4/4, 0 erros, 0 avisos** | `final-build-*.log` |
| Graphify incremental | **20.463 nós, 66.061 arestas, 555 comunidades**; consulta localizou `ResidueBackupInventory`. Aviso preexistente em `MemoryBenchmark.cs` mantido. | `graphify-update.log`, `graphify-query.log` |

## 10. Portátil de laboratório e smoke

- **Commit de origem:** `243e62ed085da51507c8aa9512c2f3cf10e8ae6a` (árvore limpa).
- **ZIP:** `D:\Testes\WinCoreManager-Evidence\post-rc26\09-desempenho-observabilidade\package-qualified-clean\WinCoreManager-1.0.0-rc.26-win-x64-portable.zip`.
- **SHA-256 do ZIP:** `055e275547aebe362b2510f9aaa2ae4fc7566230a863e1c6fca3fd57c2cab3b3`.
- **Portátil extraído:** `...\portable-win-x64-final-clean\WinCoreManager\WinCoreManager.exe`.
- **Procedência:** `Test-ReleaseChecksums.ps1` aprovado em modo `UnsignedCandidate` para `1.0.0-rc.26`, commit `243e62e`; **311 / 311** entradas de `WinCoreManager.package.sha256` verificadas (316 entradas no ZIP, incluindo diretórios/artefatos auxiliares); `--verify-wincore-package 1.0.0-rc.26` retornou código 0.
- **SHA-256 EXE:** `52E51BF53A32ED38ECB8BCD9E651101DB6A249BDE4224DEF1AA46BB657204A7E`.
- **SHA-256 DLL:** `2FC6CA8A3046373159E67968D8D86F65B98ED6393B3EF45142810E53191A00A5`.
- **Smoke PT-BR e EN-US:** janela principal aberta nas duas localidades, encerramento por `WM_CLOSE` com código 0, SQLite `PRAGMA quick_check = ok` e **0 processos residuais** (`smoke-clean.log`).

## 11. Limitações e pendências preservadas

Não são declaradas resolvidas:

- qualificação nativa da Etapa 07 em VM descartável: UAC real, escrita e commit em HKLM, Program Files, armazenamento protegido, ACL de máquina, volume fisicamente indisponível e falta real de espaço;
- dois testes de valores avulsos dependentes de KTM na hive de aplicação (`6801`);
- symlink sem privilégio nativo (`Win32 1314`);
- Administrator Protection, previsto na Etapa 10;
- validação nativa das âncoras históricas da Etapa 08;
- divergências intermitentes de localização e WPF sob carga;
- o gerenciamento de backups de máquina foi exercitado apenas na lógica e na recusa sem elevação; a operação nativa elevada, a indisponibilidade física de volume e o descarte em armazenamento administrativo real permanecem para a homologação em VM;
- CPU não foi isolada do tempo de parede; a medição registra tempo, sondas, candidatos e alocação gerenciada, sem apresentar estimativas de CPU não observadas.

## 12. Próxima etapa

**Etapa 10 — Matriz de integração automatizada**, com Administrator Protection, SID isolado, consentimento, recuperação e rejeição de material de outra conta. Modelo recomendado conforme o backlog: **DeepSeek 4.1 Flash e Gemini Hydrogen 4, Medium**, com revisão de mutação por **GPT 6.2 Sol, High**.
