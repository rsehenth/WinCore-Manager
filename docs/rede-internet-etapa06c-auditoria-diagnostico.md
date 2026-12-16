# Etapa 06C — Auditoria técnica complementar do Diagnóstico de Rede

Escopo: diff `0533890..6c44306` (Etapa 05E) no worktree `D:\Testes\Worktrees\WinCoreManager\network-internet`, branch `feature/network-internet`, e as superfícies de integração afetadas. A auditoria anterior (`docs/rede-internet-etapa06-auditoria.md`) não foi repetida. Versão estável preservada: `v1.0.2`. Data: 2026-12-16.

## 1. Resumo executivo

A Etapa 05E está bem estruturada: limites de duração, de bytes e de amostras são aplicados, os gates de exclusão mútua são liberados em `finally`, não há elevação, alteração do Windows, monitoramento permanente nem telemetria própria, e as correções P-01, P-04 e P-05 se confirmam.

A auditoria encontrou um defeito sistemático de alta gravidade e três defeitos localizados do teste de velocidade. Os quatro foram corrigidos com testes de regressão, e os quatro testes novos falham no código original:

- **A-01 (Alta, corrigido):** a verificação HTTPS usava `https://www.msftconnecttest.com/connecttest.txt`, cujo servidor apresenta só o certificado genérico da Akamai (`CN=a248.e.akamai.net`). O Windows rejeita a conexão com `SEC_E_WRONG_PRINCIPAL`, então a verificação HTTPS **falhava em toda execução real** e distorcia o resumo interpretativo. As capturas simuladas mostravam “Aprovado” e esconderam o problema.
- **A-02 (Média, corrigido):** a escalada de tamanho das requisições podia ultrapassar o timeout de 15 s e derrubar o teste inteiro em conexões lentas, nas faixas de cerca de 2,1–2,2 Mbps de download e 1,05–1,1 Mbps de upload.
- **A-03 (Média, corrigido):** os bytes de uma requisição interrompida (cancelamento, timeout ou falha) não entravam em “Dados transferidos”.
- **A-04 (Baixa, corrigido):** a queda da conexão no meio do corpo (`IOException`) virava “Erro inesperado” e não “Erro de rede”.

Há **dois bloqueadores de publicação** que não são de código. A autorização da Cloudflare e a dos servidores públicos LibreSpeed para uso por um aplicativo de terceiros **não está comprovada** em documentação oficial (seção 4). O limite de 50 MB só é representativo até cerca de 100–300 Mbps. Acima disso, a medição subestima de forma relevante e não serve para 2,5 Gbps (seção 3). A recomendação de modos fica com o proprietário.

Recomendação: **prosseguir para a Etapa 07 (homologação técnica)**, com os bloqueadores de autorização registrados. A distribuição pública das duas integrações de velocidade deve esperar a decisão do proprietário (seção 10).

## 2. Achados e correções

| ID | Severidade | Estado | Local | Resumo |
| --- | --- | --- | --- | --- |
| A-01 | Alta | Corrigido | `ConnectivityDiagnosticEngine.cs:22-24` | Endpoint HTTPS sem certificado válido para o nome; verificação sempre falhava |
| A-02 | Média | Corrigido | `SpeedTestSupport.cs` (`FitToRequestTimeout`, laços de download/upload) | Escalada de tamanho podia exceder o timeout por requisição e falhar o teste inteiro |
| A-03 | Média | Corrigido | `SpeedTestSupport.cs` (`DownloadOnceAsync`, `UploadOnceAsync`) | Bytes de requisições interrompidas não eram contabilizados |
| A-04 | Baixa | Corrigido | `SpeedTestSupport.cs` (`MeasureLatencyAsync`, `DownloadOnceAsync`, `UploadOnceAsync`) | `IOException` no corpo classificada como erro inesperado |
| A-05 | Alta (publicação) | Bloqueador | Integrações Cloudflare e LibreSpeed | Autorização de uso da infraestrutura pública não comprovada |
| A-06 | Média | Decisão do proprietário | `SpeedTestModels.cs:29-31`, `SpeedTestSupport.cs` | Limite de 50 MB e RTT por requisição subestimam conexões ≥ 300 Mbps; o aviso “limitado” aparece em quase todas as conexões |
| A-07 | Média | Pendente | `LibreSpeedEngine.cs:23,145` | Seleção de servidor sonda só os 6 primeiros da lista, não os mais próximos |
| A-08 | Baixa | Pendente | `SpeedTestSupport.cs` (`ShortSamples`) | Limitação calculada, mas nunca exibida nem exportada |
| A-09 | Baixa | Pendente | `Strings*.resx` (`Speed.LimitedByCap`, `Finding.SpeedTestDataLimit`), harness | Texto diz que o limite de 50 MB foi atingido quando só a parte de download ou de upload foi; MiB rotulado como MB; captura 07 mostra estado impossível |
| A-10 | Baixa | Pendente | `Strings*.resx` (subtítulo de `NetworkPage`) | Subtítulo da página ainda descreve só Scanner e Benchmark DNS |
| A-11 | Baixa | Pendente | `NetworkDiagnosticViewModel.cs:1038` | Link do Speedtest fixo em `/pt` para todos os idiomas |
| A-12 | Info | Registrado | `D:\Testes\WinCoreManager-TestRuns\Run-VerifiedTests.ps1:113` | O script verificado usa o SDK do perfil (10.0.404), incompatível com o `global.json` (10.0.405, sem roll-forward) |

### A-01 — Verificação HTTPS sempre falhava (Alta, corrigido)

- **Evidência:** `curl.exe` (Schannel) retornou `SEC_E_WRONG_PRINCIPAL (0x80090322)`, e `Invoke-WebRequest` (.NET) recusou o certificado como inválido. O `openssl s_client` mostrou `subject CN=a248.e.akamai.net`, com SAN restrito a `*.akamaihd.net`/`*.akamaized.net`. O mesmo vale para `https://www.msftncsi.com/ncsi.txt`. Esses domínios de NCSI só funcionam por HTTP.
- **Impacto no resumo** (`DiagnosticSummaryBuilder.cs:54-92,132-156`): “ICMP sem resposta, mas HTTPS funcional” e “possível falha de DNS com HTTPS funcional” nunca apareciam. Uma rede que bloqueia 1.1.1.1 recebia “possível problema de conectividade local” (Perigo). No monitoramento, 100 % de perda virava “instabilidade” em vez da conclusão informativa. A linha HTTPS da interface exibia “Falha” em toda execução.
- **Correção:** `HttpsUri = https://www.google.com/generate_204`. O endpoint de verificação de conectividade do Google tem certificado válido segundo o Windows, devolve 204 com corpo vazio e é de um provedor independente da âncora ICMP/TCP 1.1.1.1, o que preserva a evidência múltipla. Foram validados no host, um GET cada: `www.google.com/generate_204` → 204, `cp.cloudflare.com/generate_204` → 204, `edge-http.microsoft.com/captiveportal/generate_204` → 400 por HTTPS.
- **Teste:** `SpeedTestAuditTests.Default_https_check_avoids_endpoint_without_valid_certificate`.
- **Risco residual:** o Google passa a ser contatado durante o diagnóstico. O Benchmark DNS já usa servidores do Google. Se o proprietário preferir, `https://cp.cloudflare.com/generate_204` também funciona, porém fica correlacionado com a âncora 1.1.1.1. As capturas 02, 10 e 12 (dados simulados) ainda mostram o host antigo e não foram regeneradas.

### A-02 — Escalada de requisições contra o timeout (Média, corrigido)

- **Evidência matemática:** o download Cloudflare segue 256 KiB → 1 MiB → 4 MiB enquanto a fase dura menos de 5 s. Se 256 KiB levam `t`, a requisição de 4 MiB só sai quando `5t < 5 s`, e leva `16t`. Com `t ∈ (0,9375 s; 1 s)`, ou cerca de 2,10–2,24 Mbps, ela passa dos 15 s, e o teste inteiro termina como `Failed/Timeout`. O upload (128 KiB → 512 KiB → 2 MiB) tem a mesma faixa em cerca de 1,05–1,12 Mbps, e isso vale também para o LibreSpeed. O download LibreSpeed (1, 1, 4, 8 MiB) não é afetado.
- **Correção:** `FitToRequestTimeout` limita cada requisição ao que cabe em metade do timeout na taxa medida pela requisição anterior, sempre alinhado a 1 MiB no LibreSpeed. A primeira requisição não muda. A taxa medida inclui o RTT, então a estimativa é conservadora.
- **Testes:** `Request_size_is_capped_to_half_the_timeout_at_the_measured_rate` (matemática pura) e `Slow_link_ramp_does_not_time_out_the_whole_test` (loopback limitado a cerca de 1–1,6 KB/ms com timeout de 1,5 s). No código original o segundo teste termina `Failed`.
- **Residual:** em links extremamente lentos a primeira requisição ainda pode exceder 15 s: abaixo de cerca de 0,14 Mbps no Cloudflare (256 KiB) e de 0,56 Mbps no LibreSpeed (1 MiB, menor `ckSize`). Nesses casos o resultado continua `Failed/Timeout`, o que é aceitável.

### A-03 — Contagem de bytes de requisições interrompidas (Média, corrigido)

- **Evidência:** `downloaded += bytes` e `uploaded += written` só rodavam depois de a requisição terminar com sucesso. Com cancelamento, timeout ou falha, “Dados transferidos” omitia até 8 MiB de download ou 4 MiB de upload já trafegados. O limite em si não era violado, porque nenhuma requisição nova é feita depois da falha.
- **Correção:** a contagem passa a ser feita por callback a cada leitura do corpo (download) e uma vez no `finally` do upload, com `BytesWritten`. O truncamento no limite segue contando só até `maxRead`.
- **Testes:** `Interrupted_download_counts_received_bytes_and_reports_network_error` (100 000 bytes antes da queda; o código original reportava 0) e `Failed_upload_counts_bytes_already_sent` (65 536; o código original reportava 0).

### A-04 — Classificação de `IOException` (Baixa, corrigido)

A queda da conexão durante a leitura do corpo gera `HttpIOException : IOException`, que antes caía no `catch` genérico (“UnexpectedError”, com rastreamento). Nas sondagens de latência isso abortava o teste, quando deveria contar apenas como sondagem perdida. Agora vira `NetworkError`, tratado como as demais falhas de rede. O teste do A-03 cobre esse caminho.

### A-05 — Autorização dos provedores (bloqueador de publicação)

Ver seção 4. A integração técnica está correta e sem contorno: HTTPS com validação padrão, sem redirecionamento, sem cookies, sem proxy, sem `__results`/telemetria e só com ação explícita do usuário. Mesmo assim, não há documentação oficial que autorize um aplicativo de terceiros a usar a infraestrutura.

### A-06 a A-11 — ver seção 7.

## 3. Avaliação específica do limite de 50 MB

### Como o motor mede hoje

- **Orçamento:** 30 MiB de download e 20 MiB de upload (`SpeedTestLimits`), ou 50 MiB, cerca de 52,4 MB decimais. É respeitado: cada requisição é limitada a `min(desejado, restante)`, a leitura é truncada em `maxRead` e um `Content-Length` acima do pedido é recusado. As fases são sequenciais e há uma única transferência por vez. As sondagens de latência sob carga usam corpo vazio (`__down?bytes=0` / `empty.php`), então transferências simultâneas não ultrapassam o orçamento. O payload não inclui cabeçalhos HTTP nem overhead TLS/TCP (cerca de 3–5 % a mais no fio).
- **Amostras:** download em 256 KiB, 1 MiB, 4 MiB e 8 MiB repetidos (LibreSpeed: 1, 1, 4 e 8 MiB). Upload em 128 KiB, 512 KiB, 2 MiB e 4 MiB repetidos. Fase de até 5 s. Percentil 90 das amostras com pelo menos 10 ms. Uma conexão HTTP/1.1 por vez. `Stopwatch` (monotônico) do envio da requisição até o fim do corpo (download) ou até a resposta (upload). Mbps decimais (`bytes × 8 / s / 10⁶`).
- **Comparação com o oficial:** o Cloudflare oficial (`BandwidthEngine.ts`, README do `cloudflare/speedtest`) também mede de `requestStart` ao fim, incluindo o RTT, mas desconta o tempo de servidor (`Server-Timing`). Ele sobe até requisições de 100–250 MB e só para quando uma requisição dura 1 s (`bandwidthFinishRequestDuration`). O LibreSpeed oficial usa de 3 a 6 fluxos simultâneos por 15 s, com descarte inicial (grace time) e fator de overhead de 1,06. O WinCore mede com requisições curtas e por isso fica mais sensível ao RTT.

### Modelo determinístico

Modelo usado: tempo por requisição = RTT + bytes × 8 / velocidade. É otimista, porque ignora slow start e perdas. O script está em `D:\Testes\Temp\WinCoreManager\etapa06c-20261216\cap_model.py`, e nenhuma transferência pública foi feita.

Erro da medição atual (P90) contra a velocidade real, com RTT de 20 ms:

| Velocidade | Download | Upload | Maior amostra (DL/UL) | Tempo até o limite (DL) |
| --- | --- | --- | --- | --- |
| 100 Mbps | −2,9 % | −5,6 % | 691 / 356 ms | 2,7 s |
| 300 Mbps | −8,2 % | −15,2 % | 244 / 132 ms | 1,0 s |
| 500 Mbps | −13,0 % | −23,0 % | 154 / 87 ms | 0,6 s |
| 600 Mbps | −15,2 % | −26,3 % | 132 / 76 ms | 0,6 s |
| 1.000 Mbps | −23,0 % | −37,3 % | 87 / 54 ms | 0,4 s |
| 2.500 Mbps | −42,7 % | −59,8 % | 47 / 33 ms | 0,2 s |

Com RTT de 10 ms os erros caem para cerca de metade (1 Gbps: −13 % / −23 %). Com RTT de 40 ms quase dobram (500 Mbps: −23 % / −37 %). Saturar 5 s exigiria 62 MB a 100 Mbps, 312 MB a 500 Mbps, 625 MB a 1 Gbps e 1,56 GB a 2,5 Gbps.

### Conclusões

1. **O limite é respeitado:** nenhuma combinação de requisições ultrapassa 30 + 20 MiB de payload. A-03 corrige só a contagem exibida.
2. **Representatividade:** boa até cerca de 100 Mbps (erro ≤ 6 %) e aceitável até cerca de 300 Mbps em RTT ≤ 20 ms (download −8 %, upload −15 %). Fica **materialmente subestimada a partir de 500–600 Mbps**, sobretudo no upload, e **não representa 1 Gbps nem 2,5 Gbps**. O efeito real tende a ser maior que o do modelo, por causa do slow start e do fluxo único.
3. **O estabelecimento de conexão não distorce:** a latência sem carga reutiliza a conexão aberta por `meta` ou pela seleção do servidor. A sondagem sob carga abre uma segunda conexão, e só a primeira amostra inclui o handshake; a mediana absorve esse efeito. A distorção dominante é o RTT dentro de cada requisição curta.
4. **O resultado limitado é identificado, mas sem poder de discriminação:** `LimitedByCap` liga sempre que o download passa de cerca de 50 Mbps ou o upload de cerca de 34 Mbps (30 MiB ou 20 MiB em 5 s), ou seja, em quase toda banda larga atual. O aviso aparece tanto quando a medida está correta (100 Mbps) quanto quando está 40 % abaixo (1 Gbps).
5. **Precisão enganosa:** o valor é exibido com uma casa decimal (`770,4 Mbps`) mesmo quando a incerteza passa de 20 %.

### Recomendação ao proprietário (não implementada)

| Modo | Orçamento (DL + UL) | Maior requisição (DL/UL) | Fase | Representativo até (erro ≤ ~10 %, RTT 20 ms) |
| --- | --- | --- | --- | --- |
| Econômico (atual) | 30 + 20 MiB | 8 / 4 MiB | 5 s | ~300 Mbps de download, ~150 Mbps de upload |
| Padrão | 160 + 90 MiB (~260 MB) | 32 / 16 MiB | 6 s | ~1 Gbps de download (−6,9 %), ~600 Mbps de upload (−8,2 %) |
| Completo | 700 + 300 MiB (~1 GB) | 128 / 64 MiB | 8 s | 2,5 Gbps de download (−4,4 %) e de upload (−8,5 %) |

Mudanças complementares sugeridas, de baixo consumo e a decidir:

- Exibir Mbps sem casa decimal, com o rótulo “aproximado”, quando a maior amostra durar menos de cerca de 250 ms. Esse critério deveria substituir ou complementar `LimitedByCap` como sinal de baixa representatividade.
- Opcionalmente, descontar o RTT ocioso medido do tempo de cada amostra de download. Isso aproxima o resultado do valor real sem gastar mais dados, mas é uma mudança de metodologia e precisa de homologação. O modo Completo deve continuar voluntário, com confirmação explícita do consumo e respeitando a decisão de autorização (A-05).

## 4. Evidências de autorização dos provedores

Fontes consultadas em 2026-12-16 por leitura direta das páginas oficiais.

### Cloudflare (`speed.cloudflare.com/meta`, `/__down`, `/__up`)

- **Licença:** o `LICENSE` do `cloudflare/speedtest` (MIT, “Copyright (c) 2023 Cloudflare”) cobre o software, não o serviço.
- **README do módulo:** documenta `downloadApiUrl`/`uploadApiUrl` com padrão em `https://speed.cloudflare.com/__down|__up`, para quem incorpora o módulo. O mesmo README informa que os resultados são coletados pela Cloudflare ao fim do teste para estatísticas agregadas. O WinCore não envia resultados, então se afasta do uso que o módulo prevê.
- **Ausências:** nenhuma frase autoriza expressamente clientes de terceiros, e menos ainda clientes nativos reimplementados, a usar os endpoints. Não há limites de uso publicados. O código oficial só trata HTTP 429 com `Retry-After`.
- **Termos do site** (`cloudflare.com/website-terms`, vigentes desde 1º/08/2025, linkados no rodapé de `speed.cloudflare.com`): a seção 7 proíbe sobrecarregar os servidores ou APIs e exceder ou contornar limites. Não há proibição genérica de acesso automatizado.
- **Privacidade:** `speed.cloudflare.com` informa que o IP é compartilhado com a Cloudflare e processado conforme a política de privacidade, que o IP é truncado (/24 IPv4, /48 IPv6) e que medições anonimizadas são compartilhadas com parceiros. A política geral (`cloudflare.com/privacypolicy`) não trata especificamente do teste de velocidade.
- **Conclusão:** há consentimento implícito apenas para o módulo oficial. A autorização para o cliente WinCore **não está comprovada**, o que é **bloqueador de publicação** da integração Cloudflare até haver confirmação escrita da Cloudflare ou decisão jurídica do proprietário.

### LibreSpeed (`librespeed.org/backend-servers/servers.php` e servidores da lista)

- **Licença:** `speedtest` e `speedtest-cli` são LGPL-3.0, uma licença do software. A lista `servers.php` é um JSON sem termos, licença ou campos de uso, com 23 servidores de patrocinadores (Clouvider, Sharktech, RackGenius, CESNET, GARR e outros).
- **Ausências:** nenhuma fonte oficial lida autoriza ou proíbe apps de terceiros a usar a lista pública ou os servidores patrocinados. Não há política de uso justo nem limites publicados. Os clientes de terceiros citados no README apontam para o servidor próprio do usuário.
- **Privacidade:** a página `librespeed.org` declara telemetria habilitada no servidor de demonstração, com IP, ISP e localização aproximada, e o contato para exclusão de dados aparece literalmente como “TO BE FILLED BY DEVELOPER”. Cada servidor da lista é de um terceiro diferente, com políticas não publicadas na lista. O WinCore não chama `telemetry.php` nem `getIP.php`.
- **Conclusão:** a autorização **não está comprovada** e a política de privacidade é incompleta, o que é **bloqueador de publicação** da integração LibreSpeed com a lista pública. Alternativas sem contorno: autorização escrita dos mantenedores ou patrocinadores, ou um servidor LibreSpeed próprio do proprietário (LGPL-3.0), configurado como única origem.

### Fast.com e Speedtest

Confirmado em `NetworkDiagnosticViewModel.cs:1035-1060`: apenas dois `Uri` fixos (`https://fast.com/` e `https://www.speedtest.net/pt`), com validação de esquema, host, caminho, query e fragmento, abertos pelo navegador padrão em clique voluntário. Não há WebView, automação nem captura.

## 5. Conformidade de licenciamento

| Projeto | Commit (verificado no GitHub) | Licença verificada | Arquivos/conceitos | Distribuição |
| --- | --- | --- | --- | --- |
| NETworkManager | `7ce8a82` existe (“Bump semver…”) | GPL-3.0 (LICENSE no commit) | `LatencyStatistics.cs` e `LatencyAccumulator.cs` confirmados em `Source/NETworkManager.Models/Network`; `TracerouteHop.cs` não confirmado (listagem truncada) | `NOTICE-NETworkManager.md`; texto GPL-3.0 do próprio projeto |
| WirePeep | `61ae143` existe (“Fix whitespace”) | MIT, “Copyright (c) 2020 Bill Menees” (idêntico ao distribuído) | Conceitos de peer group/interrupções | `WirePeep-LICENSE.txt` + NOTICE |
| Cloudflare Speedtest | `564a2c1` existe (“bump version to 1.17.0”) | MIT, “Copyright (c) 2023 Cloudflare” (idêntico) | Metodologia (`BandwidthEngine.ts`, configuração padrão) | `CloudflareSpeedtest-LICENSE.txt` + NOTICE |
| LibreSpeed / speedtest-cli | `172e15b` / `8ff85ef` existem | LGPL-3.0 (texto confirmado) | Protocolo `servers.php`/`garbage.php`/`empty.php` | `LibreSpeed-LICENSE.txt` (165 linhas, LGPL-3.0) + NOTICE |

- Nenhum código literal, binário, runtime ou dependência de pacote foi incorporado: o diff não altera `.csproj` nem pacotes. As obrigações se limitam a atribuição e avisos, que estão presentes em `THIRD-PARTY-NOTICES.md`, `distribution/Licencas/AVISOS.md`, `docs/LICENSING.md` e nos cabeçalhos dos arquivos adaptados.
- LGPL-3.0 e MIT são compatíveis com a GPL-3.0 do produto. O texto GPL-3.0, que a LGPL-3.0 também referencia, é distribuído como licença do WinCore.
- As datas dos commits não foram extraídas das páginas. O `TracerouteHop.cs` não foi confirmado, e o NOTICE o cita como referência conceitual.
- Licença do código não equivale a autorização de infraestrutura; ver seção 4.

## 6. Resultados dos testes

- **Build:** `dotnet build WinCoreManager.sln -c Release -warnaserror` com SDK 10.0.405 (`C:\Program Files\dotnet`): **0 erros, 0 avisos**.
- **Testes novos** (`tests/.../Network/Diagnostics/SpeedTestAuditTests.cs`, 5 casos): todos passam. No código original, os 4 casos executáveis **falham** como esperado (Completed/Failed, 65 536/0, `NetworkError`/`UnexpectedError` e host `msftconnecttest`). O caso de matemática pura não compila contra o código original.
- **Direcionados** (`Network.Diagnostics`, `NetworkAuditCorrections`, `NetworkNativeAndOui`): **60 aprovados, 0 falhas** (`D:\Testes\Temp\WinCoreManager\etapa06c-20261216\targeted\targeted.trx`).
- **Suíte integral:** execução única sobre os binários finais: **4.067 testes, 4.035 aprovados, 30 ignorados e 2 falhas** em 12 min 49 s (`D:\Testes\Temp\WinCoreManager\etapa06c-20261216\full2\suite-integral.trx` e `.log`). As 2 falhas são as ambientais conhecidas `Rc27Stage10IntegrationTests.NativeFixtureFlowsFromInventoryThroughHistoryAndExplicitDiscard` (Streamlabs e vMix), com a mensagem “Tente remover quando as transações do Registro (KTM) estiverem disponíveis”. Neste boot, o host voltou a recusar o KTM (`RegOpenKeyTransactedW` 6801), e por isso há 21 ignorados a mais (23 de `Rc27SelectiveExecutionTests` e 1 de `Rc27Stage08FallbacksTests`, contra os 2 habituais), além dos 9 condicionais da referência. Este ciclo não altera o Registro. Em relação à referência 05E (4.062 / 4.053 / 9 / 0), o total cresceu exatamente nos 5 testes novos, e todo o resto do delta é ambiental. Uma primeira execução (`full\`) foi descartada porque rodou sobre binários desatualizados: restaurar os arquivos com `Copy-Item` preservou os timestamps antigos e o build incremental não recompilou. O build final foi refeito com `--no-incremental`.
- **Execução:** a suíte foi rodada diretamente com `dotnet test --no-build`, `MaxCpuCount=1`, `ParallelizeTestCollections=false` e `WINCORE_TEST_COLLECTION_ORDER=forward`. O script `Run-VerifiedTests.ps1` escolhe o SDK 10.0.404 do perfil, incompatível com o `global.json` (A-12). Os testes condicionais não foram forçados.
- Não foram executados testes públicos de velocidade, varreduras de rede física nem alterações no Windows. As únicas conexões externas da auditoria foram GETs únicos de verificação de certificado e status, descritos no A-01.

## 7. Pendências complexas

| ID | Severidade | Complexidade | Arquivo e linha | Evidência e impacto | Solução proposta | Testes | Risco de regressão |
| --- | --- | --- | --- | --- | --- | --- | --- |
| A-05 | Alta (publicação) | 2 (técnica) / externa | `CloudflareSpeedTestEngine.cs:13`, `LibreSpeedEngine.cs:14` | Autorização não comprovada (seção 4) | Obter autorização escrita; ou servidor LibreSpeed próprio; ou ocultar o provedor até a decisão | Teste de configuração do endpoint escolhido | Baixo |
| A-06 | Média | 5 | `SpeedTestModels.cs:29-31`; `SpeedTestSupport.cs` (tamanhos e `LimitedByCap`); `NetworkDiagnosticPresentation.cs:56` | Subestima ≥ 300–500 Mbps; aviso limitado sempre ligado; casa decimal enganosa | Modos Econômico/Padrão/Completo (seção 3), sinal de baixa representatividade pela duração da maior amostra e arredondamento | Modelo determinístico, loopback com taxas simuladas, UI e exportação | Médio: consumo de dados, tempo e textos em 3 idiomas |
| A-07 | Média | 3 | `LibreSpeedEngine.cs:23,145` | `Take(6)` na ordem da lista; usuário fora da Europa pode medir um servidor distante; o CLI oficial sonda todos | Sondar todos os servidores válidos (≤ 30), com concorrência 3 e timeout 3 s, ou permitir a escolha; depende do A-05 | Fixture com 10 servidores e latências distintas | Baixo: mais requisições a terceiros |
| A-08 | Baixa | 2 | `SpeedTestSupport.cs` (`ShortSamples`) | Limitação nunca exibida nem exportada | Texto localizado na UI/TXT | Apresentação e exportação | Baixo |
| A-09 | Baixa | 2 | `Strings*.resx`, `Etapa05EDiagnosticsCapture.cs` | “Limite de 50 MB atingido” quando só o download (30 MiB) foi; “MB” para MiB; captura 07 com `LimitedByCap` e 12 MB cancelados | Texto por direção (download/upload), unidade MiB, fixture coerente | Localização e harness | Baixo |
| A-10 | Baixa | 1 | `Strings*.resx` (subtítulo de Rede e Internet) | Subtítulo não menciona o Diagnóstico nem os contatos externos | Revisar a cópia nos 3 idiomas | Localização | Baixo |
| A-11 | Baixa | 1 | `NetworkDiagnosticViewModel.cs:1038,1047` | Speedtest em português para EN/ES | `https://www.speedtest.net/` sem idioma, ajustando a validação de caminho | Teste da validação de links | Baixo |

P-02, P-03, P-06 e P-07 seguem conforme as decisões anteriores, porque não surgiu evidência nova.

## 8. Riscos residuais

- **Confirmações independentes:**
  - **P-01:** `Read` propaga `IOException`/`UnauthorizedAccessException`, e só `JsonException`/`NotSupportedException`/`ArgumentException` vão para `.bad`. Os chamadores tratam E/S: `NetworkScannerViewModel.cs:411-416,561-565`, `DnsBenchmarkViewModel.cs:743-753`, `NetworkDiagnosticViewModel.cs:983-992` e as janelas de histórico.
  - **P-04:** aviso no plano, no resultado, no TXT e na troca de idioma (`DnsBenchmarkViewModel.cs:485,709,1181`; `NetworkPage.xaml:503,629`).
  - **P-05:** índice 0 recusado; `ResolveIpNetEntry2` por índice; `SendARP` só com origem IPv4; cache e planner filtrados por índice; sem L2 em VPN/loopback.
- **P-05 residual:** `SelectSourceAddress` volta ao primeiro IPv4 do adaptador quando nenhum está na sub-rede do alvo. Os alvos planejados são da sub-rede, mas para um alvo fora dela o `SendARP` pode resolver o próximo salto. Dois adaptadores com o mesmo IPv4 local não são distinguíveis pelo `SendARP`; o caminho nativo por índice vem antes.
- **Atribuição por interface:** sondagens ICMP/TCP/HTTPS e teste de velocidade seguem a tabela de rotas, e a limitação é exibida.
- **Precisão:** fluxo único, sem desconto de tempo de servidor e limite de 50 MB (A-06). A perda de pacotes Cloudflare continua indisponível, sem TURN.
- **Lista LibreSpeed:** aceita qualquer host HTTPS publicado, inclusive endereços privados. Exploração exigiria comprometer `librespeed.org`, e o efeito se limita a GET/POST de dados aleatórios.
- **Wi-Fi e fabricantes:** os offsets nativos de `NetworkAdapterDetailProvider` não foram reauditados nesta etapa.
- **Ambiente:** o KTM 6801 pode voltar neste host, o resíduo do DualDistribution segue arquivado e o script verificado é incompatível com o SDK fixado (A-12).

## 9. Checklist de homologação manual

- [ ] Rodar o diagnóstico de conectividade em rede comum e confirmar a linha **HTTPS Aprovado** com `www.google.com` (A-01).
- [ ] Bloquear ICMP no firewall local de teste e confirmar “ICMP sem resposta, mas HTTPS funcional”.
- [ ] Em rede que bloqueie 1.1.1.1 (ou em VPN corporativa), confirmar que não aparece “possível problema de conectividade local” quando o HTTPS funciona.
- [ ] Teste de velocidade Cloudflare e LibreSpeed (um por vez, só após a decisão do A-05): conferir servidor, Mbps, dados transferidos ≤ 50 MiB, aviso de limite e cancelamento no meio do download (os dados transferidos devem incluir a parte recebida; A-03).
- [ ] Se houver um link lento (≤ 3 Mbps, ou limitação de banda no roteador), confirmar que o teste conclui em vez de falhar por timeout (A-02).
- [ ] Em conexão ≥ 500 Mbps, comparar com o teste oficial do provedor no navegador e registrar a diferença, para subsidiar a decisão do A-06.
- [ ] Monitoramento 30 s, 60 s e 5 min; cancelar e fechar o aplicativo durante a execução.
- [ ] Traceroute alcançável, inalcançável e com saltos sem resposta.
- [ ] Exclusão mútua com Scanner, Benchmark DNS e Benchmark de Rede; liberação após sucesso, falha, cancelamento e encerramento.
- [ ] Salvar, abrir e limpar histórico; exportar CSV/TXT e conferir a neutralização de fórmulas.
- [ ] PT-BR, EN-US e ES-ES; temas claro, escuro e alto contraste; teclado e leitor de tela.
- [ ] Revisar os textos do A-09 e do A-10 antes da publicação.

## 10. Recomendação sobre a Etapa 07

**Prosseguir para a Etapa 07 (homologação prática pelo proprietário).** Não há falha de segurança, de integridade ou de perda de dados. O defeito de alta gravidade (A-01) e os defeitos do motor de velocidade (A-02 a A-04) estão corrigidos e cobertos por testes.

Condições para a publicação, e não para a homologação:

1. Decidir o A-05 para cada provedor: autorização escrita, servidor próprio ou ocultar o provedor. Até lá, as duas integrações de velocidade não devem ir para uma versão pública.
2. Decidir os modos e a apresentação de precisão do A-06.
3. Regenerar as capturas 02, 07, 10 e 12 depois dos ajustes de texto (A-01, A-09).

Commit exclusivamente local nesta etapa. Versão, `main`, tags, releases, site oficial e PR do WinGet não foram alterados, não houve push e a homologação não foi iniciada.
