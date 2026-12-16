# Benchmark DNS do WinCore Manager — Etapa 04

## Visão geral

A Etapa 04 integra a interface completa de configuração, execução progressiva, ranking, recomendações, gráficos comparativos, histórico local e exportação do Benchmark de DNS à página **Rede e Internet** (`NetworkPage`), consumindo diretamente o motor validado na Etapa 03 (`DnsCatalog`, `DnsBenchmarkPlanner`, `DnsBenchmarkEngine`, `DnsRanking` e `DnsBenchmarkReportStore`) e mantendo preservado o **Scanner de Rede** e a versão estável `v1.0.2`.

## Ajustes no catálogo DNS

Preservou-se o catálogo curado da Etapa 03 com os ajustes pontuais definidos para adequação de termos de uso e escopo regional, sem inclusão de novos provedores compensatórios e sem qualquer uso de geolocalização externa, IP público ou coleta de localização:

- **DNS.SB (`dns-sb`)**: removido do catálogo de execução padrão em [dns-catalog.json](../src/WinCoreManager/Assets/Network/dns-catalog.json). Os termos oficiais em `https://dns.sb/tos/` destinam o serviço gratuito ao uso pessoal e não comercial, mediante autorização prévia para uso comercial. Como a adequação do uso automatizado no WinCore Manager permanece inconclusiva, optou-se preventivamente por retirá-lo da execução padrão. Esta decisão é preventiva e não afirma nem implica qualquer violação prévia de termos.
- **DNS4EU (`dns4eu-protective`)**: mantido no catálogo com `autoSelect: false`, `regionScope: "Europe"` e `termsSource` apontando para os termos oficiais (`https://joindns4.eu/for-public`). O provedor é identificado como direcionado a usuários da Europa, fica **excluído de todas as seleções automáticas** (`Quick` e `Complete` sem seleção explícita em `DnsBenchmarkPlanner`) e só pode ser incluído mediante seleção explícita do usuário no diálogo de seleção de candidatos, com exibição clara de sua abrangência e finalidade.

### Contagem efetiva após os ajustes

| Escopo | Perfis | UDP (v4/v6) | TCP (v4/v6) | DoH (v4/v6) | DoT (v4/v6) | Total |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| Catálogo expandido completo (inclui `dns4eu-protective` opt-in) | 11 | 24 (13/11) | 24 (13/11) | 19 (10/9) | 21 (12/9) | 88 |
| Seleção automática padrão (`Complete` sem IDs explícitos) | 10 | 22 (12/10) | 22 (12/10) | 17 (9/8) | 19 (11/8) | 80 |
| Seleção automática padrão (`Quick`) | 2 | 4 (2/2) | 4 (2/2) | 4 (2/2) | 4 (2/2) | 16 |

## Arquitetura da interface e contratos

- **Navegação em abas (`NetworkPage.xaml` / `NetworkViewModel`)**: exibe *Scanner de Rede* e *Benchmark de DNS* no padrão de `TabControl` do WinCore Manager. Trocar de aba ou navegar para outras páginas não cancela operações em andamento.
- **ViewModel (`DnsBenchmarkViewModel`) e linhas (`DnsPresentation.cs`)**: consome `DnsCatalog.GetSnapshot()`, `DnsBenchmarkPlanner.CreatePlan()`, `DnsBenchmarkEngine.RunAsync()` e `Progress<DnsBenchmarkProgress>` no `Dispatcher`, atualizando linhas por `Candidate.Key` sem duplicar estatísticas, diagnósticos ou regras de ranking no ViewModel.
- **Modos e validação**: `Rápido`, `Completo` e `Personalizado` validados antecipadamente pelo planejador, exibindo contador `X / 100`, consultas planejadas, amostras efetivas e alertas (`SamplesAdjusted`, limites e erros) antes de habilitar o início.
- **Seleção de candidatos (`DnsCandidateSelectionWindow`)**: diálogo pesquisável e filtrável por protocolo, família IP e política de filtragem, com ações em grupo, destaque de escopo regional do DNS4EU e adição de candidatos personalizados/controle com separação explícita entre IP de conexão e identidade TLS (DoH URI / DoT SNI).
- **Recomendações e gráfico**: consome exclusivamente `DnsRankGroup.Recommendation` por grupo `(Protocol, Family, Filtering)`, oferece botões de cópia de IP e endpoint/TLS, informa que políticas equivalentes ainda podem divergir e que alterações devem ser aplicadas manualmente (**nenhum botão Aplicar DNS ou Reverter DNS**). O gráfico horizontal reutiliza `MeterBar` na mesma escala por grupo com marca de referência para o DNS atual e seletor de categoria (`Mediana geral`, `Cache aquecido`, `Aproximação sem cache`, `Consulta TLD .com`).
- **Histórico local e exportação**: `DnsBenchmarkHistoryStore` grava somente por ação explícita (`Salvar no histórico`) em `DataDirectory/dns-benchmark-history.json` (máximo de 20 execuções, 8 MB, escrita atômica e recuperação `.bad`), permitindo abrir execuções salvas, comparar execuções equivalentes e limpar mediante confirmação. `NetworkReportExporter` estende a exportação para CSV (RFC 4180 com proteção contra injeção de fórmulas) e TXT localizado, preservando a exportação JSON explícita em `DnsBenchmarkReportStore`.
- **Coordenação e encerramento**: preserva a exclusão mútua via `NetworkOperationGate` entre Scanner e Benchmark de DNS e integra o cancelamento limpo no fechamento do aplicativo em `MainWindow.Shutdown.cs`.
