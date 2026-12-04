# RC.20 — Etapa 9

A Etapa 9A auditou o commit `506747c588bf24767d638a579ed5fdf4374ad342` sobre a RC.19 oficial `3d4dc6e2882c67e9dcc50c0c605a3bd41e40a4ad`. Registrou 4 P1, 15 P2 e 15 P3, além de 6 observações. A suíte teve 2.445 aprovações, 9 falhas e 3 testes ignorados em 2.457 casos. Os três builds Release passaram com zero avisos e erros.

A Etapa 9B revisou as 34 fichas, seus consumidores e regressões pertinentes. Foram 30 achados confirmados e 4 parcialmente confirmados. Nenhum achado foi classificado como falso positivo, duplicado, não reproduzido ou com evidências insuficientes. AUD-033 subiu de P3 para P2 devido ao risco de staging inacessível após uma interrupção. A distribuição revista é 0 P0, 4 P1, 16 P2 e 14 P3. Relatos parcialmente confirmados foram corrigidos no comportamento demonstrado.

## Correções e evidências

| Área | Achados | Mudança e verificação |
| --- | --- | --- |
| Encerramento | 001, 015, 020, 034 | Descarte separado da revelação do splash. Confirmação F2 exige inicialização bem-sucedida e janela revelada em dispatcher ocioso. Saída desativa callbacks e abandona sessão pendente. Testes cobrem janela fechada antes e após criar HWND, fechamento concorrente e transição simulada do atualizador. Na cópia portátil descartável, o aplicativo saiu após dois WM_CLOSE com a janela oculta pelo DWM, sem erro fatal registrado. |
| Central de Apps e WinGet | 002, 003, 004, 018, 019, 027 | O comando atualiza WPF no Dispatcher depois do I/O. O worker distingue falha anterior ao despacho de execução incerta. Instalação curada preserva recibos com intenção pendente. O fixture confirma exclusividade do lock e retoma de fato a cauda em uma cópia do estado persistido. |
| Resíduos | 006, 023, 030, 033 | A quarentena fica acessível na revisão pós-desinstalação. O retorno do diálogo revalida somente itens da revisão. A abertura reconcilia staging autorizado por identidade NTFS, sem substituir a origem ocupada. Os testes usam caminhos e dados sintéticos. |
| Manutenção e localização | 005, 010, 013, 017, 026, 029 | O aviso de recuperação usa chave semântica. O status usa o diagnóstico interpretado. O subprocesso de teste confirma que saída incompleta não equivale a evidência suficiente mesmo após a saída do filho. Os testes de Temp passam com o rótulo aprovado. |
| Sensores | 008, 009, 021 | Subscrições acompanham o carregamento. O foco externo prevalece e o foco do alerta pode migrar quando o WPF o estaciona na janela. O cartão classifica amostras datadas de disco com estado próprio. Grupos de identidade ambígua não compartilham estado térmico. |
| Benchmark | 007, 030, 031, 032 | Tooltips têm exclusividade e descarte. A pontuação 1.000 equivale à referência. O histórico descarrega o JSON no disco antes do rename, com o mesmo esquema. |
| Inventário TXT | 011, 024, 025 | Tradução dos valores controlados, estado de firmware preservado e campo NVIDIA condicionado ao provedor. A exportação mantém UTF-8 e a lista de campos permitidos. |
| Logos | 012, 022 | O fixture HTTP mostrou 34 fontes sobrepostas, com 26 downloads restantes em cache frio e recurso local válido. Há 42 recursos XAML e uma arte incorporada para VSCodium, totalizando 43. Quatro PNGs sem consumidores saíram da compilação. |
| Atualizador, Temp e WPF | 014, 016, 028 | O rollback soma apenas as cópias necessárias porque as versões deslocadas ficam preservadas. A limpeza fixa caminhos locais longos sem mudar os flags contra reparse points. O listener de pesquisa é removido no descarregamento. |

### Observações da Etapa 9A

1. **INFO-001** — Logos de 256 × 256 continuam com a política de decodificação atual. O custo estimado depende do formato em memória. Otimização futura.
2. **INFO-002** — O rótulo histórico anterior a “(Temp)” pode continuar em PT-BR no histórico em inglês. Registros antigos preservados. Pendente para versão futura.
3. **INFO-003** — O limite da enumeração WMI não impõe o mesmo prazo à conexão inicial. Mantida a limitação registrada na Etapa 6.
4. **INFO-004** — Coleta em janela inativa ou minimizada continua conforme a Etapa 7. Benchmark usa sua sessão de telemetria quando necessário.
5. **INFO-005** — Permanecem sem arte própria `vc-redist`, `vc-aio` e `klite`. A revisão de `7zip` e `xna` e as restrições de marca ficam com o proprietário. [Logos locais](APPCENTER-ICONES-LOCAIS.md)
6. **INFO-006** — Graphify regenerado com a versão instalada. Os testes cross-volume foram habilitados usando volumes locais NTFS existentes, com `TEMP` padrão e um diretório descartável em outro volume.

## Validação técnica

A suíte serial no código `9b35c37` passou **2.475 de 2.475** em 313,8 s, com zero falhas, zero ignorados e zero timeouts. O runner registrou `parallel test collections = off`. Os três casos cross-volume passaram entre C: e D: em NTFS. A solução, o PortableReleaseVerifier e o VisualHarness compilaram em Release com `-warnaserror`. São 18 casos a mais que na 9A.

Na primeira execução integral do código corrigido, 18 casos falharam. A validação de caminhos da Temp incluía indevidamente a raiz do volume na regra de comprimento dos caminhos de arquivos. A restauração de foco precisava reconhecer a janela como destino temporário do WPF. A aplicação de atualização passou a aguardar `Closed` na saída assíncrona. As regressões relacionadas foram corrigidas em `3aca47b`. O teste de Privacidade que falhou durante o descarte de um fixture passou no reteste direcionado. A primeira execução e o reteste foram preservados. A segunda execução registrou uma falha no snapshot da fila. O terceiro ensaio passou nessa asserção após restringir a cópia ao checkpoint e registrou duas falhas em fixtures de apresentação e descarte SQLite. O teste de apresentação passou a aguardar o layout. O descarte repete de forma limitada apenas violações transitórias de compartilhamento e continua falhando se o problema persistir.

As verificações exercitaram rollback autenticado, F2, S4, assinatura P-256, pinning SPKI, identidade, proteção contra Zip Slip, reservas, quarentena e caminhos NTFS com fixtures. A alteração do orçamento de rollback precede a primeira mutação e preserva o journal pendente quando o volume é insuficiente. Os testes não executaram reparos, desinstalações, atualizações, benchmarks ou estresse reais. DFC-02 segue arquivado com suas evidências históricas.

A conferência SHA-256 confirmou os 55 arquivos históricos locais cobertos pelo manifesto da 9A. Os quatro arquivos publicados da RC.19 foram conferidos separadamente contra os digests públicos do GitHub e o `SHA256SUMS.txt` da release. A confirmação independente do pin de produção fica fora da conferência de hashes. [RC.19 oficial](https://github.com/rsehenth/WinCore-Manager/releases/tag/v1.0.0-rc.19)

### Limites e homologação manual

A homologação do proprietário deve cobrir a transição portátil autenticada com splash, fechamento precoce por sessão do Windows, teclado e tecnologia assistiva no Benchmark e nos Sensores, hardware e temperaturas em outras plataformas, quarentena em contexto elevado, fluxos reais de manutenção, atualização e desinstalação, e conferência visual e decisão de marcas da Central de Apps. Os testes automatizados preservam a recuperação de origem ocupada, mas a restauração de staging ainda depende da conta e das permissões que dão acesso ao staging protegido.

O backlog registra as observações informativas mantidas para versões futuras. O material técnico da 9B está em `D:\Testes\WinCoreManager-Evidence\1.0.0-rc.20-etapa9b\`, com `revisao-achados.md`, `matriz-resolucao.md`, `correcoes.md`, os TRX e os logs. Os relatórios da 9A permanecem no diretório original.

## Correção pós-homologação

Na homologação manual, SFC VerifyOnly impediu a desinstalação do Unity. A causa era a classificação de todas as ferramentas de Manutenção, exceto o Flush DNS, como alteração de pacotes. Isso ocorria na reserva persistente e nos sinais `MaintenanceRunning`. A correção define a compatibilidade por operação e recurso. Somente os reparos usam a reserva de pacotes. Os diagnósticos SFC e DISM usam um gate de servicing compartilhado apenas com a instalação do .NET 3.5 e a remoção de apps oficiais do Windows. CHKDSK /scan e Flush DNS não usam reservas. As proteções da 9B foram mantidas. [Correção de concorrência](rc20-correcao-concorrencia.md)

**Conclusão** — Apto tecnicamente para homologação manual. A autorização de publicação depende do proprietário após a homologação.
